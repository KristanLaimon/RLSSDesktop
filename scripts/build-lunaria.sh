#!/usr/bin/env bash
set -eu
if [ "${SWIPE_EVENTS:-0}" = "1" ]; then
  exec 2>&1
  emit() {
    printf '@@SWIPE@@'
    for part in "$@"; do
      printf '|%s' "$part"
    done
    printf '\n'
  }
else
  emit() { :; }
fi
root="$(cd "$(dirname "$0")/.." && pwd)"
export PATH="/usr/bin:/ucrt64/bin:$PATH"
astc_root="$root/src/dependencies/astc-encoder"
astc_build="$root/.cache/astc-encoder/build-runtime"
sdl_root="$root/src/dependencies/sdl3"
sdl_build="$root/.cache/sdl3/build"
sdl_prefix="$root/.cache/sdl3/prefix"
lunaria_out="$root/.cache/lunaria"
lunaria_build="$lunaria_out/build"
dynarmic_build="$lunaria_out/dynarmic"
msys_build="$root/.cache/msys-build"
framework_cache="$root/.cache/lunaria/platform-31_r01.zip"
runtime_dir="$root/src/runtime"
syslib_dir="$root/src/syslib-arm64"

build_astc=1
force_astc=0
build_sdl3=1
force_sdl3=0
build_lunaria=1
force_lunaria=0
for arg in "$@"; do
  case "$arg" in
    --build-astc-encoder) build_astc=1; force_astc=1 ;;
    --build-sdl3) build_sdl3=1; force_sdl3=1 ;;
    --build-lunaria) build_lunaria=1; force_lunaria=1 ;;
    *)
      printf 'Opcion desconocida: %s\n' "$arg" >&2
      exit 2
      ;;
  esac
done

if [ ! -f "$astc_build/Source/libastcdec-none-static.a" ] ||
   [ ! -f "$astc_build/Source/libastcdec-sse4.1-shared.dll" ]; then
  build_astc=1
fi
if [ ! -f "$sdl_prefix/bin/SDL3.dll" ] ||
   [ ! -f "$sdl_prefix/lib/libSDL3.dll.a" ]; then
  build_sdl3=1
fi
if [ ! -f "$lunaria_out/lunaria.exe" ] ||
   [ ! -f "$lunaria_out/lunaria-epic-return.exe" ]; then
  build_lunaria=1
fi

if [ "$build_astc" = 1 ]; then
  if [ "$force_astc" = 1 ]; then
    emit dep astc-encoder clean
    rm -f "$astc_build/Source/libastcdec-none-static.a" \
          "$astc_build/Source/libastcdec-sse4.1-shared.dll" \
          "$astc_build/Source/libastcdec-sse4.1-shared.dll.a"
  fi
  emit dep astc-encoder config
  cmake -S "$astc_root" -B "$astc_build" -G Ninja \
    -DCMAKE_BUILD_TYPE=Release -DCMAKE_CXX_FLAGS=-march=x86-64 \
    -DASTCENC_DECOMPRESSOR=ON -DASTCENC_ISA_NONE=ON -DASTCENC_ISA_SSE41=ON \
    -DASTCENC_SHAREDLIB=ON -DASTCENC_CLI=OFF -DASTCENC_UNITTEST=OFF -DASTCENC_WERROR=OFF
  emit dep astc-encoder build
  cmake --build "$astc_build" --parallel 3 --target astcdec-none-static astcdec-sse4.1-shared
  emit dep astc-encoder done
fi

if [ "$build_sdl3" = 1 ]; then
  if [ "$force_sdl3" = 1 ]; then
    emit dep sdl3 clean
    rm -rf "$sdl_prefix"
    rm -f "$sdl_build/SDL3.dll" "$sdl_build/libSDL3.dll.a"
  fi
  emit dep sdl3 config
  cmake -S "$sdl_root" -B "$sdl_build" -G Ninja \
    -DCMAKE_BUILD_TYPE=Release -DSDL_SHARED=ON -DSDL_STATIC=OFF \
    -DSDL_TESTS=OFF -DSDL_EXAMPLES=OFF -DSDL_TEST_LIBRARY=OFF \
    -DCMAKE_INSTALL_PREFIX="$sdl_prefix"
  emit dep sdl3 build
  cmake --build "$sdl_build" --parallel 3
  emit dep sdl3 install
  cmake --install "$sdl_build"
  emit dep sdl3 done
fi

