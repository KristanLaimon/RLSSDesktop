// SPDX-License-Identifier: MPL-2.0

use super::*;
use std::collections::VecDeque;

unsafe extern "C" {
    fn free(data: *mut c_void);
}

#[derive(Default)]
struct Pipe {
    incoming: VecDeque<u8>,
    sent: Vec<u8>,
    failed: bool,
}

impl Pipe {
    fn transport(&mut self) -> Transport {
        Transport {
            context: ptr::from_mut(self).cast(),
            read: Some(read),
            write: Some(write),
            ..Transport::default()
        }
    }

    fn commands(&self) -> Vec<serde_json::Value> {
        self.sent
            .split(|&byte| byte == 0)
            .filter(|message| !message.is_empty())
            .map(|message| serde_json::from_slice(message).unwrap())
            .collect()
    }
}

unsafe extern "C" fn read(context: *mut c_void, dest: *mut c_void, length: usize) -> isize {
    let pipe = unsafe { &mut *context.cast::<Pipe>() };
    if pipe.failed {
        return -1;
    }
    if pipe.incoming.is_empty() {
        return -2;
    }
    let count = length.min(pipe.incoming.len());
    for (i, byte) in pipe.incoming.drain(..count).enumerate() {
        unsafe { dest.cast::<u8>().add(i).write(byte) };
    }
    count as isize
}

unsafe extern "C" fn write(context: *mut c_void, input: *const c_void, length: usize) -> isize {
    let pipe = unsafe { &mut *context.cast::<Pipe>() };
    if pipe.failed {
        return 0;
    }
    let count = length.min(5);
    pipe.sent
        .extend_from_slice(unsafe { slice::from_raw_parts(input.cast(), count) });
    count as isize
}

#[test]
fn handles_fragmented_frames_would_block_and_multiple_messages_per_read() {
    let mut pipe = Pipe::default();
    let mut transport = pipe.transport();
    let mut state = 10;
    pipe.incoming.extend([b'x'; 9000]);
    unsafe {
        assert!(lunaria_cdp_try_receive(&mut transport, &mut state).is_null());
        assert_eq!(state, 0);
        pipe.incoming.extend(b"\0tail\0more");
        let message = lunaria_cdp_try_receive(&mut transport, &mut state);
        assert_eq!(state, 1);
        assert_eq!(CStr::from_ptr(message).to_bytes(), &[b'x'; 9000]);
        free(message.cast());
        assert_eq!(transport.receive(), Ok(Some(b"tail".as_slice())));
        assert_eq!(transport.receive(), Ok(None));
        pipe.incoming.extend(b" data\0");
        assert_eq!(transport.receive(), Ok(Some(b"more data".as_slice())));
        pipe.failed = true;
        assert!(lunaria_cdp_try_receive(&mut transport, &mut state).is_null());
        assert_eq!(state, -1);
        lunaria_cdp_close(&mut transport);
        lunaria_cdp_close(&mut transport);
    }
}

