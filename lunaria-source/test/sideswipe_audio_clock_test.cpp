#include "aaudio_stream.h"
#include <cassert>
#include <cstdio>
#include <limits>
#include <utility>

int main()
{
  luna_aaudio::Stream stream;
  assert(stream.negotiate() == 0);
  assert(stream.sample_rate == 48000 && stream.callback_frames == 480);
  constexpr uint64_t start = 1000000000;
  unsigned callbacks = 0;
  // A Windows scheduler waking every 15.625 ms still owes 100 callbacks/s.
  for (unsigned tick = 0; tick < 64 * 20; ++tick) {
    uint64_t now = start + tick * 15625000ull;
    unsigned count = 0;
    while (stream.next_due_ns <= now) {
      stream.advance_callback_clock(now);
      ++callbacks;
      assert(++count <= 5);
    }
    assert(tick == 0 || count <= 2);
  }
  assert(callbacks == 2003);
  // Resuming after a long stall must not enqueue seconds of old callbacks.
  uint64_t resumed = start + 30000000000ull;
  stream.advance_callback_clock(resumed);
  assert(stream.next_due_ns == resumed - 30000000ull);
  assert(stream.resize(480) == 480);
  stream.next_due_ns = 0;
  stream.advance_callback_clock(resumed);
  assert(stream.next_due_ns == resumed);

  luna_aaudio::Config config;
  config.channels = 2;
  config.format = 1;
  config.sample_rate = 24000;
  luna_aaudio::Stream source(config);
  assert(source.negotiate() == luna_aaudio::ok);
  luna_aaudio::Stream queue(std::move(source));
  int16_t stereo[] = {100, -40, -100, -60};
  assert(queue.enqueue(stereo, 2) == 2);
  int32_t mixed[4] = {};
  assert(queue.mix(mixed, 4, 48000, 1, false) == 4);
  assert(mixed[0] == 30 && mixed[1] == 30 && mixed[2] == -80 && mixed[3] == -80);
  assert(queue.frames_read == 0 && queue.queued == 2);
  assert(queue.mix(nullptr, 4, 48000, 1, true) == 4);
  assert(queue.frames_read == 2 && queue.queued == 0);

  config.channels = 1;
  config.format = 2;
  luna_aaudio::Stream floats(config);
  assert(floats.negotiate() == luna_aaudio::ok);
  float samples[] = {-2.f, 0.5f, 2.f, std::numeric_limits<float>::quiet_NaN()};
  assert(floats.enqueue(samples, 4) == 4);
  int32_t converted[4] = {};
  assert(floats.mix(converted, 4, 24000, 1, true) == 4);
  assert(converted[0] == -32768 && converted[1] == 16384 &&
         converted[2] == 32767 && converted[3] == 0);
  puts("AAudio callback cadence, restart, PCM preview and consumption passed");
}
