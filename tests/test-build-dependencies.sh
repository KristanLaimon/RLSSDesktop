#!/usr/bin/env bash
set -eu
root="$(cd "$(dirname "$0")/.." && pwd)"
mkdir -p "$root/.cache"
work="$(mktemp -d "$root/.cache/build-dependencies.XXXXXX")"
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/src" "$work/build" "$work/external"
cp "$root/src/Makefile" "$work/Makefile"
printf '#include "binary128.h"\nint value(void) { return VALUE; }\n' > "$work/src/binary128.c"
printf '#include <nested.h>\n' > "$work/src/binary128.h"
printf '#define VALUE 1\n' > "$work/external/nested.h"
cd "$work"
object="$work/build/binary128.o"
make --no-print-directory "$object" BUILD_DIR="$work/build" CPPFLAGS="-I$work/external" >/dev/null
test -f "$work/build/binary128.d"
make --no-print-directory -q "$object" BUILD_DIR="$work/build" CPPFLAGS="-I$work/external"
sleep 1
printf '#define VALUE 2\n' > "$work/external/nested.h"
if make --no-print-directory -q "$object" BUILD_DIR="$work/build" CPPFLAGS="-I$work/external"; then
  cat "$work/build/binary128.d" >&2
  echo 'Transitive header change was not detected' >&2
  exit 1
fi
make --no-print-directory "$object" BUILD_DIR="$work/build" CPPFLAGS="-I$work/external" >/dev/null
make --no-print-directory -q "$object" BUILD_DIR="$work/build" CPPFLAGS="-I$work/external"
rm "$work/build/binary128.d"
if make --no-print-directory -q "$object" BUILD_DIR="$work/build" CPPFLAGS="-I$work/external"; then
  echo 'Object without dependency information was reused' >&2
  exit 1
fi
mkdir -p src/lib syslib-arm64
touch src/lib/guest.c src/lib/gl_batch.h
sleep 1
touch syslib-arm64/liblunaria_guest.so
make --no-print-directory -q syslib-arm64/liblunaria_guest.so BUILD_DIR="$work/build"
sleep 1
touch src/lib/gl_batch.h
if make --no-print-directory -q syslib-arm64/liblunaria_guest.so BUILD_DIR="$work/build"; then
  echo 'Guest library header change was not detected' >&2
  exit 1
fi
echo 'Incremental header tracking and old cache recovery passed'
