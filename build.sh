#!/usr/bin/env bash
# Build and assemble a native ARM64 PortMaster package for Corpse Party (2021)
# (GOG Windows build, Unity 2020.3.14f1 Mono, native Unity Audio) targeting 64-bit ARM
# Linux handhelds (Anbernic RG Vita PRO / ROCKNIX 1080p and R36S / Arch-R 640x480 1 GB).
#
# Usage:
#   ./build.sh --game <path-to-Corpse-Party-GOG-dir-or-installer.exe>
#              [--out <dir>] [--prebuilt <dir-with-arm64-runtimes>] [--pmunity <checkout-dir>] [--release [tag]]
set -euo pipefail

ROOT="$(cd -P "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
GAME_SRC=""
OUT_DIR="$ROOT/out/portmaster"
PREBUILT_DIR="${CORPSEPARTY_PREBUILT:-$ROOT/prebuilt/arm64}"
PMUNITY_DIR="${PMUNITY:-$ROOT/vendor/portmaster-unity}"
MONO_WORK="${MONO_WORK:-$ROOT/.mono64}"
UNITY_VER="2020.3.14f1"
UNITYPY_URL="https://files.pythonhosted.org/packages/10/a4/5b1c786cae645d30c882eac7933ab7c8916e13f1a571bf7d0f2cdc942a52/unitypy-1.25.4.tar.gz"
TPK_SHA256="16f1f8b809d1cd3bc3aeebf0cd43ecd3690b326a7a88b2273e57bcd83f5df608"
MAKE_RELEASE=0
RELEASE_TAG="v1.0.0"

while [ $# -gt 0 ]; do
  case "$1" in
    --game)     GAME_SRC="$2"; shift 2 ;;
    --out)      OUT_DIR="$2"; shift 2 ;;
    --prebuilt) PREBUILT_DIR="$2"; shift 2 ;;
    --pmunity)  PMUNITY_DIR="$2"; shift 2 ;;
    --release)
      MAKE_RELEASE=1
      if [ $# -ge 2 ] && [[ "$2" != --* ]]; then
        RELEASE_TAG="$2"; shift 2
      else
        shift
      fi
      ;;
    -h|--help)  sed -n '2,8p' "$0"; exit 0 ;;
    *)          echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

if [ -z "$GAME_SRC" ] || [ ! -e "$GAME_SRC" ]; then
  echo "Error: specify --game <path-to-Corpse-Party-GOG-install-dir-or-installer.exe>." >&2
  exit 2
fi

DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
[ -x "$DOTNET" ] || { echo "Error: .NET 8 SDK ('dotnet') is required." >&2; exit 1; }
if [ -z "${DOTNET_ROOT:-}" ]; then
  _dotnet_dir="$(dirname "$(readlink -f "$DOTNET")")"
  [ -d "$_dotnet_dir/host" ] && export DOTNET_ROOT="$_dotnet_dir"
fi

PYTHON="${PYTHON:-$(command -v python3)}"
[ -x "$PYTHON" ] || { echo "Error: python3 is required." >&2; exit 1; }
"$PYTHON" -c 'import UnityPy, lz4.block' >/dev/null 2>&1 || {
  echo "Error: Python packages 'UnityPy' and 'lz4' are required (pip install UnityPy lz4)." >&2
  exit 1
}
command -v ffmpeg >/dev/null 2>&1 && command -v ffprobe >/dev/null 2>&1 || {
  echo "Error: 'ffmpeg' and 'ffprobe' (with libvpx + libvorbis) are required for OP video transcoding." >&2
  exit 1
}

WORK="$ROOT/work"
mkdir -p "$WORK/players" "$WORK/winbcl" "$OUT_DIR"

if [ -f "$GAME_SRC" ]; then
  command -v innoextract >/dev/null 2>&1 || { echo "Error: 'innoextract' is required to extract GOG .exe installers." >&2; exit 1; }
  echo "==> Extracting GOG Windows installer: $GAME_SRC..."
  rm -rf "$WORK/gog" && mkdir -p "$WORK/gog"
  innoextract -d "$WORK/gog" "$GAME_SRC"
  GAME_SRC="$WORK/gog"
fi
GAME_SRC="$(cd -P "$GAME_SRC" && pwd -P)"

