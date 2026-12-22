// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use breaks::{Grapheme, Line};
use core::ffi::{CStr, c_char};

mod breaks;
mod idn;
mod normalize;
#[rustfmt::skip]
mod tables;

// UnicodeData categories in java.lang.Character order, with PRIVATE_USE
// and later categories packed to close the unused slot in the Java API.
#[derive(Clone, Copy)]
struct Properties {
    category: u8,
    flags: u8,
    combining: u8,
    direction: i8,
    line: Line,
    grapheme: Grapheme,
    break_flags: u8,
}

fn properties(cp: u32) -> &'static Properties {
    let offset = (tables::PAGE[(cp >> 8) as usize] as usize) << 8;
    &tables::PROPERTIES[tables::INDEX[offset + (cp & 255) as usize] as usize]
}

fn character(cp: i32) -> Option<&'static Properties> {
    ((cp as u32) <= 0x10ffff).then(|| properties(cp as u32))
}

#[unsafe(no_mangle)]
pub(crate) extern "C" fn luna_uc_type(cp: i32) -> i32 {
    character(cp).map_or(0, |p| i32::from(p.category))
}

#[unsafe(no_mangle)]
extern "C" fn luna_uc_directionality(cp: i32) -> i32 {
    character(cp).map_or(-1, |p| i32::from(p.direction))
}

#[unsafe(no_mangle)]
extern "C" fn luna_uc_numeric_value(cp: i32) -> i32 {
    match cp {
        0x30..=0x39 => cp - 0x30,
        0x41..=0x5a => cp - 0x41 + 10,
        0x61..=0x7a => cp - 0x61 + 10,
        0xff21..=0xff3a => cp - 0xff21 + 10,
        0xff41..=0xff5a => cp - 0xff41 + 10,
        _ => tables::NUMERIC
            .binary_search_by_key(&(cp as u32), |v| v.0)
            .map_or(-1, |index| tables::NUMERIC[index].1),
    }
}

fn case_mapping(cp: i32) -> (i32, i32, i32) {
    if (0..128).contains(&cp) {
        let cp = cp as u8;
        let upper = i32::from(cp.to_ascii_uppercase());
        return (upper, i32::from(cp.to_ascii_lowercase()), upper);
    }
    if let Ok(index) = tables::CASES.binary_search_by_key(&(cp as u32), |entry| entry.0) {
        let (_, upper, lower, title) = tables::CASES[index];
        (upper as i32, lower as i32, title as i32)
    } else {
        (cp, cp, cp)
    }
}

#[unsafe(no_mangle)]
pub(crate) extern "C" fn luna_uc_upper(cp: i32) -> i32 {
    case_mapping(cp).0
}

#[unsafe(no_mangle)]
pub(crate) extern "C" fn luna_uc_lower(cp: i32) -> i32 {
    case_mapping(cp).1
}

#[unsafe(no_mangle)]
extern "C" fn luna_uc_title(cp: i32) -> i32 {
    case_mapping(cp).2
}

pub(crate) fn fold(cp: i32) -> i32 {
    let (upper, lower, _) = case_mapping(cp);
    if upper == cp { lower } else { upper }
}

pub(crate) const ALPHABETIC: i32 = 0;
pub(crate) const LOWERCASE: i32 = 2;
pub(crate) const UPPERCASE: i32 = 3;
pub(crate) const ALNUM: i32 = 4;

#[unsafe(no_mangle)]
pub(crate) extern "C" fn luna_uc_property(cp: i32, property: i32) -> bool {
    let Some(p) = character(cp) else { return false };
    match property {
        ALNUM => p.flags & (1 << ALPHABETIC) != 0 || p.category == 9,
        0..=3 => p.flags & (1 << property) != 0,
        _ => false,
    }
}

#[unsafe(no_mangle)]
extern "C" fn luna_uc_uppercase(cp: i32) -> bool {
    luna_uc_type(cp) == 1
}

#[unsafe(no_mangle)]
extern "C" fn luna_uc_lowercase(cp: i32) -> bool {
    luna_uc_type(cp) == 2
}

#[unsafe(no_mangle)]
pub(crate) extern "C" fn luna_uc_digit(cp: i32) -> bool {
    luna_uc_type(cp) == 9
}

