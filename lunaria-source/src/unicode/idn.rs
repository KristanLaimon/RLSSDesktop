// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use super::{
    normalize::{NFKC, decode, encode, normalize},
    tables,
};
use crate::c_string::owned;
use core::{
    ffi::{CStr, c_char},
    ptr,
};

const ALLOW_UNASSIGNED: u32 = 1;
const USE_STD3_ASCII_RULES: u32 = 2;
const UNASSIGNED: u8 = 1;
const PROHIBITED: u8 = 2;
const RIGHT_TO_LEFT: u8 = 4;
const LEFT_TO_RIGHT: u8 = 8;

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_idn_convert(
    input: *const c_char,
    flags: u32,
    ascii: bool,
) -> *mut c_char {
    if input.is_null() || flags & !(ALLOW_UNASSIGNED | USE_STD3_ASCII_RULES) != 0 {
        return ptr::null_mut();
    }
    let input = unsafe { CStr::from_ptr(input) }.to_bytes();
    convert(input, flags, ascii).map_or(ptr::null_mut(), |bytes| owned(&bytes))
}

fn convert(bytes: &[u8], flags: u32, ascii: bool) -> Option<Vec<u8>> {
    let mut points = decode(bytes)?;
    for cp in &mut points {
        if matches!(*cp, 0x3002 | 0xff0e | 0xff61) {
            *cp = 0x2e;
        }
    }
    if points.is_empty() || points == [0x2e] {
        return encode(&points);
    }
    let mut output = Vec::new();
    output.try_reserve(bytes.len()).ok()?;
    let mut labels = points.split(|&cp| cp == 0x2e).peekable();
    while let Some(label) = labels.next() {
        if label.is_empty() && labels.peek().is_none() {
            break;
        }
        let encoded = if ascii {
            ascii_label(label, flags)?
        } else {
            let original = encode(label)?;
            unicode_label(&original, flags).unwrap_or(original)
        };
        output.try_reserve(encoded.len() + 1).ok()?;
        output.extend_from_slice(&encoded);
        if labels.peek().is_some() {
            output.push(b'.');
        }
    }
    Some(output)
}

pub(super) fn prep_flags(cp: u32) -> u8 {
    let index = tables::PREP_RANGES.partition_point(|range| range.1 < cp);
    tables::PREP_RANGES
        .get(index)
        .filter(|range| range.0 <= cp)
        .map_or(0, |range| range.2)
}

fn nameprep(label: &[u32], flags: u32) -> Option<Vec<u32>> {
    let mut mapped = Vec::new();
    mapped.try_reserve(label.len()).ok()?;
    for &cp in label {
        if let Ok(index) = tables::PREP.binary_search_by_key(&cp, |entry| entry.0) {
            let (_, offset, length, _) = tables::PREP[index];
            let start = usize::from(offset);
            mapped.try_reserve(usize::from(length)).ok()?;
            mapped.extend_from_slice(&tables::PREP_DATA[start..start + usize::from(length)]);
        } else {
            mapped.try_reserve(1).ok()?;
            mapped.push(cp);
        }
    }
    let prepared = normalize(&mapped, NFKC, true)?;
    let mut properties = 0;
    for &cp in &prepared {
        properties |= prep_flags(cp);
    }
    if properties & PROHIBITED != 0
        || (properties & UNASSIGNED != 0 && flags & ALLOW_UNASSIGNED == 0)
    {
        return None;
    }
    if properties & RIGHT_TO_LEFT != 0
        && (properties & LEFT_TO_RIGHT != 0
            || prep_flags(*prepared.first()?) & RIGHT_TO_LEFT == 0
            || prep_flags(*prepared.last()?) & RIGHT_TO_LEFT == 0)
    {
        return None;
    }
    Some(prepared)
}

fn ascii_label(input: &[u32], flags: u32) -> Option<Vec<u8>> {
    let prepared;
    let label = if input.iter().any(|&cp| cp >= 128) {
        prepared = nameprep(input, flags)?;
        &prepared[..]
    } else {
        input
    };
    if !(1..=63).contains(&label.len()) {
        return None;
    }
    if flags & USE_STD3_ASCII_RULES != 0
        && (label.first() == Some(&0x2d)
            || label.last() == Some(&0x2d)
            || label
                .iter()
                .any(|&cp| cp < 128 && cp != 0x2d && !(cp as u8).is_ascii_alphanumeric()))
    {
        return None;
    }
    if label.iter().all(|&cp| cp < 128) {
        return encode(label);
    }
    if label.starts_with(&[0x78, 0x6e, 0x2d, 0x2d]) {
        return None;
    }
    puny_encode(label)
}

