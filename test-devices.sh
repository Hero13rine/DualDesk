#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1
if [[ -x "$PWD/build/sdk/dotnet" ]]; then export DOTNET_ROOT="$PWD/build/sdk"; fi
mkdir -p build
if [[ "${1:-}" == --same-platform ]]; then
    exec dotnet run --project Devices/Tests -c Release -- --same-platform
fi
dotnet run --project Devices/Tests -c Release
swiftc -D TRIAL -parse-as-library -target arm64-apple-macos14.0 Devices/Mac/*.swift Mac/FrameDecoder.swift Devices/Tests/Trial.swift -o build/devices-trial
build/devices-trial "${1:-$PWD/Devices/Core/bin/Release/net10.0/DeskLink}"
