#!/bin/zsh
# Pictures of every Thambi surface in light and dark, from a Debug build (DesignGalleryDebug.swift).
# Usage: scripts/capture-gallery.sh <Thambi.app> <output folder>
# Uses a throwaway test library, keeps Friends off, never touches the Keychain or the AI, and puts
# the app's settings back exactly as they were afterwards.
set -e
app="$1"; out="$2"
[[ -d "$app" && -n "$out" ]] || { echo "usage: $0 <Thambi.app> <output folder>"; exit 1; }
domain=com.dharoon.thambi
work=$(mktemp -d)
defaults export $domain "$work/settings.plist" 2>/dev/null || true
mkdir -p "$out"
only=()
[[ -n "$GALLERY_ONLY" ]] && only=(-ThambiDebugGalleryOnly "$GALLERY_ONLY")
"$app/Contents/MacOS/Thambi" -ThambiDebugGallery "$out" -ThambiDebugLibraryDirectory "$work/library" \
  -studyFriendsEnabled NO "${only[@]}" >"$work/log.txt" 2>&1 || true
# Smaller files for the repository: at most 1600 pixels wide.
for image in "$out"/*.png(N); do sips -Z 1600 "$image" >/dev/null 2>&1 || true; done
if [[ -f "$work/settings.plist" ]]; then defaults import $domain "$work/settings.plist"; else defaults delete $domain 2>/dev/null || true; fi
grep "Gallery" "$work/log.txt" || tail -5 "$work/log.txt"
rm -rf "$work"
ls "$out" | wc -l
