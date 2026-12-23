#!/bin/zsh
# Build and verify local archives only. This script never tags, uploads or deploys.
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
tag=${1:?Usage: ./package-devices.sh vMAJOR.MINOR.PATCH or --local-alpha}
source ./Devices/version.sh
load_devices_version
ref=$(git rev-parse HEAD)
if [[ "$tag" == --local-alpha ]]; then
    [[ "$channel" == Dev && -n "$alphaNumber" ]] || { print -u2 "Expected a local Alpha development build"; exit 1; }
    root="$PWD/build/alpha"
    snapshot="$PWD/build/checkpoints/$checkpoint"
    if git show-ref --verify --quiet "refs/tags/v$version"; then
        print -u2 "Alpha version already tagged: $version"
        exit 1
    fi
else
    [[ "$channel" == Release ]] || { print -u2 "Development builds cannot be packaged for release"; exit 1; }
    [[ "$tag" == "v$version" ]] || { print -u2 "Expected v$version, got $tag"; exit 1; }
    root="$PWD/build/dist"
    if git show-ref --verify --quiet "refs/tags/$tag"; then
        [[ $(git rev-parse "refs/tags/$tag^{commit}") == "$ref" ]] || { print -u2 "$tag points to a different commit"; exit 1; }
    fi
fi
check_source() {
    local changes
    changes=$(git status --porcelain --untracked-files=normal)
    [[ -z "$changes" && $(git rev-parse HEAD) == "$ref" ]] || { print -u2 "Use a clean checkout of $ref"; exit 1; }
}
check_source
./test-versions.sh
out="$root/$version"
[[ ! -e "$out" ]] || { print -u2 "Refusing to replace $out"; exit 1; }
mkdir -p "$root"
tmp=$(mktemp -d "$root/.devices.XXXXXXXX")
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/mac" "$tmp/win" "$tmp/packages"
if [[ "$tag" == --local-alpha ]]; then
    (cd "$snapshot" && shasum -a 256 -c SHA256SUMS.txt)
    printf 'Build %s\nVersion %s\nCommit %s\n' "$buildNumber" "$version" "$ref" | cmp - "$snapshot/BUILD.txt"
    ditto -x -k "$snapshot/macOS.zip" "$tmp/stage"
    app="$tmp/stage/DualDeskDevices.app"
    exe="$snapshot/Windows/DualDeskDevices.exe"
    macDeps="$snapshot/DeskLink.deps.json"
    winDeps="$snapshot/DualDeskDevices.deps.json"
    codesign --verify --strict --deep "$app"
else
    DUALDESK_SIGN_IDENTITY=- DUALDESK_LOCAL_ONLY=1 ./build-devices.sh
    app="$PWD/build/DualDeskDevices.app"
    exe="$PWD/build/devices-win/DualDeskDevices.exe"
    macDeps=Devices/Core/bin/Release/net10.0/osx-arm64/DeskLink.deps.json
    winDeps=Devices/Windows/bin/Release/net10.0-windows/win-x64/DualDeskDevices.deps.json
fi
[[ $(plutil -extract DualDeskVersion raw "$app/Contents/Info.plist") == "$version" ]]
[[ $(plutil -extract CFBundleVersion raw "$app/Contents/Info.plist") == "$buildNumber" ]]
[[ $(dotnet msbuild Devices/Windows/Devices.csproj -nologo -getProperty:Version) == "$version" ]]
[[ $(dotnet msbuild Devices/Windows/Devices.csproj -nologo -getProperty:FileVersion) == "${version%%-*}.$buildNumber" ]]
./test-devices.sh "$app/Contents/Helpers/DeskLink"
check_source

python3 - "$app/Contents/Helpers/DeskLink" "$exe" <<'PY'
import sys
from pathlib import Path
# A cached .NET build can still have the local PDB path in its binary.
for binary in sys.argv[1:]:
    if (str(Path.home()) + '/').encode() in Path(binary).read_bytes():
        raise SystemExit('Local path in ' + binary + '. Rebuild from a fresh checkout.')
PY

for dir in "$tmp/mac" "$tmp/win"; do
    mkdir "$dir/Notices"
    if [[ "$tag" == --local-alpha ]]; then
        cp docs/guides/alpha.txt "$dir/README.txt"
    else
        cp docs/guides/preview.txt "$dir/README.txt"
    fi
    printf 'DualDesk %s\nBuild %s\nCommit %s\n' "$version" "$buildNumber" "$ref" > "$dir/BUILD.txt"
done
ditto --norsrc "$app" "$tmp/mac/DualDeskDevices.app"
cp "$exe" "$tmp/win/DualDeskDevices.exe"
mac="$tmp/packages/DualDesk-$version-macOS-arm64.zip"
win="$tmp/packages/DualDesk-$version-Windows-x64.zip"
packages=$(dotnet msbuild Devices/Core/Core.csproj -nologo -getProperty:NuGetPackageRoot)
python3 scripts/package-notices.py "$tmp/mac" "$version" "$macDeps" "$packages"
python3 scripts/package-notices.py "$tmp/win" "$version" "$winDeps" "$packages"
ditto -c -k --norsrc "$tmp/mac" "$mac"
(cd "$tmp/win" && zip -qrX "$win" DualDeskDevices.exe README.txt BUILD.txt LICENSE THIRD_PARTY_NOTICES.md Notices)
python3 scripts/package-notices.py --check "$tmp/mac" "$mac"
python3 scripts/package-notices.py --check "$tmp/win" "$win"
ditto -x -k "$mac" "$tmp/check"
codesign --verify --strict --deep "$tmp/check/DualDeskDevices.app"
diff -qr "$app" "$tmp/check/DualDeskDevices.app"
unzip -tq "$win"
unzip -p "$win" DualDeskDevices.exe | cmp "$exe" -
(cd "$tmp/packages" && shasum -a 256 *.zip > SHA256SUMS.txt && shasum -a 256 -c SHA256SUMS.txt)
for archive in "$mac" "$win"; do
    unzip -p "$archive" BUILD.txt | cmp - "$tmp/mac/BUILD.txt"
    unzip -p "$archive" README.txt | cmp - "$tmp/mac/README.txt"
done
check_source
python3 -c 'import os, sys; os.rename(sys.argv[1],sys.argv[2])' "$tmp/packages" "$out"
print -r -- "Verified $version (Build $buildNumber) at $ref in $out"
