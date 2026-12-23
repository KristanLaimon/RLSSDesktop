#pragma once

#include <EGL/egl.h>
#include <EGL/eglext.h>
#include <zlib.h>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <io.h>
#include <mutex>
#include <share.h>
#include <string>
#include <map>
#include <string_view>

// ANGLE owns the opaque keys and values. Only the startup scan reads disk.
namespace luna_angle_cache {
class ProgramCache {
  struct Record {
    uint32_t key_bytes, value_bytes, checksum;
  };
  static constexpr size_t max_bytes = 32u << 20;
  static constexpr size_t max_records = 8192;
  std::mutex mutex;
  std::map<std::string, std::string, std::less<>> programs;
  FILE *file = nullptr;
  size_t bytes = 0, records = 0;

public:
  ~ProgramCache() { if (file) fclose(file); }

  bool preload(const std::filesystem::path &path) {
    std::lock_guard guard(mutex);
    if (file) return false;
    file = _wfsopen(path.c_str(), L"a+b", _SH_DENYWR);
    if (!file) return false;
    rewind(file);
    Record header;
    while (records < max_records && fread(&header, sizeof header, 1, file) == 1) {
      if (!valid(header.key_bytes, header.value_bytes)) break;
      std::string key(header.key_bytes, '\0'), value(header.value_bytes, '\0');
      if (fread(key.data(), 1, key.size(), file) != key.size() ||
          fread(value.data(), 1, value.size(), file) != value.size() ||
          checksum(key, value) != header.checksum) break;
      bytes += sizeof header + key.size() + value.size();
      ++records;
      programs[std::move(key)] = std::move(value);
    }
    // A process exit mid-write can leave a partial last record.
    if (ferror(file) || fseek(file, 0, SEEK_END) ||
        (ftell(file) != (long)bytes && _chsize_s(_fileno(file), bytes))) {
      fclose(file);
      file = nullptr;
      return false;
    }
    fprintf(stderr, "[angle] preloaded %zu cached programs (%zu bytes)\n", programs.size(), bytes);
    return true;
  }

  void put(const void *k, EGLsizeiANDROID nk, const void *v, EGLsizeiANDROID nv) {
    std::lock_guard guard(mutex);
    if (!file || !k || !v || records >= max_records || !valid(nk, nv)) return;
    std::string key((const char *)k, nk), value((const char *)v, nv);
    auto it = programs.find(key);
    if (it != programs.end() && it->second == value) return;
    Record header{(uint32_t)nk, (uint32_t)nv, checksum(key, value)};
    if (fwrite(&header, sizeof header, 1, file) != 1 ||
        fwrite(k, 1, nk, file) != (size_t)nk || fwrite(v, 1, nv, file) != (size_t)nv) {
      fclose(file);
      file = nullptr;
      return;
    }
    bytes += sizeof header + nk + nv;
    ++records;
    programs[std::move(key)] = std::move(value);
  }

  EGLsizeiANDROID get(const void *k, EGLsizeiANDROID nk, void *v, EGLsizeiANDROID nv) {
    if (!k || nk <= 0 || nk > 256) return 0;
    std::lock_guard guard(mutex);
    auto it = programs.find(std::string_view((const char *)k, nk));
    if (it == programs.end()) return 0;
    const auto size = (EGLsizeiANDROID)it->second.size();
    if (v && nv >= size) memcpy(v, it->second.data(), size);
    return size;
  }

private:
  bool valid(size_t nk, size_t nv) const {
    return nk && nk <= 256 && nv && nv <= max_bytes &&
           bytes + sizeof(Record) + nk + nv <= max_bytes;
  }
  static uint32_t checksum(const std::string &key, const std::string &value) {
    auto crc = crc32(0, (const Bytef *)key.data(), (uInt)key.size());
    return crc32(crc, (const Bytef *)value.data(), (uInt)value.size());
  }
};

inline ProgramCache cache;

inline void install(EGLDisplay display, const char *root, uint64_t renderer) try {
  if (!root || !*root) return;
  const char *extensions = eglQueryString(display, EGL_EXTENSIONS);
  if (!extensions || !strstr(extensions, "EGL_ANDROID_blob_cache")) return;
  auto set = (PFNEGLSETBLOBCACHEFUNCSANDROIDPROC)eglGetProcAddress("eglSetBlobCacheFuncsANDROID");
  if (!set) return;
  std::error_code error;
  auto dir = std::filesystem::path(reinterpret_cast<const char8_t *>(root)) / "cache" / "angle";
  std::filesystem::create_directories(dir, error);
  if (error || !cache.preload(dir / (std::to_string(renderer) + ".bin"))) return;
  set(display, [](const void *k, EGLsizeiANDROID nk, const void *v, EGLsizeiANDROID nv) {
    try { cache.put(k, nk, v, nv); } catch (const std::bad_alloc &) {}
  }, [](const void *k, EGLsizeiANDROID nk, void *v, EGLsizeiANDROID nv) {
    return cache.get(k, nk, v, nv);
  });
} catch (const std::exception &error) {
  fprintf(stderr, "[angle] program cache unavailable: %s\n", error.what());
}
}
