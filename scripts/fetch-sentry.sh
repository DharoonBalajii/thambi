#!/bin/zsh
# Fetches Sentry's Cocoa SDK (MIT) for crash reports in the Mac app: the static Sentry.xcframework
# from Sentry's GitHub release, pinned to 9.36.1 and checked by SHA-256 (the checksum Sentry's own
# Package.swift uses). Only the macOS framework goes in Vendor/ (git-ignored); the Xcode build
# links it from there. Without it the app still builds and sends no crash reports.
# (Through Swift Package Manager Xcode would fetch all seven of Sentry's frameworks, about 900 MB.)
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION=9.36.1
ARCHIVE=Sentry.xcframework.zip
ARCHIVE_SHA=feb1eb5c335015ad2011c9ea83ef5a9efb53ed2e6b2fcc02170005d9b2cec1ac
DEST=Vendor/sentry
if [[ -f $DEST/VERSION && "$(cat $DEST/VERSION)" == "$VERSION" && -d $DEST/Sentry.framework ]]; then echo "Sentry $VERSION is already in $DEST"; exit 0; fi
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
curl -fsSL -o "$WORK/$ARCHIVE" "https://github.com/getsentry/sentry-cocoa/releases/download/$VERSION/$ARCHIVE"
echo "$ARCHIVE_SHA  $WORK/$ARCHIVE" | shasum -a 256 -c -
mkdir -p "$WORK/out"
ditto -x -k "$WORK/$ARCHIVE" "$WORK/out"
SLICE=$(find "$WORK/out" -type d -path "*Sentry.xcframework/macos-*" -maxdepth 3 | head -n 1)
[[ -n $SLICE && -d $SLICE/Sentry.framework ]] || { echo "error: no macOS framework in $ARCHIVE" >&2; exit 1; }
rm -rf $DEST && mkdir -p $DEST
ditto "$SLICE/Sentry.framework" $DEST/Sentry.framework
curl -fsSL -o $DEST/LICENSE "https://raw.githubusercontent.com/getsentry/sentry-cocoa/$VERSION/LICENSE.md"
echo $VERSION > $DEST/VERSION
echo "Sentry $VERSION is ready in $DEST"
