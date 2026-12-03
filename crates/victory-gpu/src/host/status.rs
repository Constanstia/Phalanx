//! A small box over the game window while pipelines are built behind a
//! black screen, so that whoever is at the screen knows the game is working.
//!
//! It is a window of our own on its own thread (`victory-status`), owned by
//! the game window: it stays when the game shows nothing for many seconds,
//! where a box drawn into the game's own frames would freeze with them. It
//! never takes focus or clicks. Its inputs are counters only, so presenting
//! and the pipeline threads never wait on it.

use std::cell::RefCell;
use std::collections::VecDeque;
use std::sync::Once;
use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};
use std::time::{Duration, Instant};

use windows::Win32::Foundation::{COLORREF, HWND, LPARAM, LRESULT, RECT, WPARAM};
use windows::Win32::Graphics::Gdi::{
    BeginPaint, CLEARTYPE_QUALITY, CLIP_DEFAULT_PRECIS, CreateFontW, CreateSolidBrush, DEFAULT_CHARSET, DT_CALCRECT,
    DT_NOPREFIX, DT_SINGLELINE, DeleteObject, DrawTextW, EndPaint, FW_NORMAL, FW_SEMIBOLD, FillRect, GetDC, HFONT,
    InvalidateRect, OUT_DEFAULT_PRECIS, PAINTSTRUCT, ReleaseDC, SelectObject, SetBkMode, SetTextColor, TRANSPARENT,
    UpdateWindow,
};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::WindowsAndMessaging::{
    CreateWindowExW, DefWindowProcW, DestroyWindow, DispatchMessageW, GetWindowRect, HTTRANSPARENT, IsWindow,
    LWA_ALPHA, MA_NOACTIVATE, MSG, PM_REMOVE, PeekMessageW, RegisterClassExW, SW_HIDE, SW_SHOWNOACTIVATE,
    SWP_NOACTIVATE, SWP_NOZORDER, SetLayeredWindowAttributes, SetWindowPos, ShowWindow, TranslateMessage,
    WM_MOUSEACTIVATE, WM_NCHITTEST, WM_PAINT, WNDCLASSEXW, WS_EX_LAYERED, WS_EX_NOACTIVATE, WS_EX_TOOLWINDOW,
    WS_EX_TRANSPARENT, WS_POPUP,
};
use windows::core::{HSTRING, PCWSTR, w};

/// The game window (0: none yet), kept when its swap chain is made.
static GAME_WINDOW: AtomicUsize = AtomicUsize::new(0);
/// Whether the status thread was started (once a run).
static STARTED: AtomicBool = AtomicBool::new(false);
/// How often the box is looked at and redrawn.
const TICK: Duration = Duration::from_millis(250);
/// The box's ground and text (0x00BBGGRR): dark grey, light grey.
const GROUND: COLORREF = COLORREF(0x001C_1A18);
const INK: COLORREF = COLORREF(0x00E8_E8E8);

/// The box's title: our name (the Phalanx copy's renaming makes it Phalanx there).
const NAME: &str = "Phalanx";
/// No steady frame for this long, with pipelines waiting: the box appears.
const APPEAR_MS: u64 = 1500;
/// A steady frame this recent: the box goes away.
const FRAME_BACK_MS: u64 = 500;
/// Nothing waiting for this long: the box goes away.
const IDLE_MS: u64 = 1000;

/// Whether the box shows, given whether it showed (the gap between
/// [`FRAME_BACK_MS`] and [`APPEAR_MS`] keeps it as it was, so it cannot
/// flicker), the pipelines waiting, the time since a steady frame and the
/// time since anything waited.
pub(crate) fn shown(was_shown: bool, waiting: u64, since_frame_ms: u64, idle_ms: u64) -> bool {
    if was_shown {
        since_frame_ms >= FRAME_BACK_MS && idle_ms < IDLE_MS
    } else {
        waiting > 0 && since_frame_ms >= APPEAR_MS
    }
}

/// The box's lines: the name first; the last only with a list from an
/// earlier run (`early_listed` pipelines), the made share of it, at most 100%.
pub(crate) fn lines(made: u64, waiting: u64, per_second: u64, early_listed: usize) -> Vec<String> {
    let mut lines = vec![
        NAME.to_owned(),
        "Building shaders for this PC.".to_owned(),
        "The screen stays black until they are ready.".to_owned(),
        format!("{} built · {} waiting · {} a second", grouped(made), grouped(waiting), grouped(per_second)),
    ];
    if early_listed > 0 {
        let early = early_listed as u64;
        let percent = ((made * 100 + early / 2) / early).min(100);
        lines.push(format!("About {percent}% of what loading needed last time."));
    }
    lines
}