// IDNA2003 ToUnicode returns the original label on any error, including
// when a decoded label fails to round-trip through ToASCII.
fn unicode_label(label: &[u8], flags: u32) -> Option<Vec<u8>> {
    if !(5..=63).contains(&label.len()) || !label[..4].eq_ignore_ascii_case(b"xn--") {
        return None;
    }
    let decoded = puny_decode(&label[4..])?;
    let check = ascii_label(&decoded, flags)?;
    if check.eq_ignore_ascii_case(label) {
        encode(&decoded)
    } else {
        None
    }
}

// RFC 3492 Bootstring parameters for Punycode.
const BASE: u32 = 36;
const INITIAL_BIAS: u32 = 72;
const DIGITS: &[u8] = b"abcdefghijklmnopqrstuvwxyz0123456789";

fn adapt(delta: u32, count: u32, first: bool) -> u32 {
    let mut delta = delta / if first { 700 } else { 2 };
    delta += delta / count;
    let mut k = 0;
    while delta > 455 {
        delta /= 35;
        k += BASE;
    }
    k + BASE * delta / (delta + 38)
}

fn puny_encode(label: &[u32]) -> Option<Vec<u8>> {
    let mut out = Vec::with_capacity(64);
    out.extend_from_slice(b"xn--");
    out.extend(label.iter().filter(|&&cp| cp < 128).map(|&cp| cp as u8));
    let basic = (out.len() - 4) as u32;
    if basic != 0 {
        out.push(b'-');
    }
    let mut handled = basic;
    let mut n = 128;
    let mut delta = 0u32;
    let mut bias = INITIAL_BIAS;
    while (handled as usize) < label.len() {
        let next = *label.iter().filter(|&&cp| cp >= n).min()?;
        delta = delta.checked_add((next - n).checked_mul(handled + 1)?)?;
        n = next;
        for &cp in label {
            if cp < n {
                delta = delta.checked_add(1)?;
            } else if cp == n {
                let mut q = delta;
                let mut k = BASE;
                loop {
                    if out.len() >= 63 {
                        return None;
                    }
                    let threshold = k.saturating_sub(bias).clamp(1, 26);
                    if q < threshold {
                        out.push(DIGITS[q as usize]);
                        break;
                    }
                    let digit = threshold + (q - threshold) % (BASE - threshold);
                    out.push(DIGITS[digit as usize]);
                    q = (q - threshold) / (BASE - threshold);
                    k += BASE;
                }
                bias = adapt(delta, handled + 1, handled == basic);
                delta = 0;
                handled += 1;
            }
        }
        delta = delta.checked_add(1)?;
        n += 1;
    }
    Some(out)
}

fn puny_decode(encoded: &[u8]) -> Option<Vec<u32>> {
    if !encoded.is_ascii() {
        return None;
    }
    let mut out = Vec::new();
    let mut input = encoded;
    if let Some(dash) = encoded.iter().rposition(|&b| b == b'-') {
        out.extend(encoded[..dash].iter().map(|&byte| u32::from(byte)));
        input = &encoded[dash + 1..];
    }
    let mut n = 128u32;
    let mut i = 0u32;
    let mut bias = INITIAL_BIAS;
    let mut digits = input.iter();
    while !digits.as_slice().is_empty() {
        let old = i;
        let mut weight = 1u32;
        let mut k = BASE;
        loop {
            let byte = digits.next()?.to_ascii_lowercase();
            let digit = DIGITS.iter().position(|&d| d == byte)? as u32;
            i = i.checked_add(digit.checked_mul(weight)?)?;
            let threshold = k.saturating_sub(bias).clamp(1, 26);
            if digit < threshold {
                break;
            }
            weight = weight.checked_mul(BASE - threshold)?;
            k += BASE;
        }
        let count = out.len() as u32 + 1;
        bias = adapt(i - old, count, old == 0);
        n = n.checked_add(i / count)?;
        char::from_u32(n)?;
        i %= count;
        out.insert(i as usize, n);
        i += 1;
    }
    Some(out)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn nameprep_std3_and_unicode_round_trips() {
        for (unicode, ascii) in [
            ("bücher。example.", "xn--bcher-kva.example."),
            ("bücher", "xn--bcher-kva"),
            ("日本語", "xn--wgv71a119e"),
            ("Straße.de", "strasse.de"),
            ("a\u{ad}b", "ab"),
            ("｡", "."),
        ] {
            assert_eq!(
                convert(unicode.as_bytes(), 0, true).unwrap(),
                ascii.as_bytes()
            );
        }
        assert_eq!(
            convert(b"XN--bcher-kva", 0, false).unwrap(),
            "bücher".as_bytes()
        );
        assert_eq!(convert(b"xn--invalid-", 0, false).unwrap(), b"xn--invalid-");
        assert!(convert("אaא".as_bytes(), 0, true).is_none());
        assert!(convert(b"-bad", 2, true).is_none());
        assert!(convert(b"a..b", 0, true).is_none());
        assert!(convert(&[b'a'; 64], 0, true).is_none());
    }
}
