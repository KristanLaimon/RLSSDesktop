#!/usr/bin/env bash
set -eu
root="$(cd "$(dirname "$0")/.." && pwd)"
export PATH="/ucrt64/bin:/usr/bin:$PATH"
astc_root="$root/src/dependencies/astc-encoder"
sdl_root="$root/src/dependencies/sdl3"
sdl_build="$root/.cache/sdl3/build"
sdl_prefix="$root/.cache/sdl3/prefix"
cmake -S "$astc_root" -B "$astc_root/build-runtime" -G Ninja \
  -DCMAKE_BUILD_TYPE=Release -DCMAKE_CXX_FLAGS=-march=x86-64 \
  -DASTCENC_DECOMPRESSOR=ON -DASTCENC_ISA_NONE=ON -DASTCENC_ISA_SSE41=ON \
  -DASTCENC_SHAREDLIB=ON -DASTCENC_CLI=OFF -DASTCENC_UNITTEST=OFF -DASTCENC_WERROR=OFF
cmake --build "$astc_root/build-runtime" --parallel 3 --target astcdec-none-static astcdec-sse4.1-shared
cmake -S "$sdl_root" -B "$sdl_build" -G Ninja \
  -DCMAKE_BUILD_TYPE=Release -DSDL_SHARED=ON -DSDL_STATIC=OFF \
  -DSDL_TESTS=OFF -DSDL_EXAMPLES=OFF -DSDL_TEST_LIBRARY=OFF \
  -DCMAKE_INSTALL_PREFIX="$sdl_prefix"
cmake --build "$sdl_build" --parallel 3
cmake --install "$sdl_build"
cd "$root/src"
gcc -O2 -Wall -Wextra -Werror -D_WIN32_WINNT=0x0A00 -municode -mwindows \
  src/luna_epic_return.c -lshell32 -o lunaria-epic-return.exe
make -j3 lunaria.exe CC=gcc CXX=g++ DYNARMIC_JOBS=3 \
  SDL_GAMEPAD_ROOT="$sdl_prefix" HOST_WINDOW_LIBS="-lglfw3 -L$sdl_prefix/lib -lSDL3" \
  ASTC_INCLUDE="$astc_root/Source" ASTC_LIB="$astc_root/build-runtime/Source/libastcdec-none-static.a" \
  CPPFLAGS="-D_FORTIFY_SOURCE=2 -Isrc -I$root/src/toolchain-include -UANDROID_X86_LINKER -DANDROID_X86_64_LINKER -mcrtdll=ucrt -D_WIN32_WINNT=0x0A00 -DWINVER=0x0A00"
