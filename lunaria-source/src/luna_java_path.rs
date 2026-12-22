// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use crate::host_errno;
use core::{
    ffi::{CStr, c_char, c_void},
    ptr,
};

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_java_file_normalize(path: *const c_char) -> *mut c_char {
    unsafe { luna_java_file_resolve(ptr::null(), path) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_java_file_resolve(
    parent: *const c_char,
    child: *const c_char,
) -> *mut c_char {
    if child.is_null() {
        host_errno::set(host_errno::EINVAL);
        return ptr::null_mut();
    }
    let child = unsafe { CStr::from_ptr(child) }.to_bytes();
    if parent.is_null() {
        return allocate_path(normalize(child));
    }
    let parent = unsafe { CStr::from_ptr(parent) }.to_bytes();
    let parent = if parent.is_empty() { b"/" } else { parent };
    // Remove the child's root before joining, while retaining the parent's.
    let child = child
        .iter()
        .position(|&byte| byte != b'/')
        .map_or(&[][..], |start| &child[start..]);
    let separator = (!child.is_empty() && parent.iter().any(|&byte| byte != b'/')).then_some(b'/');
    allocate_path(normalize(parent).chain(separator).chain(normalize(child)))
}

fn normalize(path: &[u8]) -> impl Iterator<Item = u8> + Clone + '_ {
    let len = path
        .iter()
        .rposition(|&byte| byte != b'/')
        .map_or(path.len().min(1), |index| index + 1);
    path[..len]
        .iter()
        .copied()
        .enumerate()
        .filter_map(|(i, byte)| (byte != b'/' || i == 0 || path[i - 1] != b'/').then_some(byte))
}

fn allocate_path(bytes: impl Iterator<Item = u8> + Clone) -> *mut c_char {
    let len = bytes.clone().count();
    // JNI callers release this string with the C allocator.
    let path = unsafe { malloc(len + 1).cast::<u8>() };
    if !path.is_null() {
        for (index, byte) in bytes.chain([0]).enumerate() {
            unsafe { path.add(index).write(byte) };
        }
    }
    path.cast()
}

unsafe extern "C" {
    fn malloc(size: usize) -> *mut c_void;
}

#[cfg(test)]
mod tests {
    use super::*;

    unsafe extern "C" {
        fn free(buffer: *mut c_void);
    }

    #[test]
    fn resolves_java_paths_as_bytes() {
        for (parent, child, result) in [
            (None, c"//storage///app/", c"/storage/app"),
            (Some(c""), c"a/", c"/a"),
            (Some(c"///"), c"//a", c"/a"),
            (Some(c"base//"), c"//a", c"base/a"),
            (Some(c"base"), c"///", c"base"),
            (Some(c"base"), c"", c"base"),
            (Some(c"/base"), c"../a", c"/base/../a"),
            (Some(c"/base"), c"a\\b/\xff", c"/base/a\\b/\xff"),
        ] {
            let parent = parent.map_or(ptr::null(), CStr::as_ptr);
            let output = unsafe { luna_java_file_resolve(parent, child.as_ptr()) };
            assert!(!output.is_null());
            assert_eq!(unsafe { CStr::from_ptr(output) }, result);
            unsafe { free(output.cast()) };
        }
        assert!(unsafe { luna_java_file_normalize(ptr::null()) }.is_null());
        assert_eq!(host_errno::get(), host_errno::EINVAL);
    }
}
