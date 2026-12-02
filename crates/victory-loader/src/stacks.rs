//! Where every thread is: `VICTORY_STACKS=<seconds>[,<seconds>...]` prints
//! each thread's unwound stack as `module+rva` that many seconds after
//! [`dump_stacks_on_schedule`], to find what a title waits on.

use std::ffi::c_void;

use windows_sys::Wdk::System::Threading::{
    NtQueryInformationThread, ThreadBasicInformation, ThreadQuerySetWin32StartAddress,
};
use windows_sys::Win32::Foundation::{CloseHandle, HANDLE, INVALID_HANDLE_VALUE, LocalFree};
use windows_sys::Win32::System::Diagnostics::Debug::{
    CONTEXT, CONTEXT_FULL_AMD64, GetThreadContext, ReadProcessMemory,
};
use windows_sys::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, TH32CS_SNAPTHREAD, THREADENTRY32, Thread32First, Thread32Next,
};
use windows_sys::Win32::System::Threading::{
    GetCurrentProcess, GetCurrentProcessId, GetCurrentThreadId, GetThreadDescription, OpenThread, ResumeThread,
    SuspendThread, THREAD_GET_CONTEXT, THREAD_QUERY_INFORMATION, THREAD_SUSPEND_RESUME,
};

use crate::crash::{MAX_FRAMES, locate, unwind_copy};

/// The most of a stack copied for a walk ([rames_of]), and the zeros after.
const COPY_BYTES: usize = 512 << 10;
const COPY_SLACK: usize = 64 << 10;

thread_local! {
    /// A walking thread's copy of the stack it walks, made before any suspend.
    static COPY: std::cell::RefCell<Vec<u8>> = std::cell::RefCell::new(vec![0; COPY_BYTES + COPY_SLACK]);
}

/// Reads `VICTORY_STACKS` and, if set, starts a thread that prints every
/// thread's stack at each listed time (seconds from now).
pub fn dump_stacks_on_schedule() {
    let Ok(list) = std::env::var("VICTORY_STACKS") else {
        return;
    };
    let times = schedule(&list);
    let start = std::time::Instant::now();
    std::thread::spawn(move || {
        for at in times {
            std::thread::sleep(at.saturating_sub(start.elapsed()));
            dump_stacks();
        }
    });
}

/// The times in a `VICTORY_STACKS` list (seconds, comma-separated), in
/// order. Negative times are now; times no `Duration` holds (`inf`, `NaN`,
/// `1e20`) are left out instead of panicking the dump thread.
fn schedule(list: &str) -> Vec<std::time::Duration> {
    let mut times: Vec<_> = list
        .split(',')
        .filter_map(|t| t.trim().parse::<f64>().ok())
        .filter(|t| !t.is_nan())
        .filter_map(|t| std::time::Duration::try_from_secs_f64(t.max(0.0)).ok())
        .collect();
    times.sort();
    times
}

/// Starts a thread that writes every thread's stack to the log (as
/// [`dump_stacks`] prints them) when the title has presented at least once
/// and then not for `VICTORY_STALL_STACKS` seconds (20; 0: no watch): once
/// for each such stop, and not again until presents have come back and
/// stopped again. `presented` is the count of presents so far. The thread
/// looks once a second and sleeps between its looks.
///
/// Single frames of 36 to 102 s with the card idle and nothing waited for
/// (2026-11-29) left no word in the log of where the title's threads stood.
/// shortcut: the dumper suspends one thread at a time, only while its
/// registers and stack are copied through the kernel, so a thread stopped
/// while it holds a lock cannot stop the others; but naming the frames and
/// writing them afterwards take the loader's lock and the log's, and if a
/// stuck thread holds one of those for good this watch thread stands still
/// with it (the title's own threads do not). Walk on a thread made at the
/// start, with a time limit, if a dump is seen cut short.
pub fn dump_stacks_on_stall(presented: fn() -> u64) {
    let after = stall_seconds(std::env::var("VICTORY_STALL_STACKS").ok().as_deref());
    if after == 0 {
        return;
    }
    let watch = move || {
        let mut stall = Stall::default();
        loop {
            std::thread::sleep(std::time::Duration::from_secs(1));
            let presents = presented();
            if stall.look(presents, after) {
                tracing::warn!(
                    "no present for {after} s after {presents} presents: the stack of every thread follows \
                     (VICTORY_STALL_STACKS=<seconds>, 0: no watch)"
                );
                stacks_to(|line| tracing::warn!("{line}"));
            }
        }
    };
    if let Err(e) = std::thread::Builder::new().name("victory-stall-watch".to_owned()).spawn(watch) {
        tracing::warn!(error = %e, "no stall watch: its thread was not made");
    }
}

