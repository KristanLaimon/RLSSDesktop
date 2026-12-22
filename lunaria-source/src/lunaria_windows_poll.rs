// SPDX-License-Identifier: MPL-2.0

use core::{ffi::c_void, slice};
use std::alloc::{Layout, alloc};
use windows_sys::Win32::Networking::WinSock::{
    INVALID_SOCKET, POLLERR, POLLHUP, POLLIN, POLLNVAL, POLLOUT, SOCKET_ERROR, WSAPOLLFD, WSAPoll,
};

const IN: u32 = 0x001;
const OUT: u32 = 0x004;
const ERROR: u32 = 0x008;
const HANGUP: u32 = 0x010;
const READ_NORMAL: u32 = 0x040;
const WRITE_NORMAL: u32 = 0x100;
const READ_HANGUP: u32 = 0x2000;
const ONESHOT: u32 = 0x4000_0000;
const EDGE: u32 = 0x8000_0000;
const READ: u32 = IN | READ_NORMAL;
const WRITE: u32 = OUT | WRITE_NORMAL;
const MASK: u32 = READ | WRITE | ERROR | HANGUP | READ_HANGUP | ONESHOT | EDGE;

const ADD: i32 = 1;
const DELETE: i32 = 2;
const MODIFY: i32 = 3;

#[repr(C)]
#[derive(Clone, Copy)]
struct PollEvent {
    events: u32,
    data: u64,
}

#[repr(C)]
#[derive(Clone, Copy)]
struct Readiness {
    socket: usize,
    event_ready: u32,
    read_epoch: u64,
    write_epoch: u64,
}

type Snapshot = unsafe extern "C" fn(*const c_void, &mut Readiness);

struct Watch {
    fd: i32,
    description: *const c_void,
    interest: PollEvent,
    read_epoch: u64,
    write_epoch: u64,
    observed: u32,
    pending: u32,
    disabled: bool,
    readiness: Readiness,
}

#[derive(Default)]
struct WindowsPoller {
    watches: Vec<Watch>,
    native: Vec<WSAPOLLFD>,
    cursor: usize,
}

// The C descriptor table owns every poller and serializes all access through socket_lock.
#[unsafe(no_mangle)]
extern "C" fn win_epoll_new() -> *mut WindowsPoller {
    let poller = unsafe { alloc(Layout::new::<WindowsPoller>()) }.cast::<WindowsPoller>();
    if !poller.is_null() {
        unsafe { poller.write(WindowsPoller::default()) };
    }
    poller
}

#[unsafe(no_mangle)]
unsafe extern "C" fn win_epoll_free(poller: *mut WindowsPoller) {
    if !poller.is_null() {
        drop(unsafe { Box::from_raw(poller) });
    }
}

#[unsafe(no_mangle)]
extern "C" fn win_epoll_supported(events: u32) -> bool {
    events & !MASK == 0
}

#[unsafe(no_mangle)]
extern "C" fn win_epoll_forget(poller: &mut WindowsPoller, description: *const c_void) {
    // Watches track open descriptions across dup and vanish on last close.
    for i in (0..poller.watches.len()).rev() {
        if poller.watches[i].description == description {
            poller.remove(i);
        }
    }
}

#[repr(i32)]
enum ChangeResult {
    Ok,
    AlreadyExists,
    Missing,
    NoMemory,
}

