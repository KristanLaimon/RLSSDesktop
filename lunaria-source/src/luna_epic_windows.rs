use crate::luna_epic_browser::{valid_return, valid_scheme};
use std::{
    ffi::{CStr, c_char},
    fs::File,
    os::windows::{
        ffi::OsStrExt,
        io::{AsRawHandle, FromRawHandle},
    },
    ptr::{null, null_mut},
    sync::{Mutex, OnceLock},
    time::{Duration, Instant},
};
use windows_sys::{
    Win32::{
        Foundation::*,
        Globalization::{CSTR_EQUAL, CompareStringOrdinal},
        Storage::FileSystem::*,
        System::{Pipes::*, Registry::*, Threading::*},
        UI::Shell::{SHCNE_ASSOCCHANGED, SHCNF_IDLIST, SHChangeNotify},
    },
    core::w,
};

const LOGIN_TIMEOUT: Duration = Duration::from_secs(600);
const URI_CAPACITY: usize = 8192;
static ACTIVE: Mutex<Option<Registration>> = Mutex::new(None);
static CLEANUP: OnceLock<bool> = OnceLock::new();

unsafe extern "C" {
    fn atexit(callback: extern "C" fn()) -> i32;
}

struct Registration {
    scheme: String,
    helper: std::path::PathBuf,
    command: Vec<u16>,
    pipe: File,
    keys: Vec<(HKEY, Vec<u16>)>,
    published: bool,
    expires: Instant,
    next_poll: Instant,
}

// Registry handles are process-wide. ACTIVE serializes access and teardown.
unsafe impl Send for Registration {}

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_epic_return_begin(scheme: *const c_char) -> bool {
    if scheme.is_null() {
        return false;
    }
    let Ok(scheme) = unsafe { CStr::from_ptr(scheme) }.to_str() else {
        return false;
    };
    if !valid_scheme(scheme.as_bytes()) {
        return false;
    }
    let Ok(mut active) = ACTIVE.lock() else {
        return false;
    };
    if let Some(current) = active.as_mut() {
        if current.scheme != scheme {
            return false;
        }
        current.expires = Instant::now() + LOGIN_TIMEOUT;
        return true;
    }
    if !*CLEANUP.get_or_init(|| unsafe { atexit(luna_epic_return_end) == 0 }) {
        return false;
    }
    *active = Registration::begin(scheme);
    active.is_some()
}

#[unsafe(no_mangle)]
extern "C" fn luna_epic_return_end() {
    if let Ok(mut active) = ACTIVE.lock() {
        *active = None
    }
}

// The Android caller provides a writable LUNA_EPIC_URI_MAX byte array.
#[unsafe(no_mangle)]
unsafe extern "C" fn luna_epic_return_take(uri: *mut u8) -> bool {
    if uri.is_null() {
        return false;
    }
    let Ok(mut active) = ACTIVE.lock() else {
        return false;
    };
    let Some(current) = active.as_mut() else {
        return false;
    };
    let now = Instant::now();
    if now >= current.expires {
        *active = None;
        return false;
    }
    if now < current.next_poll {
        return false;
    }
    current.next_poll = now + Duration::from_millis(30);
    if !current.receive(uri) {
        return false;
    }
    *active = None;
    true
}

impl Registration {
    fn begin(scheme: &str) -> Option<Self> {
        let helper = std::env::current_exe()
            .ok()?
            .with_file_name("lunaria-epic-return.exe");
        if !helper.is_file() {
            return None;
        }
        let pid = std::process::id();
        let command = wide(&format!("\"{}\" {pid} \"%1\"", helper.to_str()?));
        let name = wide(&format!(r"\\.\pipe\Lunaria.Sideswipe.{pid}"));
        // Refuse any existing association, including machine-wide registrations.
        let pipe = unsafe {
            let mut existing = null_mut();
            let status = RegOpenKeyExW(
                HKEY_CLASSES_ROOT,
                wide(scheme).as_ptr(),
                0,
                KEY_READ,
                &mut existing,
            );
            if status == ERROR_SUCCESS {
                RegCloseKey(existing);
            }
            if status != ERROR_FILE_NOT_FOUND {
                return None;
            }
            let handle = CreateNamedPipeW(
                name.as_ptr(),
                PIPE_ACCESS_DUPLEX | FILE_FLAG_FIRST_PIPE_INSTANCE,
                PIPE_TYPE_MESSAGE
                    | PIPE_READMODE_MESSAGE
                    | PIPE_NOWAIT
                    | PIPE_REJECT_REMOTE_CLIENTS,
                1,
                16,
                URI_CAPACITY as u32,
                0,
                null(),
            );
            if handle == INVALID_HANDLE_VALUE {
                return None;
            }
            File::from_raw_handle(handle)
        };
        let now = Instant::now();
        let mut registration = Self {
            scheme: scheme.to_owned(),
            helper,
            command,
            pipe,
            keys: Vec::new(),
            published: false,
            expires: now + LOGIN_TIMEOUT,
            next_poll: now,
        };
        let mut parent = HKEY_CURRENT_USER;
        for part in [
            &format!(r"Software\Classes\{scheme}"),
            "shell",
            "open",
            "command",
        ] {
            let name = wide(part);
            let mut key = null_mut();
            let mut disposition = 0;
            unsafe {
                if RegCreateKeyExW(
                    parent,
                    name.as_ptr(),
                    0,
                    null(),
                    REG_OPTION_VOLATILE,
                    KEY_READ | KEY_WRITE,
                    null(),
                    &mut key,
                    &mut disposition,
                ) != ERROR_SUCCESS
                {
                    return None;
                }
                if disposition != REG_CREATED_NEW_KEY {
                    RegCloseKey(key);
                    return None;
                }
            }
            registration.keys.push((key, name));
            parent = key;
        }
        let root = registration.keys[0].0;
        set_string(parent, null(), &registration.command)?;
        set_string(root, null(), &wide("URL:RL Sideswipe (Lunaria)"))?;
        set_string(root, w!("URL Protocol"), &[0])?;
        registration.published = true;
        notify_shell();
        eprintln!("[browser] temporary Epic return ready");
        Some(registration)
    }

