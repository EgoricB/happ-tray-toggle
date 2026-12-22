#!/bin/sh
# Build locally on macOS. No SDK, keychain identity or network download is bundled.
set -eu
cd -P -- "$(dirname "$0")"
fail() { printf '%s\n' "$*" >&2; exit 1; }
[ "$(uname -s)" = Darwin ] || fail "Build on macOS with the Apple Command Line Tools."
case ${1:-} in ""|--install) ;; *) fail "Usage: sh build.sh [--install]" ;; esac

name="Happ Tray Toggle.app"
identifier="io.github.EgoricB.HappTray"
archive="HappTray-macOS-1.6.0-beta1.zip"
out="$PWD/dist"
[ ! -L "$out" ] || fail "Unexpected symbolic link: $out"
mkdir -p "$out"
/usr/bin/plutil -lint Info.plist
bundle_id() { /usr/bin/plutil -extract CFBundleIdentifier raw -o - "$1"; }
[ "$(bundle_id Info.plist)" = "$identifier" ] || fail "Unexpected bundle identifier."

# Refuse to replace an unrelated archive even when its filename matches.
if [ -e "$out/$archive" ] || [ -L "$out/$archive" ]; then
    [ ! -L "$out/$archive" ] && [ -f "$out/$archive" ] &&
        [ "$(/usr/bin/unzip -p "$out/$archive" "$name/Contents/Info.plist" | bundle_id -)" = "$identifier" ] ||
        fail "Cannot identify the previous archive at $out/$archive"
fi

build=$(mktemp -d "$out/.build.XXXXXXXX")
trap 'rm -rf "$build"' EXIT
trap 'exit 1' HUP INT TERM
app="$build/$name"
exe="$app/Contents/MacOS/HappTray"
resources="$app/Contents/Resources"
mkdir -p "$app/Contents/MacOS" "$resources"
cp Info.plist "$app/Contents/Info.plist"
cp ../LICENSE "$resources/LICENSE"
python3 make_icon.py "$resources/HappTray.icns"
test -s "$resources/HappTray.icns"

sdk=$(/usr/bin/xcrun --sdk macosx --show-sdk-path)
for arch in arm64 x86_64; do
    /usr/bin/xcrun --sdk macosx clang -arch "$arch" -isysroot "$sdk" -mmacosx-version-min=13.0 \
        -Wall -Wextra -O2 -c Profiles.c -o "$build/$arch.o"
    /usr/bin/xcrun --sdk macosx clang -arch "$arch" -isysroot "$sdk" -mmacosx-version-min=13.0 \
        -Wall -Wextra -O2 -fobjc-arc -fblocks main.m TrayIcon.m "$build/$arch.o" \
        -framework Cocoa -framework ServiceManagement -o "$build/$arch"
done
/usr/bin/xcrun lipo -create "$build/arm64" "$build/x86_64" -output "$exe"
/usr/bin/xcrun lipo "$exe" -verify_arch arm64 x86_64
/usr/bin/codesign --force --sign - --timestamp=none "$app"
/usr/bin/codesign --verify --strict --all-architectures "$app"
/usr/bin/ditto -c -k --sequesterRsrc --keepParent "$app" "$build/$archive"
/usr/bin/unzip -tq "$build/$archive"

# Keep the old bundle until its replacement is complete and verified.
publish_app() (
    target="$1/$name"
    if [ -e "$target" ] || [ -L "$target" ]; then
        [ ! -L "$target" ] && [ -x "$target/Contents/MacOS/HappTray" ] &&
            [ "$(bundle_id "$target/Contents/Info.plist")" = "$identifier" ] ||
            fail "Unrelated application or file at $target"
    fi
    stage=$(mktemp -d "$1/.HappTray.XXXXXXXX")
    cleanup() {
        if [ -d "$stage/previous.app" ] && [ ! -e "$target" ]; then
            mv "$stage/previous.app" "$target" || return 1
        fi
        rm -rf "$stage"
    }
    trap cleanup EXIT
    trap 'exit 1' HUP INT TERM
    /usr/bin/ditto "$app" "$stage/$name"
    /usr/bin/codesign --verify --strict --all-architectures "$stage/$name"
    if [ -d "$target" ]; then mv "$target" "$stage/previous.app"; fi
    mv "$stage/$name" "$target"
    printf '%s\n' "$target"
)

publish_app "$out"
mv "$build/$archive" "$out/$archive"
printf '%s\n' "$out/$archive"
if [ "${1:-}" = --install ]; then
    mkdir -p "$HOME/Applications"
    publish_app "$HOME/Applications"
fi