#[unsafe(no_mangle)]
extern "C" fn win_epoll_change(
    poller: &mut WindowsPoller,
    op: i32,
    fd: i32,
    description: *const c_void,
    interest: Option<&PollEvent>,
) -> ChangeResult {
    let index = poller
        .watches
        .iter()
        .position(|entry| entry.fd == fd && entry.description == description);
    let build = || {
        interest.map(|event| Watch {
            fd,
            description,
            interest: *event,
            read_epoch: 0,
            write_epoch: 0,
            observed: 0,
            pending: 0,
            disabled: false,
            readiness: Readiness::default(),
        })
    };
    match (op, index) {
        (ADD, Some(_)) => ChangeResult::AlreadyExists,
        (DELETE, Some(i)) => {
            poller.remove(i);
            ChangeResult::Ok
        }
        (MODIFY, Some(i)) => {
            let Some(watch) = build() else {
                return ChangeResult::Missing;
            };
            poller.watches[i] = watch;
            ChangeResult::Ok
        }
        (ADD, None) => {
            let Some(watch) = build() else {
                return ChangeResult::Missing;
            };
            if poller.watches.len() >= i32::MAX as usize
                || poller.watches.try_reserve(1).is_err()
                || poller.native.try_reserve(1).is_err()
            {
                return ChangeResult::NoMemory;
            }
            poller.watches.push(watch);
            poller.native.push(WSAPOLLFD::default());
            ChangeResult::Ok
        }
        _ => ChangeResult::Missing,
    }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn win_epoll_scan(
    poller: &mut WindowsPoller,
    events: *mut PollEvent,
    capacity: i32,
    snapshot: Snapshot,
) -> i32 {
    let mut have_native = false;
    for (watch, poll) in poller.watches.iter_mut().zip(&mut poller.native) {
        *poll = WSAPOLLFD {
            fd: INVALID_SOCKET,
            events: 0,
            revents: 0,
        };
        if watch.disabled {
            continue;
        }
        let ready = watch.snapshot(snapshot);
        watch.readiness = ready;
        if ready.socket != INVALID_SOCKET {
            have_native = true;
            poll.fd = ready.socket;
            if watch.interest.events & (READ | READ_HANGUP) != 0 {
                poll.events |= POLLIN;
            }
            if watch.interest.events & WRITE != 0 {
                poll.events |= POLLOUT;
            }
        }
    }
    if have_native
        && unsafe { WSAPoll(poller.native.as_mut_ptr(), poller.native.len() as u32, 0) }
            == SOCKET_ERROR
    {
        return -1;
    }

    let count = poller.watches.len();
    let first = poller.cursor;
    let mut found = 0;
    // The caller supplies validated writable storage for capacity events.
    let output = unsafe {
        slice::from_raw_parts_mut(
            events.cast::<core::mem::MaybeUninit<PollEvent>>(),
            capacity as usize,
        )
    };
    for i in (first..count).chain(0..first) {
        let watch = &mut poller.watches[i];
        if watch.disabled {
            continue;
        }
        let state = watch.readiness;
        let native = poller.native[i];
        let ready = if native.fd == INVALID_SOCKET {
            state.event_ready
        } else {
            socket_ready(native.revents)
        };
        let ready = watch.observe(ready, &state);
        if ready == 0 || found == output.len() {
            continue;
        }
        output[found].write(PollEvent {
            events: ready,
            data: watch.interest.data,
        });
        found += 1;
        watch.pending = 0;
        watch.disabled = watch.interest.events & ONESHOT != 0;
        poller.cursor = (i + 1) % count;
    }
    found as i32
}

impl WindowsPoller {
    fn remove(&mut self, i: usize) {
        self.watches.remove(i);
        self.native.pop();
        if self.cursor > i {
            self.cursor -= 1;
        }
        if self.cursor >= self.watches.len() {
            self.cursor = 0;
        }
    }
}

impl Watch {
    fn snapshot(&self, snapshot: Snapshot) -> Readiness {
        let mut state = Readiness::default();
        unsafe { snapshot(self.description, &mut state) };
        state
    }

    fn observe(&mut self, ready: u32, state: &Readiness) -> u32 {
        let ready = ready & (self.interest.events | ERROR | HANGUP);
        if self.interest.events & EDGE == 0 {
            return ready;
        }
        let mut changed = ready & !self.observed;
        if state.read_epoch != self.read_epoch {
            changed |= ready & READ;
        }
        if state.write_epoch != self.write_epoch {
            changed |= ready & WRITE;
        }
        self.read_epoch = state.read_epoch;
        self.write_epoch = state.write_epoch;
        self.observed = ready;
        self.pending = (self.pending & ready) | changed;
        self.pending
    }
}

impl Default for Readiness {
    fn default() -> Self {
        Self {
            socket: INVALID_SOCKET,
            event_ready: 0,
            read_epoch: 0,
            write_epoch: 0,
        }
    }
}

fn socket_ready(native: i16) -> u32 {
    let mut events = 0;
    if native & POLLIN != 0 {
        events |= READ;
    }
    if native & POLLOUT != 0 {
        events |= WRITE;
    }
    if native & (POLLERR | POLLNVAL) != 0 {
        events |= ERROR;
    }
    if native & POLLHUP != 0 {
        events |= HANGUP | READ_HANGUP | READ;
    }
    events
}
