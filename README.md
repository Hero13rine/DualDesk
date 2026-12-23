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

**[2.3.0](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0)** · Use Build 69 on both computers. The interface is in Simplified Chinese.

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

<details>
<summary>Development history and test coverage</summary>

**Build 29** adds experimental Mac screen viewing from Windows. Choose a Mac screen in the Windows tray and approve it on the Mac if prompted. macOS screen recording permission is required. Control requires keyboard and mouse sharing on both devices. Only one viewing direction can be active. [Testing limits](docs/validation-3.md#build-29-windows-查看-mac-屏幕).

**Build 30** also lets either Mac or either Windows PC in a same-system pair request one existing screen. Use Build 30 or later on both devices. Approve the selected screen if prompted. To interact, enable keyboard and mouse sharing on both devices. Either can stop. [One Windows pair](docs/validation-3.md#build-30-同系统画中画) passed viewing in both directions and basic input in one direction. Mac pairs have only passed loopback tests.

| Development build | How to use it |
| --- | --- |
| 68 · [2.3.0-dev.68](docs/guides/acceptance.md#build-68) | With both devices updated, Windows keeps the shared display active while the Mac checks HDMI. Intermittent black screens persisted in testing. |
| 67 · [2.3.0-dev.67](docs/guides/acceptance.md#build-67) | The picture viewer kept the arrow cursor in testing. The external display still went black on return. |
| 66 · [2.3.0-alpha.8](docs/guides/acceptance.md#build-66-alpha-8) | Local test build only. Drop files on the desktop, in Finder or in File Explorer. Direct drops into third-party apps are planned for 2.3.x. |
| 65 · [File drag indicator](docs/guides/devices.md#跨屏拖文件试验) | Clicking, holding, selecting text or moving a window leaves the edge unmarked. Drag a supported file to the seam to see the drop cue after the system confirms the drag. |
| 64 · [Input on slower links](docs/validation-3.md#build-64-弱网下的输入响应) | Update both devices. When you share input while watching a screen and transferring a file, picture and file blocks can take turns on slow links to reduce input delays. No setup is required. |
| 63 · [File transfer and resource use](docs/validation-3.md#build-63-文件传输与资源占用) | Update both devices and send files as usual. With picture-in-picture off, the next block can start sooner. You can still cancel while sharing your keyboard and mouse. |
| 62 · [Experimental system paste](docs/guides/devices.md#系统文件粘贴试验) | For a single file, enable system paste, hold Ctrl on Windows or ⌘ on Mac, then press V without extra modifiers. A click on Mac no longer shows the drag strip. |
| 61 · [Cross-screen file drag](docs/guides/devices.md#跨屏拖文件试验) | With shared input active, enable two-way dragging once in Files settings on each computer. Drag directly to the desktop, a folder icon or empty space in an open folder. Build 61 keeps the Finder drag at the edge and tracks fast motion. You can also use your Mac mouse to drag a file from the Windows desktop back to the Mac. |
| 58 · [Dashboard and trust](docs/guides/devices.md#桌面与设置) | Pair only your own trusted computers. Pairing permits screen viewing, desktop control, clipboard, files and display handoff. For existing pairs, select 信任全部功能 in 设置 → 通用 on each device. Receiving folders are in 设置 → 文件. |
| 57 · [Automatic receipt](docs/guides/devices.md#自动接收目录) | On the receiving computer, choose or change separate folders for single files and batches in 自动接收. Turn either off to choose a location again on the next offer of that kind. |
| 56 · [Windows pointer movement](docs/validation-3.md#build-56-区分本机移动和远端落点) | Use one mouse to cross into Windows, pause briefly, then return. Check that the pointer stays on the originating computer until you cross again. Repeat with the other mouse. |
| 55 · [Cursor handoff](docs/validation-3.md#build-55-跨屏光标交接) | Use each computer’s mouse in turn. Cross slowly, then reverse immediately. Check for a bounce, a gap or two visible arrows. The Mac mouse still bounced in Build 55. |
| 54 · [Pointer handoff](docs/validation-3.md#build-54-跨屏首步与回程) | Update both devices. Try crossing slowly and returning quickly near the middle of a shared edge. Existing clipboard and file sharing settings are preserved. |
| 42, 44–46 · [Progress and recovery](docs/guides/devices.md#查看传输进度) | Check speed and time remaining. After an interrupted direct send, check the destination and [retry manually](docs/guides/devices.md#中断后重新发送) within ten minutes. On restart, DualDesk removes verified [partial files and staged folders](docs/guides/devices.md#临时文件清理) from approved folders. |
| 40, 43, 47 · [Input responsiveness](docs/validation-3.md#build-47-减少键鼠等待的通信轮次) | Update both devices for fewer idle interruptions and shorter input waits. File transfers start with small chunks. Routine heartbeats can carry sharing status in the same exchange. |
| 39, 41 · [Files and folders](docs/guides/devices.md#多文件和文件夹) | Select items or drop them onto the device panel, up to 256 MiB and 4,096 entries. Enable the [group clipboard](docs/guides/devices.md#粘贴多项和文件夹) to transfer on demand with **粘贴到文件夹…** (Paste into Folder). Both copies survive a name conflict. |
| 35–38 · [File clipboard](docs/guides/devices.md#文件剪贴板) | Enable sharing on both devices. Copy one file up to 64 MiB, then select **粘贴文件…** (Paste File) on the receiving device. Only the name and size are shared until you request the content. Build 38 gives keyboard and mouse events priority while files and pictures share a connection. |
| 36–37 · [System paste experiments](docs/guides/devices.md#系统文件粘贴试验) | Ctrl+V on Windows and ⌘V on Mac are opt-in. Incoming file references replace the local clipboard. Mac uses existing Accessibility permission. Finder and Explorer compatibility needs testing. |
| 32–34 · [Recovery and scenes](docs/guides/devices.md) | Windows checks that the session is active and unlocked before reconnecting. Both clients can process input while syncing images. Preview a scene again if the shared picture has changed. Turning off keyboard sharing keeps the picture open. |
| 31 · View-only mode | Each computer remembers its own choice. Existing profiles without a saved setting start in view-only mode. Clear it on both computers and enable keyboard and mouse sharing to interact. Check the setting after every Windows restart on Build 30. |

See the [manual checklist](docs/guides/acceptance.md) and [isolated recovery tests](test-recovery.sh).

The development build brings back the native Mac panel and adds a matching Windows tray panel (right-click). Both ends can pause picture-in-picture control while keeping edge crossing enabled. When Mac detects Deskflow, DualDesk releases keyboard and mouse control and keeps the picture view-only. On exit, DualDesk rechecks the running apps and renegotiates previously enabled input. Identify screens, switch compatible displays or restore the Mac desktop. On Mac, choose a Windows screen or open a temporary extension. The Windows adapter checks both screen identities and the saved arrangement before handoff. The return hint on Mac hides after six seconds. Press ⌃⌥⌘1 to return or ⌃⌥⌘0 to bring back the hint. Normal HDMI returns are silent. If the screen is black after returning, press ⌃⌥⌘0 to open recovery on the built-in display. Cycling the HDMI output takes a separate click and is limited to the supported setup. [Menu guide](docs/guides/devices.md#屏幕快捷菜单).

**Build 18** labels screens by device name and number. Permission for a screen, display mode or receiving folder persists for the paired device until revoked or unpaired. Stopping a session keeps its permission.

**Build 17** lets you click directly in the picture when keyboard and mouse sharing is ready. Move out or press Esc to return to edge crossing. Build 16 integrates the optional 1.0 display profile into Devices. Approve each layout mode on first use. See the [setup and recovery guide](docs/guides/devices.md#21-适配接线的软件交接与临时扩展).

**2.3.0-alpha.7 · Build 14** adds experimental Windows-to-Windows and Mac-to-Mac sharing for keyboard and mouse, clipboard and single files. [Loopback tests](docs/validation-3.md#同系统双机试验) passed for both combinations. Physical pairs remain unverified. In Build 14, picture-in-picture and window control pads require a Mac and a Windows PC. [Previous preview](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0-alpha.6)

</details>
