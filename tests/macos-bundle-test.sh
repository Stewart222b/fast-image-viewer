#!/usr/bin/env bash
set -euo pipefail
source_root="$(cd "$(dirname "$0")/.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
root="$tmp/project with spaces"
mkdir -p "$root/cross/macos" "$root/tests" "$tmp/bin" "$tmp/state"
cp "$source_root/build-macos.sh" "$root/build-macos.sh"
cp "$source_root/cross/macos/Info.plist.in" "$root/cross/macos/Info.plist.in"
cp "$source_root/cross/macos/AppIcon.icns" "$root/cross/macos/AppIcon.icns"
cp "$source_root/cross/macos/launcher.c" "$root/cross/macos/launcher.c"
cp "$source_root/cross/macos/NativeAppearance.m" "$root/cross/macos/NativeAppearance.m"
cp "$source_root/cross/macos/NativeTrackpad.m" "$root/cross/macos/NativeTrackpad.m"
cp "$source_root/cross/macos/NativeFullscreen.m" "$root/cross/macos/NativeFullscreen.m"
cp "$source_root/cross/macos/build-native.sh" "$root/cross/macos/build-native.sh"
cp "$source_root/cross/FastImageViewer.Desktop.csproj" "$root/cross/FastImageViewer.Desktop.csproj"
chmod +x "$root/build-macos.sh"
cat > "$tmp/bin/uname" <<'SH'
#!/bin/sh
case "$1" in -s) echo Darwin;; -m) echo arm64;; esac
SH
# The bundle script asks for the SDK version and path, then compiles through
# `xcrun clang`; the stub records those invocations instead of building.
cat > "$tmp/bin/xcrun" <<'SH'
#!/bin/sh
case "$*" in
  *--show-sdk-version*) echo "${MOCK_SDK_VERSION:-26.0}" ;;
  *--show-sdk-path*) echo /mock/sdk ;;
  clang*) shift; exec "$(dirname "$0")/clang" "$@" ;;
  *) exit 0 ;;
esac
SH
cat > "$tmp/bin/clang" <<'SH'
#!/bin/bash
printf 'clang %s\n' "$*" >> "$STATE/clang"
out=''
prev=''
for arg in "$@"; do [[ "$prev" == -o ]] && out="$arg"; prev="$arg"; done
[[ -n "$out" ]] || exit 3
mkdir -p "$(dirname "$out")"
printf '#!/bin/sh\n' > "$out"
chmod +x "$out"
SH
cat > "$tmp/bin/dotnet" <<'SH'
#!/bin/bash
set -e
printf '%s\n' "$*" >> "$STATE/dotnet"
[[ "${FAIL_PUBLISH:-0}" != 1 ]] || exit 17
out=''
prev=''
for arg in "$@"; do [[ "$prev" == -o ]] && out="$arg"; prev="$arg"; done
mkdir -p "$out"
printf '#!/bin/sh\n' > "$out/FastImageViewer"; chmod +x "$out/FastImageViewer"
touch "$out/FastImageViewer.dll" "$out/libhostfxr.dylib"
SH
for tool in plutil codesign ditto; do cat > "$tmp/bin/$tool" <<'SH'
#!/bin/bash
printf '%s %s\n' "$(basename "$0")" "$*" >> "$STATE/tools"
if [[ "$(basename "$0")" == ditto ]]; then touch "$6"; fi
SH
done
cat > "$tmp/bin/file" <<'SH'
#!/bin/sh
case "$1" in *.dll|*.json|*.pdb|*.xml) echo 'ASCII text' ;; *) echo 'Mach-O 64-bit executable' ;; esac
SH
cat > "$tmp/bin/ps" <<'SH'
#!/bin/sh
printf '%s\n' "${RUNNING_VIEWER:-}"
SH
chmod +x "$tmp/bin/"*
# The bundle script also probes $HOME/.dotnet before falling back to PATH. Point
# HOME at the sandbox so a real SDK on the runner cannot shadow the stubs.
mkdir -p "$tmp/home"
unset DOTNET_ROOT
export HOME="$tmp/home"
export PATH="$tmp/bin:$PATH" STATE="$tmp/state"