    fn receive(&self, uri: *mut u8) -> bool {
        let pipe = self.pipe.as_raw_handle();
        unsafe {
            if ConnectNamedPipe(pipe, null_mut()) == 0 {
                match GetLastError() {
                    ERROR_PIPE_CONNECTED => (),
                    ERROR_NO_DATA => {
                        DisconnectNamedPipe(pipe);
                        return false;
                    }
                    _ => return false,
                }
            }
            let mut count = 0;
            if ReadFile(pipe, uri, (URI_CAPACITY - 1) as u32, &mut count, null_mut()) == 0 {
                if GetLastError() != ERROR_NO_DATA {
                    DisconnectNamedPipe(pipe);
                }
                return false;
            }
            let bytes = std::slice::from_raw_parts_mut(uri, count as usize);
            if !self.client_is_helper()
                || !valid_return(bytes)
                || !bytes.starts_with(self.scheme.as_bytes())
            {
                for byte in bytes {
                    std::ptr::write_volatile(byte, 0)
                }
                DisconnectNamedPipe(pipe);
                return false;
            }
            *uri.add(count as usize) = 0;
            let mut sent = 0;
            WriteFile(pipe, b"1".as_ptr(), 1, &mut sent, null_mut());
        }
        true
    }

    fn client_is_helper(&self) -> bool {
        let mut pid = 0;
        let mut path = [0; 32768];
        let mut size = path.len() as u32;
        unsafe {
            if GetNamedPipeClientProcessId(self.pipe.as_raw_handle(), &mut pid) == 0 {
                return false;
            }
            let process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
            if process.is_null() {
                return false;
            }
            let ok = QueryFullProcessImageNameW(process, 0, path.as_mut_ptr(), &mut size);
            CloseHandle(process);
            let expected: Vec<_> = self.helper.as_os_str().encode_wide().collect();
            ok != 0
                && CompareStringOrdinal(
                    path.as_ptr(),
                    size as i32,
                    expected.as_ptr(),
                    expected.len() as i32,
                    1,
                ) == CSTR_EQUAL
        }
    }

    fn owns_command(&self) -> bool {
        let mut value = vec![0u16; self.command.len()];
        let mut bytes = (value.len() * 2) as u32;
        let result = unsafe {
            RegGetValueW(
                self.keys[3].0,
                null(),
                null(),
                RRF_RT_REG_SZ,
                null_mut(),
                value.as_mut_ptr().cast(),
                &mut bytes,
            )
        };
        result == ERROR_SUCCESS && value == self.command
    }
}

impl Drop for Registration {
    fn drop(&mut self) {
        // Never delete a pre-existing key, a replacement command or another app's subtree.
        let mut owned = !self.published || self.owns_command();
        while let Some((key, name)) = self.keys.pop() {
            let parent = self.keys.last().map_or(HKEY_CURRENT_USER, |entry| entry.0);
            unsafe {
                RegCloseKey(key);
                owned = owned && RegDeleteKeyW(parent, name.as_ptr()) == ERROR_SUCCESS;
            }
        }
        if owned && self.published {
            notify_shell();
            eprintln!("[browser] temporary Epic association removed");
        }
    }
}

fn wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain([0]).collect()
}

fn set_string(key: HKEY, name: *const u16, value: &[u16]) -> Option<()> {
    let status = unsafe {
        RegSetValueExW(
            key,
            name,
            0,
            REG_SZ,
            value.as_ptr().cast(),
            std::mem::size_of_val(value) as u32,
        )
    };
    (status == ERROR_SUCCESS).then_some(())
}

fn notify_shell() {
    unsafe { SHChangeNotify(SHCNE_ASSOCCHANGED as i32, SHCNF_IDLIST, null(), null()) }
}
