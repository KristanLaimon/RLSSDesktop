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
echo 'Linux build prerequisite checks passed'
