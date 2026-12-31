#!/bin/bash
# Tests the code, then builds dist/TokenPanel.app. The first run downloads tokscale from npm (about 24 MB).
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION=4.29.0
SUM=ea62f3910da9fc5e46ffae5c89c4557b176bc49927996cc1eafb8e232028b14c
FILES='36e954ffcfe1dc590c71ecb23a3e348014754f02f0d0e41129345d52b85a1cf1  vendor/4.29.0/libFoundationModels.dylib
606edaf8a158329ba3e362f0e330a5e9b5afd120655e05b2b35ff84c90af5815  vendor/4.29.0/tokscale
'
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT

# Every build checks the two engine files, also when they are already here.
engine_ok() { printf '%s' "$FILES" | shasum -a 256 -c - >/dev/null 2>&1; }
if ! engine_ok; then
  curl -fsSL -o "$work/engine.tgz" "https://registry.npmjs.org/@tokscale/cli-darwin-arm64/-/cli-darwin-arm64-$VERSION.tgz"
  echo "$SUM  $work/engine.tgz" | shasum -a 256 -c - >/dev/null
  tar -xzf "$work/engine.tgz" -C "$work"
  mkdir -p vendor/$VERSION && cp "$work"/package/bin/{tokscale,libFoundationModels.dylib} vendor/$VERSION/
  engine_ok || { echo "The engine files do not match their checksums." >&2; exit 1; }
fi

swiftc -swift-version 5 Sources/{Words,Core,Finder,Quota,Engine,Schedule}.swift Tests/main.swift -o "$work/tests"
"$work/tests"
swiftc -swift-version 5 -parse-as-library Sources/{Words,Core,Finder,Quota,Engine,WorkBuddy}.swift Tests/signin.swift -o "$work/signin"
"$work/signin"

app="$work/TokenPanel.app/Contents"
mkdir -p "$app/MacOS" "$app/Resources/engine" "$work/icon.iconset"
swiftc -swift-version 5 -O -target arm64-apple-macosx14.0 Sources/*.swift -o "$app/MacOS/TokenPanel"
cp vendor/$VERSION/{tokscale,libFoundationModels.dylib} "$app/Resources/engine/"
chmod +x "$app/Resources/engine/tokscale"
cp THIRD_PARTY.txt "$app/Resources/"
swiftc scripts/icon.swift -o "$work/icon"
"$work/icon" "$work/icon.iconset"
iconutil -c icns "$work/icon.iconset" -o "$app/Resources/AppIcon.icns"
cat > "$app/Info.plist" <<P
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>local.tokenpanel</string>
<key>CFBundleName</key><string>TokenPanel</string>
<key>CFBundleExecutable</key><string>TokenPanel</string>
<key>CFBundleIconFile</key><string>AppIcon</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>0.2.0</string>
<key>CFBundleVersion</key><string>2</string>
<key>CFBundleDevelopmentRegion</key><string>en</string>
<key>CFBundleLocalizations</key><array><string>zh-Hans</string><string>en</string></array>
<key>LSMinimumSystemVersion</key><string>14.0</string>
<key>NSHighResolutionCapable</key><true/>
</dict></plist>
P
codesign --force --sign - "$app/Resources/engine/"* 2>/dev/null
codesign --force --sign - "$work/TokenPanel.app" 2>/dev/null
codesign --verify --deep --strict "$work/TokenPanel.app"
# Copy first, then swap, so a failure leaves the previous app in place.
mkdir -p dist && rm -rf dist/new.app && cp -R "$work/TokenPanel.app" dist/new.app
rm -rf dist/TokenPanel.app && mv dist/new.app dist/TokenPanel.app
echo "dist/TokenPanel.app"
