#!/usr/bin/env bash
set -euo pipefail

VERSION="${1:-v1.3.1}"
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
ROOT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
DIST_DIR="$ROOT_DIR/dist"
APP_BUNDLE="$DIST_DIR/UUAutoPaste.app"
BIN_DIR="$APP_BUNDLE/Contents/MacOS"
RES_DIR="$APP_BUNDLE/Contents/Resources"

rm -rf "$APP_BUNDLE"
mkdir -p "$BIN_DIR" "$RES_DIR"

echo "Compiling arm64..."
swiftc -swift-version 5 -O -target arm64-apple-macosx13.0 \
  -framework AppKit -framework SwiftUI -framework ApplicationServices \
  "$SCRIPT_DIR/UUAutoPaste.swift" \
  -o "$DIST_DIR/UUAutoPaste-arm64"

echo "Compiling x86_64..."
swiftc -swift-version 5 -O -target x86_64-apple-macosx13.0 \
  -framework AppKit -framework SwiftUI -framework ApplicationServices \
  "$SCRIPT_DIR/UUAutoPaste.swift" \
  -o "$DIST_DIR/UUAutoPaste-x86_64"

echo "Creating Universal binary..."
lipo -create "$DIST_DIR/UUAutoPaste-arm64" "$DIST_DIR/UUAutoPaste-x86_64" \
  -output "$BIN_DIR/UUAutoPaste"
rm -f "$DIST_DIR/UUAutoPaste-arm64" "$DIST_DIR/UUAutoPaste-x86_64"
chmod +x "$BIN_DIR/UUAutoPaste"

cp "$SCRIPT_DIR/Info.plist" "$APP_BUNDLE/Contents/Info.plist"

# Ad-hoc codesign so macOS Apple Silicon runs cleanly
codesign --force --deep --sign - "$APP_BUNDLE"

ZIP_PATH="$DIST_DIR/UUAutoPaste-$VERSION-macos-universal.zip"
rm -f "$ZIP_PATH"
(cd "$DIST_DIR" && ditto -c -k --sequesterRsrc --keepParent "UUAutoPaste.app" "$ZIP_PATH")

echo "Built macOS Universal bundle: $APP_BUNDLE"
echo "Packaged macOS zip: $ZIP_PATH"
