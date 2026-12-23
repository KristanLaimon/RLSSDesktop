#ifndef LUNA_ASTC_UPLOAD_H
#define LUNA_ASTC_UPLOAD_H

#include <stdexcept>

/* GL entry points and the guest binding map are supplied by arm_exec.cpp. */
struct GlAstcUpload {
  std::vector<uint8_t> rgba;
  GLint state[6]{};
  GLuint pbo = 0;
  bool active = false;
  static constexpr GLenum names[6] = {0x0CF5, 0x0CF2, 0x0CF3, 0x0CF4, 0x806E, 0x806D};
  bool decode(GLenum format, int w, int h, int layers, GLsizei size, const void *data)
  {
    if (size <= 0) { guest_gl_set_error(GL_INVALID_VALUE); return false; }
    pbo = g_gl_bound_bufs[0x88ECu];
    const void *source = data;
    if (pbo) {
      source = pfn_glMapBufferRange(0x88ECu, (intptr_t)(uintptr_t)data, size, 1);
      if (!source) { guest_gl_set_error(GL_INVALID_OPERATION); return false; }
    }
    bool ok = false, out_of_memory = false;
    try { ok = luna_astc_decode(format, w, h, layers, source, (size_t)size, rgba); }
    catch (const std::bad_alloc &) { out_of_memory = true; }
    catch (const std::length_error &) { out_of_memory = true; }
    if (pbo && !pfn_glUnmapBuffer(0x88ECu)) {
      guest_gl_set_error(GL_INVALID_OPERATION);
      return false;
    }
    if (!ok) {
      guest_gl_set_error(out_of_memory ? GL_OUT_OF_MEMORY : GL_INVALID_VALUE);
      return false;
    }
    for (unsigned i = 0; i < 6; ++i) {
      pfn_glGetIntegerv(names[i], &state[i]);
      pfn_glPixelStorei(names[i], i == 0 ? 1 : 0);
    }
    if (pbo) pfn_glBindBuffer(0x88ECu, 0);
    active = true;
    return true;
  }
  ~GlAstcUpload() {
    if (!active) return;
    for (unsigned i = 0; i < 6; ++i) pfn_glPixelStorei(names[i], state[i]);
    if (pbo) pfn_glBindBuffer(0x88ECu, pbo);
  }
};

#endif
