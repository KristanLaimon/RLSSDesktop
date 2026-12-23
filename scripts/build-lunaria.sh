#!/usr/bin/env bash
set -eu
root="$(cd "$(dirname "$0")/.." && pwd)"
export PATH="/ucrt64/bin:/usr/bin:$PATH"
astc_root="$root/src/dependencies/astc-encoder"
astc_build="$root/.cache/astc-encoder/build-runtime"
sdl_root="$root/src/dependencies/sdl3"
sdl_build="$root/.cache/sdl3/build"
sdl_prefix="$root/.cache/sdl3/prefix"
lunaria_out="$root/.cache/lunaria"
lunaria_build="$lunaria_out/build"
dynarmic_build="$lunaria_out/dynarmic"
cmake -S "$astc_root" -B "$astc_build" -G Ninja \
  -DCMAKE_BUILD_TYPE=Release -DCMAKE_CXX_FLAGS=-march=x86-64 \
  -DASTCENC_DECOMPRESSOR=ON -DASTCENC_ISA_NONE=ON -DASTCENC_ISA_SSE41=ON \
  -DASTCENC_SHAREDLIB=ON -DASTCENC_CLI=OFF -DASTCENC_UNITTEST=OFF -DASTCENC_WERROR=OFF
cmake --build "$astc_build" --parallel 3 --target astcdec-none-static astcdec-sse4.1-shared
cmake -S "$sdl_root" -B "$sdl_build" -G Ninja \
  -DCMAKE_BUILD_TYPE=Release -DSDL_SHARED=ON -DSDL_STATIC=OFF \
  -DSDL_TESTS=OFF -DSDL_EXAMPLES=OFF -DSDL_TEST_LIBRARY=OFF \
  -DCMAKE_INSTALL_PREFIX="$sdl_prefix"
cmake --build "$sdl_build" --parallel 3
cmake --install "$sdl_build"
mkdir -p "$lunaria_out"
cd "$root/src"
gcc -O2 -Wall -Wextra -Werror -D_WIN32_WINNT=0x0A00 -municode -mwindows \
  src/luna_epic_return.c -lshell32 -o "$lunaria_out/lunaria-epic-return.exe"
make -j3 "$lunaria_out/lunaria.exe" CC=gcc CXX=g++ DYNARMIC_JOBS=3 \
  LUNARIA_BIN="$lunaria_out/lunaria.exe" \
  BUILD_DIR="$lunaria_build" DYNARMIC_BUILD="$dynarmic_build" \
  SDL_GAMEPAD_ROOT="$sdl_prefix" HOST_WINDOW_LIBS="-lglfw3 -L$sdl_prefix/lib -lSDL3" \
  ASTC_INCLUDE="$astc_root/Source" ASTC_LIB="$astc_build/Source/libastcdec-none-static.a" \
  CPPFLAGS="-D_FORTIFY_SOURCE=2 -Isrc -I$root/src/toolchain-include -UANDROID_X86_LINKER -DANDROID_X86_64_LINKER -mcrtdll=ucrt -D_WIN32_WINNT=0x0A00 -DWINVER=0x0A00"
