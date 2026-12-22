// SPDX-License-Identifier: MPL-2.0

use core::{ffi::c_void, ptr};
use std::{
    alloc::{Layout, alloc, dealloc},
    cell::RefCell,
    sync::OnceLock,
};

const BLOCKS: [(u32, u32); 14] = [
    (4, 4),
    (5, 4),
    (5, 5),
    (6, 5),
    (6, 6),
    (8, 5),
    (8, 6),
    (8, 8),
    (10, 5),
    (10, 6),
    (10, 8),
    (10, 10),
    (12, 10),
    (12, 12),
];
const GL_ASTC_RGBA: u32 = 0x93b0;
const GL_ASTC_SRGB_ALPHA: u32 = 0x93d0;
const ASTCENC_PRF_LDR_SRGB: u32 = 0;
const ASTCENC_PRF_LDR: u32 = 1;
const ASTCENC_FLG_DECOMPRESS_ONLY: u32 = 1 << 4;
const ASTCENC_TYPE_U8: u32 = 0;
const ASTCENC_SUCCESS: u32 = 0;
const ASTCENC_PRE_FASTEST: f32 = 0.0;
const RGBA_SWIZZLE: [u32; 4] = [0, 1, 2, 3];

type ConfigInit = unsafe extern "C" fn(u32, u32, u32, u32, f32, u32, *mut c_void) -> u32;
type ContextAlloc =
    unsafe extern "C" fn(*const c_void, usize, *mut *mut c_void, *const c_void) -> u32;
type ContextFree = unsafe extern "C" fn(*mut c_void);
type Decompress =
    unsafe extern "C" fn(*mut c_void, *const u8, usize, *mut Image, *const [u32; 4], usize) -> u32;

#[repr(C)]
#[derive(Clone, Copy)]
struct Decoder {
    config_init: ConfigInit,
    context_alloc: ContextAlloc,
    context_free: ContextFree,
    decompress: Decompress,
    config_size: usize,
    config_align: usize,
}

#[repr(C)]
struct Image {
    width: usize,
    height: usize,
    depth: usize,
    data_type: u32,
    data: *mut *mut c_void,
    row_stride: usize,
}

struct Context {
    ptr: *mut c_void,
    free: ContextFree,
}

impl Drop for Context {
    fn drop(&mut self) {
        unsafe { (self.free)(self.ptr) };
    }
}

thread_local! {
    static CONTEXTS: RefCell<[Option<Context>; BLOCKS.len() * 2]> =
        const { RefCell::new([const { None }; BLOCKS.len() * 2]) };
}

struct DecodePlan {
    width: usize,
    height: usize,
    layers: usize,
    format_index: usize,
    input_per_layer: usize,
    rgba_per_layer: usize,
}

#[unsafe(no_mangle)]
extern "C" fn luna_astc_gl_format(
    format: u32,
    block_x: &mut u32,
    block_y: &mut u32,
    srgb: &mut bool,
) -> bool {
    let Some(index) = format_index(format) else {
        return false;
    };
    (*block_x, *block_y) = BLOCKS[index % BLOCKS.len()];
    *srgb = index >= BLOCKS.len();
    true
}

#[unsafe(no_mangle)]
extern "C" fn luna_astc_rgba_size(
    format: u32,
    width: i32,
    height: i32,
    layers: i32,
    input_size: usize,
) -> usize {
    DecodePlan::new(format, width, height, layers, input_size)
        .map_or(0, |plan| plan.rgba_per_layer * plan.layers)
}

#[unsafe(no_mangle)]
unsafe extern "C" fn luna_astc_decode_rgba(
    format: u32,
    width: i32,
    height: i32,
    layers: i32,
    input: *const u8,
    input_size: usize,
    output: *mut u8,
    output_size: usize,
    baseline: &Decoder,
) -> bool {
    let Some(plan) = DecodePlan::new(format, width, height, layers, input_size) else {
        return false;
    };
    if input.is_null() || output.is_null() || output_size != plan.rgba_per_layer * plan.layers {
        return false;
    }
    // The selected library stays loaded for the lifetime of the per-thread contexts.
    static DECODER: OnceLock<Decoder> = OnceLock::new();
    let decoder = DECODER.get_or_init(|| select_decoder(*baseline));
    CONTEXTS.with(|contexts| {
        let mut contexts = contexts.borrow_mut();
        let stored = &mut contexts[plan.format_index];
        if stored.is_none() {
            *stored = create_context(decoder, plan.format_index);
        }
        let Some(context) = stored else { return false };
        for layer in 0..plan.layers {
            let mut slice = unsafe { output.add(layer * plan.rgba_per_layer) }.cast();
            let mut image = Image {
                width: plan.width,
                height: plan.height,
                depth: 1,
                data_type: ASTCENC_TYPE_U8,
                data: &mut slice,
                row_stride: 0,
            };
            let result = unsafe {
                (decoder.decompress)(
                    context.ptr,
                    input.add(layer * plan.input_per_layer),
                    plan.input_per_layer,
                    &mut image,
                    &RGBA_SWIZZLE,
                    0,
                )
            };
            if result != ASTCENC_SUCCESS {
                return false;
            }
        }
        true
    })
}