/// `n` with a comma between each three digits.
fn grouped(n: u64) -> String {
    let digits = n.to_string();
    let mut out = String::with_capacity(digits.len() + digits.len() / 3);
    for (i, c) in digits.chars().enumerate() {
        if i > 0 && (digits.len() - i).is_multiple_of(3) {
            out.push(',');
        }
        out.push(c);
    }
    out
}

/// The game window, kept for the box to sit over.
pub(crate) fn set_window(hwnd: HWND) {
    GAME_WINDOW.store(hwnd.0 as usize, Ordering::Relaxed);
}

/// Starts the status thread the first time the box is needed (from the
/// pipeline queue). Cheap once started; never waits. A run without a game
/// window (a prebuild) never starts it.
pub(crate) fn poke() {
    if STARTED.load(Ordering::Relaxed)
        || !crate::toggled!("VICTORY_PIPELINE_STATUS")
        || GAME_WINDOW.load(Ordering::Relaxed) == 0
        || crate::pipeline::making() == 0
        || crate::pipeline::since_steady_frame_ms() < APPEAR_MS
        || STARTED.swap(true, Ordering::Relaxed)
    {
        return;
    }
    if let Err(e) = std::thread::Builder::new().name("victory-status".into()).spawn(run) {
        tracing::warn!(error = %e, "no pipeline status thread");
    }
}

/// The status thread: looks at the counters four times a second and shows,
/// updates or hides the box. It never waits on its message queue: the box
/// shares an input queue with the game window's thread, the one that is
/// not pumping while the screen is black.
fn run() {
    let mut was = false;
    let mut last_busy = Instant::now();
    let mut samples: VecDeque<(Instant, u64)> = VecDeque::with_capacity(9);
    let mut window: Option<StatusWindow> = None;
    let mut told = false;
    loop {
        let now = Instant::now();
        let waiting = crate::pipeline::making();
        let made = crate::pipeline::made();
        let since = crate::pipeline::since_steady_frame_ms();
        if waiting > 0 {
            last_busy = now;
        }
        let idle_ms = now.duration_since(last_busy).as_millis() as u64;
        let owner = HWND(GAME_WINDOW.load(Ordering::Relaxed) as *mut _);
        // SAFETY: IsWindow accepts any value.
        let alive = !owner.is_invalid() && unsafe { IsWindow(Some(owner)) }.as_bool();
        let want = alive && crate::toggled!("VICTORY_PIPELINE_STATUS") && shown(was, waiting, since, idle_ms);
        if want != was {
            if want {
                tracing::info!(waiting, no_frame_ms = since, "pipeline status window shown");
            } else {
                tracing::info!(waiting, no_frame_ms = since, made, "pipeline status window hidden");
            }
        }
        // A box owned by a window that is gone or no longer the game's goes.
        if window.as_ref().is_some_and(|w| !alive || w.owner != owner) {
            window = None;
        }
        samples.push_back((now, made));
        if samples.len() > 8 {
            samples.pop_front();
        }
        if want {
            if window.is_none() {
                match StatusWindow::new(owner) {
                    Ok(w) => window = Some(w),
                    Err(e) if !told => {
                        told = true;
                        tracing::warn!(error = %e, "no pipeline status window");
                    }
                    Err(_) => {}
                }
            }
            if let Some(w) = &mut window {
                let (then, before) = samples[0];
                let ms = now.duration_since(then).as_millis() as u64;
                let rate = (made.saturating_sub(before) * 1000).checked_div(ms).unwrap_or(0);
                w.show(&lines(made, waiting, rate, crate::pipeline::early_listed()));
            }
        } else if let Some(w) = &mut window {
            w.hide();
        }
        was = want;
        let mut message = MSG::default();
        // SAFETY: this thread's own messages, taken without waiting.
        unsafe {
            while PeekMessageW(&mut message, None, 0, 0, PM_REMOVE).as_bool() {
                let _ = TranslateMessage(&message);
                DispatchMessageW(&message);
            }
        }
        std::thread::sleep(TICK);
    }
}

/// What the box paints: its lines (UTF-16), their heights, the fonts (the
/// window's) and the padding.
struct Look {
    lines: Vec<Vec<u16>>,
    heights: Vec<i32>,
    title: HFONT,
    body: HFONT,
    pad: i32,
}

thread_local! {
    /// For [`paint`], which runs on the status thread.
    static LOOK: RefCell<Option<Look>> = const { RefCell::new(None) };
}

