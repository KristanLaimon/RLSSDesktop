use core::ffi::{CStr, c_char};

#[repr(C)]
#[derive(Default)]
pub struct Aspect {
    width: i32,
    height: i32,
}

#[repr(C)]
pub struct Fit {
    x: i32,
    y: i32,
    width: i32,
    height: i32,
}

/// # Safety
/// The caller supplies a null pointer or a readable NUL-terminated environment value.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn luna_parse_window_aspect(value: *const c_char) -> Aspect {
    if value.is_null() {
        return Aspect::default();
    }
    let bytes = unsafe { CStr::from_ptr(value) }.to_bytes();
    let mut parts = bytes.split(|&c| c == b':');
    match (
        parts.next().and_then(dimension),
        parts.next().and_then(dimension),
        parts.next(),
    ) {
        (Some(width), Some(height), None) => Aspect { width, height },
        _ => Aspect::default(),
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn luna_fit_window(
    width: i32,
    height: i32,
    aspect_width: i32,
    aspect_height: i32,
) -> Fit {
    let mut fit = Fit {
        x: 0,
        y: 0,
        width,
        height,
    };
    if width <= 0 || height <= 0 || aspect_width <= 0 || aspect_height <= 0 {
        return fit;
    }
    let scaled_width = i64::from(width) * i64::from(aspect_height);
    let scaled_height = i64::from(height) * i64::from(aspect_width);
    if scaled_width > scaled_height {
        fit.width = (scaled_height / i64::from(aspect_height)) as i32;
        fit.x = (width - fit.width) / 2;
    } else {
        fit.height = (scaled_width / i64::from(aspect_width)) as i32;
        fit.y = (height - fit.height) / 2;
    }
    fit
}

// Match the old %2d field width, including a leading sign.
fn dimension(bytes: &[u8]) -> Option<i32> {
    let bytes = bytes.trim_ascii_start();
    if bytes.len() > 2 {
        return None;
    }
    let digits = bytes.strip_prefix(b"+").unwrap_or(bytes);
    let mut value = 0;
    for &digit in digits {
        if !digit.is_ascii_digit() {
            return None;
        }
        value = value * 10 + i32::from(digit - b'0');
    }
    (value > 0).then_some(value)
}
