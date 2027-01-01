#define _GNU_SOURCE
#include "luna_epic_browser.h"
#include "lunaria_os.h"
#include <stdio.h>
#include <string.h>
#include <unistd.h>

int main(void)
{
  const char *scheme = "eos.0123456789abcdef0123456789abcdef";
  if (luna_os_open_https("http://example.test/")) return 1;
  if (!luna_os_open_https("https://accounts.epicgames.com/test")) return 1;
  if (!luna_epic_return_begin(scheme)) return 1;
  if (!luna_epic_return_begin(scheme)) return 1;
  if (luna_epic_return_begin("eos.11111111111111111111111111111111")) return 1;
  puts("READY");
  fflush(stdout);
  for (int i = 0; i < 200; ++i) {
    char uri[LUNA_EPIC_URI_MAX];
    if (luna_epic_return_take(uri))
      return strcmp(uri, "eos.0123456789abcdef0123456789abcdef://return?code=test") != 0;
    usleep(50000);
  }
  luna_epic_return_end();
  return 1;
}
