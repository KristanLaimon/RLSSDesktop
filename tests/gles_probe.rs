//! Run each probe in its own process with the portable ANGLE DLLs on PATH.
use std::{
    ffi::{CStr, CString, c_char, c_void},
    ptr::{null, null_mut},
};

type Handle = *mut c_void;
#[link(name = "libEGL", kind = "raw-dylib")]
unsafe extern "system" {
    fn eglGetDisplay(native: Handle) -> Handle;
    fn eglInitialize(d: Handle, major: *mut i32, minor: *mut i32) -> u32;
    fn eglBindAPI(api: u32) -> u32;
    fn eglChooseConfig(
        d: Handle,
        attrs: *const i32,
        c: *mut Handle,
        n: i32,
        count: *mut i32,
    ) -> u32;
    fn eglCreatePbufferSurface(d: Handle, c: Handle, attrs: *const i32) -> Handle;
    fn eglCreateContext(d: Handle, c: Handle, share: Handle, attrs: *const i32) -> Handle;
    fn eglMakeCurrent(d: Handle, draw: Handle, read: Handle, ctx: Handle) -> u32;
    fn eglGetProcAddress(name: *const c_char) -> Handle;
}
#[link(name = "libGLESv2", kind = "raw-dylib")]
unsafe extern "system" {
    fn glGetString(name: u32) -> *const c_char;
    fn glCreateProgram() -> u32;
    fn glCreateShader(kind: u32) -> u32;
    fn glShaderSource(id: u32, n: i32, src: *const *const c_char, len: *const i32);
    fn glCompileShader(id: u32);
    fn glAttachShader(p: u32, id: u32);
    fn glLinkProgram(p: u32);
    fn glGetProgramiv(p: u32, name: u32, out: *mut i32);
    fn glGetProgramInfoLog(p: u32, size: i32, len: *mut i32, out: *mut c_char);
    fn glGetShaderInfoLog(id: u32, size: i32, len: *mut i32, out: *mut c_char);
    fn glUseProgram(p: u32);
    fn glDisable(cap: u32);
    fn glBlendFunc(src: u32, dst: u32);
    fn glClearColor(r: f32, g: f32, b: f32, a: f32);
    fn glClear(mask: u32);
    fn glGetError() -> u32;
    fn glDrawArrays(mode: u32, first: i32, n: i32);
    fn glReadPixels(x: i32, y: i32, w: i32, h: i32, format: u32, kind: u32, data: *mut u8);
    fn glGenTextures(n: i32, t: *mut u32);
    fn glBindTexture(target: u32, t: u32);
    fn glGenBuffers(n: i32, b: *mut u32);
    fn glBindBuffer(target: u32, b: u32);
    fn glBufferData(target: u32, size: isize, data: *const c_void, usage: u32);
    fn glBindImageTexture(
        unit: u32,
        t: u32,
        level: i32,
        layered: u8,
        layer: i32,
        access: u32,
        format: u32,
    );
    fn glDispatchCompute(x: u32, y: u32, z: u32);
    fn glFinish();
    fn glMemoryBarrier(bits: u32);
    fn glMapBufferRange(target: u32, offset: isize, size: isize, access: u32) -> *const [u8; 4];
    fn glUnmapBuffer(target: u32) -> u8;
}

fn main() {
    // EGL attribute lists end in EGL_NONE. Request an RGBA8 pbuffer and ES 3.1.
    unsafe {
        let d = eglGetDisplay(null_mut());
        assert!(!d.is_null() && eglInitialize(d, null_mut(), null_mut()) != 0);
        assert_ne!(eglBindAPI(0x30a0), 0);
        let attrs = [
            0x3033, 1, 0x3040, 0x40, 0x3024, 8, 0x3023, 8, 0x3022, 8, 0x3021, 8, 0x3038,
        ];
        let mut config = null_mut();
        let mut count = 0;
        assert_ne!(
            eglChooseConfig(d, attrs.as_ptr(), &mut config, 1, &mut count),
            0
        );
        assert_eq!(count, 1);
        let surface = eglCreatePbufferSurface(d, config, [0x3057, 4, 0x3056, 4, 0x3038].as_ptr());
        let ctx = eglCreateContext(
            d,
            config,
            null_mut(),
            [0x3098, 3, 0x30fb, 1, 0x3038].as_ptr(),
        );
        assert!(!ctx.is_null() && !surface.is_null());
        assert_ne!(eglMakeCurrent(d, surface, surface, ctx), 0);
        let renderer = glGetString(0x1f01);
        assert!(!renderer.is_null());
        println!("GLES renderer: {:?}", CStr::from_ptr(renderer));
        match std::env::args().nth(1).as_deref() {
            Some("blend") => blend(),
            Some("tbo") => texture_buffer(),
            _ => panic!("expected blend or tbo"),
        }
    }
}

