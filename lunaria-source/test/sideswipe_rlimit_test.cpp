#include "luna_rlimit.h"
#include <cassert>
#include <cstdio>

int main()
{
  assert(luna_default_guest_rlimit(7, true, 8192) == 1024);
  assert(luna_default_guest_rlimit(7, false, 8192) == 1024);
  assert(luna_default_guest_rlimit(3, true, 8192) == 8192);
  assert(luna_default_guest_rlimit(9, true, 8192) == ~0ull);
  assert(luna_default_guest_rlimit(9, false, 8192) == 0xC0000000ull);
  assert(luna_default_guest_rlimit(0, false, 8192) == 0x40000000ull);
  std::puts("Android resource limit defaults passed");
}
