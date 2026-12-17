#!/bin/zsh
# Only run with both computers idle, Mac mode active and DualDesk.app closed.
set -euo pipefail
cd "${0:A:h}"
case "${1:-}" in
  --live) target=SwitchTrial; sources=(Mac/{Bridge,DeskProfile,Probe,Switch,OutputLease}.swift) ;;
  --live-interrupt) target=StreamTrial; sources=(Mac/{Bridge,DeskProfile,Probe,Stream,FrameDecoder}.swift) ;;
  *) echo 'Usage: ./test-hardware.sh --live 1 | --live-interrupt'; exit 2 ;;
esac
if lsof -nP -iTCP:43680 -sTCP:LISTEN >/dev/null; then echo 'Close DualDesk first'; exit 3; fi
app=build/Hardware.app
mkdir -p "$app/Contents/"{MacOS,Helpers}
cp build/DualDesk.app/Contents/Helpers/m1ddc "$app/Contents/Helpers/"
sed 's/DualDesk/Hardware/g;s/local.dualdesk.mac/local.dualdesk.hardware/' build/DualDesk.app/Contents/Info.plist >"$app/Contents/Info.plist"
swiftc "${sources[@]}" Tests/$target.swift -o "$app/Contents/MacOS/Hardware"
exec "$app/Contents/MacOS/Hardware" "$@"
