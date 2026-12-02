//! Phalanx: why draws and dispatches are dropped, said in every build.
//!
//! The frame line counts them ("dropped N without a host pipeline") but names
//! neither the reason nor the pipelines outside diagnostics builds. A run
//! where most of a scene went missing (2026-11-28: about 2,100 of 3,900 draws
//! a frame dropped from one place on, "0 being made") could not be told from
//! its log. This counts each drop by its reason and, for the ones without a
//! host pipeline, by the shaders of the title's pipeline, and says both in a
//! line of its own beside the frame line while there are any.
use crate::object::This;
use std::cell::RefCell;
use std::collections::HashMap;
use std::sync::Mutex;
use std::sync::atomic::{AtomicU64, Ordering};

/// Why a draw or dispatch did not run.
#[derive(Clone, Copy)]
pub(crate) enum Why {
    /// The title's pipeline has no host pipeline (left out, not translated,
    /// refused by the host, or not made yet).
    NoPipeline,
    /// A draw with a compute or mesh pipeline, or a mesh dispatch without one.
    Kind,
    /// The host pipeline could not be bound: one of the two below, or another
    /// refusal of its tables.
    Bind,
    /// Of [`Why::Bind`]: a descriptor table found no free dynamic slots.
    Slots,
    /// Of [`Why::Bind`]: title memory read by address without a view heap.
    Memory,
    /// The index buffer's host copy was not found.
    Buffers,
    /// A dispatch of a stage of the ray-tracing structure builder while the
    /// builder is off: dropped on purpose, and no part of the picture.
    Builder,
}

const REASONS: usize = 7;
static COUNTS: [AtomicU64; REASONS] = [const { AtomicU64::new(0) }; REASONS];

/// The pipelines dropped for want of a host pipeline since the last line, by
/// their shaders ("stage hash + stage hash").
static NAMED: Mutex<Option<HashMap<String, u64>>> = Mutex::new(None);

/// No more names than this are kept between two lines.
const NAMES: usize = 2048;

pub(crate) fn note(why: Why) {
    COUNTS[why as usize].fetch_add(1, Ordering::Relaxed);
}

/// A drop for want of a host pipeline, counted by the title pipeline's shaders.
pub(crate) fn note_no_pipeline(this: This) {
    note(Why::NoPipeline);
    let name = RefCell::new(String::new());
    crate::pipeline::shaders_any(this, |s| {
        let mut name = name.borrow_mut();
        if !name.is_empty() {
            name.push_str(" + ");
        }
        name.push_str(s.stage);
        name.push(' ');
        name.push_str(&s.hash);
        false
    });
    let mut name = name.into_inner();
    if name.is_empty() {
        name.push_str("no pipeline set");
    }
    let mut named = NAMED.lock().unwrap_or_else(|e| e.into_inner());
    let named = named.get_or_insert_with(HashMap::new);
    if named.len() < NAMES || named.contains_key(&name) {
        *named.entry(name).or_insert(0) += 1;
    }
}

/// The counts since the last call, and the pipelines without a host pipeline
/// with the most drops first.
fn take() -> ([u64; REASONS], Vec<(String, u64)>) {
    let counts = COUNTS.each_ref().map(|n| n.swap(0, Ordering::Relaxed));
    let named = NAMED.lock().unwrap_or_else(|e| e.into_inner()).take().unwrap_or_default();
    let mut named: Vec<(String, u64)> = named.into_iter().collect();
    named.sort_by(|a, b| b.1.cmp(&a.1).then_with(|| a.0.cmp(&b.0)));
    (counts, named)
}

/// The line's text for these counts; `None` if nothing was dropped.
fn text(counts: [u64; REASONS], named: &[(String, u64)]) -> Option<String> {
    if counts.iter().all(|n| *n == 0) {
        return None;
    }
    let [no_pipeline, kind, bind, slots, memory, buffers, builder] = counts;
    let most: Vec<String> = named.iter().take(12).map(|(name, n)| format!("{n}x {name}")).collect();
    Some(format!(
        "drops since the last line, by reason: {builder} stages of the ray-tracing structure builder (off: on purpose),          {no_pipeline} without a host pipeline ({} different pipelines), \
         {kind} with another kind of pipeline, {bind} not bound ({slots} of them a table without free slots, \
         {memory} title memory without a view heap), {buffers} without their index buffer's copy; \
         without a host pipeline, most first: {}",
        named.len(),
        if most.is_empty() { "-".to_owned() } else { most.join("; ") }
    ))
}

/// Says the drops since the last call, if there were any (beside the frame line).
pub(crate) fn report() {
    let (counts, named) = take();
    if let Some(text) = text(counts, &named) {
        tracing::info!("{text}");
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn nothing_dropped_says_nothing() {
        assert_eq!(text([0; REASONS], &[]), None);
    }

    #[test]
    fn the_line_names_the_reasons_and_the_most_dropped_first() {
        let named = vec![("pixel aaaa + vertex bbbb".to_owned(), 7), ("compute cccc".to_owned(), 2)];
        let line = text([9, 0, 5, 4, 1, 0, 30], &named).unwrap();
        assert!(line.contains("by reason: 30 stages of the ray-tracing structure builder"), "{line}");
        assert!(line.contains("9 without a host pipeline (2 different pipelines)"), "{line}");
        assert!(line.contains("5 not bound (4 of them a table without free slots, 1 title memory"), "{line}");
        assert!(line.ends_with("most first: 7x pixel aaaa + vertex bbbb; 2x compute cccc"), "{line}");
    }
}
