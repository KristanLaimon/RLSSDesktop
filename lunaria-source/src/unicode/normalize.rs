// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use super::{idn::prep_flags, properties, tables};
use crate::c_string::owned;
use core::{
    ffi::{CStr, c_char},
    ptr,
};

// Ordinals of java.text.Normalizer.Form.
pub(super) const NFD: i32 = 0;
pub(super) const NFC: i32 = 1;
pub(super) const NFKD: i32 = 2;
pub(super) const NFKC: i32 = 3;

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_unicode_normalize(input: *const c_char, form: i32) -> *mut c_char {
    if input.is_null() || !(NFD..=NFKC).contains(&form) {
        return ptr::null_mut();
    }
    let bytes = unsafe { CStr::from_ptr(input) }.to_bytes();
    if bytes.is_ascii() {
        return owned(bytes);
    }
    normalize_bytes(bytes, form).map_or(ptr::null_mut(), |result| owned(&result))
}

pub(super) fn normalize_bytes(bytes: &[u8], form: i32) -> Option<Vec<u8>> {
    let input = decode(bytes)?;
    encode(&normalize(&input, form, false)?)
}

#[unsafe(no_mangle)]
extern "C" fn luna_uc_compose(first: i32, second: i32) -> i32 {
    compose(first as u32, second as u32).map_or(-1, |cp| cp as i32)
}

pub(super) fn normalize(input: &[u32], form: i32, nameprep: bool) -> Option<Vec<u32>> {
    let mut result = Vec::new();
    result.try_reserve(input.len()).ok()?;
    for &cp in input {
        decompose(&mut result, cp, form >= NFKD, nameprep)?;
    }
    // Canonical order is stable within each run of combining marks.
    for run in result.split_mut(|&cp| properties(cp).combining == 0) {
        if run.len() > 1 {
            run.sort_by_key(|&cp| properties(cp).combining);
        }
    }
    if matches!(form, NFC | NFKC) {
        recompose(&mut result);
    }
    Some(result)
}

fn decompose(out: &mut Vec<u32>, cp: u32, compatibility: bool, nameprep: bool) -> Option<()> {
    out.try_reserve(3).ok()?;
    if nameprep {
        if prep_flags(cp) & 1 != 0 {
            out.push(cp);
            return Some(());
        }
        // RFC 3491 predates the Unicode 4.0 normalization corrections.
        let old = match cp {
            0x2f868 => Some(0x2136a),
            0x2f874 => Some(0x5f33),
            0x2f91f => Some(0x43ab),
            0x2f95f => Some(0x7aae),
            0x2f9bf => Some(0x4d57),
            _ => None,
        };
        if let Some(old) = old {
            out.push(old);
            return Some(());
        }
    }
    if (0xac00..0xd7a4).contains(&cp) {
        let syllable = cp - 0xac00;
        out.push(0x1100 + syllable / 588);
        out.push(0x1161 + (syllable % 588) / 28);
        if !syllable.is_multiple_of(28) {
            out.push(0x11a7 + syllable % 28);
        }
        return Some(());
    }
    if cp >= 0xa0
        && let Ok(index) = tables::DECOMPOSITIONS.binary_search_by_key(&cp, |v| v.0)
    {
        let (_, offset, length, compatibility_only) = tables::DECOMPOSITIONS[index];
        if compatibility || !compatibility_only {
            let start = usize::from(offset);
            for &part in &tables::DECOMPOSITIONS_DATA[start..start + usize::from(length)] {
                decompose(out, part, compatibility, nameprep)?;
            }
            return Some(());
        }
    }
    out.push(cp);
    Some(())
}

fn compose(first: u32, second: u32) -> Option<u32> {
    if (0x1100..0x1113).contains(&first) && (0x1161..0x1176).contains(&second) {
        return Some(0xac00 + (first - 0x1100) * 588 + (second - 0x1161) * 28);
    }
    if (0xac00..0xd7a4).contains(&first)
        && (first - 0xac00).is_multiple_of(28)
        && (0x11a8..0x11c3).contains(&second)
    {
        return Some(first + second - 0x11a7);
    }
    let index = tables::PAIRS
        .binary_search_by_key(&(first, second), |pair| (pair.0, pair.1))
        .ok()?;
    Some(tables::PAIRS[index].2)
}

fn recompose(points: &mut Vec<u32>) {
    let mut starter = 0;
    let mut written = 0;
    let mut previous = 0;
    for i in 0..points.len() {
        let cp = points[i];
        let combining = properties(cp).combining;
        if written != 0
            && (previous == 0 || previous < combining)
            && let Some(composed) = compose(points[starter], cp)
        {
            points[starter] = composed;
            continue;
        }
        if combining == 0 {
            starter = written;
        }
        points[written] = cp;
        written += 1;
        previous = combining;
    }
    points.truncate(written);
}

// Java strings use WTF-8 so a lone UTF-16 surrogate must survive a round trip.
pub(super) fn decode(mut bytes: &[u8]) -> Option<Vec<u32>> {
    let mut points = Vec::new();
    points.try_reserve(bytes.len()).ok()?;
    while let Some((&first, rest)) = bytes.split_first() {
        let (mut cp, count, minimum) = match first {
            0..=0x7f => (u32::from(first), 0, 0),
            0xc2..=0xdf => (u32::from(first & 31), 1, 0x80),
            0xe0..=0xef => (u32::from(first & 15), 2, 0x800),
            0xf0..=0xf4 => (u32::from(first & 7), 3, 0x10000),
            _ => return None,
        };
        for &byte in rest.get(..count)? {
            if byte & 0xc0 != 0x80 {
                return None;
            }
            cp = cp << 6 | u32::from(byte & 63);
        }
        if cp < minimum || cp > 0x10ffff {
            return None;
        }
        points.push(cp);
        bytes = &rest[count..];
    }
    Some(points)
}

pub(super) fn encode(points: &[u32]) -> Option<Vec<u8>> {
    let mut output = Vec::new();
    output.try_reserve(points.len().checked_mul(4)?).ok()?;
    for &cp in points {
        if (0xd800..=0xdfff).contains(&cp) {
            output.extend_from_slice(&[
                0xed,
                0x80 | ((cp >> 6) as u8 & 63),
                0x80 | (cp as u8 & 63),
            ]);
        } else {
            output.extend_from_slice(char::from_u32(cp)?.encode_utf8(&mut [0; 4]).as_bytes());
        }
    }
    Some(output)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn canonical_compatibility_hangul_and_unpaired_surrogates() {
        for (input, form, expected) in [
            ("Ǻ", NFD, "A\u{30a}\u{301}"),
            ("a\u{301}\u{327}", NFC, "á\u{327}"),
            ("각", NFD, "\u{1100}\u{1161}\u{11a8}"),
            ("\u{1100}\u{1161}\u{11a8}", NFC, "각"),
            ("ﬀＡ", NFKC, "ffA"),
            ("㎏", NFKD, "kg"),
        ] {
            assert_eq!(
                normalize_bytes(input.as_bytes(), form).unwrap(),
                expected.as_bytes()
            );
        }
        assert_eq!(
            normalize_bytes(b"\xed\xa0\x80", NFC).unwrap(),
            b"\xed\xa0\x80"
        );
        for invalid in [
            b"\xc0\x80".as_slice(),
            b"\xf4\x90\x80\x80",
            b"\xf0",
            b"\xee0\x80",
        ] {
            assert!(normalize_bytes(invalid, NFC).is_none());
        }
    }
}
