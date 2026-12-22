/* SPDX-License-Identifier: MPL-2.0 */
#pragma once

#include <stdbool.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

struct luna_frame_sample {
  uint64_t index, interval_ns;
  uint64_t batch_present_ns, batch_period_ns, batch_p95_ns, batch_worst_ns;
  uint32_t batch_count;
  bool batch_all_ok;
};

void luna_wait_for_direct_present(void);
void luna_record_present(uint64_t start_ns, uint64_t end_ns, bool ok, struct luna_frame_sample *sample);

#ifdef _WIN32
void *luna_high_resolution_timer_create(void);
bool luna_high_resolution_timer_arm(void *timer, uint64_t duration_ns);
#endif

#ifdef __cplusplus
}
#endif
