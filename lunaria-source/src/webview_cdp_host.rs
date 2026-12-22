// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use super::{Transport, lunaria_cdp_close};
use core::{
    ffi::{CStr, c_char, c_int, c_void},
    ptr,
};

#[cfg(unix)]
#[path = "webview_cdp_host_posix.rs"]
mod platform;
#[cfg(windows)]
#[path = "webview_cdp_host_windows.rs"]
mod platform;

const BROWSER_FLAGS: [&str; 5] = [
    "--headless",
    "--no-first-run",
    "--no-default-browser-check",
    "--remote-debugging-pipe",
    "--disable-blink-features=AutomationControlled",
];

#[repr(C)]
struct BrowserHost {
    transport: Transport,
    browser: *mut platform::Browser,
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_host_open(
    host: *mut BrowserHost,
    executable: *const c_char,
    profile: *const c_char,
) -> c_int {
    if host.is_null() {
        return -1;
    }
    unsafe {
        host.write(BrowserHost {
            transport: Transport::default(),
            browser: ptr::null_mut(),
        })
    };
    if executable.is_null() || profile.is_null() {
        return -1;
    }
    let executable = unsafe { CStr::from_ptr(executable) };
    let profile = unsafe { CStr::from_ptr(profile) };
    if executable.is_empty() || profile.is_empty() {
        return -1;
    }
    let Ok(browser) = platform::Browser::spawn(executable, profile) else {
        return -1;
    };
    let browser = Box::into_raw(Box::new(browser));
    let host = unsafe { &mut *host };
    host.browser = browser;
    host.transport.context = browser.cast();
    host.transport.read = Some(browser_read);
    host.transport.write = Some(browser_write);
    0
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_host_set_nonblocking(host: *mut BrowserHost) -> c_int {
    if let Some(host) = unsafe { host.as_mut() }
        && let Some(browser) = unsafe { host.browser.as_mut() }
        && browser.set_nonblocking().is_ok()
    {
        return 0;
    }
    -1
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_host_close(host: *mut BrowserHost) {
    let Some(host) = (unsafe { host.as_mut() }) else {
        return;
    };
    unsafe { lunaria_cdp_close(&mut host.transport) };
    host.transport.context = ptr::null_mut();
    host.transport.read = None;
    host.transport.write = None;
    let browser = core::mem::replace(&mut host.browser, ptr::null_mut());
    if !browser.is_null() {
        unsafe { Box::from_raw(browser) }.close();
    }
}

unsafe extern "C" fn browser_read(context: *mut c_void, bytes: *mut c_void, size: usize) -> isize {
    let browser = unsafe { &*context.cast::<platform::Browser>() };
    unsafe { browser.read(bytes, size) }
}

unsafe extern "C" fn browser_write(
    context: *mut c_void,
    bytes: *const c_void,
    size: usize,
) -> isize {
    let browser = unsafe { &*context.cast::<platform::Browser>() };
    unsafe { browser.write(bytes, size) }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::webview_cdp::{Page, field};
    use std::{
        ffi::CString,
        time::{Duration, Instant, SystemTime},
    };

    #[test]
    fn close_is_idempotent_after_the_browser_fails_to_start() {
        let mut host = BrowserHost {
            transport: Transport::default(),
            browser: ptr::null_mut(),
        };
        let result = unsafe { lunaria_cdp_host_open(&mut host, c"".as_ptr(), c"profile".as_ptr()) };
        assert_eq!(result, -1);
        unsafe {
            lunaria_cdp_host_close(&mut host);
            lunaria_cdp_host_close(&mut host);
            assert_eq!(lunaria_cdp_host_set_nonblocking(&mut host), -1);
        }
    }

    #[test]
    #[ignore = "set LUNARIA_TEST_BROWSER to a Chromium executable"]
    fn attaches_to_private_browser_and_receives_evaluation_result() {
        let executable = CString::new(std::env::var("LUNARIA_TEST_BROWSER").unwrap()).unwrap();
        let nonce = SystemTime::now()
            .duration_since(SystemTime::UNIX_EPOCH)
            .unwrap()
            .as_nanos();
        let profile =
            std::env::temp_dir().join(format!("lunaria browser {} {nonce}", std::process::id()));
        std::fs::create_dir(&profile).unwrap();
        let path = CString::new(profile.to_str().unwrap()).unwrap();
        let mut host = BrowserHost {
            transport: Transport::default(),
            browser: ptr::null_mut(),
        };
        let result = (|| {
            if unsafe { lunaria_cdp_host_open(&mut host, executable.as_ptr(), path.as_ptr()) } != 0
                || unsafe { lunaria_cdp_host_set_nonblocking(&mut host) } != 0
            {
                return Err("browser startup failed");
            }
            let mut page =
                Page::begin(&mut host.transport).map_err(|_| "could not create target")?;
            let mut evaluation = None;
            let deadline = Instant::now() + Duration::from_secs(20);
            while Instant::now() < deadline {
                let mut message = ptr::null_mut();
                match page.poll(&mut message, false) {
                    Ok(0) => std::thread::sleep(Duration::from_millis(10)),
                    Ok(2) => {
                        evaluation = Some(
                            page.command(
                                "Runtime.evaluate",
                                r#"{"expression":"6 * 7","returnByValue":true}"#,
                            )
                            .map_err(|_| "evaluation failed")?
                            .to_string(),
                        );
                    }
                    Ok(1) => {
                        let json = unsafe { CStr::from_ptr(message) }.to_string_lossy();
                        let matched = field(&json, "id") == evaluation.as_deref()
                            && field(&json, "value") == Some("42");
                        unsafe { free(message.cast()) };
                        if matched {
                            return Ok(());
                        }
                    }
                    _ => return Err("CDP pipe failed"),
                }
            }
            Err("timed out waiting for evaluation")
        })();
        unsafe { lunaria_cdp_host_close(&mut host) };
        std::fs::remove_dir_all(profile).unwrap();
        result.unwrap();
    }

    unsafe extern "C" {
        fn free(buffer: *mut c_void);
    }
}
