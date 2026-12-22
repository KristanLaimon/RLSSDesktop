/*
 * Copyright © 2026 Yuichiro Nakada / Project Lunaria
 *
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at https://mozilla.org/MPL/2.0/.
 */

/*
 * AAudio's per-builder configuration and owned PCM stream buffer.
 * * Android 12 contracts: frameworks/av/media/libaaudio/{include/aaudio/AAudio.h,
 * * src/core/AudioStreamBuilder.cpp,src/core/AAudioStreamParameters.cpp}.
 * * The desktop sink is shared PCM output; exclusive/MMAP/low-latency requests
 * * are hints and never reported as negotiated capabilities of that sink.
 */
#pragma once
#include <utility>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <limits>
#include <vector>

namespace luna_aaudio {
enum Result : int32_t { ok=0,disconnected=-899,illegal=-898,internal=-896,
                        invalid_state=-895,invalid_handle=-892,unimplemented=-890,unavailable=-889,
                        no_handles=-888,no_memory=-887,null_pointer=-886,timeout=-885,
                        would_block=-884,invalid_format=-883,out_of_range=-882,no_service=-881,invalid_rate=-880
                      };
enum State : int32_t { open=2,starting=3,started=4,pausing=5,paused=6,
                       flushing=7,flushed=8,stopping=9,stopped=10,closing=11,closed=12,dead=13
                     };
struct Config {
  int32_t direction=0,channels=0,format=0,sample_rate=0,callback_frames=0;
  int32_t capacity=0,sharing=1,performance=10,device=0;
  int32_t usage=1,content_type=2,input_preset=6;
  uint64_t data_cb=0,user_data=0,error_cb=0,error_user=0;
};

struct StreamState {
  State state=open;
  uint32_t burst=0,buffer_size=0,worker_tid=0,callback_args=0;
  uint64_t next_due_ns=0,presentation_end_ns=0,frames_written=0,frames_read=0;
  bool callback_pending=false,underflow=false,drain_on_stop=false;
  int32_t xruns=0;
  uint32_t head=0,queued=0,phase=0;
  int16_t *pcm=nullptr;
};

extern "C" {
int luna_aaudio_negotiate(Config *, StreamState *);
void luna_aaudio_release(StreamState *);
bool luna_aaudio_playing(const StreamState *);
void luna_aaudio_update_state(StreamState *, uint64_t);
uint32_t luna_aaudio_sample_bytes(const Config *);
uint32_t luna_aaudio_available(const StreamState *);
void luna_aaudio_advance_clock(const Config *, StreamState *, uint64_t);
int luna_aaudio_resize(const Config *, StreamState *, int32_t);
void luna_aaudio_clear(StreamState *);
int luna_aaudio_enqueue(const Config *, StreamState *, const void *, uint32_t);
uint32_t luna_aaudio_mix(const Config *, StreamState *, int32_t *, uint32_t, uint32_t, uint32_t, bool);
}

struct Stream : Config, StreamState {
  explicit Stream(const Config &config=Config{}):Config(config) {}
  Stream(Stream &&other) noexcept : Config(other), StreamState(other) { other.pcm = nullptr; }
  ~Stream() { luna_aaudio_release(this); }
  int negotiate() { return luna_aaudio_negotiate(this, this); }
  bool playing() const { return luna_aaudio_playing(this); }
  void update_state(uint64_t now) { luna_aaudio_update_state(this, now); }
  unsigned sample_bytes() const { return luna_aaudio_sample_bytes(this); }
  uint32_t available() const { return luna_aaudio_available(this); }
  void advance_callback_clock(uint64_t now) { luna_aaudio_advance_clock(this, this, now); }
  int resize(int32_t requested) { return luna_aaudio_resize(this, this, requested); }
  void clear() { luna_aaudio_clear(this); }
  int enqueue(const void *data, uint32_t frames) { return luna_aaudio_enqueue(this, this, data, frames); }
  unsigned mix(int32_t *out, unsigned frames, unsigned rate, unsigned channels, bool advance) {
    return luna_aaudio_mix(this, this, out, frames, rate, channels, advance);
  }
};
}
