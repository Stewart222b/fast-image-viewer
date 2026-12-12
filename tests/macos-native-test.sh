#!/bin/sh
set -eu

repo_root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
if [ "$(uname -s)" != Darwin ]; then
    echo "SKIP: native appearance test requires macOS"
    exit 0
fi

log_file="$repo_root/artifacts/native-appearance-test.log"
mkdir -p "$repo_root/artifacts"
test_binary=$(mktemp "${TMPDIR:-/tmp}/fiv-native-appearance.XXXXXX")
trap 'rm -f "$test_binary"' EXIT HUP INT TERM

{
    echo "Compiling AppKit bridge test with $(xcrun --sdk macosx --show-sdk-version) SDK"
    xcrun --sdk macosx clang \
        -fobjc-arc \
        -mmacosx-version-min=11.0 \
        -framework AppKit \
        -framework Foundation \
        -framework QuartzCore \
        "$repo_root/tests/macos-native-test.m" \
        "$repo_root/tests/macos-fullscreen-test.m" \
        "$repo_root/cross/macos/NativeFullscreen.m" \
        "$repo_root/cross/macos/NativeAppearance.m" \
        -o "$test_binary"
    echo "Running native appearance test"
    "$test_binary"
} >"$log_file" 2>&1 || {
    cat "$log_file"
    exit 1
}

cat "$log_file"
