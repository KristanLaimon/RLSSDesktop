// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use core::{
    cmp,
    ffi::{c_long, c_void},
    ptr, slice,
};

const ILLEGAL: i32 = -898;
const UNAVAILABLE: i32 = -889;
const NO_MEMORY: i32 = -887;
const NULL_POINTER: i32 = -886;
const INVALID_FORMAT: i32 = -883;
const OUT_OF_RANGE: i32 = -882;
const INVALID_RATE: i32 = -880;
const STARTED: i32 = 4;
const STOPPING: i32 = 9;
const STOPPED: i32 = 10;
const NS_PER_SECOND: u64 = 1_000_000_000;

// These layouts match Config and StreamState in aaudio_stream.h.
#[repr(C)]
struct Config {
    direction: i32,
    channels: i32,
    format: i32,
    sample_rate: i32,
    callback_frames: i32,
    capacity: i32,
    sharing: i32,
    performance: i32,
    device: i32,
    usage: i32,
    content_type: i32,
    input_preset: i32,
    data_cb: u64,
    user_data: u64,
    error_cb: u64,
    error_user: u64,
}

#[repr(C)]
struct StreamState {
    state: i32,
    burst: u32,
    buffer_size: u32,
    worker_tid: u32,
    callback_args: u32,
    next_due_ns: u64,
    presentation_end_ns: u64,
    frames_written: u64,
    frames_read: u64,
    callback_pending: bool,
    underflow: bool,
    drain_on_stop: bool,
    xruns: i32,
    head: u32,
    queued: u32,
    phase: u32,
    pcm: *mut i16,
}

unsafe extern "C" {
    fn calloc(count: usize, size: usize) -> *mut c_void;
    fn free(buffer: *mut c_void);
    fn lrintf(value: f32) -> c_long;
}

#[unsafe(no_mangle)]
extern "C" fn luna_aaudio_negotiate(config: &mut Config, stream: &mut StreamState) -> i32 {
    if let Err(error) = validate(config) {
        return error;
    }
    // There is no capture endpoint in the desktop sink.
    if config.direction != 0 || !matches!(config.device, 0 | 1) {
        return UNAVAILABLE;
    }
    if config.channels == 0 {
        config.channels = 2;
    }
    if config.format == 0 {
        config.format = 2;
    }
    if config.sample_rate == 0 {
        config.sample_rate = 48000;
    }
    config.device = 1;
    config.sharing = 1;
    config.performance = 10;
    let burst = (config.sample_rate / 100).max(1) as u32;
    if config.callback_frames == 0 {
        config.callback_frames = burst as i32;
    }
    let requested = if config.capacity == 0 {
        burst * 8
    } else {
        config.capacity as u32
    };
    let capacity = requested
        .max(config.callback_frames as u32 * 2)
        .max(burst * 2);
    let Some(samples) = (capacity as usize).checked_mul(config.channels as usize) else {
        return OUT_OF_RANGE;
    };
    if capacity > i32::MAX as u32 || samples > isize::MAX as usize / size_of::<i16>() {
        return OUT_OF_RANGE;
    }
    let pcm = unsafe { calloc(samples, size_of::<i16>()).cast::<i16>() };
    if pcm.is_null() {
        return NO_MEMORY;
    }
    unsafe { free(stream.pcm.cast()) };
    stream.pcm = pcm;
    stream.burst = burst;
    stream.buffer_size = capacity;
    config.capacity = capacity as i32;
    0
}

#[unsafe(no_mangle)]
extern "C" fn luna_aaudio_release(stream: &mut StreamState) {
    unsafe { free(stream.pcm.cast()) };
    stream.pcm = ptr::null_mut();
}

#[unsafe(no_mangle)]
extern "C" fn luna_aaudio_playing(stream: &StreamState) -> bool {
    stream.state == STARTED || (stream.state == STOPPING && stream.drain_on_stop)
}

#[unsafe(no_mangle)]
extern "C" fn luna_aaudio_update_state(stream: &mut StreamState, now: u64) {
    if stream.state == STOPPING
        && stream.worker_tid == 0
        && (!stream.drain_on_stop || (stream.queued == 0 && now >= stream.presentation_end_ns))
    {
        stream.state = STOPPED;
    }
}

#[unsafe(no_mangle)]
extern "C" fn luna_aaudio_sample_bytes(config: &Config) -> u32 {
    match config.format {
        1 => 2,
        3 => 3,
        _ => 4,
    }
}

#[unsafe(no_mangle)]
extern "C" fn luna_aaudio_available(stream: &StreamState) -> u32 {
    stream.buffer_size.saturating_sub(stream.queued)
}

#[unsafe(no_mangle)]
extern "C" fn luna_aaudio_advance_clock(config: &Config, stream: &mut StreamState, now: u64) {
    let rate = config.sample_rate as u64;
    let period = config.callback_frames as u64 * NS_PER_SECOND / rate;
    let window = stream.buffer_size as u64 * NS_PER_SECOND / rate;
    // Keep the sample clock across late wakes and cap restart lead at four bursts.
    if stream.next_due_ns == 0 || now.wrapping_sub(stream.next_due_ns) > window {
        let lead = u64::from(stream.buffer_size.min(4 * stream.burst)) * NS_PER_SECOND / rate;
        stream.next_due_ns = now.saturating_sub(lead);
    }
    stream.next_due_ns = stream.next_due_ns.wrapping_add(period);
}

#[unsafe(no_mangle)]
extern "C" fn luna_aaudio_resize(config: &Config, stream: &mut StreamState, requested: i32) -> i32 {
    if requested < 0 {
        return OUT_OF_RANGE;
    }
    let callback_frames = if config.data_cb == 0 {
        0
    } else {
        config.callback_frames
    };
    let minimum = (stream.burst as i32).max(callback_frames);
    stream.buffer_size = config.capacity.min(minimum.max(requested)) as u32;
    stream.buffer_size as i32
}

