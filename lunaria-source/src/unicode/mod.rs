// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use breaks::{Grapheme, Line};
use crate::bridge::Bytes;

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

#[safer_ffi::ffi_export]
pub(crate) fn luna_uc_type(cp: i32) -> i32 {
    character(cp).map_or(0, |p| i32::from(p.category))
}

#[safer_ffi::ffi_export]
fn luna_uc_directionality(cp: i32) -> i32 {
    character(cp).map_or(-1, |p| i32::from(p.direction))
}

#[safer_ffi::ffi_export]
fn luna_uc_numeric_value(cp: i32) -> i32 {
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

#[safer_ffi::ffi_export]
pub(crate) fn luna_uc_upper(cp: i32) -> i32 {
    case_mapping(cp).0
}

#[safer_ffi::ffi_export]
pub(crate) fn luna_uc_lower(cp: i32) -> i32 {
    case_mapping(cp).1
}

#[safer_ffi::ffi_export]
fn luna_uc_title(cp: i32) -> i32 {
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

#[safer_ffi::ffi_export]
pub(crate) fn luna_uc_property(cp: i32, property: i32) -> bool {
    let Some(p) = character(cp) else { return false };
    match property {
        ALNUM => p.flags & (1 << ALPHABETIC) != 0 || p.category == 9,
        0..=3 => p.flags & (1 << property) != 0,
        _ => false,
    }
}

#[safer_ffi::ffi_export]
fn luna_uc_uppercase(cp: i32) -> bool {
    luna_uc_type(cp) == 1
}

#[safer_ffi::ffi_export]
fn luna_uc_lowercase(cp: i32) -> bool {
    luna_uc_type(cp) == 2
}

#[safer_ffi::ffi_export]
pub(crate) fn luna_uc_digit(cp: i32) -> bool {
    luna_uc_type(cp) == 9
}

#[safer_ffi::ffi_export]
fn luna_uc_alpha(cp: i32) -> bool {
    matches!(luna_uc_type(cp), 1..=5)
}

#[safer_ffi::ffi_export]
fn luna_uc_alnum(cp: i32) -> bool {
    matches!(luna_uc_type(cp), 1..=5 | 9)
}

#[safer_ffi::ffi_export]
fn luna_uc_defined(cp: i32) -> bool {
    luna_uc_type(cp) != 0
}

#[safer_ffi::ffi_export]
fn luna_uc_spacechar(cp: i32) -> bool {
    matches!(luna_uc_type(cp), 12..=14)
}

#[safer_ffi::ffi_export]
pub(crate) fn luna_uc_space(cp: i32) -> bool {
    matches!(cp, 9..=13 | 0x85) || luna_uc_spacechar(cp)
}

#[safer_ffi::ffi_export]
fn luna_uc_whitespace(cp: i32) -> bool {
    matches!(cp, 9..=13 | 0x1c..=0x1f)
        || (!matches!(cp, 0xa0 | 0x2007 | 0x202f) && luna_uc_spacechar(cp))
}

#[safer_ffi::ffi_export]
pub(crate) fn luna_uc_blank(cp: i32) -> bool {
    cp == 9 || luna_uc_type(cp) == 12
}

#[safer_ffi::ffi_export]
pub(crate) fn luna_uc_control(cp: i32) -> bool {
    matches!(luna_uc_type(cp), 13..=16)
}

#[safer_ffi::ffi_export]
pub(crate) fn luna_uc_graph(cp: i32) -> bool {
    !matches!(luna_uc_type(cp), 0 | 12..=16 | 18)
}

#[safer_ffi::ffi_export]
pub(crate) fn luna_uc_print(cp: i32) -> bool {
    !matches!(luna_uc_type(cp), 0 | 15 | 16 | 18)
}

#[safer_ffi::ffi_export]
pub(crate) fn luna_uc_punct(cp: i32) -> bool {
    matches!(luna_uc_type(cp), 19..=23 | 28 | 29)
}

#[safer_ffi::ffi_export]
pub(crate) fn luna_uc_xdigit(cp: i32) -> bool {
    matches!(cp, 0x61..=0x66 | 0x41..=0x46 | 0xff21..=0xff26 | 0xff41..=0xff46) || luna_uc_digit(cp)
}

#[safer_ffi::ffi_export]
fn luna_block_bytes(name: Bytes<'_>, first: &mut i32, last: &mut i32) -> bool {
    let mut normalized = [0; 96];
    let mut length = 0;
    for byte in name.iter() {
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
    *first = *start as i32;
    *last = *end as i32;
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
        assert!(luna_block_bytes(b"basic -LATIN_".as_slice().into(), &mut start, &mut end));
        assert_eq!((start, end), (0, 127));
        assert!(luna_block_bytes(b"Garay".as_slice().into(), &mut start, &mut end));
        assert_eq!((start, end), (0x10d40, 0x10d8f));
    }
}
