#include "aaudio_stream.h"
#include <cassert>
#include <cstdio>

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
  puts("AAudio callback cadence, jitter and restart passed");
}
