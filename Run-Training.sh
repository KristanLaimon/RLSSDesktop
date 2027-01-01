#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")" && pwd)"
exec bun "$root/scripts/linux-training.ts" "$@"
