// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use crate::c_string::{owned, text};
use base64::{Engine, engine::general_purpose::STANDARD};
use core::{
    ffi::{CStr, c_char, c_int, c_long, c_void},
    ptr, slice,
};
use serde_json::{Deserializer, value::RawValue};

#[path = "webview_cdp_host.rs"]
mod host;

const MAX_MESSAGE: usize = 32 * 1024 * 1024;
const SETUP_BATCH: usize = 32;

type Read = unsafe extern "C" fn(*mut c_void, *mut c_void, usize) -> isize;
type Write = unsafe extern "C" fn(*mut c_void, *const c_void, usize) -> isize;

#[derive(Default)]
#[repr(C)]
struct Transport {
    context: *mut c_void,
    read: Option<Read>,
    write: Option<Write>,
    pending: *mut ReceiveBuffer,
}

#[derive(Default)]
struct ReceiveBuffer {
    bytes: Vec<u8>,
    start: usize,
    scanned: usize,
}

impl Transport {
    fn write_all(&self, mut bytes: &[u8]) -> Result<(), ()> {
        let write = self.write.ok_or(())?;
        if bytes.len() > MAX_MESSAGE {
            return Err(());
        }
        while !bytes.is_empty() {
            let count = unsafe { write(self.context, bytes.as_ptr().cast(), bytes.len()) };
            if count <= 0 || count as usize > bytes.len() {
                return Err(());
            }
            bytes = &bytes[count as usize..];
        }
        Ok(())
    }

    fn send(&self, mut message: String) -> Result<(), ()> {
        message.push('\0');
        self.write_all(message.as_bytes())
    }

