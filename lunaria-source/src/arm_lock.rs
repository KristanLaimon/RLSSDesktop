// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use std::{
    cell::Cell,
    collections::VecDeque,
    hint::spin_loop,
    sync::{
        Arc, Condvar, Mutex, OnceLock,
        atomic::{AtomicBool, AtomicU32, AtomicU64, Ordering::*},
    },
    time::{Duration, Instant},
};

const TAG_COUNT: usize = 4672; // ARM_LOCK_TAG_MAX in arm.h
const SPIN_TIME: Duration = Duration::from_micros(15);

#[derive(Default)]
struct Waiter {
    granted: AtomicBool,
    sleeping: AtomicBool,
    wake: Condvar,
}

struct ExecutionLock {
    held: bool,
    started: Option<Instant>,
    queue: VecDeque<Arc<Waiter>>,
}

static LOCK: Mutex<ExecutionLock> = Mutex::new(ExecutionLock {
    held: false,
    started: None,
    queue: VecDeque::new(),
});
static WAITERS: AtomicU32 = AtomicU32::new(0);
static PARALLEL: AtomicBool = AtomicBool::new(false);
static HELD_NS: AtomicU64 = AtomicU64::new(0);
static WAIT_NS: AtomicU64 = AtomicU64::new(0);
static MAX_WAIT_NS: AtomicU64 = AtomicU64::new(0);
static MAX_HOLD_NS: AtomicU64 = AtomicU64::new(0);
static MAX_HOLD_TAG: AtomicU32 = AtomicU32::new(0);
static TAG_NS: [AtomicU64; TAG_COUNT] = [const { AtomicU64::new(0) }; TAG_COUNT];

thread_local! {
    static DEPTH: Cell<u32> = const { Cell::new(0) };
    static TAG: Cell<u32> = const { Cell::new(0) };
    static SAVED_TAG: Cell<u32> = const { Cell::new(0) };
    static WAITER: Arc<Waiter> = Arc::new(Waiter::default());
}

#[unsafe(no_mangle)]
extern "C" fn arm_lock_acquire() {
    if DEPTH.get() != 0 {
        DEPTH.set(DEPTH.get() + 1);
        return;
    }
    let mut lock = LOCK.lock().unwrap();
    if lock.held {
        WAITER.with(|waiter| {
            waiter.granted.store(false, Relaxed);
            lock.queue.push_back(Arc::clone(waiter));
            WAITERS.fetch_add(1, Relaxed);
            drop(lock);
            wait_for_handoff(waiter);
            WAITERS.fetch_sub(1, Relaxed);
        });
    } else {
        lock.held = true;
        lock.started = stats_enabled().then(Instant::now);
    }
    TAG.set(0);
    DEPTH.set(1);
}

#[unsafe(no_mangle)]
extern "C" fn arm_lock_release() {
    let depth = DEPTH.get();
    if depth == 0 {
        return;
    }
    DEPTH.set(depth - 1);
    if depth != 1 {
        return;
    }
    let mut lock = LOCK.lock().unwrap();
    if let Some(started) = lock.started {
        let now = Instant::now();
        let elapsed = now.duration_since(started).as_nanos() as u64;
        let tag = TAG.get();
        HELD_NS.fetch_add(elapsed, Relaxed);
        TAG_NS[tag as usize].fetch_add(elapsed, Relaxed);
        if elapsed >= MAX_HOLD_NS.fetch_max(elapsed, Relaxed) {
            MAX_HOLD_TAG.store(tag, Relaxed);
        }
        lock.started = Some(now);
    }
    // Assign ownership before signaling. A thread that immediately reacquires
    // goes behind every queued waiter instead of winning the lock back.
    if let Some(waiter) = lock.queue.pop_front() {
        waiter.granted.store(true, Release);
        if waiter.sleeping.load(Relaxed) {
            waiter.wake.notify_one();
        }
    } else {
        lock.held = false;
    }
}

#[unsafe(no_mangle)]
extern "C" fn arm_lock_held() -> bool {
    DEPTH.get() != 0
}

#[unsafe(no_mangle)]
extern "C" fn arm_lock_unlock_all() -> u32 {
    let depth = DEPTH.get();
    if depth != 0 {
        SAVED_TAG.set(TAG.get());
        DEPTH.set(1);
        arm_lock_release();
    }
    depth
}

#[unsafe(no_mangle)]
extern "C" fn arm_lock_relock(depth: u32) {
    if depth != 0 {
        arm_lock_acquire();
        TAG.set(SAVED_TAG.get());
        DEPTH.set(depth);
    }
}

