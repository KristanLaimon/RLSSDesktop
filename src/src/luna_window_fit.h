#pragma once
#include <stdint.h>
#include <stdio.h>

struct luna_window_fit { int x, y, width, height; };

struct luna_window_aspect { int width, height; };

static inline struct luna_window_aspect luna_parse_window_aspect(const char *value)
{
  struct luna_window_aspect aspect = {0, 0};
  int width, height;
  char trailing;
  if (value && sscanf(value, "%2d:%2d%c", &width, &height, &trailing) == 2 &&
      width > 0 && height > 0) {
    aspect.width = width;
    aspect.height = height;
  }
  return aspect;
}

static inline struct luna_window_fit luna_fit_window(int width, int height,
                                                      int aspect_width, int aspect_height)
{
  struct luna_window_fit fit = {0, 0, width, height};
  if (width <= 0 || height <= 0 || aspect_width <= 0 || aspect_height <= 0)
    return fit;
  if ((int64_t)width * aspect_height > (int64_t)height * aspect_width) {
    fit.width = (int)((int64_t)height * aspect_width / aspect_height);
    fit.x = (width - fit.width) / 2;
  } else {
    fit.height = (int)((int64_t)width * aspect_height / aspect_width);
    fit.y = (height - fit.height) / 2;
  }
  return fit;
}
