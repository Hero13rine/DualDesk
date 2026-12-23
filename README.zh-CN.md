<p align="center">
  <img src="Assets/AppIcon.svg" width="104" height="104" alt="">
</p>

<h1 align="center">DualDesk</h1>

<p align="center">
  <strong>多台电脑，一个工作空间。</strong><br>
  Mac 和 Windows 共用一套键鼠，也能互相复制粘贴、传文件。
</p>

<p align="center">
  <a href="README.md">English</a> ·
  <a href="https://hero13rine.github.io/DualDesk/">交互演示</a> ·
  <a href="https://hero13rine.github.io/DualDesk/DualDesk.mp4">观看短片 · 28 秒</a> ·
  <a href="#下载">下载</a> ·
  <a href="#快速开始">快速开始</a> ·
  <a href="https://github.com/Hero13rine/DualDesk/issues">反馈问题</a> ·
  <a href="LICENSE"><img src="Assets/license.svg" alt="Apache-2.0"></a>
</p>

[![在 Mac 备忘录里复制「夏日来信」，在 Windows 记事本中粘贴](Assets/clipboard.webp)](https://hero13rine.github.io/DualDesk/)

在 Mac 上复制一行字，鼠标滑过屏幕边缘，到 Windows 上按 **Ctrl + V**。想接着写，用手边这把键盘就行。

从哪台电脑开始都可以。只想复制粘贴，就单独打开剪贴板。要盯着 Windows 那边的进度，可以在 Mac 上开个画中画。

## 下载

**[2.3.0](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0)** · 请在两台电脑上使用同一版正式包。应用界面为简体中文。

| 电脑 | 下载 |
| --- | --- |
| Apple Silicon Mac · macOS 14 及以上 | [macOS arm64 压缩包](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0/DualDesk-2.3.0-macOS-arm64.zip) |
| Windows · x64 | [Windows x64 压缩包](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0/DualDesk-2.3.0-Windows-x64.zip) |

Mac 应用采用临时签名，未公证。Windows 程序未签名。请先核对 [SHA-256 校验值](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0/SHA256SUMS.txt)，在可信局域网内使用，并保留两端的本机操作方式。

需要切换显示器输入源？[正式版 1.0.0](https://github.com/Hero13rine/DualDesk/releases/tag/v1.0.0) 适用于[特定显示器和接线](docs/guides/1.0.md#适用范围)，独立运行，配对和配置与新版分开。

## 快速开始

**两台 Windows 电脑**请使用同一份 Windows x64 压缩包，在两台电脑上分别解压并运行 `DualDeskDevices.exe`。Apple Silicon Mac 请解压 macOS 包并打开 `DualDeskDevices.app`。

**只配对自己管理的可信电脑。** 新配对会授权所有屏幕、键鼠、剪贴板、文件和显示器交接。旧配对保留原有权限，可在设置中逐项撤销。

1. **配对一次。** 两端都打开「添加设备」，在一端选择另一台电脑。核对全部 10 位码，完全一致后分别确认。
2. **按需共享。** 两端打开相同的开关。可以先只开「文本剪贴板」，新复制一段文字，在另一台电脑上粘贴。「图片剪贴板」和「键鼠共享」都能单独开关。
3. **需要跨屏时排好屏幕。** 先退出其他键鼠共享工具，按提示在 Mac 上授予辅助功能权限。拖动两组屏幕，让画板与桌面实际摆放一致。松开按键和鼠标按钮，越过绿色接缝即可接管，移回来就能继续操作本机。

**停止共享**时，在 Mac 菜单栏或 Windows 托盘选择「停止并断开」。关闭主窗口后仍会共享。接收内容会替换本机剪贴板，复制敏感信息前请暂停同步。

## 使用特点

- **一次连接一台电脑。** 任一端都能发起连接，按需开启共享。重连后需重新跨过接缝才能接管键鼠。
- **两种屏幕摆放方式。** 不同尺寸的屏幕可以两端对齐，也可以自定义错位。DualDesk 会记住布局，不改动系统显示设置。
- **文件与文件夹。** 直接发送、按需粘贴，或在两端「设置 → 文件」开启双向拖放，配合键鼠共享将文件拖到桌面、Finder 或资源管理器。同名另存。暂不支持直接拖入第三方应用或跨机移动应用窗口。
- **剪贴板与画中画。** 文本和图片可单独同步。查看 Mac 画面需要屏幕录制权限，操作画面还需单独开启键鼠共享。同系统画中画仍为实验功能。

**可选显示器交接有已知问题。** 从 Windows 双屏切回 Mac 后外屏偶尔会黑屏。请保持 Mac 开盖，按 **⌃⌥⌘0** 打开内屏救援，确认 HDMI 和内屏可用后按需点「重建 HDMI 输出」。详见[适用条件与救援](docs/guides/devices.md#21-适配接线的软件交接与临时扩展)。日常跨屏、传文件和画中画不需要切换输入源。

## 参与项目

[反馈问题或提出建议](https://github.com/Hero13rine/DualDesk/issues/new/choose) · [贡献指南](CONTRIBUTING.md) · [私密报告安全问题](SECURITY.md)

## 许可证

版权所有 © 2026 Hero13rine。你可以按照 [Apache-2.0](LICENSE) 的条款商用、修改和再分发 DualDesk。请保留适用于该版本的[第三方许可与声明](THIRD_PARTY_NOTICES.md)。

除第 6 条规定的用途外，许可证不授予商标使用权。发布衍生版本时，请明确标注为非官方版本。

## 构建和测试

在 Apple Silicon Mac 上准备 Swift 命令行工具和 .NET 10 SDK，从仓库根目录执行。第一条命令在本地构建两端客户端，第二条用打包后的服务运行本机回环和合成输入测试。

```sh
DUALDESK_LOCAL_ONLY=1 ./build-devices.sh
./test-devices.sh "$PWD/build/DualDeskDevices.app/Contents/Helpers/DeskLink"
```

[快速上手与停止操作](docs/guides/preview.txt) · [更新记录](CHANGELOG.md) · [版本与发布](docs/releases.md)

[使用指南](docs/guides/devices.md) · [实现与测试](Devices/README.md) · [系统架构](docs/02_系统架构设计文档_SAD.md) · [产品规划](docs/01_产品需求文档_PRD.md#交付顺序)

## 验证范围

一组 Windows 双机已实测画中画双向查看和单向控制。双 Mac 画中画仅完成本机回环测试。

[历次验收记录](docs/validation-3.md) · [集中验收清单](docs/guides/acceptance.md) · [隔离恢复测试](test-recovery.sh)