    fn receive(&mut self) -> Result<Option<&[u8]>, ()> {
        let read = self.read.ok_or(())?;
        if self.pending.is_null() {
            self.pending = Box::into_raw(Box::default());
        }
        let pending = unsafe { &mut *self.pending };
        loop {
            // A pipe read may contain several messages or just a fragment of a
            // large screenshot. Scan each byte once and compact only on refill.
            if let Some(offset) = pending.bytes[pending.scanned..]
                .iter()
                .position(|&b| b == 0)
            {
                let end = pending.scanned + offset;
                let message = &pending.bytes[pending.start..end];
                pending.start = end + 1;
                pending.scanned = pending.start;
                return Ok(Some(message));
            }
            if pending.start != 0 {
                pending.bytes.drain(..pending.start);
                pending.start = 0;
            }
            let used = pending.bytes.len();
            if used >= MAX_MESSAGE {
                return Err(());
            }
            pending.scanned = used;
            pending
                .bytes
                .try_reserve(4096.min(MAX_MESSAGE - used))
                .map_err(|_| ())?;
            let tail = pending.bytes.spare_capacity_mut();
            let available = tail.len().min(MAX_MESSAGE - used);
            let count = unsafe { read(self.context, tail.as_mut_ptr().cast(), available) };
            if count == -2 {
                return Ok(None);
            }
            if count <= 0 || count as usize > available {
                return Err(());
            }
            // A successful callback initialized exactly count bytes in the tail.
            unsafe { pending.bytes.set_len(used + count as usize) };
        }
    }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_send(transport: *mut Transport, json: *const c_char) -> c_int {
    let Some(transport) = (unsafe { transport.as_ref() }) else {
        return -1;
    };
    if json.is_null() {
        return -1;
    }
    let bytes = unsafe { CStr::from_ptr(json) }.to_bytes_with_nul();
    status(transport.write_all(bytes))
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_receive(transport: *mut Transport) -> *mut c_char {
    let mut state = -1;
    unsafe { lunaria_cdp_try_receive(transport, &mut state) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_try_receive(
    transport: *mut Transport,
    state: *mut c_int,
) -> *mut c_char {
    let Some(state) = (unsafe { state.as_mut() }) else {
        return ptr::null_mut();
    };
    *state = -1;
    let Some(transport) = (unsafe { transport.as_mut() }) else {
        return ptr::null_mut();
    };
    match transport.receive() {
        Ok(Some(bytes)) => {
            let result = owned(bytes);
            if !result.is_null() {
                *state = 1;
            }
            result
        }
        Ok(None) => {
            *state = 0;
            ptr::null_mut()
        }
        Err(()) => ptr::null_mut(),
    }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_close(transport: *mut Transport) {
    if let Some(transport) = unsafe { transport.as_mut() } {
        let pending = core::mem::replace(&mut transport.pending, ptr::null_mut());
        if !pending.is_null() {
            drop(unsafe { Box::from_raw(pending) });
        }
    }
}

#[repr(C)]
struct Page {
    transport: *mut Transport,
    session_id: [u8; 128],
    next_id: u32,
    target_id: [u8; 128],
    setup_id: u32,
    navigation_id: u32,
    stage: c_int,
}

const CREATING: c_int = 1;
const ATTACHING: c_int = 2;
const ENABLING: c_int = 3;
const READY: c_int = 4;

impl Page {
    fn begin(transport: *mut Transport) -> Result<Self, ()> {
        let page = Self {
            transport,
            session_id: [0; 128],
            next_id: 2,
            target_id: [0; 128],
            setup_id: 1,
            navigation_id: 0,
            stage: CREATING,
        };
        page.pipe()?.send(
            r#"{"id":1,"method":"Target.createTarget","params":{"url":"about:blank"}}"#.into(),
        )?;
        Ok(page)
    }

    fn pipe(&self) -> Result<&Transport, ()> {
        unsafe { self.transport.as_ref() }.ok_or(())
    }

    fn id(&mut self) -> u32 {
        let id = self.next_id;
        self.next_id = id.wrapping_add(1);
        id
    }

    fn session(&self) -> Result<&str, ()> {
        let end = self.session_id.iter().position(|&c| c == 0).ok_or(())?;
        if end == 0 {
            return Err(());
        }
        str::from_utf8(&self.session_id[..end]).map_err(|_| ())
    }

    fn setup(&mut self, reply: &[u8]) -> Result<Option<String>, ()> {
        let json = str::from_utf8(reply).map_err(|_| ())?;
        // Initial about:blank events are superseded by the first navigation.
        if field(json, "id").and_then(|v| v.parse().ok()) != Some(self.setup_id) {
            return Ok(None);
        }
        if field(json, "error").is_some() {
            return Err(());
        }
        match self.stage {
            CREATING => {
                let target = string_field(json, "targetId").ok_or(())?;
                copy_id(&target, &mut self.target_id)?;
                self.setup_id = self.id();
                self.stage = ATTACHING;
                Ok(Some(format!(
                    r#"{{"id":{},"method":"Target.attachToTarget","params":{{"targetId":{},"flatten":true}}}}"#,
                    self.setup_id,
                    quote(&target)
                )))
            }
            ATTACHING => {
                let session = string_field(json, "sessionId").ok_or(())?;
                copy_id(&session, &mut self.session_id)?;
                self.setup_id = self.id();
                self.stage = ENABLING;
                Ok(Some(format!(
                    r#"{{"id":{},"sessionId":{},"method":"Page.enable"}}"#,
                    self.setup_id,
                    quote(&session)
                )))
            }
            ENABLING => {
                self.stage = READY;
                Ok(None)
            }
            _ => Err(()),
        }
    }

    fn poll(&mut self, out: &mut *mut c_char, blocking: bool) -> Result<c_int, ()> {
        if !(CREATING..=READY).contains(&self.stage) {
            return Err(());
        }
        let transport = unsafe { self.transport.as_mut() }.ok_or(())?;
        for _ in 0..SETUP_BATCH {
            let Some(message) = transport.receive()? else {
                return if blocking { Err(()) } else { Ok(0) };
            };
            if self.stage == READY {
                *out = owned(message);
                return if out.is_null() { Err(()) } else { Ok(1) };
            }
            if let Some(command) = self.setup(message)? {
                transport.send(command)?;
            }
            if self.stage == READY {
                return Ok(2);
            }
        }
        Ok(0)
    }

    fn command(&mut self, method: &str, params: &str) -> Result<u32, ()> {
        let id = self.id();
        self.pipe()?.send(format!(
            r#"{{"id":{id},"sessionId":{},"method":{},"params":{params}}}"#,
            quote(self.session()?),
            quote(method)
        ))?;
        Ok(id)
    }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_begin(page: *mut Page, transport: *mut Transport) -> c_int {
    if page.is_null() {
        return -1;
    }
    let Ok(initial) = Page::begin(transport) else {
        return -1;
    };
    unsafe { page.write(initial) };
    0
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_poll(page: *mut Page, message: *mut *mut c_char) -> c_int {
    let Some(message) = (unsafe { message.as_mut() }) else {
        return -1;
    };
    *message = ptr::null_mut();
    let Some(page) = (unsafe { page.as_mut() }) else {
        return -1;
    };
    page.poll(message, false).unwrap_or(-1)
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_open(page: *mut Page, transport: *mut Transport) -> c_int {
    if unsafe { lunaria_cdp_page_begin(page, transport) } != 0 {
        return -1;
    }
    let page = unsafe { &mut *page };
    while page.stage != READY {
        if page.poll(&mut ptr::null_mut(), true).is_err() {
            return -1;
        }
    }
    0
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_receive(page: *const Page) -> *mut c_char {
    let Some(page) = (unsafe { page.as_ref() }) else {
        return ptr::null_mut();
    };
    unsafe { lunaria_cdp_receive(page.transport) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_command(
    page: *mut Page,
    method: *const c_char,
    params: *const c_char,
    request_id: *mut u32,
) -> c_int {
    let Some(method) = (unsafe { text(method) }) else {
        return -1;
    };
    let params = if params.is_null() {
        "{}"
    } else if let Some(value) = unsafe { text(params) } {
        value
    } else {
        return -1;
    };
    unsafe { command(page, method, params, request_id) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_navigate(page: *mut Page, url: *const c_char) -> c_int {
    let (Some(page), Some(url)) = (unsafe { page.as_mut() }, unsafe { text(url) }) else {
        return -1;
    };
    let params = format!(r#"{{"url":{}}}"#, quote(url));
    let Ok(id) = page.command("Page.navigate", &params) else {
        return -1;
    };
    page.navigation_id = id;
    0
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_enable_fetch(page: *mut Page) -> c_int {
    let params = r#"{"patterns":[{"resourceType":"Document"},{"urlPattern":"https://lunaria-bridge.invalid/*"},{"urlPattern":"file:///android_asset/*"}]}"#;
    unsafe { command(page, "Fetch.enable", params, ptr::null_mut()) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_fetch_response(
    page: *mut Page,
    request: *const c_char,
    mime: *const c_char,
    body: *const u8,
    length: usize,
) -> c_int {
    let (Some(request), Some(mime)) = (unsafe { text(request) }, unsafe { text(mime) }) else {
        return -1;
    };
    let body = if length == 0 {
        &[]
    } else if body.is_null() || length > MAX_MESSAGE {
        return -1;
    } else {
        unsafe { slice::from_raw_parts(body, length) }
    };
    unsafe { fetch_response(page, request, mime, body, false) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_fetch_fulfill(
    page: *mut Page,
    request: *const c_char,
    body: *const c_char,
) -> c_int {
    let Some(request) = (unsafe { text(request) }) else {
        return -1;
    };
    if body.is_null() {
        return -1;
    }
    let bytes = unsafe { CStr::from_ptr(body) }.to_bytes();
    unsafe { fetch_response(page, request, "application/json", bytes, true) }
}

unsafe fn fetch_response(
    page: *mut Page,
    request: &str,
    mime: &str,
    body: &[u8],
    cors: bool,
) -> c_int {
    if body.len() > MAX_MESSAGE / 4 * 3 {
        return -1;
    }
    // Only the JavaScript bridge is cross-origin. Inline documents retain their origin.
    let access = if cors {
        r#",{"name":"Access-Control-Allow-Origin","value":"*"}"#
    } else {
        ""
    };
    let mut params = format!(
        r#"{{"requestId":{},"responseCode":200,"responseHeaders":[{{"name":"Content-Type","value":{}}},{{"name":"Cache-Control","value":"no-store"}}{access}],"body":""#,
        quote(request),
        quote(mime)
    );
    STANDARD.encode_string(body, &mut params);
    params.push_str("\"}");
    unsafe { command(page, "Fetch.fulfillRequest", &params, ptr::null_mut()) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_fetch_continue(
    page: *mut Page,
    request: *const c_char,
) -> c_int {
    let Some(request) = (unsafe { text(request) }) else {
        return -1;
    };
    let params = format!(r#"{{"requestId":{}}}"#, quote(request));
    unsafe { command(page, "Fetch.continueRequest", &params, ptr::null_mut()) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_fetch_fail(page: *mut Page, request: *const c_char) -> c_int {
    let Some(request) = (unsafe { text(request) }) else {
        return -1;
    };
    let params = format!(
        r#"{{"requestId":{},"errorReason":"Aborted"}}"#,
        quote(request)
    );
    unsafe { command(page, "Fetch.failRequest", &params, ptr::null_mut()) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_capture(page: *mut Page, id: *mut u32) -> c_int {
    unsafe { command(page, "Page.captureScreenshot", r#"{"format":"png"}"#, id) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_mouse(
    page: *mut Page,
    x: c_int,
    y: c_int,
    pressed: c_int,
    id: *mut u32,
) -> c_int {
    let event = if pressed != 0 {
        "mousePressed"
    } else {
        "mouseReleased"
    };
    let params = format!(r#"{{"type":"{event}","x":{x},"y":{y},"button":"left","clickCount":1}}"#);
    unsafe { command(page, "Input.dispatchMouseEvent", &params, id) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_touch(
    page: *mut Page,
    x: f64,
    y: f64,
    action: c_int,
) -> c_int {
    if !x.is_finite() || !y.is_finite() {
        return -1;
    }
    let event = match action {
        1 => "touchStart",
        -1 => "touchMove",
        0 => "touchEnd",
        2 => "touchCancel",
        _ => return -1,
    };
    let point = if matches!(action, 1 | -1) {
        format!(r#"{{"x":{x},"y":{y}}}"#)
    } else {
        String::new()
    };
    let params = format!(r#"{{"type":"{event}","touchPoints":[{point}]}}"#);
    unsafe { command(page, "Input.dispatchTouchEvent", &params, ptr::null_mut()) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_viewport(
    page: *mut Page,
    width: c_int,
    height: c_int,
) -> c_int {
    unsafe { lunaria_cdp_page_viewport_scaled(page, width, height, 1.0) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_viewport_scaled(
    page: *mut Page,
    width: c_int,
    height: c_int,
    scale: f64,
) -> c_int {
    let Some(page) = (unsafe { page.as_mut() }) else {
        return -1;
    };
    if !(1..=8192).contains(&width) || !(1..=8192).contains(&height) {
        return -1;
    }
    let scale = if scale.is_finite() && scale > 0.0 {
        scale
    } else {
        1.0
    };
    let params = format!(
        r#"{{"width":{width},"height":{height},"deviceScaleFactor":{scale},"mobile":true}}"#
    );
    if page
        .command("Emulation.setDeviceMetricsOverride", &params)
        .is_err()
    {
        return -1;
    }
    status(page.command(
        "Emulation.setTouchEmulationEnabled",
        r#"{"enabled":true,"maxTouchPoints":1}"#,
    ))
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_insert_text(
    page: *mut Page,
    value: *const c_char,
    id: *mut u32,
) -> c_int {
    let Some(value) = (unsafe { text(value) }) else {
        return -1;
    };
    let params = format!(r#"{{"text":{}}}"#, quote(value));
    unsafe { command(page, "Input.insertText", &params, id) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_key(
    page: *mut Page,
    key: *const c_char,
    virtual_code: c_int,
    pressed: c_int,
    modifiers: u32,
) -> c_int {
    let Some(key) = (unsafe { text(key) }) else {
        return -1;
    };
    if key.len() > 32 || virtual_code < 0 {
        return -1;
    }
    let event = if pressed != 0 { "keyDown" } else { "keyUp" };
    let params = format!(
        r#"{{"type":"{event}","key":{},"windowsVirtualKeyCode":{virtual_code},"modifiers":{}}}"#,
        quote(key),
        modifiers & 15
    );
    unsafe { command(page, "Input.dispatchKeyEvent", &params, ptr::null_mut()) }
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_page_eval(
    page: *mut Page,
    expression: *const c_char,
    id: *mut u32,
) -> c_int {
    let Some(expression) = (unsafe { text(expression) }) else {
        return -1;
    };
    let params = format!(
        r#"{{"expression":{},"returnByValue":true}}"#,
        quote(expression)
    );
    unsafe { command(page, "Runtime.evaluate", &params, id) }
}

unsafe fn command(page: *mut Page, method: &str, params: &str, request_id: *mut u32) -> c_int {
    let Some(page) = (unsafe { page.as_mut() }) else {
        return -1;
    };
    let Ok(id) = page.command(method, params) else {
        return -1;
    };
    if !request_id.is_null() {
        unsafe { request_id.write(id) };
    }
    0
}

fn status<T>(result: Result<T, ()>) -> c_int {
    if result.is_ok() { 0 } else { -1 }
}

fn copy_id(source: &str, dest: &mut [u8]) -> Result<(), ()> {
    if source.len() >= dest.len() || source.as_bytes().contains(&0) {
        return Err(());
    }
    dest[..source.len()].copy_from_slice(source.as_bytes());
    dest[source.len()] = 0;
    Ok(())
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_json_string(
    json: *const c_char,
    key: *const c_char,
    out: *mut u8,
    capacity: usize,
) -> c_int {
    if out.is_null() || capacity == 0 || capacity > isize::MAX as usize {
        return -1;
    }
    let (Some(json), Some(key)) = (unsafe { text(json) }, unsafe { text(key) }) else {
        return -1;
    };
    let Some(value) = string_field(json, key) else {
        return -1;
    };
    status(copy_id(&value, unsafe {
        slice::from_raw_parts_mut(out, capacity)
    }))
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_json_integer(
    json: *const c_char,
    key: *const c_char,
    out: *mut c_long,
) -> c_int {
    let Some(out) = (unsafe { out.as_mut() }) else {
        return -1;
    };
    let Some(number) = (unsafe { json_field(json, key) }).and_then(|field| field.parse().ok())
    else {
        return -1;
    };
    *out = number;
    0
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_screencast_page_scale(json: *const c_char) -> f64 {
    unsafe { text(json) }
        .and_then(|json| field(json, "pageScaleFactor"))
        .and_then(|value| value.parse::<f64>().ok())
        .filter(|scale| scale.is_finite() && *scale > 0.0)
        .unwrap_or(1.0)
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_json_raw(json: *const c_char, key: *const c_char) -> *mut c_char {
    unsafe { json_field(json, key) }.map_or(ptr::null_mut(), |value| owned(value.as_bytes()))
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_json_string_dup(
    json: *const c_char,
    key: *const c_char,
) -> *mut c_char {
    unsafe { json_field(json, key) }.map_or(ptr::null_mut(), decode_string)
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_json_string_at(value: *const c_char) -> *mut c_char {
    unsafe { text(value) }
        .and_then(raw_value)
        .map_or(ptr::null_mut(), decode_string)
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_json_quote(value: *const c_char) -> *mut c_char {
    unsafe { text(value) }.map_or(ptr::null_mut(), |value| owned(quote(value).as_bytes()))
}

#[unsafe(no_mangle)]
unsafe extern "C" fn lunaria_cdp_json_image(json: *const c_char, length: *mut usize) -> *mut u8 {
    let Some(length) = (unsafe { length.as_mut() }) else {
        return ptr::null_mut();
    };
    *length = 0;
    let Some(data) = unsafe { text(json) }
        .and_then(|json| field(json, "data"))
        .and_then(|value| serde_json::from_str::<&str>(value).ok())
        .filter(|value| !value.is_empty() && value.len() <= MAX_MESSAGE)
    else {
        return ptr::null_mut();
    };
    let Ok(image) = STANDARD.decode(data) else {
        return ptr::null_mut();
    };
    let result = owned(&image);
    if !result.is_null() {
        *length = image.len();
    }
    result.cast()
}

fn decode_string(value: &str) -> *mut c_char {
    serde_json::from_str::<String>(value)
        .map_or(ptr::null_mut(), |decoded| owned(decoded.as_bytes()))
}

fn quote(value: &str) -> String {
    // Serializing a string to an in-memory string is infallible.
    serde_json::Value::from(value).to_string()
}

unsafe fn json_field<'a>(json: *const c_char, key: *const c_char) -> Option<&'a str> {
    field(unsafe { text(json) }?, unsafe { text(key) }?)
}

fn string_field(json: &str, key: &str) -> Option<String> {
    serde_json::from_str(field(json, key)?).ok()
}

// The VM also passes suffixes of arrays. Preserve first-match order, including
// nested keys and duplicates, and leave raw RemoteObject values byte-exact.
fn field<'a>(mut json: &'a str, key: &str) -> Option<&'a str> {
    while let Some(start) = json.find('"') {
        json = &json[start..];
        let token = raw_value(json)?;
        json = json[token.len()..].trim_ascii_start();
        if token.get(1..token.len() - 1) == Some(key)
            && let Some(value) = json.strip_prefix(':')
        {
            return raw_value(value.trim_ascii_start());
        }
    }
    None
}

fn raw_value(json: &str) -> Option<&str> {
    Deserializer::from_str(json)
        .into_iter::<&RawValue>()
        .next()?
        .ok()
        .map(RawValue::get)
}

#[cfg(test)]
#[path = "webview_cdp_tests.rs"]
mod tests;
