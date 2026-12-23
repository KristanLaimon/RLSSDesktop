#!/usr/bin/env bash
set -eu
root="$(cd "$(dirname "$0")/.." && pwd)"
astc_root="$root/src/dependencies/astc-encoder"
build_dir="$root/.cache/astc-encoder/build-none"
cd "$root"

cmake -S "$astc_root" -B "$build_dir" -G Ninja \
  -DCMAKE_BUILD_TYPE=Release -DASTCENC_DECOMPRESSOR=ON \
  -DASTCENC_ISA_NONE=ON -DASTCENC_CLI=OFF \
  -DASTCENC_UNITTEST=OFF -DASTCENC_WERROR=OFF
cmake --build "$build_dir" --parallel 3 --target astcdec-none-static
astc_lib="$build_dir/Source/libastcdec-none-static.a"
"${CXX:-c++}" -std=c++20 -O2 -Wall -Wextra -Werror \
  -I"$root/src/src" -I"$astc_root/Source" \
  "$root/src/src/luna_astc.cpp" "$root/src/test/sideswipe_astc_test.cpp" \
  "$astc_lib" -o "$build_dir/astc-decode-test"
"$build_dir/astc-decode-test"
"${CXX:-c++}" -std=c++20 -O2 -Wall -Wextra -Werror \
  -I"$root/src/src" -I"$astc_root/Source" \
  "$root/src/src/luna_astc.cpp" "$root/src/test/sideswipe_astc_upload_test.cpp" \
  "$astc_lib" -o "$build_dir/astc-upload-test"
"$build_dir/astc-upload-test"
if [ "${LUNARIA_TEST_GLES:-0}" = 1 ]; then
  "${CXX:-c++}" -std=c++20 -O2 -Wall -Wextra -Werror \
    -I"$root/src/src" -I"$astc_root/Source" \
    "$root/src/src/luna_astc.cpp" "$root/src/test/sideswipe_astc_gl_test.cpp" \
    "$astc_lib" -lEGL -lGLESv2 -o "$build_dir/astc-gl-test"
  "$build_dir/astc-gl-test"
fi