# Default RID follows mocked host architecture; all output stays in this temporary project.
"$root/build-macos.sh"
app="$root/artifacts/macos/osx-arm64/Fast Image Viewer.app"
version="$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' "$root/cross/FastImageViewer.Desktop.csproj")"
# The launcher is compiled natively for the target architecture.
grep -q -- '-arch arm64' "$STATE/clang"
grep -q -- 'NativeFullscreen.m' "$STATE/clang"
# The self-contained runtime, including hostfxr, is published beside the managed assembly.
grep -q -- '--self-contained true' "$STATE/dotnet"
grep -q -- '-p:UseAppHost=true' "$STATE/dotnet"
grep -q -- '-p:PublishSingleFile=false' "$STATE/dotnet"
[[ -x "$app/Contents/MacOS/FastImageViewer" ]]
[[ -f "$app/Contents/Resources/runtime/FastImageViewer.dll" ]]
[[ -f "$app/Contents/Resources/runtime/libhostfxr.dylib" ]]
[[ -f "$app/Contents/Resources/runtime/libFastImageViewerNative.dylib" ]]
grep -q "<string>$version</string>" "$app/Contents/Info.plist"
grep -q '<string>Alternate</string>' "$app/Contents/Info.plist"
grep -q '<string>AppIcon</string>' "$app/Contents/Info.plist"
cmp "$source_root/cross/macos/AppIcon.icns" "$app/Contents/Resources/AppIcon.icns"
grep -q 'codesign --verify --verbose' "$STATE/tools"
[[ -f "$root/artifacts/macos/osx-arm64/Fast-Image-Viewer-$version-osx-arm64.zip" ]]

# Invalid RID is rejected before dotnet is invoked.
: > "$STATE/dotnet"
if "$root/build-macos.sh" linux-x64 >/dev/null 2>&1; then exit 1; fi
[[ ! -s "$STATE/dotnet" ]]

# Publish failures abort before bundle creation/signing/archive.
: > "$STATE/tools"
if FAIL_PUBLISH=1 "$root/build-macos.sh" osx-x64 >/dev/null 2>&1; then echo 'publish failure was ignored' >&2; exit 1; fi
! grep -q 'codesign\|ditto' "$STATE/tools"

# Publishing from a checkout must not remove a running app's runtime.
touch "$app/marker"
if FAIL_PUBLISH=1 "$root/build-macos.sh" osx-arm64 >/dev/null 2>&1; then exit 1; fi
[[ -f "$app/marker" ]] || { echo 'failed publish removed the previous app' >&2; exit 1; }
archive="$root/artifacts/macos/osx-arm64/Fast-Image-Viewer-$version-osx-arm64.zip"
mv "$archive" "$archive.old"
RUNNING_VIEWER="$(cd "$app" && pwd -P)/Contents/MacOS/FastImageViewer" "$root/build-macos.sh" osx-arm64
[[ -f "$archive" && -f "$app/marker" ]] || { echo 'in-use app was replaced or archive not updated' >&2; exit 1; }
"$root/build-macos.sh" osx-arm64
[[ ! -e "$app/marker" && -f "$app/Contents/Resources/runtime/FastImageViewer.dll" ]]

# An SDK without Liquid Glass headers warns but still builds the bundle.
: > "$STATE/clang"
MOCK_SDK_VERSION=15.4 "$root/build-macos.sh" osx-x64 >/dev/null 2>"$tmp/old-sdk.err"
! grep -q 'Liquid Glass headers' "$tmp/old-sdk.err" && { echo 'missing an SDK warning' >&2; exit 1; }
[[ -x "$root/artifacts/macos/osx-x64/Fast Image Viewer.app/Contents/MacOS/FastImageViewer" ]]

echo 'PASS macOS bundle structure, metadata, flags, RID validation, SDK fallback and failure handling'
