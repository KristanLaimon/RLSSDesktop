#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")" && pwd)"
"$root/tests/test-linux-build.sh"
"$root/tests/test-linux-launch.sh"
bash "$root/tests/test-linux-training.sh"
python3 "$root/tests/test-linux-epic-auth.py"
bun test "$root/scripts/linux-training.test.ts" "$root/map-maker/map.test.ts"
bash "$root/tests/test-build-dependencies.sh"
