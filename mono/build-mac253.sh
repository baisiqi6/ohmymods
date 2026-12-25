#!/usr/bin/env bash
set -euo pipefail

# Build OhMyMods for Kingdom Two Crowns Mac 2.5.3 Mono (also compatible with Mac 2.4.7 Mono; Unity 6000.3.8f1 / Universal 2).
# Usage:
#   ./mono/build-mac253.sh [--game-root /Applications/ohmymods-253-mono] [--out /tmp/ohmymods-mac253-dist] [--install <isolated-dir>]
#
# Safety: --out and --install explicitly refuse active Mac 2.4.0 IL2CPP (/Applications/ohmymods) and Steam directories.

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd -P)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd -P)"

GAME_ROOT="${OHMYMODS_MAC253_ROOT:-${OHMYMODS_MAC247_ROOT:-/Applications/ohmymods-253-mono}}"
OUT_DIR="/tmp/ohmymods-mac253-dist"
INSTALL_DIR=""

while [[ $# -gt 0 ]]; do
  case "$1" in
    --game-root)
      [[ $# -ge 2 ]] || { echo "ERROR: --game-root requires a path" >&2; exit 2; }
      GAME_ROOT="$2"
      shift 2
      ;;
    --out)
      [[ $# -ge 2 ]] || { echo "ERROR: --out requires a path" >&2; exit 2; }
      OUT_DIR="$2"
      shift 2
      ;;
    --install)
      [[ $# -ge 2 ]] || { echo "ERROR: --install requires a path" >&2; exit 2; }
      INSTALL_DIR="$2"
      shift 2
      ;;
    -h|--help)
      sed -n '3,9p' "$0"
      exit 0
      ;;
    *)
      echo "Unknown argument: $1" >&2
      exit 2
      ;;
  esac
done

resolve_canonical_path() {
  local target="$1"
  local suffix=""
  local cur="$target"
  while [[ ! -e "$cur" && "$cur" != "/" && "$cur" != "." ]]; do
    suffix="/$(basename "$cur")$suffix"
    cur="$(dirname "$cur")"
  done
  if [[ -d "$cur" ]]; then
    printf '%s%s\n' "$(cd "$cur" && pwd -P)" "$suffix"
  elif [[ -e "$cur" ]]; then
    local base_dir
    base_dir="$(cd "$(dirname "$cur")" && pwd -P)"
    printf '%s/%s%s\n' "$base_dir" "$(basename "$cur")" "$suffix"
  else
    printf '%s\n' "$target"
  fi
}

check_forbidden_path() {
  local flag="$1"
  local candidate="$2"
  local lowered
  lowered="$(printf '%s' "${candidate%/}" | tr '[:upper:]' '[:lower:]')"
  case "$lowered" in
    /applications/ohmymods|/applications/ohmymods/*|*steam*)
      echo "REFUSED: $flag target '$candidate' touches active Mac 2.4.0 IL2CPP or Steam." >&2
      exit 3
      ;;
  esac
}

guard_target_tree() {
  local flag="$1"
  local target="$2"
  check_forbidden_path "$flag" "$target"
  if [[ -L "$target" ]]; then
    check_forbidden_path "$flag (symlink)" "$(readlink "$target")"
  fi
  local canon
  canon="$(resolve_canonical_path "$target")"
  check_forbidden_path "$flag" "$canon"
  local sub
  for sub in publicized patchers plugins plugins/KingdomEnhancedMod BepInEx BepInEx/patchers BepInEx/plugins BepInEx/plugins/KingdomEnhancedMod; do
    if [[ -L "$target/$sub" ]]; then
      check_forbidden_path "$flag ($sub symlink)" "$(readlink "$target/$sub")"
    fi
    if [[ -e "$target/$sub" || -L "$target/$sub" ]]; then
      check_forbidden_path "$flag ($sub)" "$(resolve_canonical_path "$target/$sub")"
    fi
  done
}

guard_target_tree "--out" "$OUT_DIR"

ABS_INSTALL=""
if [[ -n "$INSTALL_DIR" ]]; then
  guard_target_tree "--install" "$INSTALL_DIR"
  if [[ ! -d "$INSTALL_DIR" ]]; then
    echo "ERROR: Install target directory does not exist: $INSTALL_DIR" >&2
    exit 1
  fi
  ABS_INSTALL="$(cd "$INSTALL_DIR" && pwd -P)"
  if [[ ! -f "$ABS_INSTALL/BepInEx/core/BepInEx.Unity.Mono.dll" ]]; then
    echo "ERROR: Install target '$ABS_INSTALL' does not contain BepInEx/core/BepInEx.Unity.Mono.dll" >&2
    exit 1
  fi
fi

resolve_dotnet() {
  local preferred="$1"
  local fallback="$2"
  if [[ -x "$preferred" ]]; then
    echo "$preferred"
  elif [[ -n "$fallback" && -x "$fallback" ]]; then
    echo "$fallback"
  elif command -v dotnet >/dev/null 2>&1; then
    command -v dotnet
  else
    echo ""
  fi
}

COMMON_LOCAL=""
if GIT_COMMON="$(git -C "$REPO_ROOT" rev-parse --git-common-dir 2>/dev/null)"; then
  COMMON_ROOT="$(cd "$REPO_ROOT" && cd "$GIT_COMMON/.." && pwd -P)"
  COMMON_LOCAL="$COMMON_ROOT/.local/toolchains"
fi
DOTNET8="${DOTNET8:-$(resolve_dotnet "$REPO_ROOT/.local/toolchains/dotnet/dotnet" "${COMMON_LOCAL:+$COMMON_LOCAL/dotnet/dotnet}")}"
DOTNET10="${DOTNET10:-$(resolve_dotnet "$REPO_ROOT/.local/toolchains/dotnet10/dotnet" "${COMMON_LOCAL:+$COMMON_LOCAL/dotnet10/dotnet}")}"

if [[ -z "$DOTNET10" ]]; then
  echo "ERROR: .NET 10 SDK is required to build mono/OhMyMods.MacMono.csproj (C# 14 extension properties)." >&2
  exit 1
fi
[[ -n "$DOTNET8" ]] || DOTNET8="$DOTNET10"

MANAGED_DIR="$GAME_ROOT/KingdomTwoCrowns.app/Contents/Resources/Data/Managed"
BEPINEX_CORE="$GAME_ROOT/BepInEx/core"
if [[ ! -f "$MANAGED_DIR/Assembly-CSharp.dll" ]]; then
  echo "ERROR: Missing $MANAGED_DIR/Assembly-CSharp.dll" >&2
  exit 1
fi
if [[ ! -f "$BEPINEX_CORE/BepInEx.Unity.Mono.dll" ]]; then
  echo "ERROR: Missing $BEPINEX_CORE/BepInEx.Unity.Mono.dll (install BepInEx 6 Mono first)" >&2
  exit 1
fi

export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export DOTNET_ROLL_FORWARD=Major
export NuGetAudit=false

mkdir -p "$OUT_DIR/publicized" "$OUT_DIR/patchers" "$OUT_DIR/plugins/KingdomEnhancedMod"

echo "[1/3] Generating publicized Assembly-CSharp.dll..."
"$DOTNET8" run --project "$REPO_ROOT/mono/tools/RefPublicizer/RefPublicizer.csproj" -c Release \
  -p:BepInExCoreDir="$BEPINEX_CORE" -- \
  "$MANAGED_DIR/Assembly-CSharp.dll" \
  "$OUT_DIR/publicized/Assembly-CSharp.dll"

echo "[2/3] Building OhMyMods.PublicizerPatcher (Release)..."
"$DOTNET8" build "$REPO_ROOT/mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj" -c Release \
  -p:BepInExCoreDir="$BEPINEX_CORE" \
  -o "$OUT_DIR/patchers" --nologo -v minimal

echo "[3/3] Building OhMyMods.MacMono / KingdomEnhancedMod.dll (Release, C# 14)..."
"$DOTNET10" build "$REPO_ROOT/mono/OhMyMods.MacMono.csproj" -c Release \
  -p:GameManagedDir="$MANAGED_DIR" \
  -p:GamePublicizedDir="$OUT_DIR/publicized" \
  -p:BepInExCoreDir="$BEPINEX_CORE" \
  -o "$OUT_DIR/plugins/KingdomEnhancedMod" --nologo -v minimal

CONFLICTING_DLLS=(System.Buffers.dll System.Memory.dll System.Numerics.Vectors.dll
  System.Threading.Tasks.Extensions.dll System.Runtime.CompilerServices.Unsafe.dll)
for dll in "${CONFLICTING_DLLS[@]}"; do
  file="$OUT_DIR/plugins/KingdomEnhancedMod/$dll"
  if [[ -e "$file" || -L "$file" ]]; then
    echo "ERROR: Conflicting Unity Mono BCL DLL in build output: $file. Use a clean output directory." >&2
    exit 1
  fi
done

echo "Build complete:"
echo "  Game   : $GAME_ROOT"
echo "  Patcher: $OUT_DIR/patchers/OhMyMods.PublicizerPatcher.dll"
echo "  Plugin : $OUT_DIR/plugins/KingdomEnhancedMod/KingdomEnhancedMod.dll"

if [[ -n "$ABS_INSTALL" ]]; then
  mkdir -p "$ABS_INSTALL/BepInEx/patchers" "$ABS_INSTALL/BepInEx/plugins/KingdomEnhancedMod"
  for dll in "${CONFLICTING_DLLS[@]}"; do
    rm -f "$ABS_INSTALL/BepInEx/plugins/KingdomEnhancedMod/$dll"
  done
  patcher_dst="$ABS_INSTALL/BepInEx/patchers/OhMyMods.PublicizerPatcher.dll"
  if [[ -L "$patcher_dst" ]]; then
    echo "REFUSED: --install target patcher is a symlink: $patcher_dst" >&2
    exit 3
  fi
  for src_dll in "$OUT_DIR/plugins/KingdomEnhancedMod/"*.dll; do
    dst_dll="$ABS_INSTALL/BepInEx/plugins/KingdomEnhancedMod/$(basename "$src_dll")"
    if [[ -L "$dst_dll" ]]; then
      echo "REFUSED: --install target plugin DLL is a symlink: $dst_dll" >&2
      exit 3
    fi
  done
  cp "$OUT_DIR/patchers/OhMyMods.PublicizerPatcher.dll" "$patcher_dst"
  cp "$OUT_DIR/plugins/KingdomEnhancedMod/"*.dll "$ABS_INSTALL/BepInEx/plugins/KingdomEnhancedMod/"
  echo "Installed into isolated Mac Mono directory: $ABS_INSTALL"
fi
