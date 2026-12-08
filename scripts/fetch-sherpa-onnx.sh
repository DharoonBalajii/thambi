#!/bin/zsh
# Fetches sherpa-onnx (Apache-2.0) for building the Mac app: the C header and the two Apple
# Silicon libraries Thambi's built-in voice runs on. Pinned to v2.0.3 and checked by SHA-256.
# They go in Vendor/ (git-ignored) and the Xcode build copies and signs them into the app.
# Without them the app still builds and speaks with the macOS voice.
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION=2.0.3
ARCHIVE=sherpa-onnx-v$VERSION-osx-arm64-shared-lib.tar.bz2
ARCHIVE_SHA=632ea83f617d9995f01a889cc61f19579e64b0964f67e84a3526a94a049d0c70
HEADER_SHA=1f738de63a206328253ff471edda96b011fa1bd6f2a028f82967a7761abc2edd
DEST=Vendor/sherpa-onnx
if [[ -f $DEST/lib/libsherpa-onnx-c-api.dylib && -f $DEST/include/c-api.h ]]; then echo "sherpa-onnx $VERSION is already in $DEST"; exit 0; fi
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
curl -fsSL -o "$WORK/$ARCHIVE" "https://github.com/k2-fsa/sherpa-onnx/releases/download/v$VERSION/$ARCHIVE"
echo "$ARCHIVE_SHA  $WORK/$ARCHIVE" | shasum -a 256 -c -
curl -fsSL -o "$WORK/c-api.h" "https://raw.githubusercontent.com/k2-fsa/sherpa-onnx/v$VERSION/sherpa-onnx/c-api/c-api.h"
echo "$HEADER_SHA  $WORK/c-api.h" | shasum -a 256 -c -
mkdir -p "$WORK/out"
tar -xjf "$WORK/$ARCHIVE" -C "$WORK/out"
rm -rf $DEST && mkdir -p $DEST/lib $DEST/include
cp "$WORK"/out/*/lib/libsherpa-onnx-c-api.dylib "$WORK"/out/*/lib/libonnxruntime.dylib $DEST/lib/
cp "$WORK/c-api.h" $DEST/include/
cat > $DEST/include/module.modulemap <<'MAP'
module SherpaOnnxC {
    header "c-api.h"
    link "sherpa-onnx-c-api"
    export *
}
MAP
curl -fsSL -o $DEST/LICENSE "https://raw.githubusercontent.com/k2-fsa/sherpa-onnx/v$VERSION/LICENSE"
echo "sherpa-onnx $VERSION is ready in $DEST"