#[unsafe(no_mangle)]
extern "C" fn luna_uc_alpha(cp: i32) -> bool {
    matches!(luna_uc_type(cp), 1..=5)
}

#[unsafe(no_mangle)]
extern "C" fn luna_uc_alnum(cp: i32) -> bool {
    matches!(luna_uc_type(cp), 1..=5 | 9)
}

#[unsafe(no_mangle)]
extern "C" fn luna_uc_defined(cp: i32) -> bool {
    luna_uc_type(cp) != 0
}

#[unsafe(no_mangle)]
extern "C" fn luna_uc_spacechar(cp: i32) -> bool {
    matches!(luna_uc_type(cp), 12..=14)
}

#[unsafe(no_mangle)]
pub(crate) extern "C" fn luna_uc_space(cp: i32) -> bool {
    matches!(cp, 9..=13 | 0x85) || luna_uc_spacechar(cp)
}

#[unsafe(no_mangle)]
extern "C" fn luna_uc_whitespace(cp: i32) -> bool {
    matches!(cp, 9..=13 | 0x1c..=0x1f)
        || (!matches!(cp, 0xa0 | 0x2007 | 0x202f) && luna_uc_spacechar(cp))
}

#[unsafe(no_mangle)]
pub(crate) extern "C" fn luna_uc_blank(cp: i32) -> bool {
    cp == 9 || luna_uc_type(cp) == 12
}

#[unsafe(no_mangle)]
pub(crate) extern "C" fn luna_uc_control(cp: i32) -> bool {
    matches!(luna_uc_type(cp), 13..=16)
}

#[unsafe(no_mangle)]
pub(crate) extern "C" fn luna_uc_graph(cp: i32) -> bool {
    !matches!(luna_uc_type(cp), 0 | 12..=16 | 18)
}

#[unsafe(no_mangle)]
pub(crate) extern "C" fn luna_uc_print(cp: i32) -> bool {
    !matches!(luna_uc_type(cp), 0 | 15 | 16 | 18)
}

#[unsafe(no_mangle)]
pub(crate) extern "C" fn luna_uc_punct(cp: i32) -> bool {
    matches!(luna_uc_type(cp), 19..=23 | 28 | 29)
}

#[unsafe(no_mangle)]
pub(crate) extern "C" fn luna_uc_xdigit(cp: i32) -> bool {
    matches!(cp, 0x61..=0x66 | 0x41..=0x46 | 0xff21..=0xff26 | 0xff41..=0xff46) || luna_uc_digit(cp)
}

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_uc_block(name: *const c_char, first: *mut i32, last: *mut i32) -> bool {
    if name.is_null() || first.is_null() || last.is_null() {
        return false;
    }
    let mut normalized = [0; 96];
    let mut length = 0;
    for byte in unsafe { CStr::from_ptr(name) }.to_bytes() {
        if matches!(byte, b' ' | b'-' | b'_') {
            continue;
        }
        if length == normalized.len() {
            return false;
        }
        normalized[length] = byte.to_ascii_lowercase();
        length += 1;
    }
    let Some((_, start, end)) = tables::BLOCKS
        .iter()
        .find(|(block, _, _)| block.as_bytes() == &normalized[..length])
    else {
        return false;
    };
    unsafe {
        first.write(*start as i32);
        last.write(*end as i32);
    }
    true
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn java_properties_and_codepoint_boundaries() {
        assert_eq!(luna_uc_type(-1), 0);
        assert_eq!(luna_uc_directionality(0x110000), -1);
        assert_eq!(luna_uc_numeric_value('½' as i32), -2);
        assert_eq!(luna_uc_numeric_value('Ｚ' as i32), 35);
        assert!(luna_uc_alnum('猫' as i32));
        assert!(luna_uc_space(0xa0));
        assert!(!luna_uc_whitespace(0xa0));
        assert_eq!(case_mapping(0x01c6), (0x01c4, 0x01c6, 0x01c5));
        let (mut start, mut end) = (0, 0);
        assert!(unsafe { luna_uc_block(c"basic -LATIN_".as_ptr(), &mut start, &mut end) });
        assert_eq!((start, end), (0, 127));
        assert!(unsafe { luna_uc_block(c"Garay".as_ptr(), &mut start, &mut end) });
        assert_eq!((start, end), (0x10d40, 0x10d8f));
    }
}
