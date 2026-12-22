#![windows_subsystem = "windows"]

use std::{
    env,
    fs::OpenOptions,
    io::Write,
    os::windows::{
        fs::OpenOptionsExt,
        io::{AsRawHandle, RawHandle},
    },
    process::ExitCode,
    ptr, thread,
    time::{Duration, Instant},
};

#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetNamedPipeServerProcessId(pipe: RawHandle, pid: *mut u32) -> i32;
    fn PeekNamedPipe(
        pipe: RawHandle,
        buffer: *mut u8,
        size: u32,
        read: *mut u32,
        available: *mut u32,
        remaining: *mut u32,
    ) -> i32;
}

fn main() -> ExitCode {
    let mut args = env::args_os().skip(1);
    let (Some(pid), Some(link), None) = (args.next(), args.next(), args.next()) else {
        return ExitCode::FAILURE;
    };
    let Some(pid) = pid
        .to_str()
        .and_then(|s| s.parse::<u32>().ok())
        .filter(|&id| id != 0)
    else {
        return ExitCode::FAILURE;
    };
    let Ok(link) = link.into_string() else {
        return ExitCode::FAILURE;
    };
    let mut uri = link.into_bytes();
    let sent = valid_return(&uri) && forward(pid, &uri);
    for byte in &mut uri {
        // Keep the compiler from eliding the wipe of the login code.
        unsafe { ptr::write_volatile(byte, 0) };
    }
    if sent {
        ExitCode::SUCCESS
    } else {
        ExitCode::FAILURE
    }
}

fn valid_return(uri: &[u8]) -> bool {
    (38..8192).contains(&uri.len())
        && uri.starts_with(b"eos.")
        && uri[4..36]
            .iter()
            .all(|c| c.is_ascii_lowercase() || c.is_ascii_digit())
        && uri[36] == b':'
        && !uri[37..]
            .iter()
            .any(|c| matches!(*c, 0..=0x20 | 0x7f | b'"' | b'\\'))
}

fn forward(pid: u32, uri: &[u8]) -> bool {
    const SECURITY_IDENTIFICATION: u32 = 0x10000;
    let Ok(mut pipe) = OpenOptions::new()
        .read(true)
        .write(true)
        .share_mode(0)
        .security_qos_flags(SECURITY_IDENTIFICATION)
        .open(format!(r"\\.\pipe\Lunaria.Sideswipe.{pid}"))
    else {
        return false;
    };
    let handle = pipe.as_raw_handle();
    let mut owner = 0;
    // The File owns the handle throughout both calls. Only the output DWORDs are used.
    if unsafe { GetNamedPipeServerProcessId(handle, &mut owner) } == 0
        || owner != pid
        || pipe.write(uri).ok() != Some(uri.len())
    {
        return false;
    }
    // Stay alive until the game verifies our executable path.
    let start = Instant::now();
    while start.elapsed() < Duration::from_secs(10) {
        let mut available = 0;
        if unsafe {
            PeekNamedPipe(
                handle,
                ptr::null_mut(),
                0,
                ptr::null_mut(),
                &mut available,
                ptr::null_mut(),
            )
        } == 0
        {
            return false;
        }
        if available > 0 {
            return true;
        }
        thread::sleep(Duration::from_millis(20));
    }
    false
}

#[test]
fn return_boundaries() {
    let prefix = "eos.0123456789abcdef0123456789abcdef:";
    for tail in ["", "x y", "\t", "x\\", "\"", "\x7f"] {
        assert!(!valid_return(format!("{prefix}{tail}").as_bytes()));
    }
    assert!(!valid_return(
        format!("{}x", prefix.to_uppercase()).as_bytes()
    ));
    assert!(valid_return(format!("{prefix}é").as_bytes()));
    let mut link = format!("{prefix}{}", "x".repeat(8191 - prefix.len()));
    assert!(valid_return(link.as_bytes()));
    link.push('x');
    assert!(!valid_return(link.as_bytes()));
}