/// The box: a click-through, never-activated tool window owned by the game window.
struct StatusWindow {
    hwnd: HWND,
    owner: HWND,
    at: RECT,
    /// The font size in pixels and the title's and lines' fonts.
    fonts: Option<(i32, HFONT, HFONT)>,
    visible: bool,
}

/// The box's window class (the presenter never takes a window of it).
pub(super) const CLASS: PCWSTR = w!("VictoryPipelineStatus");

impl StatusWindow {
    fn new(owner: HWND) -> windows::core::Result<Self> {
        static REGISTER: Once = Once::new();
        // SAFETY: registers our class once and makes a window of it on this thread.
        unsafe {
            let instance = GetModuleHandleW(None)?;
            REGISTER.call_once(|| {
                let class = WNDCLASSEXW {
                    cbSize: size_of::<WNDCLASSEXW>() as u32,
                    lpfnWndProc: Some(window_proc),
                    hInstance: instance.into(),
                    lpszClassName: CLASS,
                    ..Default::default()
                };
                RegisterClassExW(&class);
            });
            let hwnd = CreateWindowExW(
                WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW,
                CLASS,
                &HSTRING::from(NAME),
                WS_POPUP,
                0,
                0,
                1,
                1,
                Some(owner),
                None,
                Some(instance.into()),
                None,
            )?;
            SetLayeredWindowAttributes(hwnd, COLORREF(0), 235, LWA_ALPHA)?;
            Ok(Self { hwnd, owner, at: RECT::default(), fonts: None, visible: false })
        }
    }

    /// Shows `lines` centred on the game window, sized to fit them.
    fn show(&mut self, lines: &[String]) {
        let mut owner = RECT::default();
        // SAFETY: a window handle checked alive this tick.
        if unsafe { GetWindowRect(self.owner, &mut owner) }.is_err() {
            return;
        }
        // Text sized to the game window: a 45th of its height, 16 to 48 pixels.
        let px = ((owner.bottom - owner.top) / 45).clamp(16, 48);
        if self.fonts.is_none_or(|(at, ..)| at != px) {
            self.free_fonts();
            self.fonts = Some((px, font(px, FW_SEMIBOLD.0), font(px, FW_NORMAL.0)));
        }
        let Some((_, title, body)) = self.fonts else { return };
        let mut look = Look {
            lines: lines.iter().map(|l| l.encode_utf16().collect()).collect(),
            heights: Vec::new(),
            title,
            body,
            pad: px,
        };
        let (width, height) = measure(self.hwnd, &mut look);
        LOOK.with(|l| *l.borrow_mut() = Some(look));
        let at = RECT {
            left: owner.left + (owner.right - owner.left - width) / 2,
            top: owner.top + (owner.bottom - owner.top - height) / 2,
            right: 0,
            bottom: 0,
        };
        let at = RECT { right: at.left + width, bottom: at.top + height, ..at };
        // SAFETY: our own window, on its own thread.
        unsafe {
            if at != self.at {
                self.at = at;
                let _ = SetWindowPos(self.hwnd, None, at.left, at.top, width, height, SWP_NOACTIVATE | SWP_NOZORDER);
            }
            if !self.visible {
                self.visible = true;
                let _ = ShowWindow(self.hwnd, SW_SHOWNOACTIVATE);
            }
            let _ = InvalidateRect(Some(self.hwnd), None, false);
            let _ = UpdateWindow(self.hwnd);
        }
    }

    fn hide(&mut self) {
        if self.visible {
            self.visible = false;
            // SAFETY: our own window.
            let _ = unsafe { ShowWindow(self.hwnd, SW_HIDE) };
        }
    }

    /// Frees the fonts; the look that names them goes too.
    fn free_fonts(&mut self) {
        LOOK.with(|l| l.borrow_mut().take());
        if let Some((_, title, body)) = self.fonts.take() {
            // SAFETY: our fonts, selected into no device context now.
            unsafe {
                let _ = DeleteObject(title.into());
                let _ = DeleteObject(body.into());
            }
        }
    }
}

impl Drop for StatusWindow {
    fn drop(&mut self) {
        // SAFETY: our own window (already gone with its owner is harmless).
        let _ = unsafe { DestroyWindow(self.hwnd) };
        self.free_fonts();
    }
}

/// Segoe UI, `px` pixels high, of `weight`.
fn font(px: i32, weight: u32) -> HFONT {
    // SAFETY: a plain font request.
    unsafe {
        CreateFontW(
            -px,
            0,
            0,
            0,
            weight as i32,
            0,
            0,
            0,
            DEFAULT_CHARSET,
            OUT_DEFAULT_PRECIS,
            CLIP_DEFAULT_PRECIS,
            CLEARTYPE_QUALITY,
            0,
            w!("Segoe UI"),
        )
    }
}

