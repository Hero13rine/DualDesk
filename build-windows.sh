#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
mkdir -p build
dotnet publish Windows -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o build/windows
