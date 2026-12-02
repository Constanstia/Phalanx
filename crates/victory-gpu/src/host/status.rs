//! A small box over the game window while pipelines are built behind a
//! black screen, so that whoever is at the screen knows the game is working.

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
        if i > 0 && (digits.len() - i) % 3 == 0 {
            out.push(',');
        }
        out.push(c);
    }
    out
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
