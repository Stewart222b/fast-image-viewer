#!/usr/bin/env bash
set -euo pipefail

source_dir="$(cd "$(dirname "$0")" && pwd)"
arch="${1:-$(uname -m)}"
output="$2"
xcrun clang -arch "$arch" -isysroot "$(xcrun --show-sdk-path)" -mmacosx-version-min=11.0 -O2 -Wall -Wextra -Werror \
  -dynamiclib -fobjc-arc -framework AppKit -framework QuartzCore \
  "$source_dir/NativeAppearance.m" "$source_dir/NativeTrackpad.m" "$source_dir/NativeFullscreen.m" \
  -Wl,-install_name,@rpath/libFastImageViewerNative.dylib -o "$output"
