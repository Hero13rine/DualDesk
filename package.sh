#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
app=build/DualDesk.app
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Contents/Info.plist")
[[ "$version" == 1.0.0 ]]
out="$PWD/build/dist/$version"
[[ ! -e "$out" ]] || { print -u2 "Refusing to replace $out"; exit 1; }
mkdir -p build/dist
export PATH="$PWD/build/sdk:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
packages=$(dotnet msbuild Windows/DualDesk.csproj -nologo -getProperty:NuGetPackageRoot)
tmp=$(mktemp -d "$PWD/build/bundle.XXXXXX")
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/mac" "$tmp/win" "$tmp/packages"
mac="$tmp/DualDesk-$version-macOS-arm64.zip"
win="$tmp/DualDesk-$version-Windows-x64.zip"
python3 scripts/package-notices.py "$tmp/mac" "$version"
python3 scripts/package-notices.py "$tmp/win" "$version" Windows/bin/Release/net10.0-windows/win-x64/DualDesk-Windows.deps.json "$packages"
codesign --verify --deep --strict "$app"
ditto -c -k --norsrc --keepParent "$app" "$tmp/DualDesk-$version-macOS-arm64.zip"
(cd "$tmp/mac" && zip -qX "$mac" LICENSE THIRD_PARTY_NOTICES.md)
cp build/windows/DualDesk-Windows.exe "$tmp/win/DualDesk-$version.exe"
cp docs/Release-1.0.0.md "$tmp/win/README.md"
(cd "$tmp/win" && zip -qrX "$win" "DualDesk-$version.exe" LICENSE THIRD_PARTY_NOTICES.md Notices README.md)
python3 scripts/package-notices.py --check "$tmp/mac" "$mac"
python3 scripts/package-notices.py --check "$tmp/win" "$win"
unzip -tq "$mac"
unzip -tq "$win"
mv "$mac" "$win" "$tmp/packages/"
(cd "$tmp/packages" && shasum -a 256 *.zip > SHA256SUMS.txt && shasum -a 256 -c SHA256SUMS.txt)
mv "$tmp/packages" "$out"
