// SPDX-License-Identifier: MIT
// Based on the Sea of Stars algorithm by Rich Felker (April 2012),
// from musl 1.2.5 src/regex/fnmatch.c. See src/lib/musl/COPYRIGHT.

use core::ffi::{CStr, c_char, c_int};

const PATHNAME: c_int = 1;
const NO_ESCAPE: c_int = 2;
const PERIOD: c_int = 4;
const LEADING_DIR: c_int = 8;
const CASEFOLD: c_int = 16;
const NO_MATCH: c_int = 1;
const INVALID_SCALAR: i32 = -1;
const SLASH: i32 = b'/' as i32;

struct Unicode {
    fold: extern "C" fn(i32) -> i32,
    has_class: extern "C" fn(i32, c_int) -> bool,
}

#[derive(Clone, Copy)]
enum Token<'a> {
    Literal(i32),
    Bracket(&'a [u8]),
    Question,
    Star,
    Invalid,
    End,
}

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_fnmatch_with_unicode(
    pattern: *const c_char,
    text: *const c_char,
    flags: c_int,
    fold: extern "C" fn(i32) -> i32,
    has_class: extern "C" fn(i32, c_int) -> bool,
) -> c_int {
    if pattern.is_null() || text.is_null() {
        return NO_MATCH;
    }
    let pattern = unsafe { CStr::from_ptr(pattern) }.to_bytes();
    let text = unsafe { CStr::from_ptr(text) }.to_bytes();
    c_int::from(!matches_pattern(
        pattern,
        text,
        flags,
        &Unicode { fold, has_class },
    ))
}

fn matches_pattern(mut pattern: &[u8], mut text: &[u8], flags: c_int, unicode: &Unicode) -> bool {
    if flags & PATHNAME != 0 {
        loop {
            let mut boundary = 0;
            let delimiter = loop {
                let (item, width) = token(&pattern[boundary..], flags);
                match item {
                    Token::End | Token::Literal(SLASH) => break width,
                    Token::Invalid => return false,
                    _ => boundary += width,
                }
            };
            let slash = text.iter().position(|&byte| byte == b'/');
            if slash.is_none() && delimiter != 0
                || slash.is_some() && delimiter == 0 && flags & LEADING_DIR == 0
            {
                return false;
            }
            let end = slash.unwrap_or(text.len());
            if !matches_component(&pattern[..boundary], &text[..end], flags, unicode) {
                return false;
            }
            if delimiter == 0 {
                return true;
            }
            pattern = &pattern[boundary + delimiter..];
            text = &text[end + 1..];
        }
    }
    if flags & LEADING_DIR != 0 {
        for (i, &byte) in text.iter().enumerate() {
            if byte == b'/' && matches_component(pattern, &text[..i], flags, unicode) {
                return true;
            }
        }
    }
    matches_component(pattern, text, flags, unicode)
}

fn matches_component(pattern: &[u8], text: &[u8], flags: c_int, unicode: &Unicode) -> bool {
    if flags & PERIOD != 0 && text.starts_with(b".") && !pattern.starts_with(b".") {
        return false;
    }
    let Some((mut pattern, mut text)) = match_until_star(pattern, text, flags, unicode, false)
    else {
        return false;
    };
    if pattern.is_empty() {
        return true;
    }

    // Match the trailing component first so each interior component can
    // commit its earliest match without crossing into the trailing text.
    let mut tail_pattern = 0;
    let mut tail_chars = 0;
    let mut offset = 0;
    while offset < pattern.len() {
        let (item, width) = token(&pattern[offset..], flags);
        offset += width;
        match item {
            Token::Invalid => return false,
            Token::Star => {
                tail_pattern = offset;
                tail_chars = 0;
            }
            _ => tail_chars += 1,
        }
    }
    let mut tail_text = text.len();
    for _ in 0..tail_chars {
        if tail_text == 0 {
            return false;
        }
        tail_text -= 1;
        while tail_text > 0 && matches!(text[tail_text], 0x80..=0xbf) {
            tail_text -= 1;
        }
    }
    if match_until_star(
        &pattern[tail_pattern..],
        &text[tail_text..],
        flags,
        unicode,
        false,
    )
    .is_none()
    {
        return false;
    }
    pattern = &pattern[..tail_pattern];
    text = &text[..tail_text];

    while !pattern.is_empty() {
        if let Some((remaining_pattern, remaining_text)) =
            match_until_star(pattern, text, flags, unicode, true)
        {
            pattern = remaining_pattern;
            text = remaining_text;
        } else {
            let Some((scalar, width)) = decode(text) else {
                return false;
            };
            text = &text[width..];
            if scalar == INVALID_SCALAR {
                while matches!(decode(text), Some((INVALID_SCALAR, _))) {
                    text = &text[1..];
                }
            }
        }
    }
    true
}