/// Fills `look.heights` and gives the box's size: the widest line and the
/// lines' heights (a third of a line after the title), with the padding.
fn measure(hwnd: HWND, look: &mut Look) -> (i32, i32) {
    let (mut width, mut height) = (0, 0);
    // SAFETY: a device context of our window, released before returning.
    unsafe {
        let dc = GetDC(Some(hwnd));
        let old = SelectObject(dc, look.title.into());
        look.heights.clear();
        for (i, line) in look.lines.iter_mut().enumerate() {
            SelectObject(dc, if i == 0 { look.title } else { look.body }.into());
            let mut r = RECT::default();
            let h = DrawTextW(dc, line, &mut r, DT_CALCRECT | DT_SINGLELINE | DT_NOPREFIX);
            let h = if i == 0 { h + look.pad / 3 } else { h };
            look.heights.push(h);
            width = width.max(r.right - r.left);
            height += h;
        }
        SelectObject(dc, old);
        ReleaseDC(Some(hwnd), dc);
    }
    (width + 2 * look.pad, height + 2 * look.pad)
}

fn paint(hwnd: HWND) {
    let mut ps = PAINTSTRUCT::default();
    // SAFETY: the paint of our own window, on its thread.
    unsafe {
        let dc = BeginPaint(hwnd, &mut ps);
        let brush = CreateSolidBrush(GROUND);
        FillRect(dc, &ps.rcPaint, brush);
        let _ = DeleteObject(brush.into());
        LOOK.with(|look| {
            if let Some(look) = look.borrow_mut().as_mut() {
                SetBkMode(dc, TRANSPARENT);
                SetTextColor(dc, INK);
                let old = SelectObject(dc, look.title.into());
                let mut y = look.pad;
                for (i, line) in look.lines.iter_mut().enumerate() {
                    SelectObject(dc, if i == 0 { look.title } else { look.body }.into());
                    let h = look.heights.get(i).copied().unwrap_or(0);
                    let mut r = RECT { left: look.pad, top: y, right: i32::MAX / 2, bottom: y + h };
                    DrawTextW(dc, line, &mut r, DT_SINGLELINE | DT_NOPREFIX);
                    y += h;
                }
                SelectObject(dc, old);
            }
        });
        let _ = EndPaint(hwnd, &ps);
    }
}

extern "system" fn window_proc(hwnd: HWND, message: u32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    match message {
        // Clicks fall through to the game; a click never activates the box.
        WM_NCHITTEST => LRESULT(HTTRANSPARENT as isize),
        WM_MOUSEACTIVATE => LRESULT(MA_NOACTIVATE as isize),
        WM_PAINT => {
            paint(hwnd);
            LRESULT(0)
        }
        // SAFETY: the default handling for our window.
        _ => unsafe { DefWindowProcW(hwnd, message, wparam, lparam) },
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn appears_after_a_second_and_a_half_without_a_frame() {
        assert!(shown(false, 5, 1500, 0));
        assert!(!shown(false, 5, 1499, 0));
        assert!(!shown(false, 0, 60_000, 0)); // nothing waiting
    }

    #[test]
    fn stays_through_a_crawl() {
        assert!(shown(true, 5, 60_000, 0));
        assert!(shown(true, 0, 60_000, 999)); // the queue empty for under a second
        assert!(shown(true, 5, 500, 0));
    }

    #[test]
    fn goes_when_frames_are_back_or_nothing_waits() {
        assert!(!shown(true, 5, 499, 0));
        assert!(!shown(true, 0, 60_000, 1000));
    }

    #[test]
    fn no_flicker_between_the_edges() {
        for ms in [500, 1000, 1499] {
            assert!(!shown(false, 5, ms, 0));
            assert!(shown(true, 5, ms, 0));
        }
    }

    #[test]
    fn box_text() {
        assert_eq!(
            lines(1240, 380, 25, 0),
            [
                "Phalanx",
                "Building shaders for this PC.",
                "The screen stays black until they are ready.",
                "1,240 built · 380 waiting · 25 a second",
            ]
        );
        assert_eq!(lines(600, 0, 0, 1000)[4], "About 60% of what loading needed last time.");
        assert_eq!(lines(5000, 1, 1, 1000)[4], "About 100% of what loading needed last time.");
    }

    #[test]
    fn thousands() {
        assert_eq!(grouped(0), "0");
        assert_eq!(grouped(999), "999");
        assert_eq!(grouped(1000), "1,000");
        assert_eq!(grouped(1_234_567), "1,234,567");
    }
}
