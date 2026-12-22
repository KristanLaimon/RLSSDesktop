// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use super::{Properties, character, properties};
use core::{ffi::c_char, ptr, slice};

const LINE: u8 = 1;
const GRAPHEME: u8 = 2;
const MANDATORY: u8 = 4;
const PICTOGRAPHIC: u8 = 1;
const EAST_ASIAN: u8 = 2;

// UAX #14 Line_Break and UAX #29 Grapheme_Cluster_Break property names.
#[rustfmt::skip]
#[derive(Clone, Copy, PartialEq, Eq)]
pub(super) enum Line {
    Xx, Ai, Al, B2, Ba, Bb, Bk, Cb, Cj, Cl, Cm, Cp, Cr, Eb, Em, Ex, Gl,
    H2, H3, Hl, Hy, Id, In, Is, Jl, Jt, Jv, Lf, Nl, Ns, Nu, Op, Po, Pr,
    Qu, Ri, Sa, Sg, Sp, Sy, Wj, Zw, Zwj,
}

impl Line {
    fn hard(self) -> bool {
        matches!(self, Self::Bk | Self::Cr | Self::Lf | Self::Nl)
    }

    fn alpha(self) -> bool {
        matches!(self, Self::Al | Self::Hl)
    }

    fn hangul(self) -> bool {
        matches!(self, Self::Jl | Self::Jv | Self::Jt | Self::H2 | Self::H3)
    }
}

#[rustfmt::skip]
#[derive(Clone, Copy, PartialEq, Eq)]
pub(super) enum Grapheme {
    Other, Cr, Lf, Control, Extend, Zwj, RegionalIndicator, Prepend, SpacingMark, L, V, T, Lv, Lvt,
}

#[unsafe(no_mangle)]
extern "C" fn luna_uc_grapheme_break(cp: i32) -> *const c_char {
    use Grapheme::*;
    match character(cp).map_or(Other, |p| p.grapheme) {
        Other => c"Other",
        Cr => c"CR",
        Lf => c"LF",
        Control => c"Control",
        Extend => c"Extend",
        Zwj => c"ZWJ",
        RegionalIndicator => c"Regional_Indicator",
        Prepend => c"Prepend",
        SpacingMark => c"SpacingMark",
        L => c"L",
        V => c"V",
        T => c"T",
        Lv => c"LV",
        Lvt => c"LVT",
    }
    .as_ptr()
}

#[derive(Clone, Copy)]
struct Boundary {
    props: &'static Properties,
    pos: usize,
    base: usize,
    nonspace: Line,
    line: Line,
    regional_odd: bool,
    numeric: bool,
}

