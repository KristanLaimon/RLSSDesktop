#define LUNARIA_SYMLINK_NATIVE
#include "lunaria_os.h"
#include <assert.h>
#include <stdio.h>
#include <time.h>
int main(void) {
  luna_os_setenv("TZ", "Asia/Tokyo", 1);
  for(int local=0; local<2; ++local) {
    uint64_t start=luna_os_monotonic_ns();
    for(int k=0;k<20;++k) {
      int64_t offset;
      struct tm date;
      assert(luna_os_time_break(INT64_C(1704067200)+k,local,&date,&offset)==0);
      assert(date.tm_hour==9*local && date.tm_sec==k && offset==local*32400);
    }
    printf("20 %s calls %.3fms\n",local?"local":"UTC",(luna_os_monotonic_ns()-start)/1e6);
  }
}
