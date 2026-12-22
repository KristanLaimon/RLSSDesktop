use core::ffi::{CStr, c_char};

pub(crate) fn valid_scheme(scheme: &[u8]) -> bool {
    scheme.len() == 36
        && scheme.starts_with(b"eos.")
        && scheme[4..]
            .iter()
            .all(|c| c.is_ascii_lowercase() || c.is_ascii_digit())
}

fn safe_url(url: &[u8]) -> bool {
    !url.iter()
        .any(|c| matches!(*c, 0..=0x20 | 0x7f | b'"' | b'\\'))
}

pub fn valid_return(uri: &[u8]) -> bool {
    (38..8192).contains(&uri.len())
        && valid_scheme(&uri[..36])
        && uri[36] == b':'
        && safe_url(&uri[37..])
}

fn allowed(package: &[u8], url: &[u8]) -> bool {
    // Include the slash so ports, userinfo and suffixes cannot change the destination.
    const ORIGINS: &[&[u8]] = &[
        b"https://www.epicgames.com/",
        b"https://epicgames.com/",
        b"https://accounts.epicgames.com/",
    ];
    package == b"com.Psyonix.RL2D"
        && ORIGINS.iter().any(|origin| {
            url.get(..origin.len())
                .is_some_and(|prefix| prefix.eq_ignore_ascii_case(origin))
        })
        && safe_url(url)
}

// All three C entry points accept null or a NUL-terminated string valid for the call.
#[unsafe(no_mangle)]
unsafe extern "C" fn luna_epic_scheme_valid(scheme: *const c_char) -> bool {
    !scheme.is_null() && valid_scheme(unsafe { CStr::from_ptr(scheme) }.to_bytes())
}

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_epic_return_valid(scheme: *const c_char, uri: *const c_char) -> bool {
    if scheme.is_null() || uri.is_null() {
        return false;
    }
    let uri = unsafe { CStr::from_ptr(uri) }.to_bytes();
    valid_return(uri) && uri.get(..36) == Some(unsafe { CStr::from_ptr(scheme) }.to_bytes())
}

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_epic_browser_allowed(package: *const c_char, url: *const c_char) -> bool {
    !package.is_null()
        && !url.is_null()
        && allowed(
            unsafe { CStr::from_ptr(package) }.to_bytes(),
            unsafe { CStr::from_ptr(url) }.to_bytes(),
        )
}

#[test]
fn epic_origins_only_for_sideswipe() {
    let game = b"com.Psyonix.RL2D";
    let login = b"https://www.epicgames.com/activate?lang=es&foo=1%202";
    assert!(allowed(game, login));
    assert!(allowed(game, b"HTTPS://EpicGames.com/activate"));
    assert!(allowed(game, b"https://accounts.epicgames.com/login"));
    assert!(!allowed(b"different.app", login));
    for invalid in [
        "http://epicgames.com/activate",
        "file:///C:/Windows/",
        "javascript:void(0)",
        "https://epicgames.com.example.org/",
        "https://epicgames.com@example.org/",
        "https://epicgames.com:8000/",
        "https://epicgames.com\\@example.org/",
        "https://epicgames.com/\n",
        "https://epicgames.com/\"argument\"",
    ] {
        assert!(!allowed(game, invalid.as_bytes()));
    }
    unsafe {
        assert!(!luna_epic_browser_allowed(
            core::ptr::null(),
            c"https://epicgames.com/".as_ptr()
        ));
        assert!(!luna_epic_browser_allowed(
            c"com.Psyonix.RL2D".as_ptr(),
            core::ptr::null()
        ));
    }
}

#[test]
fn return_requires_the_registered_scheme() {
    let scheme = c"eos.0123456789abcdef0123456789abcdef";
    assert!(!valid_scheme(b"eos.fake"));
    assert!(!valid_scheme(b"eos.0123456789abcdef0123456789abcde\\"));
    assert!(!valid_scheme(b"https"));
    unsafe {
        assert!(luna_epic_return_valid(
            scheme.as_ptr(),
            c"eos.0123456789abcdef0123456789abcdef://test/?x=1&y=2".as_ptr()
        ));
        assert!(!luna_epic_return_valid(
            scheme.as_ptr(),
            c"eos.0123456789abcdef0123456789abcdee://test/".as_ptr()
        ));
        assert!(!luna_epic_return_valid(
            scheme.as_ptr(),
            c"https://www.epicgames.com/".as_ptr()
        ));
    }
}
