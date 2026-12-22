// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use crate::host_errno;
use core::{
    ffi::{CStr, c_char, c_int},
    ptr, slice,
};

const ARG_COUNT_MAX: usize = 131_072;
const AUX_COUNT_MAX: usize = 1024;
const STRING_MAX: usize = 131_072;
const STRING_BYTES_MAX: usize = 2_097_152;
const RANDOM_BYTES: usize = 16;
const AT_NULL: u64 = 0;
const AT_RANDOM: u64 = 25;
const AT_EXECFN: u64 = 31;

#[repr(C)]
struct AuxEntry {
    key: u64,
    value: u64,
}

#[repr(C)]
struct GuestStackSpec {
    word_bytes: u32,
    argc: usize,
    envc: usize,
    auxc: usize,
    argv: *const *const c_char,
    envp: *const *const c_char,
    aux: *const AuxEntry,
    filename: *const c_char,
    random: *const u8,
}

#[derive(Debug, PartialEq, Eq)]
enum StackError {
    InvalidArguments,
    TooLarge,
    NullString,
    InvalidAuxiliaryEntry,
}

#[unsafe(no_mangle)]
unsafe extern "C" fn guest_stack_build(
    memory: *mut u8,
    capacity: usize,
    top: u64,
    spec: *const GuestStackSpec,
    guest_sp: *mut u64,
) -> c_int {
    let result = if !memory.is_null() && !spec.is_null() && !guest_sp.is_null() {
        unsafe { build_stack(memory, capacity, top, &*spec) }
    } else {
        Err(StackError::InvalidArguments)
    };
    match result {
        Ok(sp) => {
            unsafe { guest_sp.write(sp) };
            0
        }
        Err(error) => {
            host_errno::set(error.errno());
            -1
        }
    }
}

// Validate the ABI and every string before writing any part of the new image.
unsafe fn build_stack(
    memory: *mut u8,
    capacity: usize,
    top: u64,
    spec: &GuestStackSpec,
) -> Result<u64, StackError> {
    let width = spec.word_bytes as usize;
    let narrow = width == 4;
    if !matches!(width, 4 | 8)
        || spec.random.is_null()
        || spec.filename.is_null()
        || (spec.argc != 0 && spec.argv.is_null())
        || (spec.envc != 0 && spec.envp.is_null())
        || (spec.auxc != 0 && spec.aux.is_null())
        || top < capacity as u64
        || (narrow && top > 1_u64 << 32)
    {
        return Err(StackError::InvalidArguments);
    }
    if spec.argc > ARG_COUNT_MAX || spec.envc > ARG_COUNT_MAX || spec.auxc > AUX_COUNT_MAX {
        return Err(StackError::TooLarge);
    }

    let argv = unsafe { stack_slice(spec.argv, spec.argc) };
    let envp = unsafe { stack_slice(spec.envp, spec.envc) };
    let aux = unsafe { stack_slice(spec.aux, spec.auxc) };
    let mut strings = RANDOM_BYTES;
    for text in [spec.filename].iter().chain(argv).chain(envp) {
        if text.is_null() {
            return Err(StackError::NullString);
        }
        let len = unsafe { strnlen(*text, STRING_MAX) };
        if len == STRING_MAX || strings + len + 1 > STRING_BYTES_MAX {
            return Err(StackError::TooLarge);
        }
        strings += len + 1;
    }
    if aux.iter().any(|entry| {
        matches!(entry.key, AT_NULL | AT_RANDOM | AT_EXECFN)
            || (narrow && (entry.key > u32::MAX as u64 || entry.value > u32::MAX as u64))
    }) {
        return Err(StackError::InvalidAuxiliaryEntry);
    }

    let table_bytes = (3 + argv.len() + envp.len() + 2 * (aux.len() + 3)) * width;
    if strings + table_bytes > capacity {
        return Err(StackError::TooLarge);
    }
    let base = top - capacity as u64;
    let sp = (top - (strings + table_bytes) as u64) & !15;
    if sp < base {
        return Err(StackError::TooLarge);
    }

    let mut strings = capacity;
    let mut header = unsafe { memory.add((sp - base) as usize) };
    let mut push_bytes = |bytes: &[u8]| {
        strings -= bytes.len();
        unsafe { ptr::copy_nonoverlapping(bytes.as_ptr(), memory.add(strings), bytes.len()) };
        base + strings as u64
    };
    let mut push_word = |value: u64| unsafe {
        ptr::copy_nonoverlapping(value.to_le_bytes().as_ptr(), header, width);
        header = header.add(width);
    };
    let random = push_bytes(unsafe { slice::from_raw_parts(spec.random, RANDOM_BYTES) });
    let filename = push_bytes(unsafe { CStr::from_ptr(spec.filename) }.to_bytes_with_nul());
    push_word(argv.len() as u64);
    for group in [argv, envp] {
        for &text in group {
            push_word(push_bytes(
                unsafe { CStr::from_ptr(text) }.to_bytes_with_nul(),
            ));
        }
        push_word(0);
    }
    for entry in aux {
        push_word(entry.key);
        push_word(entry.value);
    }
    for (key, value) in [(AT_RANDOM, random), (AT_EXECFN, filename), (AT_NULL, 0)] {
        push_word(key);
        push_word(value);
    }
    Ok(sp)
}

