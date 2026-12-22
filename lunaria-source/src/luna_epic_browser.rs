use crate::bridge::Bytes;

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

#[safer_ffi::ffi_export]
fn luna_epic_scheme_bytes(scheme: Bytes<'_>) -> bool {
    valid_scheme(&scheme)
}

#[safer_ffi::ffi_export]
fn luna_epic_return_bytes(scheme: Bytes<'_>, uri: Bytes<'_>) -> bool {
    valid_return(&uri) && uri.get(..36) == Some(scheme.as_slice())
}

#[safer_ffi::ffi_export]
fn luna_epic_origin_bytes(package: Bytes<'_>, url: Bytes<'_>) -> bool {
    allowed(&package, &url)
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
    assert!(!allowed(b"", login));
    assert!(!allowed(game, b""));
}

#[test]
fn return_requires_the_registered_scheme() {
    let scheme = c"eos.0123456789abcdef0123456789abcdef";
    assert!(!valid_scheme(b"eos.fake"));
    assert!(!valid_scheme(b"eos.0123456789abcdef0123456789abcde\\"));
    assert!(!valid_scheme(b"https"));
    let check = |uri: &[u8]| luna_epic_return_bytes(scheme.to_bytes().into(), uri.into());
    assert!(check(b"eos.0123456789abcdef0123456789abcdef://test/?x=1&y=2"));
    assert!(!check(b"eos.0123456789abcdef0123456789abcdee://test/"));
    assert!(!check(b"https://www.epicgames.com/"));
}
