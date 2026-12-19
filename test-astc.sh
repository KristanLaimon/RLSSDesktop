#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"

cmake -S astc-encoder -B astc-encoder/build-sse41 -G Ninja \
  -DCMAKE_BUILD_TYPE=Release -DASTCENC_DECOMPRESSOR=ON \
  -DASTCENC_ISA_SSE41=ON -DASTCENC_CLI=OFF \
  -DASTCENC_UNITTEST=OFF -DASTCENC_WERROR=OFF
cmake --build astc-encoder/build-sse41 --parallel 3
"${CXX:-c++}" -std=c++20 -O2 -Wall -Wextra -Werror \
  -Ilunaria-source/src -Iastc-encoder/Source \
  lunaria-source/src/luna_astc.cpp lunaria-source/test/sideswipe_astc_test.cpp \
  astc-encoder/build-sse41/Source/libastcdec-sse4.1-static.a -o astc-decode-test
./astc-decode-test
"${CXX:-c++}" -std=c++20 -O2 -Wall -Wextra -Werror \
  -Ilunaria-source/src -Iastc-encoder/Source \
  lunaria-source/src/luna_astc.cpp lunaria-source/test/sideswipe_astc_upload_test.cpp \
  astc-encoder/build-sse41/Source/libastcdec-sse4.1-static.a -o astc-upload-test
./astc-upload-test
if [ "${LUNARIA_TEST_GLES:-0}" = 1 ]; then
  "${CXX:-c++}" -std=c++20 -O2 -Wall -Wextra -Werror \
    -Ilunaria-source/src -Iastc-encoder/Source \
    lunaria-source/src/luna_astc.cpp lunaria-source/test/sideswipe_astc_gl_test.cpp \
    astc-encoder/build-sse41/Source/libastcdec-sse4.1-static.a -lEGL -lGLESv2 -o astc-gl-test
  ./astc-gl-test
fi
