#include "luna_angle_cache.h"
#include <cassert>

int main() {
  using luna_angle_cache::ProgramCache;
  auto path = std::filesystem::absolute("angle-test.bin");
  if (std::filesystem::exists(path)) return 1;
  const char key[] = "A\0B", value[] = "binary\0data";
  char out[sizeof value] = {};
  {
    ProgramCache cache;
    assert(cache.preload(path));
    assert(cache.get(key, sizeof key, nullptr, 0) == 0);
    cache.put(key, sizeof key, value, sizeof value);
    assert(cache.get(key, sizeof key, nullptr, 0) == sizeof value);
    assert(cache.get(key, sizeof key, out, 1) == sizeof value && out[0] == 0);
    cache.put(key, sizeof key, value, sizeof value);
  }
  const auto bytes = std::filesystem::file_size(path);
  FILE *tail = _wfopen(path.c_str(), L"ab");
  assert(tail && fputc(1, tail) != EOF && fclose(tail) == 0);
  {
    ProgramCache cache;
    assert(cache.preload(path));
    assert(std::filesystem::file_size(path) == bytes);
    assert(cache.get(key, sizeof key, out, sizeof out) == sizeof value);
    assert(!memcmp(value, out, sizeof value));
    assert(cache.get("A\0C", sizeof key, out, sizeof out) == 0);
  }
  FILE *corrupt = _wfopen(path.c_str(), L"r+b");
  assert(corrupt && fseek(corrupt, -1, SEEK_END) == 0);
  assert(fputc(1, corrupt) != EOF && fclose(corrupt) == 0);
  ProgramCache cache;
  assert(cache.preload(path));
  assert(cache.get(key, sizeof key, out, sizeof out) == 0);
  puts("ANGLE binary reuse, size queries and corrupt record recovery passed");
}
