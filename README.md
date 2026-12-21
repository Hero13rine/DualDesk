<p align="center">
  <img src="Assets/AppIcon.svg" width="104" height="104" alt="">
</p>

<h1 align="center">DualDesk</h1>

<p align="center">
  <strong>One workspace. Multiple computers.</strong><br>
  Share a keyboard and mouse, copy and paste, and send files between Mac and Windows.
</p>

<p align="center">
  <a href="README.zh-CN.md">简体中文</a> ·
  <a href="https://hero13rine.github.io/DualDesk/">Interactive demo</a> ·
  <a href="https://hero13rine.github.io/DualDesk/DualDesk.mp4">Watch the film · 28s</a> ·
  <a href="#download">Download</a> ·
  <a href="#quick-start">Quick start</a> ·
  <a href="https://github.com/Hero13rine/DualDesk/issues">Issues</a> ·
  <a href="LICENSE"><img src="Assets/license.svg" alt="Apache-2.0"></a>
</p>

[![A title copied from Notes on a Mac and pasted into Notepad on Windows](Assets/clipboard.webp)](https://hero13rine.github.io/DualDesk/)

Copy a title on your Mac. Move the pointer past the edge of the screen and press **Ctrl + V** on Windows. Keep typing on the same keyboard.

You can start from either computer. Turn on just the features you need, or keep a Windows screen in a small window on your Mac.

## Download

**[2.3.0-alpha.7](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0-alpha.7)** · Use the same version on both computers. The interface is in Simplified Chinese.

| Computer | Download |
| --- | --- |
| Apple Silicon Mac · macOS 14+ | [macOS arm64 ZIP](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0-alpha.7/DualDesk-2.3.0-alpha.7-macOS-arm64.zip) |
| Windows · x64 | [Windows x64 ZIP](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0-alpha.7/DualDesk-2.3.0-alpha.7-Windows-x64.zip) |

The Mac app is ad hoc signed and unnotarized. The Windows app is unsigned. Check the [SHA-256 hashes](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0-alpha.7/SHA256SUMS.txt) before testing on a trusted LAN. Keep a way to control each computer locally.

Need hardware input switching? [Stable 1.0.0](https://github.com/Hero13rine/DualDesk/releases/tag/v1.0.0) is a separate utility for a [specific display setup](docs/guides/1.0.md#适用范围). It uses its own pairing and settings.

## Quick start

**Two Windows PCs** can try the same Windows x64 ZIP. Extract it separately on both computers and run `DualDeskDevices.exe`. On Apple Silicon Macs, extract the macOS archive and open `DualDeskDevices.app`.

1. **Pair once.** Open **添加设备** (Add device) on both computers. Select the other computer on one side. Compare all 10 characters of the code, then confirm on both sides if they match.
2. **Choose what to share.** Enable the same controls on both computers. Try **文本剪贴板** (text) with a new copy, then paste on the other computer. Images (**图片剪贴板**) and input (**键鼠共享**) have separate switches.
3. **Arrange your screens** if sharing input. Quit other keyboard sharing tools and grant Accessibility access on macOS when prompted. Drag the two screen groups into place. With all keys and buttons released, cross the green edge to take control and cross back to return.

**To stop**, choose **停止并断开** (Stop and disconnect) from the Mac menu bar or Windows tray. Closing the window leaves sharing active. Incoming items replace your clipboard, so pause sharing before copying secrets.

## How it works

- **One active pair.** Either computer can connect. Both sides must agree to each feature. After a reconnect, cross the edge again to resume control.
- **Two ways to align screens.** Match the full edges of different-sized screens, or choose a custom offset. DualDesk remembers each layout without changing your system display settings.
- **Local transfer.** Share newly copied text up to 256 KiB or PNG images up to 4 MiB. View a Windows screen on Mac or send one file up to 64 MiB with confirmation in the published preview. Moving an application window between computers remains unsupported.

## Get involved

[Report a bug or suggest a feature](https://github.com/Hero13rine/DualDesk/issues/new/choose) · [Contributing](CONTRIBUTING.md) · [Report a security issue privately](SECURITY.md)

## License

Copyright 2026 Hero13rine. You may use DualDesk commercially, modify it and redistribute it under the [Apache License 2.0](LICENSE). Keep the [third-party notices](THIRD_PARTY_NOTICES.md) that apply to your build.

The license grants no trademark rights beyond the uses described in Section 6. Please identify unofficial builds clearly.

## Build and test

On an Apple Silicon Mac with the Swift command line tools and .NET 10 SDK, run from the repository root. The first command builds both clients locally. The second exercises the packaged helper using loopback connections and synthetic input.

```sh
DUALDESK_LOCAL_ONLY=1 ./build-devices.sh
./test-devices.sh "$PWD/build/DualDeskDevices.app/Contents/Helpers/DeskLink"
```

[Setup and stop controls](docs/guides/preview.txt) · [Release history](CHANGELOG.md) · [Versioning](docs/releases.md)

**Further reading in Chinese** · [User guide](docs/guides/devices.md) · [Implementation and tests](Devices/README.md) · [Architecture](docs/02_系统架构设计文档_SAD.md) · [Roadmap](docs/01_产品需求文档_PRD.md#交付顺序)

**[Development build](docs/releases.md) (unreleased)** adds experimental Mac screen viewing from Windows. Choose a Mac screen in the Windows tray and approve it on the Mac. macOS screen recording permission is required. Control requires keyboard and mouse sharing on both devices. Only one viewing direction can be active. [Testing limits](docs/validation-3.md#build-29-windows-查看-mac-屏幕).

The development build brings back the native Mac panel and adds a matching Windows tray panel (right-click). Both ends can pause picture-in-picture control while keeping edge crossing enabled. When Mac detects Deskflow, DualDesk releases keyboard and mouse control and keeps the picture view-only. On exit, DualDesk rechecks the running apps and renegotiates previously enabled input. Identify screens, switch compatible displays or restore the Mac desktop. On Mac, choose a Windows screen or open a temporary extension. The Windows adapter checks both screen identities and the saved arrangement before handoff. The return hint on Mac hides after six seconds. Press ⌃⌥⌘1 to return or ⌃⌥⌘0 to bring back the hint. Normal HDMI returns are silent. If the screen is black after returning, press ⌃⌥⌘0 to open recovery on the built-in display. Cycling the HDMI output takes a separate click and is limited to the supported setup. [Menu guide](docs/guides/devices.md#屏幕快捷菜单).

**Build 18** labels screens by device name and number. Permission for a screen, display mode or receiving folder persists for the paired device until revoked or unpaired. Stopping a session keeps its permission.

**Build 17** lets you click directly in the picture when keyboard and mouse sharing is ready. Move out or press Esc to return to edge crossing. Build 16 integrates the optional 1.0 display profile into Devices. Approve each layout mode on first use. See the [setup and recovery guide](docs/guides/devices.md#21-适配接线的软件交接与临时扩展).

**2.3.0-alpha.7 · Build 14** adds experimental Windows-to-Windows and Mac-to-Mac sharing for keyboard and mouse, clipboard and single files. [Loopback tests](docs/validation-3.md#同系统双机试验) passed for both combinations. Physical pairs remain unverified. Picture-in-picture and window control pads require a Mac and a Windows PC. [Previous preview](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0-alpha.6)
