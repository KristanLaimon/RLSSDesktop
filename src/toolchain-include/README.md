# ELF headers for Windows builds

MinGW/UCRT64 does not provide `<elf.h>`. This directory contains a copy of
musl's `elf.h` so Lunaria can compile its ELF linker/loader code on Windows.

`scripts/build-lunaria.sh` adds this directory to the include path on Windows
(`-I.../src/toolchain-include`). It is used by:

- `src/src/arm_exec.cpp`
- `src/src/loader.c`
- `src/src/linker64.c`
- `src/src/linker/linker.c`
- `src/src/linker/linker.h`
