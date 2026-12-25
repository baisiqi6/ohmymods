#!/usr/bin/env bash
set -euo pipefail

# Backward-compatible entry point delegating to mono/build-mac253.sh.
# Preserves legacy defaults (--out /tmp/ohmymods-mac247-dist and OHMYMODS_MAC247_ROOT / /Applications/ohmymods-247-mono when present).

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd -P)"

has_game_root=0
has_out=0
for arg in "$@"; do
  case "$arg" in
    -h|--help)
      exec "$SCRIPT_DIR/build-mac253.sh" --help
      ;;
    --game-root) has_game_root=1 ;;
    --out) has_out=1 ;;
  esac
done

extra_args=()
if [[ "$has_game_root" -eq 0 ]]; then
  if [[ -n "${OHMYMODS_MAC247_ROOT:-}" ]]; then
    extra_args+=(--game-root "$OHMYMODS_MAC247_ROOT")
  elif [[ -d "/Applications/ohmymods-247-mono" ]]; then
    extra_args+=(--game-root "/Applications/ohmymods-247-mono")
  elif [[ -n "${OHMYMODS_MAC253_ROOT:-}" ]]; then
    extra_args+=(--game-root "$OHMYMODS_MAC253_ROOT")
  else
    extra_args+=(--game-root "/Applications/ohmymods-253-mono")
  fi
fi
if [[ "$has_out" -eq 0 ]]; then
  extra_args+=(--out "/tmp/ohmymods-mac247-dist")
fi

if [[ "${#extra_args[@]}" -gt 0 ]]; then
  exec "$SCRIPT_DIR/build-mac253.sh" "${extra_args[@]}" "$@"
else
  exec "$SCRIPT_DIR/build-mac253.sh" "$@"
fi
