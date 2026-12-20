<p align="center">
  <img src="Assets/AppIcon.svg" width="104" height="104" alt="">
</p>

<h1 align="center">DualDesk</h1>

<p align="center">
  <strong>One workspace. Multiple computers.</strong><br>
  Share your keyboard, mouse and clipboard between a Mac and a Windows PC on your local network.
</p>

<p align="center">
  <a href="README.zh-CN.md">简体中文</a> ·
  <a href="#download">Download</a> ·
  <a href="#quick-start">Quick start</a> ·
  <a href="https://github.com/Hero13rine/DualDesk/issues">Issues</a> ·
  <a href="LICENSE"><img src="Assets/license.svg" alt="Apache-2.0"></a>
</p>

![Illustration of copying text on a Mac, moving across the screen edge and pasting on Windows](Assets/workspace.svg)

Move the pointer across the edge of one screen and keep typing on the other computer. You can start from either side. If you just want to paste a link or an image, turn on clipboard sharing alone.

## Download

**[2.3.0-alpha.6](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0-alpha.6)** · Download both apps from the same preview. The interface is in Simplified Chinese.

| Computer | Download |
| --- | --- |
| Apple Silicon Mac · macOS 14+ | [macOS arm64 ZIP](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0-alpha.6/DualDesk-2.3.0-alpha.6-macOS-arm64.zip) |
| Windows · x64 | [Windows x64 ZIP](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0-alpha.6/DualDesk-2.3.0-alpha.6-Windows-x64.zip) |

The Mac app is ad hoc signed and unnotarized. The Windows app is unsigned. Check the [SHA-256 hashes](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0-alpha.6/SHA256SUMS.txt) before testing on a trusted LAN. Keep a way to control each computer locally.

Need hardware input switching? [Stable 1.0.0](https://github.com/Hero13rine/DualDesk/releases/tag/v1.0.0) is a separate utility for a [specific display setup](docs/guides/1.0.md#适用范围). It uses its own pairing and settings.

## Quick start

Extract both archives. Open `DualDeskDevices.app` on the Mac and run `DualDeskDevices.exe` on Windows.

1. **Pair once.** Open **添加设备** (Add device) on both computers. Select the other computer on one side. Compare all 10 characters of the code, then confirm on both sides if they match.
2. **Choose what to share.** Enable the same controls on both computers. Try **文本剪贴板** (text) with a new copy, then paste on the other computer. Images (**图片剪贴板**) and input (**键鼠共享**) have separate switches.
3. **Arrange your screens** if sharing input. Quit other keyboard sharing tools and grant Accessibility access on macOS when prompted. Drag the two screen groups into place. With all keys and buttons released, cross the green edge to take control and cross back to return.

**To stop**, choose **停止并断开** (Stop and disconnect) from the Mac menu bar or Windows tray. Closing the window leaves sharing active. Incoming items replace your clipboard, so pause sharing before copying secrets.

## How it works

- **One active pair.** Either computer can connect. Both sides must agree to each feature. After a reconnect, cross the edge again to resume control.
- **Two ways to align screens.** Match the full edges of different-sized screens, or choose a custom offset. DualDesk remembers each layout without changing your system display settings.
- **Local transfer.** Share newly copied text up to 256 KiB or PNG images up to 4 MiB. View a Windows screen on Mac or send one file up to 64 MiB with confirmation. Moving an application window between computers remains unsupported.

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

**2.3.0-alpha.6 · Build 13** includes [picture-in-picture, manual handoff, local presets and single-file transfers](docs/guides/devices.md). With build 11 or later on both computers, picture updates wake the sender and yield to pending clipboard transfers. Older peers retain their original transfer limits. Build 13 drops delayed idle heartbeats on Mac while retaining the input timeout and key release safeguards. See the [roadmap](docs/releases.md#产品路线) and [validation notes](docs/validation-3.md).

This development branch adds experimental Mac-to-Mac and Windows-to-Windows clipboard, file transfer and two-way keyboard and mouse sharing. [Loopback tests](docs/validation-3.md#同系统双机试验) cover both combinations. Physical pairs remain unverified. These changes are absent from the downloads.
