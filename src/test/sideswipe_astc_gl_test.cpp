#include <EGL/egl.h>
#include <GLES3/gl3.h>
#include "luna_astc.h"
#include <cassert>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <map>
#include <new>
#include <vector>

static std::map<uint32_t, uint32_t> g_gl_bound_bufs;
static GLenum guest_error;
static void guest_gl_set_error(GLenum error) { guest_error = error; }
static auto pfn_glMapBufferRange = glMapBufferRange;
static auto pfn_glUnmapBuffer = glUnmapBuffer;
static auto pfn_glGetIntegerv = glGetIntegerv;
static auto pfn_glPixelStorei = glPixelStorei;
static auto pfn_glBindBuffer = glBindBuffer;
#include "luna_astc_upload.h"

int main()
{
  EGLDisplay display = eglGetDisplay(EGL_DEFAULT_DISPLAY);
  EGLint major, minor;
  assert(display != EGL_NO_DISPLAY && eglInitialize(display, &major, &minor));
  assert(eglBindAPI(EGL_OPENGL_ES_API));
  const EGLint config_attrs[] = {EGL_SURFACE_TYPE, EGL_PBUFFER_BIT, EGL_RENDERABLE_TYPE,
                                 EGL_OPENGL_ES3_BIT, EGL_RED_SIZE, 8, EGL_GREEN_SIZE, 8,
                                 EGL_BLUE_SIZE, 8, EGL_ALPHA_SIZE, 8, EGL_NONE};
  EGLConfig config;
  EGLint count;
  assert(eglChooseConfig(display, config_attrs, &config, 1, &count) && count == 1);
  const EGLint surface_attrs[] = {EGL_WIDTH, 4, EGL_HEIGHT, 4, EGL_NONE};
  EGLSurface surface = eglCreatePbufferSurface(display, config, surface_attrs);
  const EGLint context_attrs[] = {EGL_CONTEXT_CLIENT_VERSION, 3, EGL_NONE};
  EGLContext context = eglCreateContext(display, config, EGL_NO_CONTEXT, context_attrs);
  assert(surface != EGL_NO_SURFACE && context != EGL_NO_CONTEXT);
  assert(eglMakeCurrent(display, surface, surface, context));
  std::printf("GLES renderer: %s\n", (const char *)glGetString(GL_RENDERER));

  GLuint texture, buffer, framebuffer;
  glGenTextures(1, &texture);
  glBindTexture(GL_TEXTURE_2D, texture);
  glTexStorage2D(GL_TEXTURE_2D, 1, GL_RGBA8, 4, 4);
  glGenBuffers(1, &buffer);
  glBindBuffer(GL_PIXEL_UNPACK_BUFFER, buffer);
  const uint8_t compressed[] = {0,0,0,0,0,0,0,0,
    0xFC,0xFD,0xFF,0xFF,0xFF,0xFF,0xFF,0xFF,
    0xFF,0xFF,0x00,0x00,0xFF,0xFF,0xFF,0xFF};
  glBufferData(GL_PIXEL_UNPACK_BUFFER, sizeof compressed, compressed, GL_STATIC_DRAW);
  g_gl_bound_bufs[GL_PIXEL_UNPACK_BUFFER] = buffer;
  const GLint values[] = {8, 9, 2, 3, 10, 1};
  for (unsigned i = 0; i < 6; ++i) glPixelStorei(GlAstcUpload::names[i], values[i]);
  assert(glGetError() == GL_NO_ERROR);
  {
    GlAstcUpload upload;
    assert(upload.decode(0x93B0, 4, 4, 1, 16, (void *)8));
    glTexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 4, 4, GL_RGBA, GL_UNSIGNED_BYTE, upload.rgba.data());
    assert(glGetError() == GL_NO_ERROR);
  }
  GLint actual;
  glGetIntegerv(GL_PIXEL_UNPACK_BUFFER_BINDING, &actual);
  assert((GLuint)actual == buffer);
  for (unsigned i = 0; i < 6; ++i) {
    glGetIntegerv(GlAstcUpload::names[i], &actual);
    assert(actual == values[i]);
  }
  assert(guest_error == 0 && glGetError() == GL_NO_ERROR);
  glGenFramebuffers(1, &framebuffer);
  glBindFramebuffer(GL_FRAMEBUFFER, framebuffer);
  glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
  assert(glCheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE);
  uint8_t pixels[4 * 4 * 4];
  glReadPixels(0, 0, 4, 4, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
  assert(glGetError() == GL_NO_ERROR);
  for (unsigned i = 0; i < sizeof pixels; i += 4)
    assert(pixels[i] == 255 && pixels[i + 1] == 0 && pixels[i + 2] == 255 && pixels[i + 3] == 255);

  const uint8_t layer_data[] = {
    0xFC,0xFD,0xFF,0xFF,0xFF,0xFF,0xFF,0xFF, 0xFF,0xFF,0,0,0xFF,0xFF,0xFF,0xFF,
    0xFC,0xFD,0xFF,0xFF,0xFF,0xFF,0xFF,0xFF, 0,0,0xFF,0xFF,0,0,0xFF,0xFF
  };
  glBufferData(GL_PIXEL_UNPACK_BUFFER, sizeof layer_data, layer_data, GL_STATIC_DRAW);
  GLuint array_texture;
  glGenTextures(1, &array_texture);
  glBindTexture(GL_TEXTURE_2D_ARRAY, array_texture);
  glTexStorage3D(GL_TEXTURE_2D_ARRAY, 1, GL_RGBA8, 4, 4, 2);
  {
    GlAstcUpload upload;
    assert(upload.decode(0x93B0, 4, 4, 2, sizeof layer_data, nullptr));
    glTexSubImage3D(GL_TEXTURE_2D_ARRAY, 0, 0, 0, 0, 4, 4, 2,
                    GL_RGBA, GL_UNSIGNED_BYTE, upload.rgba.data());
    assert(glGetError() == GL_NO_ERROR);
  }
  for (int layer = 0; layer < 2; ++layer) {
    glFramebufferTextureLayer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, array_texture, 0, layer);
    assert(glCheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE);
    glReadPixels(0, 0, 4, 4, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
    assert(glGetError() == GL_NO_ERROR);
    for (unsigned i = 0; i < sizeof pixels; i += 4) {
      assert(pixels[i] == (layer ? 0 : 255));
      assert(pixels[i + 1] == (layer ? 255 : 0));
      assert(pixels[i + 2] == (layer ? 0 : 255));
      assert(pixels[i + 3] == 255);
    }
  }

  FILE *fixture = std::fopen("src/dependencies/astc-encoder/Test/Data/Tiles/ldr.astc", "rb");
  assert(fixture);
  uint8_t file_data[80];
  assert(std::fread(file_data, 1, sizeof file_data, fixture) == sizeof file_data);
  assert(std::fclose(fixture) == 0);
  const uint8_t expected_header[] = {0x13,0xAB,0xA1,0x5C,4,4,1,8,0,0,8,0,0,1,0,0};
  assert(std::memcmp(file_data, expected_header, sizeof expected_header) == 0);
  std::vector<uint8_t> expected_pixels;
  assert(luna_astc_decode(0x93B0, 8, 8, 1, file_data + 16, 64, expected_pixels));
  bool varied = false;
  for (size_t i = 4; i < expected_pixels.size(); i += 4)
    if (std::memcmp(expected_pixels.data(), expected_pixels.data() + i, 4)) varied = true;
  assert(varied);
  glBufferData(GL_PIXEL_UNPACK_BUFFER, 64, file_data + 16, GL_STATIC_DRAW);
  GLuint fixture_texture;
  glGenTextures(1, &fixture_texture);
  glBindTexture(GL_TEXTURE_2D, fixture_texture);
  glTexStorage2D(GL_TEXTURE_2D, 1, GL_RGBA8, 8, 8);
  {
    GlAstcUpload upload;
    assert(upload.decode(0x93B0, 8, 8, 1, 64, nullptr));
    glTexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 8, 8, GL_RGBA, GL_UNSIGNED_BYTE, upload.rgba.data());
    assert(glGetError() == GL_NO_ERROR);
  }
  glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, fixture_texture, 0);
  assert(glCheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE);
  uint8_t fixture_pixels[8 * 8 * 4];
  glReadPixels(0, 0, 8, 8, GL_RGBA, GL_UNSIGNED_BYTE, fixture_pixels);
  assert(glGetError() == GL_NO_ERROR);
  assert(std::memcmp(fixture_pixels, expected_pixels.data(), sizeof fixture_pixels) == 0);

  const uint8_t srgb_data[] = {0xFC,0xFD,0xFF,0xFF,0xFF,0xFF,0xFF,0xFF,
                               0x80,0x80,0x40,0x40,0xC0,0xC0,0xFF,0xFF};
  glBufferData(GL_PIXEL_UNPACK_BUFFER, sizeof srgb_data, srgb_data, GL_STATIC_DRAW);
  GLuint cube;
  glGenTextures(1, &cube);
  glBindTexture(GL_TEXTURE_CUBE_MAP, cube);
  glTexStorage2D(GL_TEXTURE_CUBE_MAP, 3, GL_SRGB8_ALPHA8, 6, 6);
  uint8_t cube_pixels[6 * 6 * 4];
  for (unsigned face = 0; face < 6; ++face) {
    for (int level = 0; level < 3; ++level) {
      const int size = 6 >> level;
      {
        GlAstcUpload upload;
        assert(upload.decode(0x93D4, size, size, 1, sizeof srgb_data, nullptr));
        glTexSubImage2D(GL_TEXTURE_CUBE_MAP_POSITIVE_X + face, level, 0, 0, size, size,
                        GL_RGBA, GL_UNSIGNED_BYTE, upload.rgba.data());
        assert(glGetError() == GL_NO_ERROR);
      }
      glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0,
                             GL_TEXTURE_CUBE_MAP_POSITIVE_X + face, cube, level);
      assert(glCheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE);
      glReadPixels(0, 0, size, size, GL_RGBA, GL_UNSIGNED_BYTE, cube_pixels);
      assert(glGetError() == GL_NO_ERROR);
      for (int i = 0; i < size * size * 4; i += 4)
        assert(cube_pixels[i] == 128 && cube_pixels[i + 1] == 64 && cube_pixels[i + 2] == 192 && cube_pixels[i + 3] == 255);
    }
  }
  glGetIntegerv(GL_PIXEL_UNPACK_BUFFER_BINDING, &actual);
  assert((GLuint)actual == buffer);
  for (unsigned i = 0; i < 6; ++i) {
    glGetIntegerv(GlAstcUpload::names[i], &actual);
    assert(actual == values[i]);
  }
  glDeleteTextures(1, &cube);
  glDeleteTextures(1, &fixture_texture);
  glDeleteTextures(1, &array_texture);
  glDeleteFramebuffers(1, &framebuffer);
  glDeleteBuffers(1, &buffer);
  glDeleteTextures(1, &texture);
  eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT);
  eglDestroyContext(display, context);
  eglDestroySurface(display, surface);
  eglTerminate(display);
  std::puts("ASTC PBO upload and state restoration passed on GLES");
}
