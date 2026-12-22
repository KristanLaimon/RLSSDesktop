// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use crate::host_errno;
use core::{
    ffi::{CStr, c_char, c_int, c_ulong, c_void},
    fmt::{self, Write},
    ptr,
};

const PATH_CAPACITY: usize = 4096;
const EIO: c_int = 5;
const EEXIST: c_int = 17;
#[cfg(windows)]
const ENAMETOOLONG: c_int = 38;
#[cfg(target_os = "linux")]
const ENAMETOOLONG: c_int = 36;
#[cfg(target_os = "macos")]
const ENAMETOOLONG: c_int = 63;

#[repr(C)]
struct CertApi {
    default_file_env: unsafe extern "C" fn() -> *const c_char,
    default_file: unsafe extern "C" fn() -> *const c_char,
    open: unsafe extern "C" fn(*const c_char, *const c_char) -> *mut c_void,
    unlink: unsafe extern "C" fn(*const c_char) -> c_int,
    read: unsafe extern "C" fn(*mut c_void) -> *mut c_void,
    write: unsafe extern "C" fn(*mut c_void, *const c_void) -> c_int,
    legacy_hash: unsafe extern "C" fn(*const c_void) -> c_ulong,
    subject_hash: unsafe extern "C" fn(*const c_void) -> c_ulong,
    free: unsafe extern "C" fn(*mut c_void),
    clear_error: unsafe extern "C" fn(),
}

unsafe extern "C" {
    fn getenv(name: *const c_char) -> *const c_char;
    fn fclose(file: *mut c_void) -> c_int;
    fn ferror(file: *mut c_void) -> c_int;
}

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_certs_open_bundle_with(api: &CertApi) -> *mut c_void {
    let configured = unsafe { getenv((api.default_file_env)()) };
    let primary = if !configured.is_null() && unsafe { *configured != 0 } {
        configured
    } else {
        unsafe { (api.default_file)() }
    };
    for path in [
        primary,
        c"/etc/ssl/certs/ca-certificates.crt".as_ptr(),
        c"/etc/pki/ca-trust/extracted/pem/tls-ca-bundle.pem".as_ptr(),
        c"/etc/ssl/cert.pem".as_ptr(),
    ] {
        if path.is_null() {
            break;
        }
        let stream = unsafe { (api.open)(path, c"rb".as_ptr()) };
        if !stream.is_null() {
            return stream;
        }
    }
    ptr::null_mut()
}

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_certs_make_cache_with(
    api: &CertApi,
    source: *mut c_void,
    directory: *const c_char,
) -> c_int {
    if source.is_null() || directory.is_null() || unsafe { *directory == 0 } {
        host_errno::set(host_errno::EINVAL);
        return -1;
    }
    let directory = unsafe { CStr::from_ptr(directory) }.to_bytes();
    let mut count = 0;
    loop {
        let cert = unsafe { (api.read)(source) };
        if cert.is_null() {
            break;
        }
        let old = unsafe { (api.legacy_hash)(cert) };
        let current = unsafe { (api.subject_hash)(cert) };
        let result = write_hash(api, cert, old, directory).and_then(|()| {
            if old == current {
                Ok(())
            } else {
                write_hash(api, cert, current, directory)
            }
        });
        unsafe { (api.free)(cert) };
        if result.is_err() {
            return -1;
        }
        count += 1;
    }
    // A PEM end-of-input marker must not leak into the next OpenSSL operation.
    unsafe { (api.clear_error)() };
    if unsafe { ferror(source) } != 0 {
        host_errno::set(EIO);
        return -1;
    }
    count
}

fn write_hash(
    api: &CertApi,
    cert: *const c_void,
    hash: c_ulong,
    directory: &[u8],
) -> Result<(), ()> {
    let hash = u32::from_le_bytes(*hash.to_le_bytes().first_chunk().unwrap());
    for suffix in 0..=u32::MAX {
        let mut path = CachePath {
            bytes: [0; PATH_CAPACITY],
            len: 0,
        };
        if path.push(directory).is_err() || write!(path, "/{hash:08x}.{suffix}").is_err() {
            host_errno::set(ENAMETOOLONG);
            return Err(());
        }
        let name = path.bytes.as_ptr().cast();
        let stream = unsafe { (api.open)(name, c"wbx".as_ptr()) };
        if stream.is_null() {
            if host_errno::get() == EEXIST {
                continue;
            }
            return Err(());
        }
        let written = unsafe { (api.write)(stream, cert) } != 0;
        let closed = unsafe { fclose(stream) } == 0;
        if !written || !closed {
            unsafe { (api.unlink)(name) };
            host_errno::set(EIO);
            return Err(());
        }
        return Ok(());
    }
    host_errno::set(host_errno::EOVERFLOW);
    Err(())
}

struct CachePath {
    bytes: [u8; PATH_CAPACITY],
    len: usize,
}

impl CachePath {
    fn push(&mut self, bytes: &[u8]) -> fmt::Result {
        if bytes.len() >= self.bytes.len() - self.len {
            return Err(fmt::Error);
        }
        let end = self.len + bytes.len();
        self.bytes[self.len..end].copy_from_slice(bytes);
        self.len = end;
        Ok(())
    }
}

impl Write for CachePath {
    fn write_str(&mut self, text: &str) -> fmt::Result {
        self.push(text.as_bytes())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::Mutex;

    static OPENED: Mutex<Vec<Vec<u8>>> = Mutex::new(Vec::new());

    #[test]
    fn assigns_consecutive_suffixes_only_to_existing_cache_names() {
        unsafe extern "C" fn open(path: *const c_char, mode: *const c_char) -> *mut c_void {
            assert_eq!(unsafe { CStr::from_ptr(mode) }, c"wbx");
            let mut names = OPENED.lock().unwrap();
            names.push(unsafe { CStr::from_ptr(path) }.to_bytes().to_vec());
            host_errno::set(if names.len() == 1 { EEXIST } else { EIO });
            ptr::null_mut()
        }
        unsafe extern "C" fn default_file() -> *const c_char {
            ptr::null()
        }
        unsafe extern "C" fn unlink(_: *const c_char) -> c_int {
            0
        }
        unsafe extern "C" fn read(_: *mut c_void) -> *mut c_void {
            ptr::null_mut()
        }
        unsafe extern "C" fn write(_: *mut c_void, _: *const c_void) -> c_int {
            0
        }
        unsafe extern "C" fn hash(_: *const c_void) -> c_ulong {
            0
        }
        unsafe extern "C" fn free(_: *mut c_void) {}
        unsafe extern "C" fn clear_error() {}

        let api = CertApi {
            default_file_env: default_file,
            default_file,
            open,
            unlink,
            read,
            write,
            legacy_hash: hash,
            subject_hash: hash,
            free,
            clear_error,
        };
        assert!(write_hash(&api, ptr::null(), 0x123abc, b"cache\xff").is_err());
        assert_eq!(host_errno::get(), EIO);
        assert_eq!(
            OPENED.lock().unwrap().as_slice(),
            [b"cache\xff/00123abc.0", b"cache\xff/00123abc.1"]
        );
        assert!(write_hash(&api, ptr::null(), 0, &[b'a'; PATH_CAPACITY]).is_err());
        assert_eq!(host_errno::get(), ENAMETOOLONG);
    }
}
