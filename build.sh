#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
app=build/DualDesk.app
mkdir -p "$app/Contents/MacOS"
mkdir -p "$app/Contents/Helpers" "$app/Contents/Resources"
clang -fmodules -IThirdParty/m1ddc/headers ThirdParty/m1ddc/sources/*.m -framework CoreDisplay -o "$app/Contents/Helpers/m1ddc"
codesign --force -s - "$app/Contents/Helpers/m1ddc"
cp ThirdParty/m1ddc/LICENSE "$app/Contents/Resources/m1ddc-LICENSE"
swiftc -swift-version 5 -target arm64-apple-macos14.0 Mac/*.swift -o "$app/Contents/MacOS/DualDesk"
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>local.dualdesk.mac</string>
<key>CFBundleName</key><string>DualDesk</string>
<key>CFBundleExecutable</key><string>DualDesk</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>1.0.0</string>
<key>CFBundleVersion</key><string>1</string>
<key>LSMinimumSystemVersion</key><string>14.0</string>
<key>LSUIElement</key><true/>
</dict></plist>
PLIST
codesign --force -s - "$app"
codesign --verify --strict "$app"
