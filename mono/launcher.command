#!/bin/bash
# OhMyMods Mac 2.5.3 Mono 启动器（Kingdom Two Crowns 2.5.3 / 兼容 2.4.7 / Unity 6000.3.8f1 / Mono Universal 2 / BepInEx 6 Mono）
#
# 设计边界：
#   - 绝不修改玩家的 KingdomTwoCrowns.app；唯一包外操作是在 .app 所在目录按需创建相对符号链接
#     KingdomTwoCrowns_Data -> KingdomTwoCrowns.app/Contents/Resources/Data（BepInEx 探测所需）。
#   - 若目标位置已存在未知目录/文件/非预期链接，拒绝覆盖并提示人工处理。
#   - 仅支持 Mac 2.5.3 / 2.4.7 Mono（含 libmonobdwgc-2.0.dylib 且不含 GameAssembly.dylib）；
#     不适用于 Mac 2.4.0 IL2CPP 或 Steam IL2CPP。
#   - Bash 3.2 兼容（macOS 默认 /bin/bash）。
#
# 用法：
#   双击本文件；或终端运行：
#     ./launcher.command [--game <KingdomTwoCrowns.app 路径>] [--check-only] [--help] [游戏参数...]

set -u

APP_NAME="KingdomTwoCrowns.app"
EXE_REL="Contents/MacOS/KingdomTwoCrowns"
PLIST_REL="Contents/Info.plist"
MONO_DYLIB_REL="Contents/Frameworks/libmonobdwgc-2.0.dylib"
MANAGED_DLL_REL="Contents/Resources/Data/Managed/Assembly-CSharp.dll"
IL2CPP_DYLIB_REL="Contents/Frameworks/GameAssembly.dylib"
DATA_REL="Contents/Resources/Data"
DATA_ALIAS="KingdomTwoCrowns_Data"
SUPPORTED_VERSIONS="2.5.3 / 2.4.7"

usage() {
    cat <<'EOF'
OhMyMods Mac 2.5.3 Mono 启动器（兼容 2.4.7 Mono）

用法:
  ./launcher.command [--game <KingdomTwoCrowns.app 路径>] [--check-only] [--help] [游戏参数...]

选项:
  --game <路径>   显式指定 KingdomTwoCrowns.app 目录（或 Contents/MacOS/KingdomTwoCrowns）。
                  未指定时自动在启动器同目录或上级目录查找 KingdomTwoCrowns.app。
  --check-only    只读预检：核验游戏版本/Mono 运行时、Mod 文件与 Gatekeeper 隔离状态，
                  不创建任何文件或符号链接，不启动游戏。
  -h, --help      显示本帮助。

说明:
  - 其余参数将原样转发给游戏进程；保留参数 --doorstop* 将被拒绝。
  - 首次从浏览器下载解压后若 macOS 拦截 libdoorstop.dylib，请按报错提示信任本包目录。
EOF
}

die() {
    printf '错误: %s\n' "$*" >&2
    exit 1
}

info() {
    printf '%s\n' "$*"
}

resolve_dir() {
    (cd "$1" 2>/dev/null && pwd -P)
}

