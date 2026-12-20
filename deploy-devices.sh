#!/bin/zsh
# Explicit opt-in. Supply a mounted SMB directory, never a credential or SMB URL.
set -euo pipefail
cd "${0:A:h}"
dest=${1:?Usage: ./deploy-devices.sh /Volumes/SHARE/path}
[[ -d "$dest" ]] || { print -u2 "未找到共享目录，未写入"; exit 1; }
mount | grep -F ' (smbfs,' | while IFS= read -r entry; do
    root=${entry#* on }
    root=${root% \(smbfs,*}
    if [[ "${dest:A}/" == "$root/"* ]]; then
        print -r -- "$root"
    fi
done | grep -q . || { print -u2 '未找到对应的 SMB 挂载，未写入'; exit 1; }
src=${2:-build/devices-win/DualDeskDevices.exe}
digest=$(shasum -a 256 "$src" | awk '{print $1}')
target="$dest/DualDeskDevices-${digest[1,10]}.exe"
if [[ ! -e "$target" ]]; then
    temp=$(mktemp "$dest/.dualdesk.XXXXXXXX")
    trap 'rm -f "$temp"' EXIT
    cat "$src" > "$temp"
    cmp "$src" "$temp"
    mv -n "$temp" "$target"
fi
cmp "$src" "$target"
print -r -- "Verified $target"
