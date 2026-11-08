#!/bin/sh
set -eu

repo_root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
if [ "$(uname -s)" != Darwin ]; then
    echo "SKIP: native trackpad test requires macOS"
    exit 0
fi

log_file="$repo_root/artifacts/trackpad-native-test.log"
mkdir -p "$repo_root/artifacts"
test_binary=$(mktemp "${TMPDIR:-/tmp}/fiv-native-trackpad.XXXXXX")
trap 'rm -f "$test_binary"' EXIT HUP INT TERM
chmod +x "$test_binary"

{
    echo "Compiling AppKit trackpad bridge test with $(xcrun --sdk macosx --show-sdk-version) SDK"
    xcrun --sdk macosx clang \
        -fobjc-arc \
        -mmacosx-version-min=11.0 \
        -framework AppKit \
        "$repo_root/tests/macos-trackpad-test.m" \
        "$repo_root/cross/macos/NativeTrackpad.m" \
        -o "$test_binary"
    echo "Running native trackpad bridge test"
    "$test_binary"
} >"$log_file" 2>&1 || {
    cat "$log_file"
    exit 1
}

cat "$log_file"