DATA_DIR=""
for cand in "$GAME_SRC/CorpseParty_Data" "$GAME_SRC/app/CorpseParty_Data" "$GAME_SRC"; do
  if [ -d "$cand/Managed" ] && [ -f "$cand/globalgamemanagers" ]; then
    DATA_DIR="$cand"
    break
  fi
done
[ -n "$DATA_DIR" ] || { echo "Error: 'CorpseParty_Data' not found in $GAME_SRC" >&2; exit 1; }

if [ ! -d "$PMUNITY_DIR/.git" ]; then
  PMUNITY_DIR="$ROOT/vendor/portmaster-unity"
  if [ ! -d "$PMUNITY_DIR/.git" ]; then
    echo "==> Cloning wild1walker/portmaster-unity..."
    mkdir -p "$(dirname "$PMUNITY_DIR")"
    git clone --depth 1 --recurse-submodules --shallow-submodules \
      https://github.com/wild1walker/portmaster-unity "$PMUNITY_DIR"
  fi
fi

PMU_BIN="$PMUNITY_DIR/setup-rs/target/release/pmu"
if [ ! -x "$PMU_BIN" ]; then
  (cd "$PMUNITY_DIR/setup-rs" && cargo build --release --bin pmu)
fi

PMHLSLCC_BIN="$PMUNITY_DIR/tools/hlslcc/out/pmhlslcc"
[ -x "$PMHLSLCC_BIN" ] || "$PMUNITY_DIR/tools/hlslcc/build.sh"

ASMPATCH_DLL="$PMUNITY_DIR/tools/asmpatch/out/any/asmpatch.dll"
[ -f "$ASMPATCH_DLL" ] || "$DOTNET" build "$PMUNITY_DIR/tools/asmpatch/asmpatch.csproj" \
  -c Release -o "$PMUNITY_DIR/tools/asmpatch/out/any" -v q -nologo

TPK_FILE="${PMU_TPK:-$WORK/lzma.tpk}"
if [ ! -f "$TPK_FILE" ]; then
  curl -fsSL "$UNITYPY_URL" | tar -xzO unitypy-1.25.4/UnityPy/resources/lzma.tpk > "$TPK_FILE"
  echo "$TPK_SHA256  $TPK_FILE" | sha256sum -c -
fi
export PMU_TPK="$TPK_FILE"
export PMHLSLCC="$PMHLSLCC_BIN"

echo "==> Building CorpsePartyPatcher..."
"$DOTNET" build "$ROOT/tools/CorpsePartyPatcher/CorpsePartyPatcher.csproj" -c Release \
  -p:MonoCecilPath="$PMUNITY_DIR/tools/asmpatch/out/any/Mono.Cecil.dll" -v q -nologo
PATCHER_DLL="$ROOT/tools/CorpsePartyPatcher/bin/Release/net8.0/CorpsePartyPatcher.dll"

# Locate ARM64 open-source runtime components
UA_HOST="$PREBUILT_DIR/ua_host"
LIBIL2CPP_MONO="$PREBUILT_DIR/libil2cpp.so"
MONO_DIR="$PREBUILT_DIR/unity-2020.3-mbe"
[ -x "$UA_HOST" ] || UA_HOST="$PMUNITY_DIR/runtime/host/out/arm64/ua_host"
[ -f "$LIBIL2CPP_MONO" ] || LIBIL2CPP_MONO="$PMUNITY_DIR/runtime/mono64/out/arm64/libil2cpp_mono.so"
[ -f "$MONO_DIR/libmonobdwgc-2.0.so" ] || MONO_DIR="$MONO_WORK/out/unity-2020.3-mbe"

[ -x "$UA_HOST" ] || OPENH264=0 "$PMUNITY_DIR/runtime/build.sh"
[ -f "$LIBIL2CPP_MONO" ] || "$PMUNITY_DIR/runtime/mono64/build.sh"
[ -f "$MONO_DIR/libmonobdwgc-2.0.so" ] || "$PMUNITY_DIR/tools/mono64/build-mono.sh" "$UNITY_VER" "$MONO_WORK"

# Fetch official Unity 2020.3.14f1 Android ARM64 IL2CPP player
PLAYER_DIR="$WORK/players/$UNITY_VER"
if [ ! -f "$PLAYER_DIR/Variations/il2cpp/Release/Libs/arm64-v8a/libunity.so" ]; then
  echo "==> Fetching official Unity $UNITY_VER ARM64 Android player..."
  "$PMU_BIN" player fetch "$UNITY_VER" "$PLAYER_DIR" --backend il2cpp --abi arm64-v8a --managed