#[unsafe(no_mangle)]
extern "C" fn arm_lock_yield() {
    if arm_lock_waiters() != 0 {
        arm_lock_relock(arm_lock_unlock_all());
    }
}

#[unsafe(no_mangle)]
extern "C" fn arm_lock_waiters() -> u32 {
    WAITERS.load(Relaxed)
}

#[unsafe(no_mangle)]
extern "C" fn arm_lock_tag(tag: u32) -> u32 {
    TAG.replace(if (tag as usize) < TAG_COUNT { tag } else { 0 })
}

#[unsafe(no_mangle)]
extern "C" fn arm_lock_tag_take_ns(tag: u32) -> u64 {
    TAG_NS.get(tag as usize).map_or(0, |ns| ns.swap(0, Relaxed))
}

#[unsafe(no_mangle)]
extern "C" fn arm_lock_held_ns() -> u64 {
    HELD_NS.load(Relaxed)
}

#[unsafe(no_mangle)]
extern "C" fn arm_lock_wait_ns() -> u64 {
    WAIT_NS.load(Relaxed)
}

#[unsafe(no_mangle)]
extern "C" fn arm_lock_max_wait_ns() -> u64 {
    MAX_WAIT_NS.swap(0, Relaxed)
}

#[unsafe(no_mangle)]
unsafe extern "C" fn arm_lock_max_hold_ns(tag: *mut u32) -> u64 {
    if !tag.is_null() {
        unsafe { tag.write(MAX_HOLD_TAG.load(Relaxed)) };
    }
    MAX_HOLD_NS.swap(0, Relaxed)
}

#[unsafe(no_mangle)]
extern "C" fn arm_parallel_engines() -> bool {
    PARALLEL.load(Relaxed)
}

#[unsafe(no_mangle)]
extern "C" fn arm_set_parallel_engines(on: bool) {
    PARALLEL.store(on, Relaxed);
}

fn stats_enabled() -> bool {
    static ENABLED: OnceLock<bool> = OnceLock::new();
    *ENABLED.get_or_init(|| std::env::var_os("LUNARIA_SLICE_DETAIL").is_some())
}

fn wait_for_handoff(waiter: &Waiter) {
    static CAN_SPIN: OnceLock<bool> = OnceLock::new();
    let started = Instant::now();
    if *CAN_SPIN.get_or_init(|| std::thread::available_parallelism().is_ok_and(|n| n.get() > 2)) {
        while !waiter.granted.load(Acquire) {
            for _ in 0..128 {
                if waiter.granted.load(Acquire) {
                    break;
                }
                spin_loop();
            }
            if started.elapsed() >= SPIN_TIME {
                break;
            }
        }
    }
    if !waiter.granted.load(Acquire) {
        let mut lock = LOCK.lock().unwrap();
        while !waiter.granted.load(Acquire) {
            waiter.sleeping.store(true, Relaxed);
            lock = waiter.wake.wait(lock).unwrap();
        }
        waiter.sleeping.store(false, Relaxed);
    }
    if stats_enabled() {
        let elapsed = started.elapsed().as_nanos() as u64;
        WAIT_NS.fetch_add(elapsed, Relaxed);
        MAX_WAIT_NS.fetch_max(elapsed, Relaxed);
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::{sync::mpsc, thread};

    #[test]
    fn hands_off_fifo_and_restores_recursive_depth_and_tag() {
        arm_lock_acquire();
        arm_lock_acquire();
        assert_eq!(arm_lock_tag(42), 0);
        let (sender, observed) = mpsc::channel();
        let mut workers = Vec::new();
        for id in 1..=3 {
            let sender = sender.clone();
            workers.push(thread::spawn(move || {
                arm_lock_acquire();
                sender.send(id).unwrap();
                arm_lock_release();
            }));
            let started = Instant::now();
            while arm_lock_waiters() < id {
                assert!(started.elapsed() < Duration::from_secs(5));
                thread::yield_now();
            }
        }
        let depth = arm_lock_unlock_all();
        assert_eq!(depth, 2);
        assert!(!arm_lock_held());
        arm_lock_relock(depth);
        assert_eq!(arm_lock_tag(0), 42);
        assert_eq!(observed.try_iter().collect::<Vec<_>>(), [1, 2, 3]);
        arm_lock_release();
        assert!(arm_lock_held());
        arm_lock_release();
        assert!(!arm_lock_held());
        for worker in workers {
            worker.join().unwrap();
        }
    }
}