fn program(shaders: &[(u32, &CStr)]) {
    unsafe {
        let p = glCreateProgram();
        for &(kind, src) in shaders {
            let id = glCreateShader(kind);
            glShaderSource(id, 1, &src.as_ptr(), null());
            glCompileShader(id);
            let mut log = [0; 2048];
            glGetShaderInfoLog(id, 2048, null_mut(), log.as_mut_ptr());
            if log[0] != 0 {
                eprintln!("{:?}", CStr::from_ptr(log.as_ptr()));
            }
            glAttachShader(p, id);
        }
        glLinkProgram(p);
        let mut linked = 0;
        glGetProgramiv(p, 0x8b82, &mut linked);
        if linked == 0 {
            let mut log = [0; 2048];
            glGetProgramInfoLog(p, 2048, null_mut(), log.as_mut_ptr());
            panic!("link failed: {:?}", CStr::from_ptr(log.as_ptr()));
        }
        glUseProgram(p);
    }
}

fn proc_address(name: &str) -> Handle {
    let symbol = CString::new(name).unwrap();
    let address = unsafe { eglGetProcAddress(symbol.as_ptr()) };
    assert!(!address.is_null(), "missing {name}");
    address
}

fn blend() {
    const BLEND: u32 = 0xbe2;
    const VERTEX_SHADER: u32 = 0x8b31;
    const FRAGMENT_SHADER: u32 = 0x8b30;
    let vertex = c"#version 310 es
        void main() {
            vec2 c = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
            gl_Position = vec4(c * 2. - 1., 0., 1.);
        }";
    let fragment = c"#version 310 es
        layout(location=0) out highp vec4 color;
        void main() { color = vec4(1., 0., 0., 0.5); }";
    program(&[(VERTEX_SHADER, vertex), (FRAGMENT_SHADER, fragment)]);
    for suffix in ["", "EXT", "OES"] {
        unsafe {
            let enable: unsafe extern "system" fn(u32, u32) =
                std::mem::transmute(proc_address(&format!("glEnablei{suffix}")));
            let set_blend: unsafe extern "system" fn(u32, u32, u32, u32, u32) =
                std::mem::transmute(proc_address(&format!("glBlendFuncSeparatei{suffix}")));
            let query: unsafe extern "system" fn(u32, u32) -> u8 =
                std::mem::transmute(proc_address(&format!("glIsEnabledi{suffix}")));
            glDisable(BLEND);
            glBlendFunc(1, 0);
            glClearColor(0., 0., 1., 1.);
            glClear(0x4000);
            assert_eq!(glGetError(), 0);
            enable(BLEND, 0);
            let e1 = glGetError();
            set_blend(0, 0x302, 0x303, 0, 1);
            let e2 = glGetError();
            let state = query(BLEND, 0);
            let e3 = glGetError();
            glDrawArrays(4, 0, 3);
            let mut pixel = [0; 4];
            glReadPixels(1, 1, 1, 1, 0x1908, 0x1401, pixel.as_mut_ptr());
            println!("blend {suffix}: errors {e1:x} {e2:x} {e3:x} enabled={state} RGBA={pixel:?}");
            assert_eq!(glGetError(), 0);
        }
    }
}

fn texture_buffer() {
    const TEXTURE_BUFFER: u32 = 0x8c2a;
    const RGBA8: u32 = 0x8058;
    const COMPUTE_SHADER: u32 = 0x91b9;
    let compute = c"#version 310 es
        #extension GL_EXT_texture_buffer : require
        layout(rgba8,binding=0) writeonly uniform highp imageBuffer b;
        layout(local_size_x=1) in;
        void main() { imageStore(b, 0, vec4(1)); }";
    program(&[(COMPUTE_SHADER, compute)]);
    unsafe {
        let attach: unsafe extern "system" fn(u32, u32, u32, isize, isize) =
            std::mem::transmute(proc_address("glTexBufferRangeEXT"));
        let (mut texture, mut buffer) = (0, 0);
        glGenTextures(1, &mut texture);
        glBindTexture(TEXTURE_BUFFER, texture);
        glGenBuffers(1, &mut buffer);
        glBindBuffer(TEXTURE_BUFFER, buffer);
        glBufferData(TEXTURE_BUFFER, 16, null(), 0x88e4);
        attach(TEXTURE_BUFFER, RGBA8, buffer, 0, 16);
        glBindImageTexture(0, texture, 0, 0, 0, 0x88b9, RGBA8);
        assert_eq!(glGetError(), 0);
        glDispatchCompute(1, 1, 1);
        glFinish();
        glMemoryBarrier(0x200);
        let pixel = glMapBufferRange(TEXTURE_BUFFER, 0, 4, 1);
        assert!(!pixel.is_null());
        assert_eq!(*pixel, [255; 4]);
        assert_ne!(glUnmapBuffer(TEXTURE_BUFFER), 0);
        assert_eq!(glGetError(), 0);
        println!("RGBA verified");
    }
}
