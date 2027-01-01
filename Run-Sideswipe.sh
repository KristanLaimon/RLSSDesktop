#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")" && pwd)"
runtime="$root/.cache/linux/lunaria"
apk="${1:-$root/RL_Sideswipe.apk}"
if [[ ! -x "$runtime" ]]; then
  echo 'Linux runtime not found; run ./build.sh first.' >&2
  exit 1
fi
if [[ ! -f "$apk" ]]; then
  echo "APK not found: $apk" >&2
  exit 1
fi
apk="$(realpath "$apk")"
export LD_LIBRARY_PATH="$root/.cache/linux/sdl3/lib:$root/src/runtime${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
export LUNARIA_FRAMEWORK_RES="$root/src/runtime/framework-res" LUNARIA_SYSLIB_DIR="$root/src/syslib-arm64"
export LUNARIA_OPENH264="$root/src/runtime/libopenh264.so"
export LUNARIA_EPIC_HELPER="$root/scripts/linux-epic-auth.py" LUNARIA_EPIC_BROWSER=1 LUNARIA_EPIC_RETURN=1
export LUNARIA_DATA_ROOT="${LUNARIA_DATA_ROOT:-$root/RLSSDesk-data/linux}"
export LUNARIA_CACHE_DIR="${LUNARIA_CACHE_DIR:-$root/.cache/linux/apk-cache}"
export LUNARIA_GUEST_LIBC=0 LUNARIA_A64_FASTMEM=1 LUNARIA_SIDESWIPE_ASTC=1
export LUNARIA_GL_BATCH="${LUNARIA_GL_BATCH:-1}" LUNARIA_RESIZE_MODE=fit
export LUNARIA_SHOW_FPS="${LUNARIA_SHOW_FPS:-1}"
cd "$root/src"
exec "$runtime" "$apk"