impl DecodePlan {
    fn new(format: u32, width: i32, height: i32, layers: i32, input_size: usize) -> Option<Self> {
        let format_index = format_index(format)?;
        if width <= 0 || height <= 0 || layers <= 0 {
            return None;
        }
        let (width, height, layers) = (width as usize, height as usize, layers as usize);
        let (block_x, block_y) = BLOCKS[format_index % BLOCKS.len()];
        let input_per_layer = width
            .div_ceil(block_x as usize)
            .checked_mul(height.div_ceil(block_y as usize))?
            .checked_mul(16)?;
        let rgba_per_layer = width.checked_mul(height)?.checked_mul(4)?;
        if input_per_layer.checked_mul(layers)? != input_size
            || input_size > isize::MAX as usize
            || rgba_per_layer.checked_mul(layers)? > isize::MAX as usize
        {
            return None;
        }
        Some(Self {
            width,
            height,
            layers,
            format_index,
            input_per_layer,
            rgba_per_layer,
        })
    }
}

fn format_index(format: u32) -> Option<usize> {
    for (base, bank) in [(GL_ASTC_RGBA, 0), (GL_ASTC_SRGB_ALPHA, 1)] {
        if (base..base + BLOCKS.len() as u32).contains(&format) {
            return Some(bank * BLOCKS.len() + (format - base) as usize);
        }
    }
    None
}

fn create_context(decoder: &Decoder, index: usize) -> Option<Context> {
    let layout = Layout::from_size_align(decoder.config_size, decoder.config_align).ok()?;
    if layout.size() == 0 {
        return None;
    }
    let storage = unsafe { alloc(layout) };
    if storage.is_null() {
        return None;
    }
    let (bx, by) = BLOCKS[index % BLOCKS.len()];
    let profile = if index < BLOCKS.len() {
        ASTCENC_PRF_LDR
    } else {
        ASTCENC_PRF_LDR_SRGB
    };
    let mut context = ptr::null_mut();
    let status = unsafe {
        let initialized = (decoder.config_init)(
            profile,
            bx,
            by,
            1,
            ASTCENC_PRE_FASTEST,
            ASTCENC_FLG_DECOMPRESS_ONLY,
            storage.cast(),
        );
        let status = if initialized == ASTCENC_SUCCESS {
            (decoder.context_alloc)(storage.cast(), 1, &mut context, ptr::null())
        } else {
            initialized
        };
        dealloc(storage, layout);
        status
    };
    (status == ASTCENC_SUCCESS && !context.is_null()).then(|| Context {
        ptr: context,
        free: decoder.context_free,
    })
}

#[cfg(all(windows, target_arch = "x86_64"))]
fn select_decoder(mut baseline: Decoder) -> Decoder {
    use core::arch::x86_64::__cpuid;
    use windows_sys::Win32::Foundation::{FARPROC, FreeLibrary};
    use windows_sys::Win32::System::LibraryLoader::{
        GetProcAddress, LOAD_LIBRARY_SEARCH_APPLICATION_DIR, LOAD_LIBRARY_SEARCH_SYSTEM32,
        LoadLibraryExW,
    };

    let id = __cpuid(0);
    let mut vendor = [0; 12];
    vendor[..4].copy_from_slice(&id.ebx.to_le_bytes());
    vendor[4..8].copy_from_slice(&id.edx.to_le_bytes());
    vendor[8..].copy_from_slice(&id.ecx.to_le_bytes());
    let vendor = String::from_utf8_lossy(&vendor);
    if is_x86_feature_detected!("sse4.1") && is_x86_feature_detected!("popcnt") {
        let library: Vec<u16> = "libastcdec-sse4.1-shared.dll"
            .encode_utf16()
            .chain([0])
            .collect();
        let module = unsafe {
            LoadLibraryExW(
                library.as_ptr(),
                ptr::null_mut(),
                LOAD_LIBRARY_SEARCH_APPLICATION_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32,
            )
        };
        if !module.is_null() {
            unsafe {
                if let (Some(init), Some(allocate), Some(free), Some(decompress)) = (
                    GetProcAddress(module, c"astcenc_config_init".as_ptr().cast()),
                    GetProcAddress(module, c"astcenc_context_alloc".as_ptr().cast()),
                    GetProcAddress(module, c"astcenc_context_free".as_ptr().cast()),
                    GetProcAddress(module, c"astcenc_decompress_image".as_ptr().cast()),
                ) {
                    baseline.config_init = core::mem::transmute::<FARPROC, ConfigInit>(Some(init));
                    baseline.context_alloc =
                        core::mem::transmute::<FARPROC, ContextAlloc>(Some(allocate));
                    baseline.context_free =
                        core::mem::transmute::<FARPROC, ContextFree>(Some(free));
                    baseline.decompress =
                        core::mem::transmute::<FARPROC, Decompress>(Some(decompress));
                    eprintln!("[astc] CPU {vendor}, decoder SSE4.1 + POPCNT");
                    return baseline;
                }
                FreeLibrary(module);
            }
        }
    }
    eprintln!("[astc] CPU {vendor}, portable decoder");
    baseline
}

#[cfg(not(all(windows, target_arch = "x86_64")))]
fn select_decoder(baseline: Decoder) -> Decoder {
    baseline
}