unsafe fn stack_slice<'a, T>(data: *const T, len: usize) -> &'a [T] {
    if len == 0 {
        &[]
    } else {
        unsafe { slice::from_raw_parts(data, len) }
    }
}

impl StackError {
    fn errno(self) -> c_int {
        match self {
            Self::InvalidArguments => host_errno::EINVAL,
            Self::TooLarge => host_errno::E2BIG,
            Self::NullString => host_errno::EFAULT,
            Self::InvalidAuxiliaryEntry => host_errno::EOVERFLOW,
        }
    }
}

unsafe extern "C" {
    fn strnlen(text: *const c_char, limit: usize) -> usize;
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn writes_a32_and_a64_initial_stacks() {
        let argv = [c"game".as_ptr()];
        let envp = [c"HOME=/data".as_ptr()];
        let aux = [AuxEntry {
            key: 6,
            value: 4096,
        }];
        let random = [0x42; RANDOM_BYTES];
        for width in [4, 8] {
            let mut memory = [0xcc; 256];
            let base = 0x4000;
            let top = base + memory.len() as u64;
            let mut sp = 0;
            let mut spec = GuestStackSpec {
                word_bytes: width,
                argc: argv.len(),
                envc: envp.len(),
                auxc: aux.len(),
                argv: argv.as_ptr(),
                envp: envp.as_ptr(),
                aux: aux.as_ptr(),
                filename: c"/system/game".as_ptr(),
                random: random.as_ptr(),
            };
            assert_eq!(
                unsafe {
                    guest_stack_build(memory.as_mut_ptr(), memory.len(), top, &spec, &mut sp)
                },
                0
            );
            let width = width as usize;
            let table = &memory[(sp - base) as usize..];
            let word = |index: usize| {
                let mut bytes = [0; 8];
                bytes[..width].copy_from_slice(&table[index * width..][..width]);
                u64::from_le_bytes(bytes)
            };
            let at = |index| &memory[(word(index) - base) as usize..];
            assert_eq!(sp % 16, 0);
            assert_eq!(word(0), 1);
            assert!(at(1).starts_with(b"game\0"));
            assert_eq!(word(2), 0);
            assert!(at(3).starts_with(b"HOME=/data\0"));
            assert_eq!([word(4), word(5), word(6)], [0, 6, 4096]);
            assert_eq!(word(7), AT_RANDOM);
            assert_eq!(at(8), random);
            assert_eq!(word(9), AT_EXECFN);
            assert!(at(10).starts_with(b"/system/game\0"));
            assert_eq!([word(11), word(12)], [AT_NULL, 0]);

            let before = memory;
            let previous_sp = sp;
            let null_argv = [ptr::null()];
            spec.argv = null_argv.as_ptr();
            assert_eq!(
                unsafe {
                    guest_stack_build(memory.as_mut_ptr(), memory.len(), top, &spec, &mut sp)
                },
                -1
            );
            assert_eq!(host_errno::get(), host_errno::EFAULT);
            assert_eq!(memory, before);
            assert_eq!(sp, previous_sp);
        }
    }
}
