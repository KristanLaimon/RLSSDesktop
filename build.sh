#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "$0")" && pwd)"
cache="$root/.cache/linux"
jobs="${JOBS:-1}"
ndk="${LUNARIA_ANDROID_NDK:-$root/requirements/android-ndk/android-ndk-r27c}"
if [[ ! "$jobs" =~ ^0*[1-9][0-9]*$ ]]; then
  echo 'JOBS must be a positive integer' >&2
  exit 2
fi
if [[ ! -x "$ndk/toolchains/llvm/prebuilt/linux-x86_64/bin/clang" ]]; then
  echo "Android NDK not found at $ndk; see requirements/README.md" >&2
  exit 1
fi
if ! printf '#include <vulkan/vulkan.h>\n' | "${CC:-cc}" -E -x c - >/dev/null 2>&1; then
  echo 'Vulkan headers not found; on Arch install vulkan-headers.' >&2
  exit 1
fi
for dependency in sdl3 astc-encoder; do
  if [[ ! -f "$root/src/dependencies/$dependency/CMakeLists.txt" ]]; then
    echo "Missing $dependency: run git submodule update --init --recursive" >&2
    exit 1
  fi
done
export LUNARIA_ANDROID_NDK="$ndk"
mkdir -p "$cache"
if pkg-config --exists 'sdl3 = 3.4.22' && [[ "$(pkg-config --variable=libdir sdl3)" == "$(pkg-config --variable=prefix sdl3)/lib" ]]; then
  sdl_root="$(pkg-config --variable=prefix sdl3)"
else
  sdl_root="$cache/sdl3"
  cmake -S "$root/src/dependencies/sdl3" -B "$cache/sdl3-build" -G Ninja \
    -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX="$sdl_root" \
    -DSDL_SHARED=ON -DSDL_STATIC=OFF -DSDL_TESTS=OFF -DSDL_EXAMPLES=OFF
  cmake --build "$cache/sdl3-build" --parallel "$jobs"
  cmake --install "$cache/sdl3-build"
fi
cmake -S "$root/src/dependencies/astc-encoder" -B "$cache/astc-build" -G Ninja \
  -DCMAKE_BUILD_TYPE=Release -DASTCENC_DECOMPRESSOR=ON -DASTCENC_ISA_NONE=ON \
  -DASTCENC_CLI=OFF -DASTCENC_UNITTEST=OFF -DASTCENC_WERROR=OFF
cmake --build "$cache/astc-build" --parallel "$jobs" --target astcdec-none-static
make -C "$root/src" -j"$jobs" host-all guestlib \
  OPTFLAGS="${OPTFLAGS:--O2}" \
  BUILD_DIR="$cache/build-arm64" DYNARMIC_BUILD="$cache/dynarmic" DYNARMIC_JOBS="$jobs" \
  LUNARIA_BIN="$cache/lunaria" SDL_GAMEPAD_ROOT="$sdl_root" \
  ASTC_INCLUDE="$root/src/dependencies/astc-encoder/Source" \
  ASTC_LIB="$cache/astc-build/Source/libastcdec-none-static.a" \
  HOST_WINDOW_LIBS="$(pkg-config --libs glfw3 wayland-client) -L$sdl_root/lib -lSDL3" \
  CPPFLAGS="-D_FORTIFY_SOURCE=2 -Isrc -UANDROID_X86_LINKER -DANDROID_X86_64_LINKER $(pkg-config --cflags glfw3 wayland-client)"
