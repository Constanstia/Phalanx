//! Work for a list that a thread of ours does while the title records on:
//! the pass over the heap's buffer views (`crate::draw`), which took 12 to 17
//! ms of one recording thread at the frame's first list that needs it, with
//! the submission of that list, and of those behind it, waiting.
//! `VICTORY_HEAP_PASS_ASIDE=0`: done where it is needed, as before.
//!
//! What it finds are refreshes of host copies, which are steps of the list
//! for its submission, and what it makes are descriptors, which the card
//! reads when the list runs: both are there when the list is closed
//! (`HostList::close` waits, or `Host::submit` with
//! `VICTORY_COMING_AT_SUBMIT=1`), and the refreshes stand at the place in the
//! list's steps where the pass was begun.
//!
//! Or ([`first_submitted`]) every list of the frame that reads the heap's
//! buffers has a hold of what is found, with its own place for it, and the
//! first of them to be submitted takes it there.

use super::*;

/// A host copy, and the title memory of it (from, to).
pub(crate) type Refresh = (std::sync::Arc<crate::shadow::Shadow>, u64, u64);

/// What is being found, until it is.
pub(crate) struct Coming(Mutex<Option<Vec<Refresh>>>, std::sync::Condvar);

/// Since the last frame line: microseconds lists waited at their close (or submission).
pub(crate) static WAITED: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(0);

/// Passes whose refreshes went with a list that did not begin them, because
/// it was submitted ahead of the one that did ([`first_submitted`]): since
/// the last frame line, and since the start.
pub(crate) static AHEAD: [std::sync::atomic::AtomicU64; 2] = [const { std::sync::atomic::AtomicU64::new(0) }; 2];

/// Whether what the pass finds goes with the first list of its frame to be
/// submitted that reads the heap's buffers, at that list's place for it, and
/// not with the list that began the pass (`VICTORY_HEAP_FIRST_SUBMITTED=1`).
/// Off by default: the one drive with it on (2026-11-29 19:59) flickered with
/// wrong colours, and the build that followed with it off did too, so it is
/// neither shown to be the cause nor shown to be sound.
pub(crate) fn first_submitted() -> bool {
    crate::asked_for!("VICTORY_HEAP_FIRST_SUBMITTED") && on()
}

impl Coming {
    /// What was found, for the first that asks; those after it wait as long
    /// and get nothing.
    pub(crate) fn wait(&self) -> Vec<Refresh> {
        self.found_there().as_mut().map(std::mem::take).unwrap_or_default()
    }

    /// Waits until it is found, and leaves it there.
    pub(crate) fn found_there(&self) -> std::sync::MutexGuard<'_, Option<Vec<Refresh>>> {
        let began = std::time::Instant::now();
        let _waiting = crate::timeline::span("a list waits for the heap's views");
        let mut found = self.0.lock().unwrap_or_else(|e| e.into_inner());
        while found.is_none() {
            found = self.1.wait(found).unwrap_or_else(|e| e.into_inner());
        }
        WAITED.fetch_add(began.elapsed().as_micros() as u64, Ordering::Relaxed);
        found
    }

    fn found(&self, what: Vec<Refresh>) {
        *self.0.lock().unwrap_or_else(|e| e.into_inner()) = Some(what);
        self.1.notify_all();
    }
}

pub(crate) fn on() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_HEAP_PASS_ASIDE").is_none_or(|v| v != "0"))
}

type Job = Box<dyn FnOnce() + Send>;

/// `work` begins on the thread for it, one after another; here and now if
/// there is no such thread.
pub(crate) fn begin(work: impl FnOnce() -> Vec<Refresh> + Send + 'static) -> std::sync::Arc<Coming> {
    static THREAD: OnceLock<Option<Mutex<std::sync::mpsc::Sender<Job>>>> = OnceLock::new();
    let coming = std::sync::Arc::new(Coming(Mutex::new(None), std::sync::Condvar::new()));
    let told = coming.clone();
    let job: Job = Box::new(move || {
        // (However it ends, the list that waits goes on.)
        let _aside = crate::timeline::span("beside: the heap's views");
        let found = std::panic::catch_unwind(std::panic::AssertUnwindSafe(work)).unwrap_or_default();
        told.found(found);
    });
    let thread = THREAD.get_or_init(|| {
        let (send, jobs) = std::sync::mpsc::channel::<Job>();
        std::thread::Builder::new()
            .name("victory-aside".into())
            .spawn(move || {
                crate::cores::keep_on_fast_cores("victory-aside");
                // (The submitting thread waits for its pass at the lists' close.)
                let mut priority = crate::cores::Priority::new();
                jobs.into_iter().for_each(|job| {
                    priority.keep();
                    job()
                })
            })
            .ok()
            .map(|_| Mutex::new(send))
    });
    match thread {
        Some(send) => {
            if let Err(job) = send.lock().unwrap_or_else(|e| e.into_inner()).send(job) {
                (job.0)();
            }
        }
        None => job(),
    }
    coming
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn what_is_found_is_waited_for_and_a_panic_lets_the_list_go_on() {
        let (go, wait) = std::sync::mpsc::channel::<()>();
        let coming = begin(move || {
            let _ = wait.recv();
            Vec::new()
        });
        assert!(coming.0.lock().unwrap().is_none());
        go.send(()).unwrap();
        assert!(coming.wait().is_empty());
        assert!(begin(|| panic!("a panic of the work")).wait().is_empty());
        assert!(begin(Vec::new).wait().is_empty());
    }

    #[test]
    fn what_is_found_goes_to_the_first_list_that_takes_it() {
        let data = Box::leak(Box::new([0u8; 16])).as_mut_ptr();
        let copy = crate::shadow::Shadow::unbacked(0x1000, data, 16, false);
        let (go, wait) = std::sync::mpsc::channel::<()>();
        let found = vec![(copy.clone(), 0x1000, 0x1010)];
        let coming = begin(move || {
            let _ = wait.recv();
            found
        });
        // Two lists of the frame are submitted while the pass still runs:
        // both wait for it, one takes what it found.
        let lists: Vec<_> = (0..2)
            .map(|_| {
                let coming = coming.clone();
                std::thread::spawn(move || coming.wait().len())
            })
            .collect();
        go.send(()).unwrap();
        let mut took: Vec<usize> = lists.into_iter().map(|list| list.join().unwrap()).collect();
        took.sort_unstable();
        assert_eq!(took, [0, 1]);
        // One submitted after them does not wait for ever.
        assert!(coming.wait().is_empty());
        // A list reset without having been submitted leaves it for another.
        let coming = begin(move || vec![(copy, 0x1000, 0x1010)]);
        drop(coming.found_there());
        assert_eq!(coming.wait().len(), 1);
    }
}
