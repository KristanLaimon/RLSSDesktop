// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use core::{
    ffi::{CStr, c_void},
    ptr,
};
use std::{
    io,
    os::windows::io::{AsRawHandle, FromRawHandle, OwnedHandle},
};
use windows_sys::Win32::{
    Foundation::{HANDLE, HANDLE_FLAG_INHERIT, SetHandleInformation, WAIT_TIMEOUT},
    Security::SECURITY_ATTRIBUTES,
    Storage::FileSystem::{ReadFile, WriteFile},
    System::{
        Pipes::{CreatePipe, PeekNamedPipe},
        Threading::{
            CREATE_NO_WINDOW, CreateProcessW, DeleteProcThreadAttributeList,
            EXTENDED_STARTUPINFO_PRESENT, INFINITE, InitializeProcThreadAttributeList,
            LPPROC_THREAD_ATTRIBUTE_LIST, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, PROCESS_INFORMATION,
            STARTUPINFOEXW, TerminateProcess, UpdateProcThreadAttribute, WaitForSingleObject,
        },
    },
};

pub(super) struct Browser {
    input: OwnedHandle,
    output: OwnedHandle,
    child: OwnedHandle,
    nonblocking: bool,
}

impl Browser {
    pub(super) fn spawn(executable: &CStr, profile: &CStr) -> io::Result<Self> {
        let executable = executable.to_str().map_err(io::Error::other)?;
        let profile = profile.to_str().map_err(io::Error::other)?;
        if let Err(error) = std::fs::create_dir(profile)
            && error.kind() != io::ErrorKind::AlreadyExists
        {
            return Err(error);
        }
        let (browser_read, output) = inherited_pipe()?;
        let (input, browser_write) = inherited_pipe()?;
        for parent in [&input, &output] {
            if unsafe { SetHandleInformation(parent.as_raw_handle(), HANDLE_FLAG_INHERIT, 0) } == 0
            {
                return Err(io::Error::last_os_error());
            }
        }
        let inherited = [browser_read.as_raw_handle(), browser_write.as_raw_handle()];
        let attributes = ProcessAttributes::new(&inherited)?;
        let startup = STARTUPINFOEXW {
            StartupInfo: windows_sys::Win32::System::Threading::STARTUPINFOW {
                cb: size_of::<STARTUPINFOEXW>() as u32,
                ..Default::default()
            },
            lpAttributeList: attributes.raw,
        };
        let flags = super::BROWSER_FLAGS.join(" ");
        let profile = quote_argument(&format!("--user-data-dir={profile}"));
        let command = format!(
            "{} {flags} --remote-debugging-io-pipes={},{} {profile} about:blank",
            quote_argument(executable),
            inherited[0] as usize,
            inherited[1] as usize,
        );
        let executable: Vec<u16> = executable.encode_utf16().chain([0]).collect();
        let mut command: Vec<u16> = command.encode_utf16().chain([0]).collect();
        let mut process = PROCESS_INFORMATION::default();
        let started = unsafe {
            CreateProcessW(
                executable.as_ptr(),
                command.as_mut_ptr(),
                ptr::null(),
                ptr::null(),
                1,
                EXTENDED_STARTUPINFO_PRESENT | CREATE_NO_WINDOW,
                ptr::null(),
                ptr::null(),
                &startup.StartupInfo,
                &mut process,
            )
        };
        if started == 0 {
            return Err(io::Error::last_os_error());
        }
        drop(unsafe { OwnedHandle::from_raw_handle(process.hThread) });
        let child = unsafe { OwnedHandle::from_raw_handle(process.hProcess) };
        Ok(Self {
            input,
            output,
            child,
            nonblocking: false,
        })
    }

    pub(super) fn set_nonblocking(&mut self) -> io::Result<()> {
        self.nonblocking = true;
        Ok(())
    }

    pub(super) unsafe fn read(&self, bytes: *mut c_void, mut size: usize) -> isize {
        let input = self.input.as_raw_handle();
        if self.nonblocking {
            let mut available = 0;
            let peeked = unsafe {
                PeekNamedPipe(
                    input,
                    ptr::null_mut(),
                    0,
                    ptr::null_mut(),
                    &mut available,
                    ptr::null_mut(),
                )
            };
            if peeked == 0 {
                return -1;
            }
            if available == 0 {
                return -2;
            }
            size = size.min(available as usize);
        }
        let mut read = 0;
        let ok = unsafe {
            ReadFile(
                input,
                bytes.cast(),
                size.min(i32::MAX as usize) as u32,
                &mut read,
                ptr::null_mut(),
            )
        };
        if ok != 0 { read as isize } else { -1 }
    }

