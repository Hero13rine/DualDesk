#!/bin/zsh
# Build and verify local archives only. This script never tags, uploads or deploys.
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
tag=${1:?Usage: ./package-devices.sh vMAJOR.MINOR.PATCH}
source ./Devices/version.sh
load_devices_version
[[ "$channel" == Release ]] || { print -u2 "Development builds cannot be packaged for release"; exit 1; }
[[ "$tag" == "v$version" ]] || { print -u2 "Expected v$version, got $tag"; exit 1; }
ref=$(git rev-parse HEAD)
if git show-ref --verify --quiet "refs/tags/$tag"; then
    [[ $(git rev-parse "refs/tags/$tag^{commit}") == "$ref" ]] || { print -u2 "$tag points to a different commit"; exit 1; }
fi
check_source() {
    local changes
    changes=$(git status --porcelain --untracked-files=normal)
    [[ -z "$changes" && $(git rev-parse HEAD) == "$ref" ]] || { print -u2 "Use a clean checkout of $ref"; exit 1; }
}
check_source
./test-versions.sh
out="$PWD/build/dist/$version"
[[ ! -e "$out" ]] || { print -u2 "Refusing to replace $out"; exit 1; }
mkdir -p build/dist
tmp=$(mktemp -d "$PWD/build/dist/.devices.XXXXXXXX")
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/mac" "$tmp/win" "$tmp/packages"
DUALDESK_SIGN_IDENTITY=- DUALDESK_LOCAL_ONLY=1 ./build-devices.sh
app="$PWD/build/DualDeskDevices.app"
exe="$PWD/build/devices-win/DualDeskDevices.exe"
[[ $(plutil -extract DualDeskVersion raw "$app/Contents/Info.plist") == "$version" ]]
[[ $(plutil -extract CFBundleVersion raw "$app/Contents/Info.plist") == "$buildNumber" ]]
[[ $(dotnet msbuild Devices/Windows/Devices.csproj -nologo -getProperty:Version) == "$version" ]]
[[ $(dotnet msbuild Devices/Windows/Devices.csproj -nologo -getProperty:FileVersion) == "${version%%-*}.$buildNumber" ]]
./test-devices.sh "$app/Contents/Helpers/DeskLink"
check_source

python3 - <<'PY'
from pathlib import Path
# A cached .NET build can still have the local PDB path in its binary.
for binary in ('build/DualDeskDevices.app/Contents/Helpers/DeskLink', 'build/devices-win/DualDeskDevices.exe'):
    if (str(Path.home()) + '/').encode() in Path(binary).read_bytes():
        raise SystemExit('Local path in ' + binary + '. Rebuild from a fresh checkout.')
PY

for dir in "$tmp/mac" "$tmp/win"; do
    mkdir "$dir/Notices"
    cp docs/guides/preview.txt "$dir/README.txt"
    printf 'DualDesk %s\nBuild %s\nCommit %s\n' "$version" "$buildNumber" "$ref" > "$dir/BUILD.txt"
done
ditto --norsrc "$app" "$tmp/mac/DualDeskDevices.app"
cp "$exe" "$tmp/win/DualDeskDevices.exe"
mac="$tmp/packages/DualDesk-$version-macOS-arm64.zip"
win="$tmp/packages/DualDesk-$version-Windows-x64.zip"
packages=$(dotnet msbuild Devices/Core/Core.csproj -nologo -getProperty:NuGetPackageRoot)
python3 scripts/package-notices.py "$tmp/mac" "$version" Devices/Core/bin/Release/net10.0/osx-arm64/DeskLink.deps.json "$packages"
python3 scripts/package-notices.py "$tmp/win" "$version" Devices/Windows/bin/Release/net10.0-windows/win-x64/DualDeskDevices.deps.json "$packages"
ditto -c -k --norsrc "$tmp/mac" "$mac"
(cd "$tmp/win" && zip -qrX "$win" DualDeskDevices.exe README.txt BUILD.txt LICENSE THIRD_PARTY_NOTICES.md Notices)
python3 scripts/package-notices.py --check "$tmp/mac" "$mac"
python3 scripts/package-notices.py --check "$tmp/win" "$win"
ditto -x -k "$mac" "$tmp/check"
codesign --verify --strict --deep "$tmp/check/DualDeskDevices.app"
unzip -tq "$win"
unzip -p "$win" DualDeskDevices.exe | cmp "$exe" -
(cd "$tmp/packages" && shasum -a 256 *.zip > SHA256SUMS.txt && shasum -a 256 -c SHA256SUMS.txt)
check_source
mv "$tmp/packages" "$out"
print -r -- "Verified $tag at $ref in $out"
