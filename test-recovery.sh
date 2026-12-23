#!/bin/zsh
# Run disposable loopback clients from a private copy, even during another build.
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1
if [[ -x "$PWD/build/sdk/dotnet" ]]; then export DOTNET_ROOT="$PWD/build/sdk"; fi
mkdir -p build
tmp=$(mktemp -d "$PWD/build/recovery.XXXXXXXX")
trap 'rm -rf "$tmp"' EXIT
dotnet publish Devices/Tests -c Release --no-self-contained -o "$tmp"
"$tmp/Tests" --recovery "${1:-100}" "${2:-20}" "${3:-0}"