#[test]
fn setup_ignores_early_events_then_delivers_messages_and_tracks_navigation() {
    let mut pipe = Pipe::default();
    let mut transport = pipe.transport();
    let mut page = Page::begin(&mut transport).unwrap();
    let mut message = ptr::null_mut();
    pipe.incoming
        .extend(b"{\"id\":99}\0{\"result\":{\"targetId\":\"main\"},\"id\":1}\0");
    assert_eq!(page.poll(&mut message, false), Ok(0));
    assert_eq!(page.stage, ATTACHING);
    pipe.incoming
        .extend(b"{\"id\":2,\"sessionId\":\"s\\\"1\"}\0{\"id\":3}\0{\"id\":4}\0");
    assert_eq!(page.poll(&mut message, false), Ok(2));
    unsafe {
        assert_eq!(
            lunaria_cdp_page_navigate(&mut page, c"https://local/a\"b".as_ptr()),
            0
        );
        assert_eq!(page.navigation_id, 4);
        assert_eq!(lunaria_cdp_page_poll(&mut page, &mut message), 1);
        assert_eq!(CStr::from_ptr(message), c"{\"id\":4}");
        free(message.cast());
        assert_eq!(
            lunaria_cdp_page_key(&mut page, c"\"".as_ptr(), 34, 1, 31),
            0
        );
        assert_eq!(lunaria_cdp_page_touch(&mut page, f64::NAN, 0.0, 1), -1);
        assert_eq!(lunaria_cdp_page_touch(&mut page, 1.25, 2.0, 2), 0);
        assert_eq!(
            lunaria_cdp_page_viewport_scaled(&mut page, 800, 600, 1.5),
            0
        );
        let data = [0, 255, 0];
        assert_eq!(
            lunaria_cdp_page_fetch_response(
                &mut page,
                c"r".as_ptr(),
                c"text/html".as_ptr(),
                data.as_ptr(),
                data.len()
            ),
            0
        );
        assert_eq!(
            lunaria_cdp_page_fetch_fulfill(&mut page, c"j".as_ptr(), c"{}".as_ptr()),
            0
        );
        pipe.failed = true;
        assert_eq!(lunaria_cdp_page_navigate(&mut page, c"b".as_ptr()), -1);
        assert_eq!(page.navigation_id, 4);
        lunaria_cdp_close(&mut transport);
    }
    let commands = pipe.commands();
    assert_eq!(commands.len(), 10);
    for (i, command) in commands.iter().enumerate() {
        assert_eq!(command["id"], i + 1);
    }
    assert_eq!(commands[1]["params"]["targetId"], "main");
    assert_eq!(commands[2]["sessionId"], "s\"1");
    assert_eq!(commands[3]["params"]["url"], "https://local/a\"b");
    assert_eq!(commands[4]["params"]["key"], "\"");
    assert_eq!(commands[4]["params"]["modifiers"], 15);
    assert_eq!(commands[5]["params"]["touchPoints"], serde_json::json!([]));
    assert_eq!(commands[6]["params"]["deviceScaleFactor"], 1.5);
    assert_eq!(commands[7]["method"], "Emulation.setTouchEmulationEnabled");
    assert_eq!(commands[8]["params"]["body"], "AP8A");
    assert_eq!(
        commands[8]["params"]["responseHeaders"]
            .as_array()
            .unwrap()
            .len(),
        2
    );
    assert_eq!(
        commands[9]["params"]["responseHeaders"][2]["name"],
        "Access-Control-Allow-Origin"
    );
}

#[test]
fn rejects_setup_errors_and_bounds_main_looper_work() {
    let mut pipe = Pipe::default();
    let mut transport = pipe.transport();
    let mut page = Page::begin(&mut transport).unwrap();
    pipe.incoming.extend(b"{}\0".repeat(SETUP_BATCH));
    pipe.incoming.extend(b"{\"error\":{},\"id\":1}\0");
    let mut message = ptr::null_mut();
    assert_eq!(page.poll(&mut message, false), Ok(0));
    assert_eq!(page.poll(&mut message, false), Err(()));
    unsafe { lunaria_cdp_close(&mut transport) };
}

#[test]
fn envelope_fields_preserve_order_and_nested_json() {
    let json = r#"{"text":"\"id\":0","id":1,"id":2,"result":{"value":[true, {"s":"}"}]}}"#;
    assert_eq!(field(json, "id"), Some("1"));
    assert_eq!(field(json, "value"), Some(r#"[true, {"s":"}"}]"#));
    assert_eq!(field(r#"{"a":[1}"#, "a"), None);
    assert_eq!(
        string_field(r#"{"a":"\ud83c\udf19"}"#, "a").as_deref(),
        Some("🌙")
    );
    assert_eq!(string_field(r#"{"a":"\u2"}"#, "a"), None);
    assert_eq!(
        string_field(r#"{"name":"one"},{"name":"two"}]"#, "name").as_deref(),
        Some("one")
    );
    unsafe {
        let mut length = 99;
        let image = lunaria_cdp_json_image(c"{\"data\":\"AAECAw==\"}".as_ptr(), &mut length);
        assert_eq!(length, 4);
        assert_eq!(slice::from_raw_parts(image, length), &[0, 1, 2, 3]);
        free(image.cast());
        assert!(lunaria_cdp_json_image(c"{\"data\":\"AB=*\"}".as_ptr(), &mut length).is_null());
        assert_eq!(length, 0);
    }
}
