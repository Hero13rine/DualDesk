#!/bin/zsh
# Archive only committed sources and freshly built applications. No tags or uploads.
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
source ./Devices/version.sh
load_devices_version
[[ "$channel" == Dev ]] || { print -u2 "Use package-devices.sh for release builds"; exit 1; }
ref=$(git rev-parse HEAD)
check_source() {
    [[ -z "$(git status --porcelain --untracked-files=normal)" && "$(git rev-parse HEAD)" == "$ref" ]] ||
        { print -u2 'Commit source changes before archiving'; exit 1; }
}
check_source
root="$PWD/build/checkpoints"
mkdir -p "$root"
out="$root/$checkpoint"
[[ ! -e "$out" ]] || { print -u2 "Refusing to replace $checkpoint"; exit 1; }
tmp=$(mktemp -d "$root/.checkpoint.XXXXXXXX")
trap 'rm -rf "$tmp"' EXIT
./test-versions.sh
DUALDESK_LOCAL_ONLY=1 ./build-devices.sh
check_source
app=build/DualDeskDevices.app
[[ $(plutil -extract DualDeskVersion raw "$app/Contents/Info.plist") == "$version" ]]
[[ $(plutil -extract CFBundleVersion raw "$app/Contents/Info.plist") == "$buildNumber" ]]
[[ $(plutil -extract DualDeskDisplayVersion raw "$app/Contents/Info.plist") == "$displayVersion" ]]
mkdir "$tmp/Windows"
cp build/devices-win/DualDeskDevices.exe "$tmp/Windows/"
ditto -c -k --norsrc --keepParent "$app" "$tmp/macOS.zip"
git archive --format=tar.gz -o "$tmp/source.tar.gz" "$ref"
printf 'Build %s\nVersion %s\nCommit %s\n' "$buildNumber" "$version" "$ref" > "$tmp/BUILD.txt"
files=(macOS.zip Windows/DualDeskDevices.exe source.tar.gz BUILD.txt)
if [[ -n "$alphaNumber" ]]; then
    # Package the exact tested binaries later, even after another build.
    cp Devices/Core/bin/Release/net10.0/osx-arm64/DeskLink.deps.json "$tmp/"
    cp Devices/Windows/bin/Release/net10.0-windows/win-x64/DualDeskDevices.deps.json "$tmp/"
    files+=(DeskLink.deps.json DualDeskDevices.deps.json)
fi
(cd "$tmp" && shasum -a 256 "${files[@]}" > SHA256SUMS.txt && shasum -a 256 -c SHA256SUMS.txt)
check_source
python3 -c 'import os, sys; os.rename(sys.argv[1],sys.argv[2])' "$tmp" "$out"
print -r -- "Verified $out"
