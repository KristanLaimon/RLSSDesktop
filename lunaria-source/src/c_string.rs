// SPDX-License-Identifier: MPL-2.0

use core::{
    ffi::{CStr, c_char, c_void},
    ptr,
};

/// Converts a nullable string borrowed from a caller for the duration of a call.
pub(crate) unsafe fn text<'a>(value: *const c_char) -> Option<&'a str> {
    if value.is_null() {
        return None;
    }
    unsafe { CStr::from_ptr(value) }.to_str().ok()
}

/// JVM callers release these strings with the host C allocator.
pub(crate) fn owned(bytes: &[u8]) -> *mut c_char {
    let result = unsafe { malloc(bytes.len() + 1) }.cast::<u8>();
    if !result.is_null() {
        unsafe {
            ptr::copy_nonoverlapping(bytes.as_ptr(), result, bytes.len());
            result.add(bytes.len()).write(0);
        }
    }
    result.cast()
}

unsafe extern "C" {
    fn malloc(size: usize) -> *mut c_void;
}
