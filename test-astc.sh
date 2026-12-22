#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"

cmake -S astc-encoder -B astc-encoder/build-none -G Ninja \
  -DCMAKE_BUILD_TYPE=Release -DASTCENC_DECOMPRESSOR=ON \
  -DASTCENC_ISA_NONE=ON -DASTCENC_CLI=OFF \
  -DASTCENC_UNITTEST=OFF -DASTCENC_WERROR=OFF
cmake --build astc-encoder/build-none --parallel 3 --target astcdec-none-static
astc_lib=astc-encoder/build-none/Source/libastcdec-none-static.a
"${CXX:-c++}" -std=c++20 -O2 -Wall -Wextra -Werror \
  -Ilunaria-source/src -Iastc-encoder/Source \
  lunaria-source/src/luna_astc.cpp lunaria-source/test/sideswipe_astc_test.cpp \
  "$astc_lib" -o astc-decode-test
./astc-decode-test
"${CXX:-c++}" -std=c++20 -O2 -Wall -Wextra -Werror \
  -Ilunaria-source/src -Iastc-encoder/Source \
  lunaria-source/src/luna_astc.cpp lunaria-source/test/sideswipe_astc_upload_test.cpp \
  "$astc_lib" -o astc-upload-test
./astc-upload-test
if [ "${LUNARIA_TEST_GLES:-0}" = 1 ]; then
  "${CXX:-c++}" -std=c++20 -O2 -Wall -Wextra -Werror \
    -Ilunaria-source/src -Iastc-encoder/Source \
    lunaria-source/src/luna_astc.cpp lunaria-source/test/sideswipe_astc_gl_test.cpp \
    "$astc_lib" -lEGL -lGLESv2 -o astc-gl-test
  ./astc-gl-test
  if [ "${OS:-}" = Windows_NT ]; then
    rustc --edition 2024 --target x86_64-pc-windows-gnu tests/gles_probe.rs -o gles-probe.exe
    ./gles-probe.exe blend
    ./gles-probe.exe tbo
  fi
fi
