#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
mkdir -p build/test
rm -f build/test/peer.der build/test/live.ok
if [[ ! -e build/preview.png ]]; then ./build.sh; build/DualDesk.app/Contents/MacOS/DualDesk --inspect --preview "$PWD/build/preview.png"; fi
swiftc -D TESTING Mac/DeskProfile.swift Mac/Bridge.swift Tests/Key.swift -o build/key
build/key test
swiftc -D TESTING Mac/DeskProfile.swift Mac/Bridge.swift Mac/Stream.swift Mac/FrameDecoder.swift Tests/Client.swift -o build/client
dotnet build Tests/Peer -v:q
dotnet Tests/Peer/bin/Debug/net10.0/Test.dll &
pid=$!
sleep 1
build/client
wait $pid
