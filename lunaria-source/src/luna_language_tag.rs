// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use core::{
    ffi::{CStr, c_char, c_void},
    ptr,
};

// Longest legacy prefixes come first. These replacements match Android ICU.
const LEGACY: &[(&[u8], &[u8])] = &[
    (b"zh-min-nan", b"nan"),
    (b"art-lojban", b"jbo"),
    (b"cel-gaulish", b"xtg"),
    (b"en-gb-oed", b"en-GB-x-oed"),
    (b"i-ami", b"ami"),
    (b"i-bnn", b"bnn"),
    (b"i-default", b"en-x-i-default"),
    (b"i-enochian", b"und-x-i-enochian"),
    (b"i-hak", b"hak"),
    (b"i-klingon", b"tlh"),
    (b"i-lux", b"lb"),
    (b"i-mingo", b"see-x-i-mingo"),
    (b"i-navajo", b"nv"),
    (b"i-pwn", b"pwn"),
    (b"i-tao", b"tao"),
    (b"i-tay", b"tay"),
    (b"i-tsu", b"tsu"),
    (b"no-bok", b"nb"),
    (b"no-nyn", b"nn"),
    (b"sgn-be-fr", b"sfb"),
    (b"sgn-be-nl", b"vgt"),
    (b"sgn-ch-de", b"sgg"),
    (b"zh-guoyu", b"cmn"),
    (b"zh-hakka", b"hak"),
    (b"zh-min", b"nan-x-zh-min"),
    (b"zh-xiang", b"hsn"),
];

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum TagError {
    Invalid(usize),
    NoMemory,
}

enum Casing {
    Lower,
    Title,
    Upper,
}

struct Subtags<'a> {
    input: &'a [u8],
    start: usize,
    end: usize,
}

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_uc_language_tag(tag: *const c_char, error: *mut usize) -> *mut c_char {
    if tag.is_null() || error.is_null() {
        return ptr::null_mut();
    }
    unsafe { error.write(usize::MAX) };
    let bytes = unsafe { CStr::from_ptr(tag) }.to_bytes();
    match canonicalize(bytes) {
        Ok(value) => {
            // The JNI caller owns the result and releases it with free().
            let out = unsafe { malloc(value.len() + 1).cast::<u8>() };
            if !out.is_null() {
                unsafe {
                    ptr::copy_nonoverlapping(value.as_ptr(), out, value.len());
                    out.add(value.len()).write(0);
                }
            }
            out.cast()
        }
        Err(TagError::Invalid(offset)) => {
            unsafe { error.write(offset) };
            ptr::null_mut()
        }
        Err(TagError::NoMemory) => ptr::null_mut(),
    }
}

fn canonicalize(input: &[u8]) -> Result<Vec<u8>, TagError> {
    let expanded = expand_legacy(input)?;
    let bytes = expanded.as_deref().unwrap_or(input);
    let mut result = Vec::new();
    result
        .try_reserve_exact(bytes.len().max(3))
        .map_err(|_| TagError::NoMemory)?;
    if bytes.is_empty() {
        result.extend_from_slice(b"und");
        return Ok(result);
    }
    let mut subtags = Subtags::new(bytes);
    let invalid = |start| TagError::Invalid(if expanded.is_some() { 0 } else { start });
    let mut extensions = [None; 36];

    let mut language = subtags.current();
    if (2..=8).contains(&language.len()) && language.iter().all(u8::is_ascii_alphabetic) {
        subtags.advance();
        if language.len() <= 3 {
            for index in 0..3 {
                let subtag = subtags.current();
                if subtag.len() != 3 || !subtag.iter().all(u8::is_ascii_alphabetic) {
                    break;
                }
                if index == 0 {
                    language = subtag;
                }
                subtags.advance();
            }
        }
        let language = [(&b"iw"[..], &b"he"[..]), (b"in", b"id"), (b"ji", b"yi")]
            .into_iter()
            .find_map(|(old, new)| language.eq_ignore_ascii_case(old).then_some(new))
            .unwrap_or(language);
        write_subtag(&mut result, language, Casing::Lower);

        let script = subtags.current();
        if script.len() == 4 && script.iter().all(u8::is_ascii_alphabetic) {
            write_subtag(&mut result, script, Casing::Title);
            subtags.advance();
        }
        let region = subtags.current();
        if (region.len() == 2 && region.iter().all(u8::is_ascii_alphabetic))
            || (region.len() == 3 && region.iter().all(u8::is_ascii_digit))
        {
            write_subtag(&mut result, region, Casing::Upper);
            subtags.advance();
        }
        let variants_start = result.len();
        while is_variant(subtags.current()) {
            let variant = subtags.current();
            if !result[variants_start..]
                .split(|&byte| byte == b'-')
                .any(|existing| existing.eq_ignore_ascii_case(variant))
            {
                write_subtag(&mut result, variant, Casing::Lower);
            }
            subtags.advance();
        }
        while let [key] = subtags.current() {
            let order = match key.to_ascii_lowercase() {
                b'0'..=b'9' => (key - b'0') as usize,
                key @ (b'a'..=b'w' | b'y'..=b'z') => (key - b'a') as usize + 10,
                _ => break,
            };
            let start = subtags.start;
            let extension = subtags.extension(2).ok_or_else(|| invalid(start))?;
            extensions[order].get_or_insert(extension);
        }
    }
    let private = if subtags.current().eq_ignore_ascii_case(b"x") {
        let start = subtags.start;
        Some(subtags.extension(1).ok_or_else(|| invalid(start))?)
    } else {
        None
    };
    if subtags.start != bytes.len() || bytes.ends_with(b"-") {
        return Err(invalid(subtags.start));
    }
    for extension in extensions.into_iter().flatten() {
        write_subtag(&mut result, extension, Casing::Lower);
    }
    if let Some(private) = private {
        if result == b"und" {
            result.clear();
        }
        write_subtag(&mut result, private, Casing::Lower);
    }
    Ok(result)
}

