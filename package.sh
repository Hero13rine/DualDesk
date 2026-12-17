#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
app=build/DualDesk.app
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Contents/Info.plist")
[[ "$version" == 1.0.0 ]]
out="$PWD/build/dist/$version"
mkdir -p "$out"
tmp=$(mktemp -d "$PWD/build/bundle.XXXXXX")
codesign --verify --deep --strict "$app"
ditto -c -k --norsrc --keepParent "$app" "$tmp/DualDesk-$version-macOS-arm64.zip"
cp build/windows/DualDesk-Windows.exe "$tmp/DualDesk-$version.exe"
cat ThirdParty/Windows/* >"$tmp/NOTICE.txt"
cp docs/Release-1.0.0.md "$tmp/README.md"
cd "$tmp"
zip -q -X "DualDesk-$version-Windows-x64.zip" "DualDesk-$version.exe" NOTICE.txt README.md
for f in *.zip; do unzip -tq "$f"; mv "$f" "$out/"; done
cd "$out"
shasum -a 256 *.zip >SHA256SUMS.txt
shasum -a 256 -c SHA256SUMS.txt
