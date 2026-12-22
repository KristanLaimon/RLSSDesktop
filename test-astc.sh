#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"

cmake -S astc-encoder -B astc-encoder/build-none -G Ninja \
  -DCMAKE_BUILD_TYPE=Release -DASTCENC_DECOMPRESSOR=ON \
  -DASTCENC_ISA_NONE=ON -DASTCENC_CLI=OFF \
  -DASTCENC_UNITTEST=OFF -DASTCENC_WERROR=OFF
cmake --build astc-encoder/build-none --parallel 3 --target astcdec-none-static
astc_lib=astc-encoder/build-none/Source/libastcdec-none-static.a
rust_target=()
rust_lib=target/release/liblunaria.a
rust_system_libs=(-ldl -lpthread -lm -lrt -lutil)
if [ "${OS:-}" = Windows_NT ]; then
  rust_target=(--target x86_64-pc-windows-gnu)
  rust_lib=target/x86_64-pc-windows-gnu/release/liblunaria.a
  rust_system_libs=(-lkernel32 -lntdll -luserenv -lws2_32 -ldbghelp)
elif [ "$(uname -s)" = Darwin ]; then
  rust_system_libs=(-lSystem -lresolv)
fi
cargo build --locked --release --lib --manifest-path lunaria-source/Cargo.toml \
  --target-dir lunaria-source/target "${rust_target[@]}"
rust_lib="lunaria-source/$rust_lib"
"${CXX:-c++}" -std=c++20 -O2 -Wall -Wextra -Werror \
  -Ilunaria-source/src -Iastc-encoder/Source \
  lunaria-source/test/sideswipe_astc_test.cpp "$rust_lib" "$astc_lib" \
  "${rust_system_libs[@]}" -o astc-decode-test
./astc-decode-test
"${CXX:-c++}" -std=c++20 -O2 -Wall -Wextra -Werror \
  -Ilunaria-source/src -Iastc-encoder/Source \
  lunaria-source/test/sideswipe_astc_upload_test.cpp "$rust_lib" "$astc_lib" \
  "${rust_system_libs[@]}" -o astc-upload-test
./astc-upload-test
if [ "${LUNARIA_TEST_GLES:-0}" = 1 ]; then
  "${CXX:-c++}" -std=c++20 -O2 -Wall -Wextra -Werror \
    -Ilunaria-source/src -Iastc-encoder/Source \
    lunaria-source/test/sideswipe_astc_gl_test.cpp "$rust_lib" "$astc_lib" \
    "${rust_system_libs[@]}" -lEGL -lGLESv2 -o astc-gl-test
  ./astc-gl-test
  if [ "${OS:-}" = Windows_NT ]; then
    rustc --edition 2024 --target x86_64-pc-windows-gnu tests/gles_probe.rs -o gles-probe.exe
    ./gles-probe.exe blend
    ./gles-probe.exe tbo
  fi
fi
