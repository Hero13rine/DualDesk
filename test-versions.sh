#!/bin/zsh
# Validate the Devices version without writing packages or contacting another computer.
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
source ./Devices/version.sh
for sample in 2.3.0 2.10.0 10.0.0; do
    is_devices_version "$sample" && is_devices_checkpoint "$sample" || exit 1
done
for sample in 2.3.0-alpha.20 2.3.0-beta.1 2.3.0-rc.2 2.0.0-preview.{1..7} Build-28 Build-65534; do
    is_devices_checkpoint "$sample" || exit 1
    if is_devices_version "$sample"; then exit 1; fi
done
for sample in '' 2.3 02.3.0 2.3.0-alpha.0 2.3.0-dev.28 2.0.0-preview.8 ../Build-1 Build-0 Build-01 Build-65535 Build-28/..; do
    if is_devices_checkpoint "$sample"; then print -u2 "Accepted invalid checkpoint: $sample"; exit 1; fi
done
alphaNumber= prefix=2.3.0 buildNumber=28 version=2.3.0-dev.28 channel=Dev
devices_identity
[[ "$displayVersion" == '开发版 · Build 28' && "$checkpoint" == Build-28 ]]
version=2.3.0-dev.29
if devices_identity; then exit 1; fi
version=2.3.0
if devices_identity; then exit 1; fi
channel=Release
devices_identity
[[ "$displayVersion" == 2.3.0 && "$checkpoint" == 2.3.0 ]]
version=2.3.0-alpha.21
if devices_identity; then exit 1; fi
channel=Dev alphaNumber=21
devices_identity
[[ "$displayVersion" == "$version" && "$checkpoint" == Build-28 ]]
for sample in '' 0 01 22 -1 '21/..'; do
    alphaNumber="$sample"
    if devices_identity; then exit 1; fi
done
alphaNumber=21 version=2.3.0-dev.28
if devices_identity; then exit 1; fi
print 'PASS development, local alpha, stable, historical and invalid checkpoint names'
load_devices_version
for project in Devices/Core/Core.csproj Devices/Windows/Devices.csproj; do
    [[ $(dotnet msbuild "$project" -nologo -getProperty:Version) == "$version" ]]
    [[ $(dotnet msbuild "$project" -nologo -getProperty:FileVersion) == "$prefix.$buildNumber" ]]
    [[ $(dotnet msbuild "$project" -nologo -getProperty:Version -p:DualDeskChannel=Dev -p:DualDeskAlpha=) == "$prefix-dev.$buildNumber" ]]
    [[ $(dotnet msbuild "$project" -nologo -getProperty:Version -p:DualDeskChannel=Dev -p:DualDeskAlpha=21) == "$prefix-alpha.21" ]]
    [[ $(dotnet msbuild "$project" -nologo -getProperty:Version -p:DualDeskChannel=Release) == "$prefix" ]]
done
print -r -- "PASS both projects: $version (build $buildNumber)"
if [[ "$channel" == Dev ]]; then
    grep -Fq "Build $buildNumber" docs/releases.md
    if [[ -n "$alphaNumber" ]]; then
        for doc in README.md README.zh-CN.md CHANGELOG.md docs/releases.md docs/guides/acceptance.md; do
            grep -Fq "$version" "$doc" || { print -u2 "Missing candidate $version in $doc"; exit 1; }
        done
        [[ -s docs/guides/alpha.txt ]]
    fi
    grep -Fq '## Unreleased' CHANGELOG.md
    if rejection=$(./package-devices.sh "v$version" 2>&1); then exit 1; fi
    [[ "$rejection" == *'Development builds cannot be packaged'* ]]
    for doc in README.md README.zh-CN.md; do grep -Fq 'docs/releases.md' "$doc"; done
else
    for doc in README.md README.zh-CN.md CHANGELOG.md docs/releases.md; do
        grep -Fq "$version" "$doc" || { print -u2 "Missing $version in $doc"; exit 1; }
    done
fi
print 'PASS documentation and release channel'
