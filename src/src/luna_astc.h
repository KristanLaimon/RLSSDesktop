#ifndef LUNA_ASTC_H
#define LUNA_ASTC_H

#include <cstddef>
#include <cstdint>
#include <vector>

/* GL_KHR_texture_compression_astc_ldr 2D formats, including sRGB. */
bool luna_astc_format(uint32_t format, unsigned &block_x, unsigned &block_y, bool &srgb);
bool luna_astc_decode(uint32_t format, int width, int height, int layers,
                      const void *input, size_t input_size, std::vector<uint8_t> &rgba);

#endif
