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
publish="$root/artifacts/macos/publish/$rid"
out="$root/artifacts/macos/$rid"
app="$out/Fast Image Viewer.app"
rm -rf "$publish" "$app"
mkdir -p "$publish"
dotnet publish "$project" -c Release -r "$rid" --self-contained true -p:UseAppHost=true -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -o "$publish"
[[ -f "$publish/FastImageViewer.dll" && -f "$publish/libhostfxr.dylib" ]] || { echo 'Publish did not produce the self-contained assembly and hostfxr.' >&2; exit 1; }
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources/runtime"
cp -R "$publish"/. "$app/Contents/Resources/runtime/"
# Compile the process entry point with the installed SDK, so AppKit adopts the
# current system window controls. hostfxr starts .NET in this same process.
xcrun clang -arch "$arch" -isysroot "$sdk_path" -mmacosx-version-min=11.0 -O2 -Wall -Wextra -Werror \
  "$root/cross/macos/launcher.c" -o "$app/Contents/MacOS/FastImageViewer"
xcrun clang -arch "$arch" -isysroot "$sdk_path" -mmacosx-version-min=11.0 -O2 -Wall -Wextra -Werror \
  -dynamiclib -fobjc-arc -framework AppKit -framework QuartzCore \
  "$root/cross/macos/NativeAppearance.m" "$root/cross/macos/NativeTrackpad.m" \
  -Wl,-install_name,@rpath/libFastImageViewerNative.dylib -o "$app/Contents/Resources/runtime/libFastImageViewerNative.dylib"
sed "s/@VERSION@/$version/g" "$root/cross/macos/Info.plist.in" > "$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist"
# Sign native code explicitly before sealing the bundle. Managed assemblies live
# in Resources/runtime, where macOS treats them as data, not nested native code.
while IFS= read -r -d '' binary; do
  if file -b "$binary" | grep -q 'Mach-O'; then codesign --force --sign - "$binary"; fi
done < <(find "$app/Contents" -type f -print0)
codesign --force --sign - "$app"
codesign --verify --verbose "$app"
ditto -c -k --sequesterRsrc --keepParent "$app" "$out/Fast-Image-Viewer-$version-$rid.zip"
echo "Built $app"
