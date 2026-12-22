#ifndef LUNA_RLIMIT_H
#define LUNA_RLIMIT_H

#include <cstdint>

extern "C" uint64_t luna_default_guest_rlimit(uint32_t resource, bool arm64, uint64_t stack_size);

#endif
