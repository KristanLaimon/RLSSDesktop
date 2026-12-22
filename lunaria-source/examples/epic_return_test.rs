#[cfg(windows)]
fn main() {
    use std::{
        ffi::CString,
        ptr::{null, null_mut},
        time::{Duration, Instant},
    };
    use windows_sys::{
        Win32::{Foundation::ERROR_FILE_NOT_FOUND, System::Registry::*, UI::Shell::ShellExecuteA},
        core::s,
    };

    // Exercise the same C ABI that Android's browser integration calls.
    unsafe extern "C" {
        fn luna_epic_return_begin(scheme: *const i8) -> bool;
        fn luna_epic_return_take(uri: *mut u8) -> bool;
        fn luna_epic_return_end();
    }
    let mut input = String::new();
    std::io::stdin().read_line(&mut input).unwrap();
    let scheme = CString::new(input.trim()).unwrap();
    let request = CString::new(format!(
        "{}://test/return?source=local&check=1",
        scheme.to_str().unwrap()
    ))
    .unwrap();
    assert!(lunaria::valid_return(request.as_bytes()));
    let mut received = [0; 8192];
    unsafe {
        assert!(luna_epic_return_begin(scheme.as_ptr()));
        assert!(luna_epic_return_begin(scheme.as_ptr()));
        let result = ShellExecuteA(
            null_mut(),
            s!("open"),
            request.as_ptr().cast(),
            null(),
            null(),
            0,
        );
        let start = Instant::now();
        let delivered = loop {
            if result as isize <= 32 || start.elapsed() >= Duration::from_secs(10) {
                break false;
            }
            if luna_epic_return_take(received.as_mut_ptr()) {
                break true;
            }
            std::thread::sleep(Duration::from_millis(20));
        };
        if !delivered {
            luna_epic_return_end();
        }
        let mut key = null_mut();
        let status = RegOpenKeyExA(
            HKEY_CLASSES_ROOT,
            scheme.as_ptr().cast(),
            0,
            KEY_READ,
            &mut key,
        );
        if !key.is_null() {
            RegCloseKey(key);
        }
        assert_eq!(status, ERROR_FILE_NOT_FOUND);
        assert!(delivered);
        assert_eq!(
            &received[..request.as_bytes_with_nul().len()],
            request.as_bytes_with_nul()
        );
    }
    println!("Synthetic URL delivered and temporary association removed");
}

#[cfg(not(windows))]
fn main() {}
