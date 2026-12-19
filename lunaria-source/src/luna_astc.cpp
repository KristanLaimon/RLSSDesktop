#include "luna_astc.h"
#include "astcenc.h"

#include <array>
#include <limits>

bool luna_astc_format(uint32_t format, unsigned &block_x, unsigned &block_y, bool &srgb)
{
  static constexpr unsigned blocks[][2] = {
    {4,4}, {5,4}, {5,5}, {6,5}, {6,6}, {8,5}, {8,6},
    {8,8}, {10,5}, {10,6}, {10,8}, {10,10}, {12,10}, {12,12}
  };
  unsigned index;
  if (format >= 0x93B0 && format <= 0x93BD) {
    index = format - 0x93B0;
    srgb = false;
  } else if (format >= 0x93D0 && format <= 0x93DD) {
    index = format - 0x93D0;
    srgb = true;
  } else return false;
  block_x = blocks[index][0];
  block_y = blocks[index][1];
  return true;
}

bool luna_astc_decode(uint32_t format, int width, int height, int layers,
                      const void *input, size_t input_size, std::vector<uint8_t> &rgba)
{
  unsigned bx, by;
  bool srgb;
  if (!luna_astc_format(format, bx, by, srgb) || width <= 0 || height <= 0 ||
      layers <= 0 || !input) return false;
  const size_t w = (size_t)width, h = (size_t)height, d = (size_t)layers;
  const size_t max = std::numeric_limits<size_t>::max();
  const size_t blocks_x = (w + bx - 1) / bx, blocks_y = (h + by - 1) / by;
  if (blocks_x > max / blocks_y || blocks_x * blocks_y > max / d ||
      blocks_x * blocks_y * d > max / 16 ||
      input_size != blocks_x * blocks_y * d * 16 ||
      w > max / h || w * h > max / d || w * h * d > max / 4) return false;

  struct contexts {
    std::array<astcenc_context *, 28> values{};
    ~contexts() { for (auto *value : values) if (value) astcenc_context_free(value); }
  };
  static thread_local contexts cache;
  const size_t index = (srgb ? 14 : 0) + (format - (srgb ? 0x93D0 : 0x93B0));
  astcenc_context *&context = cache.values[index];
  if (!context) {
    astcenc_config config;
    if (astcenc_config_init(srgb ? ASTCENC_PRF_LDR_SRGB : ASTCENC_PRF_LDR,
                            bx, by, 1, ASTCENC_PRE_FASTEST,
                            ASTCENC_FLG_DECOMPRESS_ONLY, &config) != ASTCENC_SUCCESS ||
        astcenc_context_alloc(&config, 1, &context, nullptr) != ASTCENC_SUCCESS)
      return false;
  }
  rgba.resize(w * h * d * 4);
  const astcenc_swizzle swizzle{ASTCENC_SWZ_R, ASTCENC_SWZ_G, ASTCENC_SWZ_B, ASTCENC_SWZ_A};
  const size_t bytes_per_layer = blocks_x * blocks_y * 16;
  for (size_t i = 0; i < d; ++i) {
    void *slice = rgba.data() + i * w * h * 4;
    astcenc_image image{w, h, 1, ASTCENC_TYPE_U8, &slice, 0};
    if (astcenc_decompress_image(context,
          static_cast<const uint8_t *>(input) + i * bytes_per_layer, bytes_per_layer,
          &image, &swizzle, 0) != ASTCENC_SUCCESS) return false;
  }
  return true;
}
