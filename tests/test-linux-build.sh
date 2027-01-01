#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"

if JOBS=0 bash "$root/build.sh" >/dev/null 2>&1; then
  echo 'build accepted an invalid job count' >&2
  exit 1
fi
if JOBS=00 bash "$root/build.sh" >/dev/null 2>&1; then
  echo 'build accepted a zero job count with leading zeros' >&2
  exit 1
fi
if LUNARIA_ANDROID_NDK=/nonexistent JOBS=1 bash "$root/build.sh" >/dev/null 2>&1; then
  echo 'build accepted a missing Android NDK' >&2
  exit 1
fi
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/ndk/toolchains/llvm/prebuilt/linux-x86_64/bin"
touch "$work/ndk/toolchains/llvm/prebuilt/linux-x86_64/bin/clang"
chmod +x "$work/ndk/toolchains/llvm/prebuilt/linux-x86_64/bin/clang"
printf '#!/bin/sh\nexit 1\n' > "$work/cc"
chmod +x "$work/cc"
if LUNARIA_ANDROID_NDK="$work/ndk" CC="$work/cc" bash "$root/build.sh" >/dev/null 2>&1; then
  echo 'build accepted missing Vulkan headers' >&2
  exit 1
fi
echo 'Linux build prerequisite checks passed'
