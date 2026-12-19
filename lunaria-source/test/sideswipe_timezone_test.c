#define LUNARIA_SYMLINK_NATIVE
#include "lunaria_os.h"
#include <assert.h>
#include <stdio.h>
#include <time.h>

static int32_t offset(const char *zone, int64_t milliseconds)
{
  struct tm result;
  int32_t seconds;
  char name[128];
  assert(luna_calendar_break(milliseconds, zone, &result, &seconds, name, sizeof name) == 0);
  return seconds;
}

int main(void)
{
  assert(offset("Asia/Tokyo", INT64_C(1704067200000)) == 9 * 3600);
  assert(offset("America/New_York", INT64_C(1704067200000)) == -5 * 3600);
  assert(offset("America/New_York", INT64_C(1719878400000)) == -4 * 3600);
  assert(offset("Asia/Tokyo", INT64_C(1719878400000)) == 9 * 3600);
  luna_calendar_scan_begin();
  luna_calendar_scan_begin();
  assert(offset("Asia/Tokyo", INT64_C(1704067200000)) == 9 * 3600);
  assert(offset("America/New_York", INT64_C(1719878400000)) == -4 * 3600);
  luna_calendar_scan_end();
  uint64_t start = luna_os_monotonic_ns();
  for (int i = 0; i < 47482; ++i)
    assert(offset("Asia/Tokyo", (int64_t)i * INT64_C(86400000)) == 9 * 3600);
  printf("47482 timezone conversions: %.3f ms\n", (luna_os_monotonic_ns() - start) / 1e6);
  luna_calendar_scan_end();
  /* Log timestamps alternate between UTC and the device zone outside a scan. */
  assert(luna_os_setenv("TZ", "America/New_York", 1) == 0);
  struct tm date;
  int64_t seconds;
  start = luna_os_monotonic_ns();
  for (int i = 0; i < 20; ++i) {
    const int64_t instant = INT64_C(1710053990) + i;
    assert(luna_os_time_break(instant, 0, &date, &seconds) == 0);
    assert(seconds == 0 && date.tm_hour == (i < 10 ? 6 : 7));
    assert(luna_os_time_break(instant, 1, &date, &seconds) == 0);
    assert(seconds == (i < 10 ? -5 : -4) * 3600 && date.tm_hour == (i < 10 ? 1 : 3));
    assert(date.tm_isdst == (i >= 10));
  }
  printf("20 UTC/local pairs: %.3f ms\n", (luna_os_monotonic_ns() - start) / 1e6);
  assert(luna_os_setenv("TZ", "Asia/Tokyo", 1) == 0);
  assert(luna_os_time_break(INT64_C(1710054000), 1, &date, &seconds) == 0);
  assert(seconds == 9 * 3600 && date.tm_hour == 16);
  /* Runtime rules must also change on a year boundary in the same zone. */
  assert(offset("America/New_York", INT64_C(1142121600000)) == -5 * 3600);
  assert(offset("America/New_York", INT64_C(1173657600000)) == -4 * 3600);
  assert(offset("America/New_York", INT64_C(1142121600000)) == -5 * 3600);
  puts("Timezone offsets and zone switching passed");
}
