#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1
if [[ -x "$PWD/build/sdk/dotnet" ]]; then export DOTNET_ROOT="$PWD/build/sdk"; fi
mkdir -p build
if grep -nE '对方|对端|仅本次|允许本次|临时授权' Devices/{Core,Windows}/*.cs Devices/Mac/*.swift; then
    print -u2 '请使用个人设备名称，并检查是否记住首次授权'
    exit 1
fi
print 'PASS device labels and permission wording'
case "${1:-}" in
    --file-cost|--device-trust|--receive-folders|--drag-crash|--directory-identity|--drag-route|--file-drag|--group-drag|--group-drag-stress|--group-crash|--file-crash|--retry-files|--retry-expiry|--transfer-budget|--file-progress|--group-expiry|--group-paste|--file-groups|--group-stress|--poll-rounds|--link-faults|--mixed-stop|--mixed-load)
        exec dotnet run --project Devices/Tests -c Release -- "$@"
        ;;
    --file-paste|--scene-picture|--same-platform|--slow-clipboard|--view-only)
        exec dotnet run --project Devices/Tests -c Release -- "$1"
        ;;
esac
dotnet run --project Devices/Tests -c Release
swiftc -D DEVICES -D TRIAL -parse-as-library -target arm64-apple-macos14.0 Devices/Mac/*.swift Mac/{FrameDecoder,DeskProfile,Probe,Switch,OutputLease}.swift Devices/Tests/{Trial,ApplicationPasteTrial,DragTrial,FinderDropTrial}.swift -o build/devices-trial
build/devices-trial "${1:-$PWD/Devices/Core/bin/Release/net10.0/DeskLink}" "$PWD/Devices/Tests/bin/Release/net10.0/Tests"