    pub(super) unsafe fn write(&self, bytes: *const c_void, size: usize) -> isize {
        let mut written = 0;
        let ok = unsafe {
            WriteFile(
                self.output.as_raw_handle(),
                bytes.cast(),
                size.min(i32::MAX as usize) as u32,
                &mut written,
                ptr::null_mut(),
            )
        };
        if ok != 0 { written as isize } else { -1 }
    }

    pub(super) fn close(self) {
        let Self {
            input,
            output,
            child,
            ..
        } = self;
        drop(output);
        drop(input);
        let handle = child.as_raw_handle();
        if unsafe { WaitForSingleObject(handle, 1000) } == WAIT_TIMEOUT
            && unsafe { TerminateProcess(handle, 1) } != 0
        {
            unsafe { WaitForSingleObject(handle, INFINITE) };
        }
    }
}

struct ProcessAttributes {
    raw: LPPROC_THREAD_ATTRIBUTE_LIST,
    _storage: Vec<usize>,
}

impl ProcessAttributes {
    fn new(inherited: &[HANDLE; 2]) -> io::Result<Self> {
        let mut size = 0;
        unsafe { InitializeProcThreadAttributeList(ptr::null_mut(), 1, 0, &mut size) };
        if size == 0 {
            return Err(io::Error::last_os_error());
        }
        let mut storage = vec![0usize; size.div_ceil(size_of::<usize>())];
        let raw = storage.as_mut_ptr().cast();
        if unsafe { InitializeProcThreadAttributeList(raw, 1, 0, &mut size) } == 0 {
            return Err(io::Error::last_os_error());
        }
        let attributes = Self {
            raw,
            _storage: storage,
        };
        let ok = unsafe {
            UpdateProcThreadAttribute(
                attributes.raw,
                0,
                PROC_THREAD_ATTRIBUTE_HANDLE_LIST as usize,
                inherited.as_ptr().cast(),
                size_of_val(inherited),
                ptr::null_mut(),
                ptr::null(),
            )
        };
        if ok == 0 {
            return Err(io::Error::last_os_error());
        }
        Ok(attributes)
    }
}

impl Drop for ProcessAttributes {
    fn drop(&mut self) {
        unsafe { DeleteProcThreadAttributeList(self.raw) };
    }
}

fn inherited_pipe() -> io::Result<(OwnedHandle, OwnedHandle)> {
    let attributes = SECURITY_ATTRIBUTES {
        nLength: size_of::<SECURITY_ATTRIBUTES>() as u32,
        lpSecurityDescriptor: ptr::null_mut(),
        bInheritHandle: 1,
    };
    let (mut read, mut write) = (ptr::null_mut(), ptr::null_mut());
    if unsafe { CreatePipe(&mut read, &mut write, &attributes, 0) } == 0 {
        return Err(io::Error::last_os_error());
    }
    Ok(unsafe {
        (
            OwnedHandle::from_raw_handle(read),
            OwnedHandle::from_raw_handle(write),
        )
    })
}

// Apply Windows argv quoting to the whole argument, including any trailing backslashes.
fn quote_argument(argument: &str) -> String {
    let mut quoted = String::from("\"");
    let mut slashes = 0;
    for character in argument.chars() {
        if character == '\\' {
            slashes += 1;
            continue;
        }
        let count = if character == '"' {
            slashes * 2 + 1
        } else {
            slashes
        };
        quoted.extend(std::iter::repeat_n('\\', count));
        quoted.push(character);
        slashes = 0;
    }
    quoted.extend(std::iter::repeat_n('\\', slashes * 2));
    quoted.push('"');
    quoted
}

#[cfg(test)]
mod tests {
    #[test]
    fn quotes_windows_profile_paths_with_spaces_and_trailing_slashes() {
        assert_eq!(
            super::quote_argument(r"C:\Profile Folder\"),
            "\"C:\\Profile Folder\\\\\""
        );
        assert_eq!(super::quote_argument("one\"two"), "\"one\\\"two\"");
    }
}
