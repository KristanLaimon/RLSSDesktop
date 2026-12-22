// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use core::ffi::{CStr, c_int, c_void};
use std::{
    ffi::{OsStr, OsString},
    fs::DirBuilder,
    io::{self, ErrorKind, PipeReader, PipeWriter},
    os::{
        fd::{AsFd, AsRawFd, BorrowedFd, OwnedFd},
        unix::{ffi::OsStrExt, fs::DirBuilderExt, process::CommandExt},
    },
    path::Path,
    process::{Child, Command},
    time::{Duration, Instant},
};

const CDP_INPUT_FD: c_int = 3;
const CDP_OUTPUT_FD: c_int = 4;
const F_GETFL: c_int = 3;
const F_SETFL: c_int = 4;
const SIGTERM: c_int = 15;
#[cfg(target_os = "linux")]
const O_NONBLOCK: c_int = 0x800;
#[cfg(target_os = "macos")]
const O_NONBLOCK: c_int = 0x4;

pub(super) struct Browser {
    input: PipeReader,
    output: PipeWriter,
    child: Child,
    nonblocking: bool,
}

impl Browser {
    pub(super) fn spawn(executable: &CStr, profile: &CStr) -> io::Result<Self> {
        let executable = Path::new(OsStr::from_bytes(executable.to_bytes()));
        let profile = OsStr::from_bytes(profile.to_bytes());
        if let Err(error) = DirBuilder::new().mode(0o700).create(profile)
            && error.kind() != ErrorKind::AlreadyExists
        {
            return Err(error);
        }
        let (browser_read, output) = io::pipe()?;
        let (input, browser_write) = io::pipe()?;
        // Remapping FD 3 must leave the source for FD 4 intact.
        let child_read = clone_above_pipe_fds(browser_read.as_fd())?;
        let child_write = clone_above_pipe_fds(browser_write.as_fd())?;
        let mut profile_flag = OsString::from("--user-data-dir=");
        profile_flag.push(profile);
        let executable = if executable.components().count() == 1 {
            Path::new(".").join(executable)
        } else {
            executable.to_path_buf()
        };
        let mut command = Command::new(executable);
        command
            .args(super::BROWSER_FLAGS)
            .arg(profile_flag)
            .arg("about:blank");
        if unsafe { geteuid() } == 0 {
            command.arg("--no-sandbox");
        }
        // The two original pipes are close-on-exec. Only these duplicates
        // survive, and dup2 does not allocate or take a Rust lock after fork.
        unsafe {
            command.pre_exec(move || {
                if dup2(child_read.as_raw_fd(), CDP_INPUT_FD) == -1
                    || dup2(child_write.as_raw_fd(), CDP_OUTPUT_FD) == -1
                {
                    return Err(io::Error::last_os_error());
                }
                Ok(())
            });
        }
        let child = command.spawn()?;
        Ok(Self {
            input,
            output,
            child,
            nonblocking: false,
        })
    }

    pub(super) fn set_nonblocking(&mut self) -> io::Result<()> {
        let fd = self.input.as_raw_fd();
        let flags = unsafe { fcntl(fd, F_GETFL) };
        if flags < 0 || unsafe { fcntl(fd, F_SETFL, flags | O_NONBLOCK) } < 0 {
            return Err(io::Error::last_os_error());
        }
        self.nonblocking = true;
        Ok(())
    }

    pub(super) unsafe fn read(&self, bytes: *mut c_void, size: usize) -> isize {
        retry_pipe(
            || unsafe { read(self.input.as_raw_fd(), bytes, size) },
            self.nonblocking,
        )
    }

    pub(super) unsafe fn write(&self, bytes: *const c_void, size: usize) -> isize {
        retry_pipe(
            || unsafe { write(self.output.as_raw_fd(), bytes, size) },
            false,
        )
    }

    pub(super) fn close(self) {
        let Self {
            input,
            output,
            mut child,
            ..
        } = self;
        drop(output);
        drop(input);
        if !wait_for_exit(&mut child) {
            unsafe { kill(child.id() as c_int, SIGTERM) };
            if !wait_for_exit(&mut child) {
                let _ = child.kill();
                let _ = child.wait();
            }
        }
    }
}

fn clone_above_pipe_fds(fd: BorrowedFd<'_>) -> io::Result<OwnedFd> {
    let mut occupied = Vec::new();
    loop {
        let cloned = fd.try_clone_to_owned()?;
        if cloned.as_raw_fd() > CDP_OUTPUT_FD {
            return Ok(cloned);
        }
        occupied.push(cloned);
    }
}

fn retry_pipe(mut io: impl FnMut() -> isize, nonblocking: bool) -> isize {
    loop {
        let count = io();
        if count >= 0 {
            return count;
        }
        match io::Error::last_os_error().kind() {
            ErrorKind::Interrupted => continue,
            ErrorKind::WouldBlock if nonblocking => return -2,
            _ => return -1,
        }
    }
}

fn wait_for_exit(child: &mut Child) -> bool {
    let deadline = Instant::now() + Duration::from_secs(1);
    loop {
        match child.try_wait() {
            Ok(Some(_)) | Err(_) => return true,
            Ok(None) if Instant::now() >= deadline => return false,
            Ok(None) => std::thread::sleep(Duration::from_millis(10)),
        }
    }
}

unsafe extern "C" {
    fn fcntl(fd: c_int, command: c_int, ...) -> c_int;
    fn dup2(fd: c_int, new_fd: c_int) -> c_int;
    fn read(fd: c_int, buffer: *mut c_void, size: usize) -> isize;
    fn write(fd: c_int, buffer: *const c_void, size: usize) -> isize;
    fn geteuid() -> u32;
    fn kill(pid: c_int, signal: c_int) -> c_int;
}
