// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use std::{
    cell::Cell,
    sync::{Mutex, OnceLock},
    time::{Duration, Instant},
};

const SWAPS_PER_BATCH: usize = 50;
const NS_PER_SECOND: u64 = 1_000_000_000;
const MIN_REFRESH_HZ: u32 = 30;
const DEFAULT_REFRESH_HZ: u32 = 60;
const MAX_REFRESH_HZ: u32 = 180;

#[safer_ffi::derive_ReprC]
#[repr(C)]
#[derive(Default)]
struct FrameSample {
    index: u64,
    interval_ns: u64,
    batch_present_ns: u64,
    batch_period_ns: u64,
    batch_p95_ns: u64,
    batch_worst_ns: u64,
    batch_count: u32,
    batch_all_ok: bool,
}

struct FrameHistory {
    last_end_ns: Option<u64>,
    index: u64,
    present_ns: u64,
    intervals: [u64; SWAPS_PER_BATCH],
    count: usize,
    all_ok: bool,
}

static HISTORY: Mutex<FrameHistory> = Mutex::new(FrameHistory::new());

thread_local! {
    static NEXT_PRESENT: Cell<Option<Instant>> = const { Cell::new(None) };
}

#[safer_ffi::ffi_export]
fn luna_display_refresh_hz() -> u32 {
    static DISPLAY_REFRESH_HZ: OnceLock<u32> = OnceLock::new();
    *DISPLAY_REFRESH_HZ.get_or_init(|| {
        std::env::var("LUNARIA_REFRESH_HZ")
            .ok()
            .and_then(|value| parse_refresh_hz(&value))
            .unwrap_or(DEFAULT_REFRESH_HZ)
    })
}

#[safer_ffi::ffi_export]
fn luna_wait_for_direct_present() {
    const PERIOD: Duration = Duration::from_nanos(NS_PER_SECOND.div_ceil(MAX_REFRESH_HZ as u64));
    NEXT_PRESENT.with(|next| {
        if let Some(deadline) = next.get() {
            let remaining = deadline.saturating_duration_since(Instant::now());
            if !remaining.is_zero() {
                #[cfg(windows)]
                let waited = crate::luna_windows_timer::wait_for_duration(remaining);
                #[cfg(not(windows))]
                let waited = false;
                if !waited {
                    std::thread::sleep(deadline.saturating_duration_since(Instant::now()));
                }
            }
        }
        // Late frames restart the ceiling from the actual start of this present.
        next.set(Some(Instant::now() + PERIOD));
    });
}

#[safer_ffi::ffi_export]
fn luna_record_present(start_ns: u64, end_ns: u64, ok: bool, sample: &mut FrameSample) {
    *sample = HISTORY.lock().unwrap().record(start_ns, end_ns, ok);
}

fn parse_refresh_hz(value: &str) -> Option<u32> {
    let value = value
        .trim_start_matches(|c| matches!(c, ' ' | '\t'..='\r'))
        .parse()
        .ok()?;
    (MIN_REFRESH_HZ..=MAX_REFRESH_HZ)
        .contains(&value)
        .then_some(value)
}

impl FrameHistory {
    const fn new() -> Self {
        Self {
            last_end_ns: None,
            index: 0,
            present_ns: 0,
            intervals: [0; SWAPS_PER_BATCH],
            count: 0,
            all_ok: true,
        }
    }

    fn record(&mut self, start_ns: u64, end_ns: u64, ok: bool) -> FrameSample {
        let mut sample = FrameSample {
            index: self.index,
            ..FrameSample::default()
        };
        if let Some(last) = self.last_end_ns.replace(end_ns) {
            sample.interval_ns = end_ns.saturating_sub(last);
            self.intervals[self.count] = sample.interval_ns;
            self.count += 1;
        }
        self.present_ns += end_ns.saturating_sub(start_ns);
        self.all_ok &= ok;
        self.index = self.index.wrapping_add(1);

        if self.index.is_multiple_of(SWAPS_PER_BATCH as u64) && self.count != 0 {
            let intervals = &mut self.intervals[..self.count];
            intervals.sort_unstable();
            sample.batch_present_ns = self.present_ns;
            sample.batch_period_ns = intervals.iter().sum();
            sample.batch_p95_ns = intervals[(self.count * 95).div_ceil(100) - 1];
            sample.batch_worst_ns = intervals[self.count - 1];
            sample.batch_count = self.count as u32;
            sample.batch_all_ok = self.all_ok;

            self.present_ns = 0;
            self.count = 0;
            // The next batch starts with the interval from this swap.
            self.all_ok = ok;
        }
        sample
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn reports_first_batch_and_carries_the_boundary_interval() {
        let mut history = FrameHistory::new();
        let mut end = 4;
        let first = history.record(0, end, true);
        assert_eq!(
            (first.index, first.interval_ns, first.batch_count),
            (0, 0, 0)
        );
        for gap in 1..=49 {
            end += gap;
            let sample = history.record(end - 1, end, gap != 49);
            if gap == 49 {
                assert_eq!(sample.batch_count, 49);
                assert_eq!(sample.batch_period_ns, 1225);
                assert_eq!(sample.batch_present_ns, 53);
                assert_eq!((sample.batch_p95_ns, sample.batch_worst_ns), (47, 49));
                assert!(!sample.batch_all_ok);
            }
        }
        for batch in 0..2 {
            for i in 0..50 {
                end += 10;
                let sample = history.record(end - 2, end, true);
                assert_eq!(sample.interval_ns, 10);
                if i == 49 {
                    assert_eq!(sample.batch_count, 50);
                    assert_eq!(sample.batch_period_ns, 500);
                    assert_eq!(sample.batch_all_ok, batch == 1);
                }
            }
        }
    }
}
#[test]
fn reads_the_guest_refresh_rate_in_its_supported_range() {
    assert_eq!(parse_refresh_hz("\t +030"), Some(30));
    assert_eq!(parse_refresh_hz("180"), Some(180));
    for rejected in ["", "29", "181", "-60", "60 ", "999999999999999999"] {
        assert_eq!(parse_refresh_hz(rejected), None);
    }
}
