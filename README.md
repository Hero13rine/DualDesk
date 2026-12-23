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

**[2.3.0](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0)** · Install the same release on both computers. The interface is in Simplified Chinese.

| Computer | Download |
| --- | --- |
| Apple Silicon Mac · macOS 14+ | [macOS arm64 ZIP](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0/DualDesk-2.3.0-macOS-arm64.zip) |
| Windows · x64 | [Windows x64 ZIP](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0/DualDesk-2.3.0-Windows-x64.zip) |

The Mac app is ad hoc signed and unnotarized. The Windows app is unsigned. Check the [SHA-256 hashes](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0/SHA256SUMS.txt) before use on a trusted LAN. Keep a way to control each computer locally.

Need hardware input switching? [Stable 1.0.0](https://github.com/Hero13rine/DualDesk/releases/tag/v1.0.0) is a separate utility for a [specific display setup](docs/guides/1.0.md#适用范围). It uses its own pairing and settings.

## Quick start

**Two Windows PCs** can try the same Windows x64 ZIP. Extract it separately on both computers and run `DualDeskDevices.exe`. On Apple Silicon Macs, extract the macOS archive and open `DualDeskDevices.app`.

**Pair only computers you own and trust.** New pairings authorize all screens, input, clipboard, files and display handoff. Older pairings keep existing permissions. Revoke access in Settings.

1. **Pair once.** Open **添加设备** (Add device) on both computers. Select the other computer on one side. Compare all 10 characters of the code, then confirm on both sides if they match.
2. **Choose what to share.** Enable the same controls on both computers. Try **文本剪贴板** (text) with a new copy, then paste on the other computer. Images (**图片剪贴板**) and input (**键鼠共享**) have separate switches.
3. **Arrange your screens** if sharing input. Quit other keyboard sharing tools and grant Accessibility access on macOS when prompted. Drag the two screen groups into place. With all keys and buttons released, cross the green edge to take control and cross back to return.

**To stop**, choose **停止并断开** (Stop and disconnect) from the Mac menu bar or Windows tray. Closing the window leaves sharing active. Incoming items replace your clipboard, so pause sharing before copying secrets.

## How it works

- **One active pair.** Either computer can connect. Choose what to share on each computer. After a reconnect, cross the edge again to resume control.
- **Two ways to align screens.** Match the full edges of different-sized screens, or choose a custom offset. DualDesk remembers each layout without changing your system display settings.
- **Files and folders.** Send directly or paste on demand. With input sharing on, enable two-way drag and drop in Settings → Files on both devices. Drop onto the desktop, Finder or File Explorer. Name conflicts create separate copies. Drops into third-party apps and moving application windows between computers are unsupported.
- **Clipboard and picture-in-picture.** Sync text and images independently. Viewing a Mac screen requires Screen Recording permission. Interaction requires shared input. Same-platform viewing is experimental.

**Known issue with optional monitor handoff.** The external screen may go black after returning from a Windows dual display setup to Mac. Keep the Mac open. Press **⌃⌥⌘0** on the built-in screen. Check HDMI and the built-in display before choosing **重建 HDMI 输出** (Rebuild HDMI output). See [setup and recovery](docs/guides/devices.md#21-适配接线的软件交接与临时扩展). Sharing input, files and picture-in-picture works without switching monitor inputs.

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

## Test coverage

One Windows pair passed picture-in-picture viewing in both directions and control in one direction. Mac-to-Mac viewing has only been tested over loopback.

[Validation history](docs/validation-3.md) · [Acceptance checklist](docs/guides/acceptance.md) · [Recovery tests](test-recovery.sh)