fi

echo "==> Converting DX11 shaders (GLES 3.00), settings, and 2,692 textures (1.0x ASTC 6x6; 4x4 sharp UI/fonts/portraits)..."
rm -rf "$WORK/converted_core" && mkdir -p "$WORK/converted_core"
"$PMU_BIN" convert "$DATA_DIR" "$WORK/converted_core" \
  --config "$ROOT/tools/convert.json" --steps shaders,settings,textures

echo "==> Staging assets, downscaling built-in Linux VP8 openings, and patching globalgamemanagers + Managed DLLs..."
rm -rf "$WORK/staged_data" "$WORK/asmpatch_out"
mkdir -p "$WORK/staged_data"
cp -al "$DATA_DIR/." "$WORK/staged_data/"
# Replace Managed/ and globalgamemanagers/resources.assets with non-hardlinked copies before mutating
rm -rf "$WORK/staged_data/Managed"
cp -a "$DATA_DIR/Managed" "$WORK/staged_data/Managed"
cp --remove-destination -f "$DATA_DIR/globalgamemanagers" "$WORK/staged_data/globalgamemanagers"
cp --remove-destination -f "$DATA_DIR/resources.assets" "$WORK/staged_data/resources.assets"
# Drop unused 115 MiB Windows H.264 StreamingAssets/Movie/*.mp4 (MovieCTRL uses built-in VP8 LinuxOP / LinuxOPEn)
rm -rf "$WORK/staged_data/StreamingAssets/Movie"

# Overlay converted shaders, settings, and ASTC textures (including StreamingAssets/PC/* bundles)
(cd "$WORK/converted_core" && find . -type f ! -name '.pmunity.json' -print0) | while IFS= read -r -d '' rel; do
  mkdir -p "$WORK/staged_data/$(dirname "$rel")"
  cp --remove-destination -f "$WORK/converted_core/$rel" "$WORK/staged_data/$rel"
done

# Audit GLES 3.00 shaders across staged assets
"$PYTHON" "$ROOT/tools/audit_gles3_assets.py" --audit "$WORK/staged_data"

# Transcode built-in LinuxOP & LinuxOPEn in-place to 540p 4-slice VP8 preserving both 2010 & 2015 Vorbis tracks
"$PYTHON" "$ROOT/tools/downscale_linux_ops.py" "$WORK/staged_data" 540

# Remap PC_XBOX_1P_* InputManager entries for Android ua_host + disable Log/Warning stack traces
"$PYTHON" "$ROOT/tools/patch_ggm.py" "$WORK/staged_data/globalgamemanagers"