if [ "$build_lunaria" = 1 ]; then
  if [ "$force_lunaria" = 1 ]; then
    emit dep lunaria clean
    rm -f "$lunaria_out/lunaria.exe" "$lunaria_out/lunaria-epic-return.exe"
  fi
  mkdir -p "$lunaria_out"
  cd "$root/src"
  # Compiler options and Makefile recipes are not tracked by make's timestamps.
  config_hash="$( {
    sha256sum Makefile "$root/scripts/build-lunaria.sh"
    gcc --version
    g++ --version
    printf '%s\n' "${CFLAGS:-}" "${CXXFLAGS:-}" "${LDFLAGS:-}" "${OPTFLAGS:-}" "${DYNARMIC_IPO:-}"
  } | sha256sum | cut -d ' ' -f 1)"
  config_file="$lunaria_out/build-config.sha256"
  config_changed=0
  if [ ! -f "$config_file" ] || [ "$(cat "$config_file")" != "$config_hash" ]; then
    config_changed=1
    rm -f "$lunaria_build"/*.o "$lunaria_build"/*.d
  fi
  if [ "$config_changed" = 1 ] || [ ! -f "$lunaria_out/lunaria-epic-return.exe" ] ||
     [ src/luna_epic_return.c -nt "$lunaria_out/lunaria-epic-return.exe" ] ||
     [ src/luna_epic_browser.h -nt "$lunaria_out/lunaria-epic-return.exe" ]; then
    emit dep lunaria compile
    gcc -O2 -Wall -Wextra -Werror -D_WIN32_WINNT=0x0A00 -municode -mwindows \
      src/luna_epic_return.c -lshell32 -o "$lunaria_out/lunaria-epic-return.exe"
  fi
  emit dep lunaria build
  # Let CMake inspect every Dynarmic and bundled external input itself.
  make -j3 -W dynarmic/CMakeLists.txt dynarmic-build CC=gcc CXX=g++ DYNARMIC_JOBS=3 \
    DYNARMIC_BUILD="$dynarmic_build"
  make -j3 "$lunaria_out/lunaria.exe" CC=gcc CXX=g++ DYNARMIC_JOBS=3 \
    LUNARIA_BIN="$lunaria_out/lunaria.exe" \
    BUILD_DIR="$lunaria_build" DYNARMIC_BUILD="$dynarmic_build" \
    SDL_GAMEPAD_ROOT="$sdl_prefix" HOST_WINDOW_LIBS="-lglfw3 -L$sdl_prefix/lib -lSDL3" \
    ASTC_INCLUDE="$astc_root/Source" ASTC_LIB="$astc_build/Source/libastcdec-none-static.a" \
    CPPFLAGS="-D_FORTIFY_SOURCE=2 -Isrc -I$root/src/toolchain-include -UANDROID_X86_LINKER -DANDROID_X86_64_LINKER -mcrtdll=ucrt -D_WIN32_WINNT=0x0A00 -DWINVER=0x0A00"
  printf '%s\n' "$config_hash" > "$config_file"
  emit dep lunaria done
fi

need_runtime=0
for asset in "$runtime_dir/openh264.dll" \
             "$runtime_dir/framework-res/resources.arsc" \
             "$syslib_dir/libm.so" \
             "$syslib_dir/libc-pure.so" \
             "$syslib_dir/libz.so" \
             "$syslib_dir/liblunaria_guest.so"; do
  [ -f "$asset" ] || need_runtime=1
done
if [ -f "$root/src/src/lib/guest.c" ] && [ -f "$syslib_dir/liblunaria_guest.so" ] &&
   { [ "$root/src/src/lib/guest.c" -nt "$syslib_dir/liblunaria_guest.so" ] ||
     [ "$root/src/src/lib/gl_batch.h" -nt "$syslib_dir/liblunaria_guest.so" ] ||
     [ "$root/src/Makefile" -nt "$syslib_dir/liblunaria_guest.so" ]; }; then
  need_runtime=1
fi
if [ "$need_runtime" = 1 ]; then
  emit dep runtime-assets fetch
  if [ -n "${LUNARIA_ANDROID_NDK:-}" ]; then
    ndk_root="$(cygpath -u "$LUNARIA_ANDROID_NDK" 2>/dev/null || printf '%s' "$LUNARIA_ANDROID_NDK")"
    export LUNARIA_ANDROID_NDK="$ndk_root"
    ndk_clang="$(find "$ndk_root" -path '*/toolchains/llvm/prebuilt/*/bin/clang.exe' -print -quit 2>/dev/null || true)"
    if [ -n "$ndk_clang" ]; then
      PATH="$PATH:$(dirname "$ndk_clang")"
      export PATH
    fi
  fi
  mkdir -p "$msys_build" "$(dirname "$framework_cache")"
  (
    cd "$root/src"
    make -j3 fetch-openh264 fetch-framework syslib guestlib \
      BUILD_DIR="$msys_build" FRAMEWORK_ZIP="$framework_cache"
  )
  emit dep runtime-assets done
fi
