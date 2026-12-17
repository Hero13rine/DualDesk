#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
./test.sh
for f in build/test/peer.der build/test/canvas.ok; do
  if [[ -f "$f" ]]; then mv "$f" "$f.previous"; fi
done
mkdir -p build/Canvas.app/Contents/MacOS
swiftc -D TESTING Mac/{Bridge,Control,DeskProfile,FrameDecoder,OutputLease,Player,Probe,RemoteCanvas,ReturnPanel,Stream,Switch,Validation}.swift Tests/CanvasTrial.swift -o build/Canvas.app/Contents/MacOS/Canvas
sed 's/DualDesk/Canvas/g; s/local.dualdesk.mac/local.dualdesk.canvas/g' build/DualDesk.app/Contents/Info.plist >build/Canvas.app/Contents/Info.plist
codesign -s - -f build/Canvas.app
dotnet Tests/Peer/bin/Debug/net10.0/Test.dll &
pid=$!
: >build/panel5.log
: >build/panel5.err
open -W --stdout "$PWD/build/panel5.log" --stderr "$PWD/build/panel5.err" build/Canvas.app --args "$PWD" &
viewer=$!
sleep 1.4
if kill -0 "$viewer" 2>/dev/null; then open -a "$PWD/build/Canvas.app"; fi
wait "$viewer"
wait $pid
cat build/panel5.log
grep -q "PASS AppKit" build/panel5.log
