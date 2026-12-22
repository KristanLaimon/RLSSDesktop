#include "luna_window_fit.h"
#include <assert.h>
#include <stdio.h>

int main(void)
{
  struct luna_window_aspect aspect = luna_parse_window_aspect("5:4");
  assert(aspect.width == 5 && aspect.height == 4);
  struct luna_window_fit locked = luna_fit_window(1280, 720, aspect.width, aspect.height);
  assert(locked.width == 900 && locked.height == 720);
  aspect = luna_parse_window_aspect("4:3");
  locked = luna_fit_window(1280, 720, aspect.width, aspect.height);
  assert(locked.width == 960 && locked.height == 720);
  assert(!luna_parse_window_aspect(NULL).width);
  assert(!luna_parse_window_aspect("").width);
  assert(!luna_parse_window_aspect("16:0").width);
  assert(!luna_parse_window_aspect("16:9junk").width);
  assert(!luna_parse_window_aspect("100:9").width);
  assert(!luna_parse_window_aspect("16:9:1").width);
  assert(luna_parse_window_aspect(" 16: +9").height == 9);
  assert(luna_fit_window(2000000000, 1000000000, 16, 9).width == 1777777777);
  struct luna_window_fit fit = luna_fit_window(1024, 576, 16, 9);
  assert(fit.x == 0 && fit.y == 0 && fit.width == 1024 && fit.height == 576);
  fit = luna_fit_window(1920, 1000, 16, 9);
  assert(fit.x == 71 && fit.y == 0 && fit.width == 1777 && fit.height == 1000);
  fit = luna_fit_window(1280, 900, 16, 9);
  assert(fit.x == 0 && fit.y == 90 && fit.width == 1280 && fit.height == 720);
  fit = luna_fit_window(0, 0, 16, 9);
  assert(fit.width == 0 && fit.height == 0);
  puts("Window fit preserves the aspect ratio in normal and maximized dimensions");
}
