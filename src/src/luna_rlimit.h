#ifndef LUNA_RLIMIT_H
#define LUNA_RLIMIT_H

#include <cstdint>

static inline uint64_t luna_default_guest_rlimit(uint32_t resource, bool arm64, uint64_t stack_size)
{
  if (resource == 3) return stack_size;                 /* RLIMIT_STACK */
  if (resource == 7) return 1024;                       /* RLIMIT_NOFILE */
  if (resource == 9) return arm64 ? ~0ull : 0xC0000000ull; /* RLIMIT_AS */
  return 0x40000000ull;
}

#endif
