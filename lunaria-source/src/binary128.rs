// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use core::{
    cmp::Ordering,
    ffi::{CStr, c_char},
};

#[repr(C)]
struct Binary128 {
    lo: u64,
    hi: u64,
}

#[cfg(windows)]
type WideChar = u16;
#[cfg(not(windows))]
type WideChar = i32;

const BIAS: i64 = 16383;
const FRACTION_BITS: i64 = 112;
const MIN_NORMAL: i64 = 1 - BIAS;
const MIN_SUBNORMAL: i64 = MIN_NORMAL - FRACTION_BITS;
const SIGN: u128 = 1 << 127;
const INFINITY: u128 = 0x7fff << FRACTION_BITS;
const FRACTION_MASK: u128 = (1 << FRACTION_BITS) - 1;

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_binary128_from_string(
    input: *const c_char,
    end: *mut *mut c_char,
) -> Binary128 {
    let (bits, offset) = if input.is_null() {
        (0, 0)
    } else {
        parse(unsafe { CStr::from_ptr(input) }.to_bytes())
    };
    if !end.is_null() {
        unsafe { *end = input.wrapping_add(offset).cast_mut() };
    }
    Binary128 {
        hi: (bits >> 64) as u64,
        lo: bits as u64,
    }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_binary128_from_wstring(
    input: *const WideChar,
    end: *mut *mut WideChar,
) -> Binary128 {
    let (bits, offset) = if input.is_null() {
        (0, 0)
    } else {
        let mut count = 0;
        // Only the ASCII prefix can be part of a number. Its length is also the wide offset.
        while matches!(unsafe { *input.add(count) } as u32, 1..=127) {
            count += 1;
        }
        let mut ascii = Vec::new();
        if ascii.try_reserve_exact(count).is_err() {
            (0, 0)
        } else {
            for i in 0..count {
                ascii.push(unsafe { *input.add(i) } as u8);
            }
            parse(&ascii)
        }
    };
    if !end.is_null() {
        unsafe { *end = input.wrapping_add(offset).cast_mut() };
    }
    Binary128 {
        hi: (bits >> 64) as u64,
        lo: bits as u64,
    }
}

fn parse(input: &[u8]) -> (u128, usize) {
    let mut offset = input.iter().take_while(|&&byte| ascii_space(byte)).count();
    let sign = if input.get(offset) == Some(&b'-') {
        SIGN
    } else {
        0
    };
    if matches!(input.get(offset), Some(b'-' | b'+')) {
        offset += 1;
    }

    let suffix = &input[offset..];
    if starts_ci(suffix, b"inf") {
        return (
            sign | INFINITY,
            offset + if starts_ci(suffix, b"infinity") { 8 } else { 3 },
        );
    }
    if starts_ci(suffix, b"nan") {
        offset += 3;
        if input.get(offset) == Some(&b'(') {
            let payload = input[offset + 1..]
                .iter()
                .take_while(|c| c.is_ascii_alphanumeric() || **c == b'_')
                .count();
            if input.get(offset + 1 + payload) == Some(&b')') {
                offset += payload + 2;
            }
        }
        return (sign | INFINITY | (1 << (FRACTION_BITS - 1)), offset);
    }

    let hex = starts_ci(suffix, b"0x");
    let radix = if hex {
        offset += 2;
        16
    } else {
        10
    };
    let mut numerator = Words::default();
    let mut allocation_ok = true;
    let mut any = false;
    let mut dot = false;
    let mut fractional_digits = 0;
    while let Some(&byte) = input.get(offset) {
        let digit = match byte {
            b'0'..=b'9' => byte - b'0',
            b'a'..=b'f' if hex => byte - b'a' + 10,
            b'A'..=b'F' if hex => byte - b'A' + 10,
            b'.' if !dot => {
                dot = true;
                offset += 1;
                continue;
            }
            _ => break,
        };
        any = true;
        fractional_digits += i64::from(dot);
        offset += 1;
        if allocation_ok {
            allocation_ok = numerator.multiply_add(radix, u32::from(digit)).is_some();
        }
    }
    if !any {
        return (0, 0);
    }

    let exponent = parse_exponent(input, &mut offset, if hex { b'p' } else { b'e' });
    if !allocation_ok || numerator.0.is_empty() {
        return (sign, offset);
    }

    let packed = if hex {
        from_ratio(numerator, Words::small(1), exponent - 4 * fractional_digits)
    } else {
        from_decimal(numerator, exponent - fractional_digits)
    };
    (sign | packed.unwrap_or(0), offset)
}

fn from_decimal(mut numerator: Words, exp: i64) -> Option<u128> {
    // 3.321 is a lower bound on log2(10). Clamp obvious infinities and zeros
    // before allocating the large power of five.
    let bits = numerator.bits();
    if exp >= 0 && (bits - 1) * 1000 + exp * 3321 > (BIAS + 1) * 1000 {
        return Some(INFINITY);
    }
    if exp < 0 && bits * 1000 + exp * 3321 < (MIN_SUBNORMAL - 1) * 1000 {
        return Some(0);
    }
    let mut denominator = Words::small(1)?;
    let scale = if exp >= 0 {
        &mut numerator
    } else {
        &mut denominator
    };
    for _ in 0..exp.unsigned_abs() {
        scale.multiply_add(5, 0)?;
    }
    from_ratio(numerator, Some(denominator), exp)
}

fn from_ratio(mut numerator: Words, denominator: Option<Words>, exp: i64) -> Option<u128> {
    let mut denominator = denominator?;
    let unscaled = numerator.bits() - denominator.bits();
    if unscaled + exp - 1 > BIAS {
        return Some(INFINITY);
    }
    if unscaled + exp < MIN_SUBNORMAL - 1 {
        return Some(0);
    }

    let below = if unscaled >= 0 {
        let mut threshold = denominator.copy()?;
        threshold.shift_left(unscaled)?;
        numerator.compare(&threshold) == Ordering::Less
    } else {
        let mut scaled = numerator.copy()?;
        scaled.shift_left(-unscaled)?;
        scaled.compare(&denominator) == Ordering::Less
    };
    let mut exponent = unscaled + exp - i64::from(below);
    if exponent > BIAS {
        return Some(INFINITY);
    }
    if exponent < MIN_SUBNORMAL - 1 {
        return Some(0);
    }

    let shift = exp + FRACTION_BITS - exponent.max(MIN_NORMAL);
    if shift >= 0 {
        numerator.shift_left(shift)?;
    } else {
        denominator.shift_left(-shift)?;
    }

    let mut quotient = 0u128;
    let difference = numerator.bits() - denominator.bits();
    if difference >= 0 {
        let mut divisor = denominator.copy()?;
        divisor.shift_left(difference)?;
        for bit in (0..=difference).rev() {
            if numerator.compare(&divisor) != Ordering::Less {
                numerator.subtract(&divisor);
                quotient |= 1u128 << bit;
            }
            divisor.shift_right_one();
        }
    }
    // Round at the destination precision, including halfway subnormals.
    numerator.shift_left(1)?;
    match numerator.compare(&denominator) {
        Ordering::Greater => quotient += 1,
        Ordering::Equal if quotient & 1 != 0 => quotient += 1,
        _ => (),
    }
    if exponent < MIN_NORMAL {
        return Some(quotient); // The carry bit is also the minimum normal exponent.
    }
    if quotient >> (FRACTION_BITS + 1) != 0 {
        quotient >>= 1;
        exponent += 1;
    }
    if exponent > BIAS {
        return Some(INFINITY);
    }
    Some(((exponent + BIAS) as u128) << FRACTION_BITS | (quotient & FRACTION_MASK))
}

fn starts_ci(input: &[u8], prefix: &[u8]) -> bool {
    input
        .get(..prefix.len())
        .is_some_and(|start| start.eq_ignore_ascii_case(prefix))
}

fn ascii_space(byte: u8) -> bool {
    matches!(byte, b' ' | b'\t'..=b'\r')
}

fn parse_exponent(input: &[u8], offset: &mut usize, marker: u8) -> i64 {
    if !input
        .get(*offset)
        .is_some_and(|b| b.eq_ignore_ascii_case(&marker))
    {
        return 0;
    }
    let mut i = *offset + 1;
    let negative = input.get(i) == Some(&b'-');
    if matches!(input.get(i), Some(b'-' | b'+')) {
        i += 1;
    }
    let digits = i;
    let mut exponent = 0;
    while let Some(b @ b'0'..=b'9') = input.get(i) {
        if exponent < 100000 {
            exponent = exponent * 10 + i64::from(b - b'0');
        }
        i += 1;
    }
    if i == digits {
        return 0;
    }
    *offset = i;
    if negative { -exponent } else { exponent }
}

// Fallible little-endian magnitude so the C ABI can return zero on allocation failure.
#[derive(Default)]
struct Words(Vec<u32>);

impl Words {
    fn small(word: u32) -> Option<Self> {
        let mut result = Self::default();
        result.push(word)?;
        Some(result)
    }

    fn push(&mut self, word: u32) -> Option<()> {
        self.0.try_reserve(1).ok()?;
        self.0.push(word);
        Some(())
    }

    fn copy(&self) -> Option<Self> {
        let mut result = Self::default();
        result.0.try_reserve_exact(self.0.len()).ok()?;
        result.0.extend_from_slice(&self.0);
        Some(result)
    }

    fn trim(&mut self) {
        while self.0.last() == Some(&0) {
            self.0.pop();
        }
    }

    fn bits(&self) -> i64 {
        self.0.last().map_or(0, |word| {
            self.0.len() as i64 * 32 - i64::from(word.leading_zeros())
        })
    }

    fn compare(&self, rhs: &Self) -> Ordering {
        self.0
            .len()
            .cmp(&rhs.0.len())
            .then_with(|| self.0.iter().rev().cmp(rhs.0.iter().rev()))
    }

    fn multiply_add(&mut self, multiplier: u32, value: u32) -> Option<()> {
        let mut carry = u64::from(value);
        for word in &mut self.0 {
            let wide = u64::from(*word) * u64::from(multiplier) + carry;
            *word = wide as u32;
            carry = wide >> 32;
        }
        if carry != 0 {
            self.push(carry as u32)?;
        }
        Some(())
    }

    fn shift_left(&mut self, count: i64) -> Option<()> {
        if self.0.is_empty() || count == 0 {
            return Some(());
        }
        let words = usize::try_from(count / 32).ok()?;
        let bits = count % 32;
        self.0.try_reserve(words).ok()?;
        let len = self.0.len();
        self.0.resize(len + words, 0);
        self.0.copy_within(..len, words);
        self.0[..words].fill(0);
        let mut carry = 0;
        for word in &mut self.0[words..] {
            let wide = (u64::from(*word) << bits) | carry;
            *word = wide as u32;
            carry = wide >> 32;
        }
        if carry != 0 {
            self.push(carry as u32)?;
        }
        Some(())
    }

    fn shift_right_one(&mut self) {
        let mut carry = 0;
        for word in self.0.iter_mut().rev() {
            let low = *word << 31;
            *word = (*word >> 1) | carry;
            carry = low;
        }
        self.trim();
    }

    fn subtract(&mut self, rhs: &Self) {
        let mut borrow = 0;
        for (i, word) in self.0.iter_mut().enumerate() {
            let rhs = u64::from(rhs.0.get(i).copied().unwrap_or(0)) + borrow;
            let lhs = u64::from(*word);
            *word = lhs.wrapping_sub(rhs) as u32;
            borrow = u64::from(lhs < rhs);
        }
        self.trim();
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn exact_binary128_boundaries() {
        for (source, expected) in [
            ("1.0", 0x3fff_u128 << 112),
            ("0.1", 0x3ffb999999999999999999999999999a),
            ("-0e99999", SIGN),
            ("0x1p-16382", 1 << 112),
            ("0x1p-16494", 1),
            ("0x1p-16495", 0),
            ("0x3p-16495", 2),
            ("0x1.ffffffffffffffffffffffffffffp16383", INFINITY - 1),
            ("0x1.ffffffffffffffffffffffffffff8p16383", INFINITY),
            ("0x1.00000000000000000000000000008p0", 0x3fff_u128 << 112),
            (
                "0x1.00000000000000000000000000018p0",
                (0x3fff_u128 << 112) | 2,
            ),
            ("1e4933", INFINITY),
            ("1e-5000", 0),
        ] {
            assert_eq!(
                parse(source.as_bytes()),
                (expected, source.len()),
                "{source}"
            );
        }
    }

    #[test]
    fn signed_specials_and_c_end_offsets() {
        assert_eq!(parse(b"\x0b -iNfInItY!"), (SIGN | INFINITY, 11));
        assert_eq!(parse(b"+nan(_12)!"), (INFINITY | (1 << 111), 9));
        assert_eq!(parse(b"nan(unclosed"), (INFINITY | (1 << 111), 3));
        assert_eq!(parse(b" -xyz"), (0, 0));
        let input = c"  1.25e+tail";
        let mut end = core::ptr::null_mut();
        let value = unsafe { luna_binary128_from_string(input.as_ptr(), &mut end) };
        assert_eq!(value.hi, 0x3fff400000000000);
        assert_eq!(value.lo, 0);
        assert_eq!(unsafe { end.offset_from(input.as_ptr()) }, 6);
        let wide = [
            b'2' as WideChar,
            b'.' as WideChar,
            b'5' as WideChar,
            0xe9,
            0,
        ];
        let mut end = core::ptr::null_mut();
        let value = unsafe { luna_binary128_from_wstring(wide.as_ptr(), &mut end) };
        assert_eq!(value.hi, 0x4000400000000000);
        assert_eq!(unsafe { end.offset_from(wide.as_ptr()) }, 3);
    }
}
