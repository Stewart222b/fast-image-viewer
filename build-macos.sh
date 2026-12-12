#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "$0")" && pwd)"
project="$root/cross/FastImageViewer.Desktop.csproj"
if [[ -x "${DOTNET_ROOT:-}/dotnet" ]]; then
  export PATH="$DOTNET_ROOT:$PATH"
elif [[ -x "$HOME/.dotnet/dotnet" ]]; then
  export DOTNET_ROOT="$HOME/.dotnet"
  export PATH="$DOTNET_ROOT:$PATH"
fi
[[ "$(uname -s)" == Darwin ]] || { echo 'macOS bundles must be built on Darwin.' >&2; exit 1; }
command -v dotnet >/dev/null || { echo '.NET 8 SDK not found.' >&2; exit 1; }

if [[ $# -gt 1 ]]; then echo 'Usage: build-macos.sh [osx-arm64|osx-x64]' >&2; exit 2; fi
if [[ $# -eq 1 ]]; then rid="$1"
else
  case "$(uname -m)" in arm64|aarch64) rid=osx-arm64 ;; x86_64) rid=osx-x64 ;; *) echo "Unsupported host architecture: $(uname -m)" >&2; exit 2 ;; esac
fi
case "$rid" in osx-arm64) arch=arm64 ;; osx-x64) arch=x86_64 ;; *) echo "Unsupported runtime identifier: $rid" >&2; exit 2 ;; esac

sdk_path="$(xcrun --show-sdk-path)"
sdk_version="$(xcrun --show-sdk-version)"
# Liquid Glass needs the macOS 26 SDK headers. Older SDKs still produce a fully
# working .app; the native bridge compiles the feature out.
if (( ${sdk_version%%.*} < 26 )); then
  echo "warning: macOS SDK $sdk_version has no Liquid Glass headers; building without native glass." >&2
fi

version="$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' "$project" | head -1)"
[[ -n "$version" ]] || { echo 'Could not read project version.' >&2; exit 1; }
out="$root/artifacts/macos/$rid"
mkdir -p "$out"
work="$(mktemp -d "$out/.bundle.XXXXXXXX")"
destination="$out/Fast Image Viewer.app"
app="$work/Fast Image Viewer.app"
publish="$app/Contents/Resources/runtime"
archive="Fast-Image-Viewer-$version-$rid.zip"
cleanup_bundle() {
  if [[ -d "$work/previous.app" && ! -e "$destination" ]]; then
    mv "$work/previous.app" "$destination" || return
  fi
  rm -rf "$work"
}
trap cleanup_bundle EXIT
mkdir -p "$app/Contents/MacOS" "$publish"
dotnet publish "$project" -c Release -r "$rid" --self-contained true -p:UseAppHost=true -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -o "$publish"
[[ -f "$publish/FastImageViewer.dll" && -f "$publish/libhostfxr.dylib" ]] || { echo 'Publish did not produce the self-contained assembly and hostfxr.' >&2; exit 1; }
cp "$root/cross/macos/AppIcon.icns" "$app/Contents/Resources/AppIcon.icns"
# Compile the process entry point with the installed SDK, so AppKit adopts the
# current system window controls. hostfxr starts .NET in this same process.
xcrun clang -arch "$arch" -isysroot "$sdk_path" -mmacosx-version-min=11.0 -O2 -Wall -Wextra -Werror \
  "$root/cross/macos/launcher.c" -o "$app/Contents/MacOS/FastImageViewer"
bash "$root/cross/macos/build-native.sh" "$arch" "$publish/libFastImageViewerNative.dylib"
sed "s/@VERSION@/$version/g" "$root/cross/macos/Info.plist.in" > "$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist"
# Sign native code explicitly before sealing the bundle. Managed assemblies live
# in Resources/runtime, where macOS treats them as data, not nested native code.
while IFS= read -r -d '' binary; do
  if file -b "$binary" | grep -q 'Mach-O'; then codesign --force --sign - "$binary"; fi
done < <(find "$app/Contents" -type f -print0)
codesign --force --sign - "$app"
codesign --verify --verbose "$app"
ditto -c -k --sequesterRsrc --keepParent "$app" "$work/$archive"
mv "$work/$archive" "$out/$archive"
echo "Built $out/$archive"

# A running viewer loads assemblies on demand. Keep its entire bundle in place
# even on a successful rebuild. Compare canonical paths, including /private/var.
if [[ -d "$destination" ]]; then
  executable="$(cd "$destination" && pwd -P)/Contents/MacOS/FastImageViewer"
  if ps -Ao comm= | grep -Fx -- "$executable" >/dev/null; then
    echo "Left the running app unchanged. The new build is in the ZIP."
    exit 0
  fi
  mv "$destination" "$work/previous.app"
fi
mv "$app" "$destination"
echo "Built $destination"
