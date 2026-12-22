#ifndef LUNA_ASTC_H
#define LUNA_ASTC_H

#include <cstddef>
#include <cstdint>
#include <vector>
#include "astcenc.h"

/* GL_KHR_texture_compression_astc_ldr 2D formats, including sRGB. */
struct luna_astc_decoder {
  decltype(&astcenc_config_init) config_init;
  decltype(&astcenc_context_alloc) context_alloc;
  decltype(&astcenc_context_free) context_free;
  decltype(&astcenc_decompress_image) decompress;
  size_t config_size, config_align;
};

extern "C" bool luna_astc_gl_format(uint32_t, unsigned *, unsigned *, bool *);
extern "C" size_t luna_astc_rgba_size(uint32_t, int, int, int, size_t);
extern "C" bool luna_astc_decode_rgba(uint32_t, int, int, int, const void *, size_t,
                                     void *, size_t, const luna_astc_decoder *);

inline bool luna_astc_format(uint32_t format, unsigned &block_x, unsigned &block_y, bool &srgb)
{
  return luna_astc_gl_format(format, &block_x, &block_y, &srgb);
}

inline bool luna_astc_decode(uint32_t format, int width, int height, int layers,
                             const void *input, size_t input_size, std::vector<uint8_t> &rgba)
{
  if (!input) return false;
  const size_t size = luna_astc_rgba_size(format, width, height, layers, input_size);
  if (!size) return false;
  rgba.resize(size);
  static const luna_astc_decoder baseline = {
    astcenc_config_init, astcenc_context_alloc, astcenc_context_free, astcenc_decompress_image,
    sizeof(astcenc_config), alignof(astcenc_config)
  };
  return luna_astc_decode_rgba(format, width, height, layers, input, input_size,
                              rgba.data(), rgba.size(), &baseline);
}

#endif
