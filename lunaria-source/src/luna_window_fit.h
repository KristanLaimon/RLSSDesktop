#pragma once

struct luna_window_fit { int x, y, width, height; };
struct luna_window_aspect { int width, height; };

#ifdef __cplusplus
extern "C" {
#endif
struct luna_window_aspect luna_parse_window_aspect(const char *value);
struct luna_window_fit luna_fit_window(int width, int height, int aspect_width, int aspect_height);
#ifdef __cplusplus
}
#endif