/// The seconds without a present after which the stall watch speaks, from
/// `VICTORY_STALL_STACKS`: 20 if it is not set or is no number, 0 for none.
fn stall_seconds(value: Option<&str>) -> u64 {
    value.and_then(|v| v.trim().parse().ok()).unwrap_or(20)
}

/// What the stall watch knows between two looks, a second apart: the count
/// of presents at the last one, for how many looks it has stood there, and
/// whether that stop was spoken of.
#[derive(Default)]
struct Stall {
    presents: u64,
    stood: u64,
    said: bool,
}

impl Stall {
    /// One look: whether this is the one at which a stop of `after` seconds
    /// is spoken of. Before the first present nothing is (the start and its
    /// loading present nothing), and a stop is spoken of once.
    fn look(&mut self, presents: u64, after: u64) -> bool {
        if presents != self.presents {
            *self = Stall { presents, stood: 0, said: false };
            return false;
        }
        if presents == 0 || self.said {
            return false;
        }
        self.stood += 1;
        self.said = self.stood >= after;
        self.said
    }
}

/// `THREAD_BASIC_INFORMATION` (ntddk).
#[repr(C)]
struct BasicInfo {
    exit_status: i32,
    teb: *const usize,
    client_id: [usize; 2],
    affinity: usize,
    priority: i32,
    base_priority: i32,
}

/// `GetThreadContext` wants a 16-byte aligned context.
#[repr(C, align(16))]
struct Aligned(CONTEXT);

/// The ids of this process's threads but the caller's.
pub(crate) fn other_threads() -> Vec<u32> {
    // SAFETY: plain queries and a snapshot of this process's threads.
    let (me, process, snapshot) = unsafe {
        (
            GetCurrentThreadId(),
            GetCurrentProcessId(),
            CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0),
        )
    };
    if snapshot == INVALID_HANDLE_VALUE {
        return Vec::new();
    }
    let mut ids = Vec::new();
    // SAFETY: zeroed is a valid THREADENTRY32; its size is set before use.
    let mut entry: THREADENTRY32 = unsafe { std::mem::zeroed() };
    entry.dwSize = size_of::<THREADENTRY32>() as u32;
    // SAFETY: `snapshot` is open; `entry` is sized.
    let mut more = unsafe { Thread32First(snapshot, &mut entry) } != 0;
    while more {
        if entry.th32OwnerProcessID == process && entry.th32ThreadID != me {
            ids.push(entry.th32ThreadID);
        }
        // SAFETY: as above.
        more = unsafe { Thread32Next(snapshot, &mut entry) } != 0;
    }
    // SAFETY: we opened it.
    unsafe { CloseHandle(snapshot) };
    ids
}

/// Prints every other thread's stack to stderr. Each thread is suspended
/// only while its context is read and unwound into a buffer allocated
/// beforehand (it may hold the heap lock).
pub fn dump_stacks() {
    stacks_to(|line| eprintln!("{line}"));
}

