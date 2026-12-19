#include "luna_window_fit.h"
#include <assert.h>
#include <stdio.h>

int main(void)
{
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
