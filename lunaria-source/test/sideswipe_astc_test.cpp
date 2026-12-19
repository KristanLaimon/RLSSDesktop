#include "luna_astc.h"
#include <cassert>
#include <cstdint>
#include <cstdio>
#include <vector>

int main()
{
  const uint8_t magenta[] = {
    0xFC,0xFD,0xFF,0xFF,0xFF,0xFF,0xFF,0xFF,
    0xFF,0xFF,0x00,0x00,0xFF,0xFF,0xFF,0xFF
  };
  std::vector<uint8_t> pixels;
  assert(luna_astc_decode(0x93B0, 4, 4, 1, magenta, sizeof magenta, pixels));
  assert(pixels.size() == 64);
  for (size_t i = 0; i < pixels.size(); i += 4) {
    assert(pixels[i] == 255 && pixels[i + 1] == 0 &&
           pixels[i + 2] == 255 && pixels[i + 3] == 255);
  }
  for (uint32_t index = 0; index < 14; ++index) {
    unsigned bx, by;
    bool srgb;
    assert(luna_astc_format(0x93B0 + index, bx, by, srgb) && !srgb);
    assert(luna_astc_decode(0x93B0 + index, bx, by, 1, magenta, sizeof magenta, pixels));
    assert(pixels.size() == bx * by * 4 && pixels[0] == 255 && pixels[1] == 0 && pixels[2] == 255);
    assert(luna_astc_format(0x93D0 + index, bx, by, srgb) && srgb);
    assert(luna_astc_decode(0x93D0 + index, bx, by, 1, magenta, sizeof magenta, pixels));
  }
  assert(luna_astc_decode(0x93D0, 3, 2, 1, magenta, sizeof magenta, pixels));
  assert(pixels.size() == 24);
  uint8_t layers[32];
  for (size_t i = 0; i < sizeof layers; ++i) layers[i] = magenta[i % sizeof magenta];
  assert(luna_astc_decode(0x93B0, 4, 4, 2, layers, sizeof layers, pixels));
  assert(pixels.size() == 128 && pixels[64] == 255 && pixels[65] == 0 && pixels[66] == 255);
  assert(!luna_astc_decode(0x93B0, 4, 4, 1, magenta, sizeof magenta - 1, pixels));
  assert(!luna_astc_decode(0x93B0, 0, 4, 1, magenta, sizeof magenta, pixels));
  assert(!luna_astc_decode(0x93AE, 4, 4, 1, magenta, sizeof magenta, pixels));
  const uint8_t invalid[16] = {};
  assert(!luna_astc_decode(0x93B0, 4, 4, 1, invalid, sizeof invalid, pixels));
  std::puts("ASTC decode and validation passed");
}
