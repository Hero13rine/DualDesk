#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
source ./mac-signing.sh
export PATH="$PWD/build/sdk:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
source ./Devices/version.sh
load_devices_version
print -r -- "DualDesk $displayVersion ($version)"
mkdir -p build
stage=$(mktemp -d "$PWD/build/device-stage.XXXXXX")
app="$stage/DualDeskDevices.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Helpers" "$app/Contents/Resources"
clang -fmodules -IThirdParty/m1ddc/headers ThirdParty/m1ddc/sources/*.m -framework CoreDisplay -o "$app/Contents/Helpers/m1ddc"
codesign --force -s "$signingIdentity" "$app/Contents/Helpers/m1ddc"
cp ThirdParty/m1ddc/LICENSE "$app/Contents/Resources/m1ddc-LICENSE"
cp Assets/AppIcon.icns "$app/Contents/Resources/AppIcon.icns"
dotnet publish Devices/Core -c Release -r osx-arm64 --self-contained true -p:PublishSingleFile=true -p:DebugType=None -p:IncludeNativeLibrariesForSelfExtract=true -o build/device-helper
cp build/device-helper/DeskLink "$app/Contents/Helpers/DeskLink"
codesign --force -s "$signingIdentity" "$app/Contents/Helpers/DeskLink"
swiftc -D DEVICES -parse-as-library -swift-version 5 -target arm64-apple-macos14.0 Devices/Mac/*.swift Mac/{FrameDecoder,DeskProfile,Probe,Switch,OutputLease}.swift -o "$app/Contents/MacOS/Devices"
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>local.dualdesk.devices</string>
<key>CFBundleName</key><string>DualDesk Devices</string>
<key>CFBundleExecutable</key><string>Devices</string>
<key>CFBundleIconFile</key><string>AppIcon</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>LSMinimumSystemVersion</key><string>14.0</string>
<key>NSLocalNetworkUsageDescription</key><string>在局域网发现、配对和重连你的电脑。</string>
</dict></plist>
PLIST
plist="$app/Contents/Info.plist"
plutil -insert CFBundleShortVersionString -string "${version%%-*}" "$plist"
plutil -insert CFBundleVersion -string "$buildNumber" "$plist"
plutil -insert DualDeskDisplayVersion -string "$displayVersion" "$plist"
plutil -insert DualDeskVersion -string "$version" "$plist"
codesign --force -s "$signingIdentity" "$app"
codesign --verify --strict --deep "$app"
dotnet publish Devices/Windows -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=None -p:IncludeNativeLibrariesForSelfExtract=true -o build/devices-win
# Leave the previous signed bundle intact for any running process.
if [[ -d build/DualDeskDevices.app ]]; then
    mv build/DualDeskDevices.app "$stage/previous.app"
fi
mv "$app" build/DualDeskDevices.app
print -r -- "Mac build: build/DualDeskDevices.app (staging: $stage)"
# Only this checkout's explicit opt-in enables copying to an SMB share.
if [[ "${DUALDESK_LOCAL_ONLY:-0}" != 1 ]] && dest=$(git config --local --get dualdesk.windowsDeployDir 2>/dev/null) && [[ -n "$dest" ]]; then
    ./deploy-devices.sh "$dest" || {
        print -u2 '本地构建成功，共享盘部署失败。请检查挂载后重试 deploy-devices.sh。'
        exit 1
    }
fi
