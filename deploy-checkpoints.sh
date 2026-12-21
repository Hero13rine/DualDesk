#!/bin/zsh
# Re-send selected, locally verified development builds to the configured SMB directory.
set -eu
cd "${0:A:h}"
source ./Devices/version.sh
(( $# )) || { print -u2 'Usage: ./deploy-checkpoints.sh Build-N|VERSION [...]'; exit 1; }
for version in "$@"; do
    is_devices_checkpoint "$version" || { print -u2 "Invalid checkpoint: $version"; exit 1; }
    folder="$PWD/build/checkpoints/$version"
    (cd "$folder" && shasum -a 256 -c SHA256SUMS.txt)
done
dest=$(git config --local --get dualdesk.windowsDeployDir) || { print -u2 '未配置 Windows 共享目录'; exit 1; }
for version in "$@"; do
    folder="$PWD/build/checkpoints/$version"
    print -r -- "$version"
    ./deploy-devices.sh "$dest" "$folder/Windows/DualDeskDevices.exe"
done
