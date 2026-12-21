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
if [[ "${1:-}" == --same-platform ]]; then
    exec dotnet run --project Devices/Tests -c Release -- --same-platform
fi
dotnet run --project Devices/Tests -c Release
swiftc -D DEVICES -D TRIAL -parse-as-library -target arm64-apple-macos14.0 Devices/Mac/*.swift Mac/{FrameDecoder,DeskProfile,Probe,Switch,OutputLease}.swift Devices/Tests/Trial.swift -o build/devices-trial
build/devices-trial "${1:-$PWD/Devices/Core/bin/Release/net10.0/DeskLink}"
