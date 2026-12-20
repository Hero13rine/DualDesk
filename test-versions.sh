#!/bin/zsh
# Validate the Devices version without writing packages or contacting another computer.
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
source ./Devices/version.sh
for sample in 2.3.0-alpha.1 2.3.0-beta.12 2.3.0-rc.1 2.3.0 2.3.1 2.10.0; do
    is_devices_version "$sample" && is_devices_checkpoint "$sample" || exit 1
done
for n in {1..7}; do
    sample="2.0.0-preview.$n"
    is_devices_checkpoint "$sample" || exit 1
    if is_devices_version "$sample"; then exit 1; fi
done
for sample in '' 2.3 2.03.0 v2.3.0 2.3.0-beta 2.3.0-rc.0 2.3.0-alpha.01 2.0.0-preview.8 2.3.0-preview.1 2.3.0/.. '../2.3.0'; do
    if is_devices_checkpoint "$sample"; then print -u2 "Accepted invalid checkpoint: $sample"; exit 1; fi
done
print 'PASS release channels, archived previews and invalid checkpoint names'
load_devices_version
for project in Devices/Core/Core.csproj Devices/Windows/Devices.csproj; do
    [[ $(dotnet msbuild "$project" -nologo -getProperty:Version) == "$version" ]]
    [[ $(dotnet msbuild "$project" -nologo -getProperty:FileVersion) == "${version%%-*}.$buildNumber" ]]
done
print -r -- "PASS both projects: $version (build $buildNumber)"
grep -Fq "\`$version\` · Build $buildNumber " docs/releases.md
for doc in README.md README.zh-CN.md CHANGELOG.md; do
    grep -Fq "$version" "$doc" || { print -u2 "Missing $version in $doc"; exit 1; }
done
print 'PASS version references in release notes and both homepages'