/// [`dump_stacks`], each of its lines given to `line` (the stall watch's go
/// to the log: a run's log does not hold what is printed to stderr).
fn stacks_to(mut line: impl FnMut(String)) {
    let ids = other_threads();
    line(format!("VIctory: stacks of {} threads", ids.len()));
    for id in ids {
        // SAFETY: opens a thread of our own process.
        let thread = unsafe {
            OpenThread(
                THREAD_SUSPEND_RESUME | THREAD_GET_CONTEXT | THREAD_QUERY_INFORMATION,
                0,
                id,
            )
        };
        if thread.is_null() {
            continue;
        }
        let (frames, (priority, base, affinity)) = frames_of(thread);
        line(format!(
            "  thread {id} \"{}\" start {} priority {priority} (base {base}) affinity {affinity:#x}",
            name_of(thread),
            locate(start_of(thread))
        ));
        for (i, pc) in frames.into_iter().enumerate() {
            line(format!("    #{i:<2} {}", locate(pc as usize)));
        }
        // SAFETY: we opened it.
        unsafe { CloseHandle(thread) };
    }
}

/// The thread's frames and its current and base scheduling priority (0-31).
pub(crate) fn frames_of(thread: HANDLE) -> (Vec<u64>, (i32, i32, usize)) {
    let mut frames = Vec::with_capacity(MAX_FRAMES);
    // The copy's buffer is made now, before the suspend below (a suspended
    // thread may hold the heap's lock).
    COPY.with(|_| ());
    let mut info: BasicInfo = BasicInfo {
        exit_status: 0,
        teb: std::ptr::null(),
        client_id: [0; 2],
        affinity: 0,
        priority: 0,
        base_priority: 0,
    };
    // Suspended first: a running thread may exit and free its TEB between
    // the query and the read below.
    // SAFETY: a thread of this process that is not this one.
    if unsafe { SuspendThread(thread) } == u32::MAX {
        return (frames, (0, 0, 0));
    }
    // SAFETY: writes `info`, whose layout and size are the system's.
    let status = unsafe {
        NtQueryInformationThread(
            thread,
            ThreadBasicInformation,
            (&raw mut info).cast(),
            size_of::<BasicInfo>() as u32,
            std::ptr::null_mut(),
        )
    };
    if status != 0 || info.teb.is_null() {
        // SAFETY: suspended above.
        unsafe { ResumeThread(thread) };
        return (frames, (0, 0, 0));
    }
    // SAFETY: the TEB of a suspended thread of this process: its NT_TIB
    // holds the stack base at +8 and the stack limit at +0x10.
    let (high, low) = unsafe { (info.teb.add(1).read(), info.teb.add(2).read()) };
    // SAFETY: zeroed is a valid CONTEXT.
    let mut context = Aligned(unsafe { std::mem::zeroed() });
    context.0.ContextFlags = CONTEXT_FULL_AMD64;
    // (Local addition, port-3090.) The stack is copied while the thread is
    // suspended and unwound after the resume, in the copy (unwind_copy):
    // unwinding the live stack read pages the thread had not committed and
    // faulted. The read goes through the kernel, which fails where memory is
    // missing instead of faulting; the buffer was made before the suspend.
    let _ = (low, high);
    let copied = COPY.with(|copy| {
        let mut copy = copy.borrow_mut();
        let mut got = None;
        // SAFETY: reads and resumes the thread suspended above; nothing until
        // the resume allocates or takes a lock the thread could hold.
        unsafe {
            if GetThreadContext(thread, &mut context.0) != 0 {
                let rsp = context.0.Rsp as usize;
                let want = high.saturating_sub(rsp).min(COPY_BYTES);
                let mut read = 0usize;
                let ok = rsp >= low
                    && want > 0
                    && ReadProcessMemory(GetCurrentProcess(), rsp as *const c_void, copy.as_mut_ptr().cast(), want, &mut read) != 0;
                got = Some(if ok { want } else { read });
            }
            ResumeThread(thread);
        }
        if let Some(len) = got {
            copy[len..].fill(0);
            unwind_copy(context.0, &copy, len, &mut frames);
        }
        got.is_some()
    });
    let _ = copied;
    (frames, (info.priority, info.base_priority, info.affinity))
}