fn match_until_star<'a, 'b>(
    mut pattern: &'a [u8],
    mut text: &'b [u8],
    flags: c_int,
    unicode: &Unicode,
    interior: bool,
) -> Option<(&'a [u8], &'b [u8])> {
    loop {
        let (item, width) = token(pattern, flags);
        pattern = &pattern[width..];
        match item {
            Token::Invalid => return None,
            Token::Star => return Some((pattern, text)),
            Token::End => {
                return match decode(text) {
                    None | Some((INVALID_SCALAR, _)) => Some((pattern, text)),
                    _ => None,
                };
            }
            _ => (),
        }
        let (scalar, width) = decode(text)?;
        if scalar == INVALID_SCALAR && !interior {
            return None;
        }
        let folded = if flags & CASEFOLD == 0 {
            scalar
        } else {
            (unicode.fold)(scalar)
        };
        let matched = match item {
            Token::Question => true,
            Token::Literal(literal) => literal == scalar || literal == folded,
            Token::Bracket(contents) => match_bracket(contents, scalar, folded, unicode),
            _ => false,
        };
        if !matched {
            return None;
        }
        text = &text[width..];
    }
}

fn token(pattern: &[u8], flags: c_int) -> (Token<'_>, usize) {
    let Some(&first) = pattern.first() else {
        return (Token::End, 0);
    };
    match first {
        b'*' => return (Token::Star, 1),
        b'?' => return (Token::Question, 1),
        b'[' => {
            let mut i = 1 + usize::from(matches!(pattern.get(1), Some(b'^' | b'!')));
            i += usize::from(pattern.get(i) == Some(&b']'));
            while let Some(&byte) = pattern.get(i) {
                if byte == b']' {
                    return (Token::Bracket(&pattern[1..i]), i + 1);
                }
                match bracket_expression(&pattern[i..]) {
                    Some((_, _, width)) => i += width,
                    None if nested_bracket(&pattern[i..]) => break,
                    None => i += 1,
                }
            }
        }
        _ => (),
    }
    let escape = usize::from(first == b'\\' && pattern.len() > 1 && flags & NO_ESCAPE == 0);
    match decode(&pattern[escape..]) {
        Some((scalar, width)) if scalar != INVALID_SCALAR => {
            (Token::Literal(scalar), escape + width)
        }
        _ => (Token::Invalid, 1),
    }
}

fn match_bracket(contents: &[u8], scalar: i32, folded: i32, unicode: &Unicode) -> bool {
    let inverted = matches!(contents.first(), Some(b'^' | b'!'));
    let mut index = usize::from(inverted);
    let mut previous = if inverted {
        i32::from(contents[0])
    } else {
        i32::from(b'[')
    };
    if let Some(&byte @ (b']' | b'-')) = contents.get(index) {
        if scalar == i32::from(byte) {
            return !inverted;
        }
        previous = i32::from(byte);
        index += 1;
    }
    let mut remaining = &contents[index..];
    while let Some(&first) = remaining.first() {
        if first == b'-' && remaining.len() > 1 && remaining[1] != b']' {
            let Some((end, width)) = decode(&remaining[1..]) else {
                return false;
            };
            if end == INVALID_SCALAR {
                return false;
            }
            let range = previous..=end;
            if range.contains(&scalar) || range.contains(&folded) {
                return !inverted;
            }
            // Preserve musl's scan position at the final byte of the range endpoint.
            remaining = &remaining[width..];
        } else if let Some((kind, name, width)) = bracket_expression(remaining) {
            if kind == b':'
                && let Some(class) = class_id(name)
                && ((unicode.has_class)(scalar, class) || (unicode.has_class)(folded, class))
            {
                return !inverted;
            }
            remaining = &remaining[width..];
        } else {
            let (literal, width) = decode(remaining).unwrap();
            if literal == INVALID_SCALAR {
                return false;
            }
            if literal == scalar || literal == folded {
                return !inverted;
            }
            previous = literal;
            remaining = &remaining[width..];
        }
    }
    inverted
}