resolve_path() {
    local p="$1"
    local depth=0
    while [ -L "$p" ]; do
        depth=$((depth + 1))
        [ "$depth" -le 40 ] || return 1
        local t
        t="$(readlink "$p")" || return 1
        case "$t" in
            /*) p="$t" ;;
            *) p="$(dirname "$p")/$t" ;;
        esac
    done
    local d b
    d="$(resolve_dir "$(dirname "$p")")" || return 1
    b="$(basename "$p")"
    printf '%s/%s\n' "$d" "$b"
}

GAME_ARG=""
CHECK_ONLY=0
GAME_ARGS=()

while [ $# -gt 0 ]; do
    case "$1" in
        --game)
            [ $# -ge 2 ] || die "--game 需要一个路径参数。"
            [ -z "$GAME_ARG" ] || die "--game 只能指定一次。"
            GAME_ARG="$2"
            shift 2
            ;;
        --check-only)
            CHECK_ONLY=1
            shift
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        --doorstop*)
            die "拒绝保留参数（不允许覆盖加载器配置）: $1"
            ;;
        *)
            GAME_ARGS[${#GAME_ARGS[@]}]="$1"
            shift
            ;;
    esac
done

SCRIPT_DIR="$(resolve_dir "$(dirname "$0")")" || die "无法解析启动器所在目录。"
PARENT_DIR="$(resolve_dir "$SCRIPT_DIR/..")" || die "无法解析上级目录。"

# 1. 校验本包核心文件
for req in \
    "run_bepinex.sh" \
    "libdoorstop.dylib" \
    "BepInEx/core/BepInEx.Unity.Mono.Preloader.dll" \
    "BepInEx/core/BepInEx.Unity.Mono.dll" \
    "BepInEx/patchers/OhMyMods.PublicizerPatcher.dll" \
    "BepInEx/plugins/KingdomEnhancedMod/KingdomEnhancedMod.dll" \
    "BepInEx/config/BepInEx.cfg"
do
    [ -f "$SCRIPT_DIR/$req" ] || die "缺少本包必需文件：${req}（请确认压缩包已完整解压）。"
done
[ -x "$SCRIPT_DIR/run_bepinex.sh" ] || die "run_bepinex.sh 缺少可执行权限，请执行：chmod +x \"${SCRIPT_DIR}/run_bepinex.sh\""

conflicts=()
for dll in System.Buffers.dll System.Memory.dll System.Numerics.Vectors.dll \
    System.Threading.Tasks.Extensions.dll System.Runtime.CompilerServices.Unsafe.dll; do
    file="$SCRIPT_DIR/BepInEx/plugins/KingdomEnhancedMod/$dll"
    if [ -e "$file" ] || [ -L "$file" ]; then
        conflicts+=("$file")
    fi
done
if [ "${#conflicts[@]}" -ne 0 ]; then
    printf '错误: 检测到与 Unity 6 Mono 冲突的旧版 DLL。请在终端运行以下命令，再重试。\n' >&2
    printf '  rm -f' >&2
    printf ' %q' "${conflicts[@]}" >&2
    printf '\n' >&2
    exit 1
fi

# 2. 校验 BepInEx.cfg [Logging.Console] 节必备 TTY 驱动项（防非终端 / Finder 启动崩溃）
if ! awk '
    /^[[:space:]]*\[/ { in_console = ($0 ~ /^[[:space:]]*\[Logging\.Console\][[:space:]]*$/); next }
    in_console && /^[[:space:]]*ForceBepInExTTYDriver[[:space:]]*=[[:space:]]*true([[:space:]]|$)/ { found = 1; exit 0 }
    END { exit (found ? 0 : 1) }
' "$SCRIPT_DIR/BepInEx/config/BepInEx.cfg"; then
    die "BepInEx/config/BepInEx.cfg 的 [Logging.Console] 节缺少 ForceBepInExTTYDriver = true；在 macOS Finder/非终端环境下启动会触发 BepInEx Mono Preloader 崩溃。请恢复本包自带的 BepInEx.cfg 或在 [Logging.Console] 下开启该项。"
fi

# 3. 只读检测 Gatekeeper 隔离属性（绝不静默清除，提示命令仅针对本包 3 个入口文件，不递归也不触及 .app）
if command -v xattr >/dev/null 2>&1; then
    if xattr -p com.apple.quarantine "$SCRIPT_DIR/libdoorstop.dylib" >/dev/null 2>&1; then
        printf '错误: 检测到 libdoorstop.dylib 带有 macOS 下载隔离属性（com.apple.quarantine），系统会阻止注入加载。\n' >&2
        printf '请确认本包来自可信官方 Release 后，在终端仅对本包加载器与脚本文件解除隔离（不递归、不触及 .app），再重新运行：\n' >&2
        printf '  xattr -d com.apple.quarantine "%s/libdoorstop.dylib" "%s/launcher.command" "%s/run_bepinex.sh"\n' "$SCRIPT_DIR" "$SCRIPT_DIR" "$SCRIPT_DIR" >&2
        exit 1
    fi
fi

# 4. 自动发现或解析 KingdomTwoCrowns.app（保留 .app 路径本身，不强行拆解顶层符号链接）
APP_PATH=""
if [ -n "$GAME_ARG" ]; then
    case "$GAME_ARG" in
        *.app/Contents/MacOS/*)
            APP_CANDIDATE="${GAME_ARG%/Contents/MacOS/*}"
            ;;
        *)
            APP_CANDIDATE="${GAME_ARG%/}"
            ;;
    esac
    [ -d "$APP_CANDIDATE" ] || die "找不到指定的游戏目录：${APP_CANDIDATE}"
    APP_DIR_TMP="$(resolve_dir "$(dirname "$APP_CANDIDATE")")" || die "无法解析游戏所在目录：${APP_CANDIDATE}"
    APP_PATH="${APP_DIR_TMP}/$(basename "$APP_CANDIDATE")"
else
    IN_SAME=0
    IN_PARENT=0
    [ -d "$SCRIPT_DIR/$APP_NAME" ] && IN_SAME=1
    if [ "$PARENT_DIR" != "$SCRIPT_DIR" ] && [ -d "$PARENT_DIR/$APP_NAME" ]; then
        IN_PARENT=1
    fi
    if [ "$IN_SAME" -eq 1 ] && [ "$IN_PARENT" -eq 1 ]; then
        die "同时在当前目录与上级目录检测到 ${APP_NAME}，存在歧义。请仅保留一处，或使用 --game <路径> 明确指定。"
    elif [ "$IN_SAME" -eq 1 ]; then
        APP_PATH="${SCRIPT_DIR}/${APP_NAME}"
    elif [ "$IN_PARENT" -eq 1 ]; then
        APP_PATH="${PARENT_DIR}/${APP_NAME}"
    else
        die "未在当前目录（${SCRIPT_DIR}）或上级目录（${PARENT_DIR}）找到 ${APP_NAME}。请将本包解压到 ${APP_NAME} 同目录或其子目录内，或使用 --game <路径> 指定。"
    fi
fi

APP_DIR="$(dirname "$APP_PATH")"
APP_BASENAME="$(basename "$APP_PATH")"

# 5. 核验目标 .app 为 Mac 2.5.3 / 2.4.7 Mono（绝不修改 .app）
[ -x "$APP_PATH/$EXE_REL" ] || die "游戏可执行文件不存在或不可执行：${APP_PATH}/${EXE_REL}"
if [ -e "$APP_PATH/$IL2CPP_DYLIB_REL" ]; then
    die "检测到 IL2CPP 版游戏（含 ${IL2CPP_DYLIB_REL}）。本包（Mac 2.5.3 Mono）仅适用于 Mac ${SUPPORTED_VERSIONS} Mono，不适用于 Mac 2.4.0 IL2CPP 或 Steam IL2CPP 版本。"
fi
[ -f "$APP_PATH/$MONO_DYLIB_REL" ] || die "未检测到 Mono 运行时（缺少 ${MONO_DYLIB_REL}）。本包仅适用于 Mac ${SUPPORTED_VERSIONS} Mono 版本。"
[ -f "$APP_PATH/$MANAGED_DLL_REL" ] || die "未检测到 Managed 程序集（缺少 ${MANAGED_DLL_REL}），游戏目录可能不完整或非 Mono 版本。"
[ -f "$APP_PATH/$PLIST_REL" ] || die "缺少游戏 Info.plist：${APP_PATH}/${PLIST_REL}"

GAME_SHORT_VER="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$APP_PATH/$PLIST_REL" 2>/dev/null || /usr/bin/defaults read "$APP_PATH/Contents/Info" CFBundleShortVersionString 2>/dev/null || true)"
case "$GAME_SHORT_VER" in
    2.5.3|2.4.7) ;;
    *)
        die "游戏版本不匹配：检测到 CFBundleShortVersionString='${GAME_SHORT_VER:-未知}'，本包仅支持 Mac ${SUPPORTED_VERSIONS} Mono。"
        ;;
esac

# 6. 核验或按需创建 KingdomTwoCrowns_Data 相对符号链接（位于 .app 所在目录）
ALIAS_PATH="${APP_DIR}/${DATA_ALIAS}"
DESIRED_TARGET="${APP_BASENAME}/${DATA_REL}"
EXPECTED_DATA_PHYS="$(resolve_path "${APP_PATH}/${DATA_REL}")" || die "无法解析游戏 Data 目录物理路径。"
ALIAS_STATUS="ok"

if [ -L "$ALIAS_PATH" ]; then
    CUR_PHYS="$(resolve_path "$ALIAS_PATH" 2>/dev/null || true)"
    if [ "$CUR_PHYS" != "$EXPECTED_DATA_PHYS" ]; then
        die "游戏目录下已有 ${DATA_ALIAS} 符号链接，但指向异常（当前：$(readlink "$ALIAS_PATH" 2>/dev/null || printf '未知')）。为防误删，请手动检查并移走后重试。"
    fi
    ALIAS_STATUS="reuse (${ALIAS_PATH} -> $(readlink "$ALIAS_PATH"))"
elif [ -e "$ALIAS_PATH" ]; then
    die "游戏目录下 ${ALIAS_PATH} 已被非符号链接的文件或目录占用。为防数据丢失，请确认无用后手动移走再重试。"
else
    if [ "$CHECK_ONLY" -eq 1 ]; then
        ALIAS_STATUS="missing (启动时将自动创建：${ALIAS_PATH} -> ${DESIRED_TARGET})"
    else
        ln -s "$DESIRED_TARGET" "$ALIAS_PATH" || die "无法在 ${APP_DIR} 创建符号链接 ${DATA_ALIAS} -> ${DESIRED_TARGET}（请检查目录写权限）。"
        ALIAS_STATUS="created (${ALIAS_PATH} -> ${DESIRED_TARGET})"
    fi
fi

if [ "$CHECK_ONLY" -eq 1 ]; then
    info "[CHECK-ONLY PASS] OhMyMods Mac ${GAME_SHORT_VER} Mono 启动预检通过"
    info "  Mod 目录   : ${SCRIPT_DIR}"
    info "  游戏目标   : ${APP_PATH} (v${GAME_SHORT_VER} Mono)"
    info "  Data 链接  : ${ALIAS_STATUS}"
    info "  启动命令   : cd \"${SCRIPT_DIR}\" && ./run_bepinex.sh \"${APP_PATH}\" --doorstop-mono-dll-search-path-override \"${SCRIPT_DIR}/BepInEx/core\""
    exit 0
fi

info "正在通过 BepInEx 6 Mono 启动 Kingdom Two Crowns (${GAME_SHORT_VER} Mono)..."
info "  Mod 目录 : ${SCRIPT_DIR}"
info "  游戏目标 : ${APP_PATH}"
info "  Data 链接: ${ALIAS_STATUS}"

cd "$SCRIPT_DIR" || die "无法切换到 Mod 目录：${SCRIPT_DIR}"
export MONO_GC_PARAMS="${MONO_GC_PARAMS:-incremental=1}"
if [ "${#GAME_ARGS[@]}" -gt 0 ]; then
    exec ./run_bepinex.sh "$APP_PATH" --doorstop-mono-dll-search-path-override "${SCRIPT_DIR}/BepInEx/core" "${GAME_ARGS[@]}"
else
    exec ./run_bepinex.sh "$APP_PATH" --doorstop-mono-dll-search-path-override "${SCRIPT_DIR}/BepInEx/core"
fi
