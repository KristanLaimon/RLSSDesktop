#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/scripts" "$work/map-maker" "$work/maps" "$work/src" "$work/.cache/linux"
cp "$root/Run-Training.sh" "$work/Run-Training.sh"
cp "$root/scripts/linux-training.ts" "$work/scripts/"
cp "$root/map-maker/map.ts" "$work/map-maker/"
cp "$root/maps/floating-goals.rlssmap" "$work/maps/"
touch "$work/RL_Sideswipe.apk"
cat > "$work/.cache/linux/lunaria" <<'EOF'
#!/usr/bin/env bash
if [[ "${1:-}" == --rlssmap-capabilities ]]; then echo rlssmap-v2; exit; fi
printf '%s\n' "$LUNARIA_NET" "${LUNARIA_RLSSMAP_DATA-unset}" "$1" "$2" "$3" "$LUNARIA_CACHE_DIR"
EOF
chmod +x "$work/.cache/linux/lunaria"
output="$(LUNARIA_RLSSMAP_DATA=stale bash "$work/Run-Training.sh")"
expected="$(printf '%s\n' 0 unset --data-root "$work/.cache/linux/rlssmap-data" "$work/RL_Sideswipe.apk" "$work/.cache/linux/apk-cache")"
[[ "$output" == "$expected" ]]
config="$work/.cache/linux/rlssmap-data/data/com.Psyonix.RL2D/files/UE4Game/RL2D/RL2D/Saved/Config/Android/Engine.ini"
grep -q '^GameDefaultMap=/Game/' "$config"
cp "$root/map-maker/examples/highline.rlssmap" "$work/maps/highline.rlssmap"
output="$(bash "$work/Run-Training.sh" "$work/maps/highline.rlssmap")"
[[ "$output" == $'0\n'* ]]
[[ "$output" != *$'\nunset\n'* ]]
echo 'Linux offline training launch checks passed'