fn nested_bracket(text: &[u8]) -> bool {
    matches!(text, [b'[', b':' | b'.' | b'=', ..])
}

fn bracket_expression(text: &[u8]) -> Option<(u8, &[u8], usize)> {
    if !nested_bracket(text) {
        return None;
    }
    let delimiter = text[1];
    let end = text[2..]
        .windows(2)
        .position(|pair| pair == [delimiter, b']'])?
        + 2;
    Some((delimiter, &text[2..end], end + 2))
}

fn decode(text: &[u8]) -> Option<(i32, usize)> {
    let &first = text.first()?;
    let width = match first {
        0..=0x7f => return Some((i32::from(first), 1)),
        0xc2..=0xdf => 2,
        0xe0..=0xef => 3,
        0xf0..=0xf4 => 4,
        _ => return Some((INVALID_SCALAR, 1)),
    };
    let scalar = text
        .get(..width)
        .and_then(|bytes| core::str::from_utf8(bytes).ok())
        .and_then(|valid| valid.chars().next());
    Some(scalar.map_or((INVALID_SCALAR, 1), |value| (value as i32, width)))
}

fn class_id(name: &[u8]) -> Option<c_int> {
    // Keep IDs in the order used by the Unicode adapter in luna_unicode.c.
    Some(match name {
        b"alnum" => 0,
        b"alpha" => 1,
        b"blank" => 2,
        b"cntrl" => 3,
        b"digit" => 4,
        b"graph" => 5,
        b"lower" => 6,
        b"print" => 7,
        b"punct" => 8,
        b"space" => 9,
        b"upper" => 10,
        b"xdigit" => 11,
        _ => return None,
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn matches_glob_components_and_path_flags() {
        extern "C" fn fold(codepoint: i32) -> i32 {
            match codepoint as u32 {
                0xe9 => 0xc9,
                _ => codepoint,
            }
        }
        extern "C" fn has_class(codepoint: i32, class: c_int) -> bool {
            class == 4 && (i32::from(b'0')..=i32::from(b'9')).contains(&codepoint)
        }
        let unicode = Unicode { fold, has_class };
        for (pattern, text, flags, expected) in [
            ("a*ab*bc", "aababbc", 0, true),
            ("a*ab*bc", "aabbc/", 0, false),
            ("a*ab*bc", "aabc", 0, false),
            ("a/*", "a/b/c", PATHNAME, false),
            ("a/*", "a/b/c", PATHNAME | LEADING_DIR, true),
            ("a*", "abcd/ef", LEADING_DIR, true),
            ("*/*", "a/.secret", PATHNAME | PERIOD, false),
            ("a/*", "a/.secret", PATHNAME, true),
            ("a\\/b", "a/b", PATHNAME, true),
            ("a\\/b", "a/b", PATHNAME | NO_ESCAPE, false),
            ("\\*", "*", 0, true),
            ("\\*", "*", NO_ESCAPE, false),
            ("[![:digit:]]", "9", 0, false),
            ("[[:digit:]]", "9", 0, true),
            ("[a-z]", "q", 0, true),
            ("[z-a]", "a", 0, true),
            ("[[]", "[", 0, true),
            ("[xyz", "[xyz", 0, true),
            ("*É?", "pré猫", CASEFOLD, true),
            ("*É?", "pré猫", 0, false),
        ] {
            assert_eq!(
                matches_pattern(pattern.as_bytes(), text.as_bytes(), flags, &unicode),
                expected,
                "{pattern:?} {text:?} {flags}"
            );
        }
        assert!(!matches_pattern(b"\xff/a", b"x/a", PATHNAME, &unicode));
    }
}