fn expand_legacy(input: &[u8]) -> Result<Option<Vec<u8>>, TagError> {
    for &(prefix, preferred) in LEGACY {
        let len = prefix.len();
        if input
            .get(..len)
            .is_some_and(|start| start.eq_ignore_ascii_case(prefix))
            && matches!(input.get(len), None | Some(b'-'))
        {
            let suffix = &input[len..];
            let mut expanded = Vec::new();
            expanded
                .try_reserve_exact(preferred.len() + suffix.len())
                .map_err(|_| TagError::NoMemory)?;
            expanded.extend_from_slice(preferred);
            expanded.extend_from_slice(suffix);
            return Ok(Some(expanded));
        }
    }
    Ok(None)
}

fn is_variant(subtag: &[u8]) -> bool {
    ((5..=8).contains(&subtag.len()) || (subtag.len() == 4 && subtag[0].is_ascii_digit()))
        && subtag.iter().all(u8::is_ascii_alphanumeric)
}

fn write_subtag(out: &mut Vec<u8>, subtag: &[u8], casing: Casing) {
    if !out.is_empty() {
        out.push(b'-');
    }
    out.extend(subtag.iter().enumerate().map(|(i, byte)| {
        if matches!(casing, Casing::Upper) || (i == 0 && matches!(casing, Casing::Title)) {
            byte.to_ascii_uppercase()
        } else {
            byte.to_ascii_lowercase()
        }
    }));
}

impl<'a> Subtags<'a> {
    fn new(input: &'a [u8]) -> Self {
        let end = input
            .iter()
            .position(|&byte| byte == b'-')
            .unwrap_or(input.len());
        Self {
            input,
            start: 0,
            end,
        }
    }

    fn current(&self) -> &'a [u8] {
        &self.input[self.start..self.end]
    }

    fn advance(&mut self) {
        self.start = (self.end + 1).min(self.input.len());
        self.end = self.input[self.start..]
            .iter()
            .position(|&byte| byte == b'-')
            .map_or(self.input.len(), |len| self.start + len);
    }

    fn extension(&mut self, minimum: usize) -> Option<&'a [u8]> {
        let start = self.start;
        self.advance();
        let mut end = start;
        while (minimum..=8).contains(&self.current().len())
            && self.current().iter().all(u8::is_ascii_alphanumeric)
        {
            end = self.end;
            self.advance();
        }
        (end != start).then_some(&self.input[start..end])
    }
}

unsafe extern "C" {
    fn malloc(size: usize) -> *mut c_void;
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn keeps_android_legacy_tags_variants_and_sorted_extensions() {
        for (input, expected) in [
            ("", "und"),
            ("zh-min-nan", "nan"),
            ("en-gb-oed", "en-GB-x-oed"),
            (
                "iw-latn-il-POSIX-posix-b-foo-a-BAR-b-BAZ",
                "he-Latn-IL-posix-a-bar-b-foo",
            ),
            ("zh-CMN-latn-419", "cmn-Latn-419"),
            ("UND-X-ABC", "x-abc"),
            ("en-9-AA-0-BB", "en-0-bb-9-aa"),
        ] {
            assert_eq!(
                canonicalize(input.as_bytes()).unwrap(),
                expected.as_bytes(),
                "{input}"
            );
        }
        for (input, offset) in [
            ("en-", 3),
            ("en-a-x", 3),
            ("x", 0),
            ("en-😀", 3),
            ("i-default-@", 0),
        ] {
            assert_eq!(
                canonicalize(input.as_bytes()),
                Err(TagError::Invalid(offset)),
                "{input}"
            );
        }
    }
}
