#!/bin/zsh
# Packs a built Thambi.app into a disk image with an Applications shortcut, ready to share.
#   scripts/make-dmg.sh [path/to/Thambi.app] [output folder]
# Defaults: the Release build from xcodebuild (-derivedDataPath /tmp/thambi-build) and ./releases.
# Uses only macOS's own hdiutil. Nothing is uploaded and nothing is signed here: sign (and later
# notarize) the app before packing it. Without a Developer ID, people must right-click > Open the
# first time.
set -euo pipefail
cd "$(dirname "$0")/.."

app="${1:-/tmp/thambi-build/Build/Products/Release/Thambi.app}"
out_dir="${2:-releases}"
[[ -d "$app" ]] || { echo "No app at $app. Build the Release scheme first."; exit 1; }

version=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$app/Contents/Info.plist" 2>/dev/null || echo "0")
build=$(/usr/libexec/PlistBuddy -c "Print :CFBundleVersion" "$app/Contents/Info.plist" 2>/dev/null || echo "0")
name="Thambi-$version-$build"
mkdir -p "$out_dir"
dmg="$out_dir/$name.dmg"

stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
ditto "$app" "$stage/Thambi.app"
ln -s /Applications "$stage/Applications"
# A short note for first-time openers.
cat > "$stage/Read me first.txt" <<'NOTE'
Drag Thambi into Applications, then open it from there.

If macOS says it can't check the app, right-click Thambi in Applications and choose Open,
then Open again. You only need to do this once.

Thambi asks for Microphone, Accessibility and Screen Recording when you start it.
NOTE

rm -f "$dmg"
hdiutil create -volname "Thambi" -srcfolder "$stage" -fs HFS+ -format UDZO -imagekey zlib-level=9 -ov "$dmg" >/dev/null
hdiutil verify "$dmg" >/dev/null
shasum -a 256 "$dmg" | tee "$dmg.sha256"
echo "Made $dmg ($(du -h "$dmg" | cut -f1))"
