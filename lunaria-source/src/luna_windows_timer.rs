// SPDX-License-Identifier: MPL-2.0

use core::ptr;
use std::time::Duration;
use windows_sys::Win32::{
    Foundation::{CloseHandle, HANDLE, WAIT_OBJECT_0},
    Storage::FileSystem::SYNCHRONIZE,
    System::Threading::{
        CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, CreateWaitableTimerExW, INFINITE, SetWaitableTimer,
        TIMER_MODIFY_STATE, WaitForSingleObject,
    },
};

struct PresentTimer(HANDLE);

impl Drop for PresentTimer {
    fn drop(&mut self) {
        if !self.0.is_null() {
            unsafe { CloseHandle(self.0) };
        }
    }
}

thread_local! {
    static PRESENT_TIMER: PresentTimer = PresentTimer(luna_high_resolution_timer_create());
}

#[unsafe(no_mangle)]
extern "C" fn luna_high_resolution_timer_create() -> HANDLE {
    if !std::env::var_os("LUNARIA_TIMER_1MS").is_some_and(|value| value == "1") {
        return ptr::null_mut();
    }
    unsafe {
        CreateWaitableTimerExW(
            ptr::null(),
            ptr::null(),
            CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
            TIMER_MODIFY_STATE | SYNCHRONIZE,
        )
    }
}

#[unsafe(no_mangle)]
extern "C" fn luna_high_resolution_timer_arm(timer: HANDLE, duration_ns: u64) -> bool {
    let due = -(duration_ns.div_ceil(100) as i64);
    !timer.is_null() && unsafe { SetWaitableTimer(timer, &due, 0, None, ptr::null(), 0) != 0 }
}

pub(crate) fn wait_for_duration(remaining: Duration) -> bool {
    PRESENT_TIMER.with(|timer| {
        let ns = remaining.as_nanos() as u64;
        luna_high_resolution_timer_arm(timer.0, ns)
            && unsafe { WaitForSingleObject(timer.0, INFINITE) == WAIT_OBJECT_0 }
    })
}