pub(crate) fn start_of(thread: HANDLE) -> usize {
    let mut start = 0usize;
    // SAFETY: writes one pointer-sized start address.
    unsafe {
        NtQueryInformationThread(
            thread,
            ThreadQuerySetWin32StartAddress,
            (&raw mut start).cast(),
            size_of::<usize>() as u32,
            std::ptr::null_mut(),
        )
    };
    start
}

pub(crate) fn name_of(thread: HANDLE) -> String {
    let mut name = std::ptr::null_mut();
    // SAFETY: the system allocates the string; we free it with LocalFree.
    unsafe {
        if GetThreadDescription(thread, &mut name) < 0 || name.is_null() {
            return String::new();
        }
        let len = (0..).take_while(|&i| *name.add(i) != 0).count();
        let text = String::from_utf16_lossy(std::slice::from_raw_parts(name, len));
        LocalFree(name.cast::<c_void>());
        text
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn another_threads_stack_unwinds_to_its_start() {
        let (tx, rx) = std::sync::mpsc::channel();
        let (stop_tx, stop_rx) = std::sync::mpsc::channel::<()>();
        let parked = std::thread::spawn(move || {
            // SAFETY: plain query.
            tx.send(unsafe { GetCurrentThreadId() }).unwrap();
            stop_rx.recv().ok();
        });
        let id = rx.recv().unwrap();
        // SAFETY: a thread of this process.
        let thread = unsafe {
            OpenThread(
                THREAD_SUSPEND_RESUME | THREAD_GET_CONTEXT | THREAD_QUERY_INFORMATION,
                0,
                id,
            )
        };
        assert!(!thread.is_null());
        let (frames, _) = frames_of(thread);
        // Waiting in the kernel, several frames down from the thread start.
        assert!(frames.len() >= 3, "{frames:?}");
        assert!(start_of(thread) != 0);
        // SAFETY: opened above.
        unsafe { CloseHandle(thread) };
        dump_stacks();
        stop_tx.send(()).unwrap();
        parked.join().unwrap();
    }

    /// Times no `Duration` holds are left out instead of panicking the dump
    /// thread (`from_secs_f64` panicked on `inf`); the rest come in order.
    #[test]
    fn schedules_skip_times_out_of_range() {
        let secs = |list| {
            schedule(list)
                .iter()
                .map(|d| d.as_secs_f64())
                .collect::<Vec<_>>()
        };
        assert_eq!(secs("30, 5,x,-2,inf,NaN,1e20"), [0.0, 5.0, 30.0]);
        assert!(schedule("").is_empty());
    }

    /// The stall watch speaks once when presents have begun and then stood
    /// still for the seconds asked, and again only after they came back.
    #[test]
    fn a_stop_of_presents_is_spoken_of_once() {
        let mut stall = Stall::default();
        // Nothing presented yet: however long, no stall.
        assert!((0..100).all(|_| !stall.look(0, 3)));
        // Presents come, then stand at 7: spoken of at the third look, once.
        assert!(!stall.look(5, 3) && !stall.look(7, 3));
        assert_eq!([(); 6].map(|()| stall.look(7, 3)), [false, false, true, false, false, false]);
        // They come back and stop again: once more.
        assert!(!stall.look(8, 3));
        assert_eq!([(); 4].map(|()| stall.look(8, 3)), [false, false, true, false]);
        // The switch: 20 s unless a number is given; 0 is no watch.
        assert_eq!([stall_seconds(None), stall_seconds(Some("x")), stall_seconds(Some(" 5 ")), stall_seconds(Some("0"))], [20, 20, 5, 0]);
    }
}