impl Boundary {
    fn new(cp: u32, pos: usize, context: &[Self]) -> Self {
        use Line::*;
        let props = properties(cp);
        let previous = context.last();
        let mut base = context.len();
        let mut line = match props.line {
            Ai | Sg | Xx => Al,
            Cj => Ns,
            Sa if matches!(props.category, 6 | 8) => Cm,
            Sa => Al,
            class => class,
        };
        if matches!(line, Cm | Zwj) {
            if let Some(prev) = previous
                && !prev.line.hard()
                && !matches!(prev.line, Sp | Zw)
            {
                base = prev.base;
                line = prev.line;
            } else {
                line = Al;
            }
        }
        let nonspace = if line == Sp {
            previous.map_or(Sp, |p| p.nonspace)
        } else {
            line
        };
        let regional_odd =
            line == Ri && (previous.is_some_and(|p| p.regional_odd) ^ (base == context.len()));
        let numeric =
            line == Nu || (matches!(line, Sy | Is) && previous.is_some_and(|p| p.numeric));
        Self {
            props,
            pos,
            base,
            nonspace,
            line,
            regional_odd,
            numeric,
        }
    }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_uc_breaks_utf16(
    text: *const u16,
    length: usize,
    result: *mut u8,
) -> bool {
    if result.is_null()
        || length > i32::MAX as usize
        || length > isize::MAX as usize / size_of::<u16>()
    {
        return false;
    }
    let input = if length == 0 {
        &[]
    } else if text.is_null() {
        return false;
    } else {
        unsafe { slice::from_raw_parts(text, length) }
    };
    let mut points = Vec::new();
    if points.try_reserve_exact(length).is_err() {
        return false;
    }
    let mut start = 0;
    for decoded in char::decode_utf16(input.iter().copied()) {
        let cp = decoded.map_or_else(|e| u32::from(e.unpaired_surrogate()), u32::from);
        points.push(Boundary::new(cp, start, &points));
        start += if cp > 0xffff { 2 } else { 1 };
    }
    unsafe { ptr::write_bytes(result, 0, length + 1) };
    let breaks = unsafe { slice::from_raw_parts_mut(result, length + 1) };
    breaks[0] = GRAPHEME;
    let mut pictographic = false;
    let mut joined = false;
    let mut regional_odd = false;
    for (i, current) in points.iter().enumerate() {
        if i > 0 {
            let mut flags = line_break(&points, i);
            if grapheme_break(
                points[i - 1].props.grapheme,
                current.props,
                joined,
                regional_odd,
            ) {
                flags |= GRAPHEME;
            }
            breaks[current.pos] = flags;
        }
        // GB11 joins an extended pictograph, zero or more extends, ZWJ and another pictograph.
        joined = pictographic && current.props.grapheme == Grapheme::Zwj;
        pictographic = current.props.break_flags & PICTOGRAPHIC != 0
            || (pictographic && current.props.grapheme == Grapheme::Extend);
        regional_odd = current.props.grapheme == Grapheme::RegionalIndicator && !regional_odd;
    }
    breaks[length] = GRAPHEME | LINE | MANDATORY;
    true
}

fn grapheme_break(left: Grapheme, right: &Properties, joined: bool, regional_odd: bool) -> bool {
    use Grapheme::*;
    match (left, right.grapheme) {
        (Cr, Lf) => false,
        (Cr | Lf | Control, _) | (_, Cr | Lf | Control) => true,
        (L, L | V | Lv | Lvt) | (Lv | V, V | T) | (Lvt | T, T) => false,
        (_, Extend | Zwj | SpacingMark) | (Prepend, _) => false,
        (RegionalIndicator, RegionalIndicator) if regional_odd => false,
        _ => !joined || right.break_flags & PICTOGRAPHIC == 0,
    }
}

fn line_break(points: &[Boundary], i: usize) -> u8 {
    use Line::*;
    let before = &points[i - 1];
    let after = &points[i];
    let (left, right) = (before.line, after.line);
    if before.props.line == Cr && after.props.line == Lf {
        return 0;
    }
    if before.props.line.hard() {
        return LINE | MANDATORY;
    }
    if after.props.line.hard() || matches!(right, Sp | Zw) {
        return 0;
    }
    if before.nonspace == Zw {
        return LINE;
    }
    if before.props.line == Zwj || after.base != i {
        return 0;
    }
    if matches!(left, Wj | Gl)
        || right == Wj
        || (right == Gl && !matches!(left, Sp | Ba | Hy))
        || right == Ex
        || (left != Nu && matches!(right, Cl | Cp | Is | Sy))
    {
        return 0;
    }
    if matches!(
        (before.nonspace, right),
        (Op, _) | (Qu, Op) | (Cl | Cp, Ns) | (B2, B2)
    ) {
        return 0;
    }
    if left == Sp {
        return LINE;
    }
    if left == Qu || right == Qu {
        return 0;
    }
    if left == Cb || right == Cb {
        return LINE;
    }
    if matches!(right, Ba | Hy | Ns | In)
        || left == Bb
        || (matches!(left, Hy | Ba) && before.base > 0 && points[before.base - 1].line == Hl)
        || (left == Sy && right == Hl)
    {
        return 0;
    }
    if (left.alpha() && matches!(right, Nu | Pr | Po))
        || (right.alpha() && matches!(left, Nu | Pr | Po))
        || matches!((left, right), (Pr, Id | Eb | Em) | (Id | Eb | Em, Po))
    {
        return 0;
    }
    // UAX #14 §8.2 example 7 uses contextual numeric expressions.
    if matches!(left, Pr | Po)
        && matches!(right, Op | Hy)
        && points[i + 1..]
            .iter()
            .find(|next| next.base != i)
            .is_some_and(|next| next.line == Nu)
    {
        return 0;
    }
    if (matches!(left, Pr | Po | Op | Hy) && right == Nu)
        || (before.numeric && matches!(right, Nu | Sy | Is | Cl | Cp | Po | Pr))
        || (matches!(left, Cl | Cp)
            && before.base > 0
            && points[before.base - 1].numeric
            && matches!(right, Po | Pr))
    {
        return 0;
    }
    if matches!(
        (left, right),
        (Jl, Jl | Jv | H2 | H3) | (Jv | H2, Jv | Jt) | (Jt | H3, Jt)
    ) || (left.hangul() && right == Po)
        || (left == Pr && right.hangul())
    {
        return 0;
    }
    let base = points[before.base].props;
    if ((left.alpha() || left == Is) && right.alpha())
        || ((left.alpha() || left == Nu)
            && right == Op
            && after.props.break_flags & EAST_ASIAN == 0)
        || (left == Cp && base.break_flags & EAST_ASIAN == 0 && (right.alpha() || right == Nu))
        || (left == Ri && right == Ri && before.regional_odd)
        || (right == Em
            && (left == Eb || (base.break_flags & PICTOGRAPHIC != 0 && base.category == 0)))
    {
        return 0;
    }
    LINE
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn utf16_boundary_offsets_preserve_clusters_and_mandatory_breaks() {
        for (text, expected) in [
            ("", &[7][..]),
            ("a\r\nb", &[2, 2, 0, 7, 7]),
            ("a\u{301}", &[2, 0, 7]),
            ("👩‍🚀", &[2, 0, 0, 0, 0, 7]),
            ("🇲🇽🇦🇷", &[2, 0, 0, 0, 3, 0, 0, 0, 7]),
        ] {
            let input: Vec<_> = text.encode_utf16().collect();
            let mut breaks = vec![0; input.len() + 1];
            assert!(unsafe {
                luna_uc_breaks_utf16(input.as_ptr(), input.len(), breaks.as_mut_ptr())
            });
            assert_eq!(breaks, expected, "{text:?}");
        }
    }
}
