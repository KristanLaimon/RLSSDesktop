#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/src" "$work/.cache/linux"
cp "$root/Run-Sideswipe.sh" "$work/Run-Sideswipe.sh"
touch "$work/game.apk"
cat > "$work/.cache/linux/lunaria" <<'EOF'
#!/usr/bin/env bash
printf '%s\n' "$PWD" "$1" "$LUNARIA_A64_FASTMEM" "$LUNARIA_SHOW_FPS" "$LUNARIA_DATA_ROOT" "$LUNARIA_CACHE_DIR" "$LUNARIA_EPIC_BROWSER" "$LUNARIA_EPIC_RETURN" "$LUNARIA_EPIC_HELPER"
EOF
chmod +x "$work/.cache/linux/lunaria"
output="$(LUNARIA_SHOW_FPS=0 bash "$work/Run-Sideswipe.sh" "$work/game.apk")"
expected="$(printf '%s\n' "$work/src" "$work/game.apk" 1 0 "$work/RLSSDesk-data/linux" "$work/.cache/linux/apk-cache" 1 1 "$work/scripts/linux-epic-auth.py")"
[[ "$output" == "$expected" ]]
if bash "$work/Run-Sideswipe.sh" "$work/missing.apk" >/dev/null 2>&1; then
  echo 'launcher accepted a missing APK' >&2
  exit 1
fi
echo 'Linux launch environment checks passed'
