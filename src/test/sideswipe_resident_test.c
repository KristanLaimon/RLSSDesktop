#define LUNARIA_SYMLINK_NATIVE
#include "lunaria_os.h"
#include <assert.h>
#include <stdio.h>

int main(void)
{
  size_t resident = luna_os_process_resident_bytes();
  assert(resident > 0);
  assert(resident <= luna_os_peak_rss_kb() * 1024);
  puts("Windows process working set is available without a page scan");
}
