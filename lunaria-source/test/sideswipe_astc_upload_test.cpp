#include "luna_astc.h"
#include <cassert>
#include <cstdint>
#include <cstdio>
#include <map>
#include <new>
#include <vector>

using GLenum = unsigned;
using GLuint = unsigned;
using GLint = int;
using GLsizei = int;
constexpr GLenum GL_INVALID_VALUE = 0x501, GL_INVALID_OPERATION = 0x502, GL_OUT_OF_MEMORY = 0x505;
static std::map<uint32_t, uint32_t> g_gl_bound_bufs;
static std::map<GLenum, GLint> unpack;
static GLenum error_code;
static GLuint host_pbo;
static bool mapped, fail_unmap;
static const uint8_t blocks[] = {
  0,0,0,0,0,0,0,0,
  0xFC,0xFD,0xFF,0xFF,0xFF,0xFF,0xFF,0xFF,
  0xFF,0xFF,0x00,0x00,0xFF,0xFF,0xFF,0xFF
};
static void guest_gl_set_error(GLenum error) { error_code = error; }
static void *pfn_glMapBufferRange(GLenum, intptr_t offset, intptr_t length, unsigned)
{
  if (offset < 0 || length < 0 || (size_t)offset + (size_t)length > sizeof blocks) return nullptr;
  mapped = true;
  return const_cast<uint8_t *>(blocks) + offset;
}
static unsigned char pfn_glUnmapBuffer(GLenum) { assert(mapped); mapped = false; return !fail_unmap; }
static void pfn_glGetIntegerv(GLenum name, GLint *value) { *value = unpack[name]; }
static void pfn_glPixelStorei(GLenum name, GLint value) { unpack[name] = value; }
static void pfn_glBindBuffer(GLenum, GLuint buffer) { host_pbo = buffer; }

#include "luna_astc_upload.h"

int main()
{
  for (unsigned i = 0; i < 6; ++i) unpack[GlAstcUpload::names[i]] = (GLint)i + 2;
  const auto initial = unpack;
  g_gl_bound_bufs[0x88EC] = host_pbo = 7;
  {
    GlAstcUpload upload;
    assert(upload.decode(0x93B0, 4, 4, 1, 16, (void *)8));
    assert(!mapped && host_pbo == 0 && g_gl_bound_bufs[0x88EC] == 7);
    assert(upload.rgba.size() == 64 && upload.rgba[0] == 255 && upload.rgba[1] == 0);
    for (unsigned i = 0; i < 6; ++i)
      assert(unpack[GlAstcUpload::names[i]] == (i == 0 ? 1 : 0));
  }
  assert(host_pbo == 7 && unpack == initial);
  {
    GlAstcUpload upload;
    assert(!upload.decode(0x93B0, 4, 4, 1, 16, (void *)100));
    assert(error_code == GL_INVALID_OPERATION && host_pbo == 7 && unpack == initial);
  }
  {
    GlAstcUpload upload;
    assert(!upload.decode(0x93B0, 4, 4, 1, 15, (void *)8));
    assert(!mapped && error_code == GL_INVALID_VALUE && host_pbo == 7 && unpack == initial);
  }
  fail_unmap = true;
  {
    GlAstcUpload upload;
    assert(!upload.decode(0x93B0, 4, 4, 1, 16, (void *)8));
    assert(!mapped && error_code == GL_INVALID_OPERATION && host_pbo == 7 && unpack == initial);
  }
  fail_unmap = false;
  error_code = 0;
  g_gl_bound_bufs[0x88EC] = host_pbo = 0;
  {
    GlAstcUpload upload;
    assert(upload.decode(0x93B0, 4, 4, 1, 16, blocks + 8));
  }
  assert(error_code == 0 && host_pbo == 0 && unpack == initial);
  std::puts("ASTC PBO and unpack state restoration passed");
}