#[unsafe(no_mangle)]
extern "C" fn luna_aaudio_clear(stream: &mut StreamState) {
    stream.frames_read = stream.frames_read.wrapping_add(u64::from(stream.queued));
    stream.head = 0;
    stream.queued = 0;
    stream.phase = 0;
}

// The SVC supplies a readable buffer for the accepted frames in the negotiated format.
#[unsafe(no_mangle)]
unsafe extern "C" fn luna_aaudio_enqueue(
    config: &Config,
    stream: &mut StreamState,
    data: *const u8,
    frames: u32,
) -> i32 {
    let frames = frames.min(luna_aaudio_available(stream));
    if frames == 0 {
        return 0;
    }
    if data.is_null() {
        return NULL_POINTER;
    }
    let channels = config.channels as usize;
    let capacity = config.capacity as usize;
    let width = luna_aaudio_sample_bytes(config) as usize;
    let pcm = unsafe { slice::from_raw_parts_mut(stream.pcm, capacity * channels) };
    let source = unsafe { slice::from_raw_parts(data, frames as usize * channels * width) };
    for (i, frame) in source.chunks_exact(channels * width).enumerate() {
        let start = ((stream.head as usize + stream.queued as usize + i) % capacity) * channels;
        for (sample, bytes) in pcm[start..start + channels]
            .iter_mut()
            .zip(frame.chunks_exact(width))
        {
            *sample = sample_to_pcm(config.format, bytes);
        }
    }
    stream.queued += frames;
    stream.frames_written = stream.frames_written.wrapping_add(u64::from(frames));
    frames as i32
}

// A non-null output contains frames * output_channels samples. Preview leaves the queue untouched.
#[unsafe(no_mangle)]
unsafe extern "C" fn luna_aaudio_mix(
    config: &Config,
    stream: &mut StreamState,
    output: *mut i32,
    frames: u32,
    output_rate: u32,
    output_channels: u32,
    advance: bool,
) -> u32 {
    if output_rate == 0 || output_channels == 0 || stream.queued == 0 {
        return 0;
    }
    let capacity = config.capacity as u32;
    let channels = config.channels as usize;
    let pcm = unsafe { slice::from_raw_parts(stream.pcm, capacity as usize * channels) };
    let mut remainder = stream.phase;
    let mut left = stream.queued;
    let mut pos = stream.head;
    let mut produced = 0;
    consume_frames(&mut pos, &mut left, &mut remainder, capacity, output_rate);
    while produced < frames && left != 0 {
        if !output.is_null() {
            let input = &pcm[pos as usize * channels..][..channels];
            for channel in 0..output_channels as usize {
                let sample = if output_channels == 1 && channels > 1 {
                    input.iter().map(|&sample| i32::from(sample)).sum::<i32>() / channels as i32
                } else {
                    i32::from(input[channel % channels])
                };
                let dest = unsafe {
                    &mut *output.add(produced as usize * output_channels as usize + channel)
                };
                *dest = dest.wrapping_add(sample);
            }
        }
        produced += 1;
        remainder = remainder.wrapping_add(config.sample_rate as u32);
        consume_frames(&mut pos, &mut left, &mut remainder, capacity, output_rate);
    }
    if advance {
        stream.frames_read = stream
            .frames_read
            .wrapping_add(u64::from(stream.queued - left));
        stream.head = pos;
        stream.queued = left;
        stream.phase = remainder;
    }
    produced
}

fn validate(config: &Config) -> Result<(), i32> {
    if !matches!(config.direction, 0 | 1)
        || !matches!(config.sharing, 0 | 1)
        || !matches!(config.performance, 10..=12)
        || !matches!(config.usage, 0..=6 | 10..=14 | 16 | 1000..=1003)
        || !matches!(config.content_type, 0..=4)
        || !matches!(config.input_preset, 0 | 1 | 5..=7 | 9 | 10)
    {
        return Err(ILLEGAL);
    }
    if !(0..=32).contains(&config.channels)
        || config.capacity < 0
        || config.device < 0
        || !(0..=1024 * 1024).contains(&config.callback_frames)
    {
        return Err(OUT_OF_RANGE);
    }
    if !(0..=4).contains(&config.format) {
        return Err(INVALID_FORMAT);
    }
    if !matches!(config.sample_rate, 0 | 8000..=1600000) {
        return Err(INVALID_RATE);
    }
    Ok(())
}

fn consume_frames(pos: &mut u32, left: &mut u32, remainder: &mut u32, capacity: u32, rate: u32) {
    let count = (*left).min(*remainder / rate);
    *remainder -= count * rate;
    *pos = (*pos + count) % capacity;
    *left -= count;
}

fn sample_to_pcm(format: i32, bytes: &[u8]) -> i16 {
    match format {
        1 => i16::from_ne_bytes([bytes[0], bytes[1]]),
        2 => {
            let sample = f32::from_ne_bytes([bytes[0], bytes[1], bytes[2], bytes[3]]);
            if sample.is_nan() {
                return 0;
            }
            if sample <= -1.0 {
                return i16::MIN;
            }
            if sample >= 1.0 {
                return i16::MAX;
            }
            cmp::min(i16::MAX as c_long, unsafe { lrintf(sample * 32768.0) }) as i16
        }
        3 => i16::from_le_bytes([bytes[1], bytes[2]]),
        _ => (i32::from_ne_bytes([bytes[0], bytes[1], bytes[2], bytes[3]]) >> 16) as i16,
    }
}
