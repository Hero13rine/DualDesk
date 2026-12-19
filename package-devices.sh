#!/bin/zsh
# Build and verify local archives only. This script never tags, uploads or deploys.
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
tag=${1:?Usage: ./package-devices.sh vMAJOR.MINOR.PATCH[-preview.N]}
version=$(dotnet msbuild Devices/Core/Core.csproj -nologo -getProperty:Version)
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
out="$PWD/build/dist/$version"
[[ ! -e "$out" ]] || { print -u2 "Refusing to replace $out"; exit 1; }
mkdir -p build/dist
tmp=$(mktemp -d "$PWD/build/dist/.devices.XXXXXXXX")
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/mac" "$tmp/win" "$tmp/packages"
DUALDESK_LOCAL_ONLY=1 ./build-devices.sh
app="$PWD/build/DualDeskDevices.app"
exe="$PWD/build/devices-win/DualDeskDevices.exe"
[[ $(plutil -extract DualDeskVersion raw "$app/Contents/Info.plist") == "$version" ]]
[[ $(dotnet msbuild Devices/Windows/Devices.csproj -nologo -getProperty:Version) == "$version" ]]
./test-devices.sh "$app/Contents/Helpers/DeskLink"
check_source

# Ship the notices of the runtime packs used by each self-contained application.
packages=$(dotnet msbuild Devices/Core/Core.csproj -nologo -getProperty:NuGetPackageRoot)
python3 - "$packages" "$tmp" "$version" <<'PY'
import json, shutil, sys
from pathlib import Path
cache, stage = map(Path, sys.argv[1:3])
# A cached .NET build can still have the local PDB path in its binary.
for binary in ('build/DualDeskDevices.app/Contents/Helpers/DeskLink', 'build/devices-win/DualDeskDevices.exe'):
    if (str(Path.home()) + '/').encode() in Path(binary).read_bytes():
        raise SystemExit('Local path in ' + binary + '. Rebuild from a fresh checkout.')
for platform, project, app in [
    ('mac', 'Core/bin/Release/net10.0/osx-arm64', 'DeskLink'),
    ('win', 'Windows/bin/Release/net10.0-windows/win-x64', 'DualDeskDevices')
]:
    deps = Path('Devices', project, app + '.deps.json')
    libs = json.loads(deps.read_text())['libraries']
    if app + '/' + sys.argv[3] not in libs:
        raise SystemExit('Version mismatch in ' + str(deps))
    packs = [key[len('runtimepack.'):] for key in libs if key.startswith('runtimepack.')]
    if not packs:
        raise SystemExit('Missing runtime dependencies in ' + str(deps))
    for pack in packs:
        dest = stage / platform / 'Notices' / pack.replace('/', '-')
        dest.mkdir(parents=True)
        files = {p.name.lower(): p for p in (cache / pack.lower()).iterdir()}
        license_file = files.get('license') or files['license.txt']
        shutil.copyfile(license_file, dest / 'LICENSE.txt')
        if 'third-party-notices.txt' in files:
            shutil.copyfile(files['third-party-notices.txt'], dest / 'THIRD-PARTY-NOTICES.txt')
PY

for dir in "$tmp/mac" "$tmp/win"; do
    cp docs/guides/preview.txt "$dir/README.txt"
    printf 'DualDesk %s\nCommit %s\n' "$version" "$ref" > "$dir/BUILD.txt"
done
ditto --norsrc "$app" "$tmp/mac/DualDeskDevices.app"
cp "$exe" "$tmp/win/DualDeskDevices.exe"
mac="$tmp/packages/DualDesk-$version-macOS-arm64.zip"
win="$tmp/packages/DualDesk-$version-Windows-x64.zip"
ditto -c -k --norsrc "$tmp/mac" "$mac"
(cd "$tmp/win" && zip -qrX "$win" DualDeskDevices.exe README.txt BUILD.txt Notices)
ditto -x -k "$mac" "$tmp/check"
codesign --verify --strict --deep "$tmp/check/DualDeskDevices.app"
unzip -tq "$win"
unzip -p "$win" DualDeskDevices.exe | cmp "$exe" -
(cd "$tmp/packages" && shasum -a 256 *.zip > SHA256SUMS.txt && shasum -a 256 -c SHA256SUMS.txt)
check_source
mv "$tmp/packages" "$out"
print -r -- "Verified $tag at $ref in $out"