# Patch Managed DLLs: asmpatch (loose StreamingAssets) + CorpsePartyPatcher
mkdir -p "$WORK/asmpatch_out"
"$DOTNET" "$ASMPATCH_DLL" --with=streaming-assets-all "$WORK/staged_data/Managed" "$WORK/asmpatch_out"
if compgen -G "$WORK/asmpatch_out/*.dll" >/dev/null; then
  cp -f "$WORK/asmpatch_out"/*.dll "$WORK/staged_data/Managed/"
fi
"$DOTNET" "$PATCHER_DLL" "$WORK/staged_data/Managed"

echo "==> Checking Unity $UNITY_VER Unix BCL (winbcl)..."
mkdir -p "$WORK/winbcl"
"$PMU_BIN" winbcl "$WORK/staged_data" "$WORK/winbcl" --player "$PLAYER_DIR" >/dev/null || true
BCL_ARGS=()
for dll in "$WORK/winbcl"/*.dll; do
  [ -f "$dll" ] && BCL_ARGS+=(--managed-file "$dll")
done

DEST="$OUT_DIR/corpseparty"
rm -rf "$DEST" && mkdir -p "$DEST/lib" "$DEST/data"

echo "==> Packing Android ARM64 APK + loose StreamingAssets..."
rm -rf "$WORK/android" && mkdir -p "$WORK/android"
"$PMU_BIN" android-data \
  --src "$WORK/staged_data" \
  --pkg "$PLAYER_DIR" \
  --out "$WORK/android" \
  --name "corpseparty" \
  --package "com.mages.corpseparty" \
  --version-code 1 \
  --mono64 \
  --mt-rendering on \
  --swappy off \
  --streaming-assets loose \
  --pack apk \
  --zip-dir "$DEST" \
  --force \
  "${BCL_ARGS[@]}"
cp -f "$WORK/android/plugins.map" "$DEST/plugins.map"

echo "==> Re-chunking audio/manifest AssetBundles (128 KiB LZ4) and switching BGM/Voice2 (~287 MiB) to Streaming..."
"$PYTHON" "$ROOT/tools/rechunk_audio_bundles.py" "$DEST/Game_Data/StreamingAssets/PC"

cp -f "$ROOT/portmaster/Corpse Party.sh" "$OUT_DIR/Corpse Party.sh"
chmod 755 "$OUT_DIR/Corpse Party.sh"
cp -f "$ROOT/portmaster/corpseparty/port.env" "$DEST/port.env"
cp -f "$ROOT/portmaster/corpseparty/gamepad.ini" "$DEST/gamepad.ini"
cp -f "$ROOT/portmaster/corpseparty/port.json" "$DEST/port.json"
cp -f "$ROOT/portmaster/corpseparty/gameinfo.xml" "$DEST/gameinfo.xml"
[ -f "$ROOT/portmaster/corpseparty/screenshot.jpg" ] && cp -f "$ROOT/portmaster/corpseparty/screenshot.jpg" "$DEST/screenshot.jpg"
if [ -d "$ROOT/portmaster/corpseparty/licenses" ]; then
  mkdir -p "$DEST/licenses"
  cp -a "$ROOT/portmaster/corpseparty/licenses/." "$DEST/licenses/"
fi
cp -f "$UA_HOST" "$DEST/ua_host" && chmod 755 "$DEST/ua_host"
cp -f "$PLAYER_DIR/Variations/il2cpp/Release/Libs/arm64-v8a/libmain.so" "$DEST/lib/libmain.so"
cp -f "$PLAYER_DIR/Variations/il2cpp/Release/Libs/arm64-v8a/libunity.so" "$DEST/lib/libunity.so"
cp -f "$LIBIL2CPP_MONO" "$DEST/lib/libil2cpp.so"
cp -f "$MONO_DIR/libmonobdwgc-2.0.so" "$DEST/lib/libmonobdwgc-2.0.so"
[ -f "$MONO_DIR/libMonoPosixHelper.so" ] && cp -f "$MONO_DIR/libMonoPosixHelper.so" "$DEST/lib/libMonoPosixHelper.so"
[ -f "$MONO_DIR/libmono-native.so" ] && cp -f "$MONO_DIR/libmono-native.so" "$DEST/lib/libmono-native.so"

if [ "$MAKE_RELEASE" -eq 1 ]; then
  REL_ZIP="$ROOT/out/CorpseParty-ARM64-Runtime-${RELEASE_TAG}.zip"
  REL_STAGE="$WORK/rel_stage"
  rm -rf "$REL_STAGE" "$REL_ZIP"
  mkdir -p "$REL_STAGE/arm64/unity-2020.3-mbe"
  cp -f "$UA_HOST" "$REL_STAGE/arm64/ua_host"
  cp -f "$LIBIL2CPP_MONO" "$REL_STAGE/arm64/libil2cpp.so"
  cp -f "$MONO_DIR/libmonobdwgc-2.0.so" "$REL_STAGE/arm64/unity-2020.3-mbe/"
  [ -f "$MONO_DIR/libMonoPosixHelper.so" ] && cp -f "$MONO_DIR/libMonoPosixHelper.so" "$REL_STAGE/arm64/unity-2020.3-mbe/"
  [ -f "$MONO_DIR/libmono-native.so" ] && cp -f "$MONO_DIR/libmono-native.so" "$REL_STAGE/arm64/unity-2020.3-mbe/"
  (cd "$REL_STAGE" && zip -q -r -9 "$REL_ZIP" arm64)
  rm -rf "$REL_STAGE"
  echo "==> Built clean open-source runtime archive: $REL_ZIP ($(du -h "$REL_ZIP" | awk '{print $1}'))"
fi

echo "==> Done! PortMaster package ready in $OUT_DIR (Corpse Party.sh + corpseparty/)"
du -sh "$DEST"
