#!/usr/bin/env bash
set -eu
export PATH="/ucrt64/bin:/usr/bin:$PATH"
cd "$(dirname "$0")"
cmake -S astc-encoder -B astc-encoder/build-runtime -G Ninja \
  -DCMAKE_BUILD_TYPE=Release -DCMAKE_CXX_FLAGS=-march=x86-64 \
  -DASTCENC_DECOMPRESSOR=ON -DASTCENC_ISA_NONE=ON -DASTCENC_ISA_SSE41=ON \
  -DASTCENC_SHAREDLIB=ON -DASTCENC_CLI=OFF -DASTCENC_UNITTEST=OFF -DASTCENC_WERROR=OFF
cmake --build astc-encoder/build-runtime --parallel 3 --target astcdec-none-static astcdec-sse4.1-shared
cd lunaria-source
gcc -O2 -Wall -Wextra -Werror -D_WIN32_WINNT=0x0A00 -municode -mwindows \
  src/luna_epic_return.c -lshell32 -o lunaria-epic-return.exe
sdl_root=../.deps/SDL3-3.4.22/x86_64-w64-mingw32
make -j3 lunaria.exe CC=gcc CXX=g++ DYNARMIC_JOBS=3 \
  SDL_GAMEPAD_ROOT="$sdl_root" HOST_WINDOW_LIBS="-lglfw3 -L$sdl_root/lib -lSDL3" \
  ASTC_INCLUDE=../astc-encoder/Source ASTC_LIB=../astc-encoder/build-runtime/Source/libastcdec-none-static.a \
  CPPFLAGS='-D_FORTIFY_SOURCE=2 -Isrc -I../toolchain-include -UANDROID_X86_LINKER -DANDROID_X86_64_LINKER -mcrtdll=ucrt -D_WIN32_WINNT=0x0A00 -DWINVER=0x0A00'
