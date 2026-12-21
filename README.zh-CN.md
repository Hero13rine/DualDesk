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

**[2.3.0-alpha.7](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0-alpha.7)** · 请在两台电脑上使用同一版预览包。应用界面为简体中文。

| 电脑 | 下载 |
| --- | --- |
| Apple Silicon Mac · macOS 14 及以上 | [macOS arm64 压缩包](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0-alpha.7/DualDesk-2.3.0-alpha.7-macOS-arm64.zip) |
| Windows · x64 | [Windows x64 压缩包](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0-alpha.7/DualDesk-2.3.0-alpha.7-Windows-x64.zip) |

Mac 应用采用临时签名，未公证。Windows 程序未签名。请先核对 [SHA-256 校验值](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0-alpha.7/SHA256SUMS.txt)，在可信局域网内试用，并保留两端的本机操作方式。

需要切换显示器输入源？[正式版 1.0.0](https://github.com/Hero13rine/DualDesk/releases/tag/v1.0.0) 适用于[特定显示器和接线](docs/guides/1.0.md#适用范围)，独立运行，配对和配置与新版分开。

## 快速开始

**两台 Windows 电脑**请使用同一份 Windows x64 压缩包，在两台电脑上分别解压并运行 `DualDeskDevices.exe`。Apple Silicon Mac 请解压 macOS 包并打开 `DualDeskDevices.app`。

1. **配对一次。** 两端都打开「添加设备」，在一端选择另一台电脑。核对全部 10 位码，完全一致后分别确认。
2. **按需共享。** 两端打开相同的开关。可以先只开「文本剪贴板」，新复制一段文字，在另一台电脑上粘贴。「图片剪贴板」和「键鼠共享」都能单独开关。
3. **需要跨屏时排好屏幕。** 先退出其他键鼠共享工具，按提示在 Mac 上授予辅助功能权限。拖动两组屏幕，让画板与桌面实际摆放一致。松开按键和鼠标按钮，越过绿色接缝即可接管，移回来就能继续操作本机。

**停止共享**时，在 Mac 菜单栏或 Windows 托盘选择「停止并断开」。关闭主窗口后仍会共享。接收内容会替换本机剪贴板，复制敏感信息前请暂停同步。

## 使用特点

- **一次连接一台电脑。** 任一端都能发起连接，每项共享都要双方同意。重连后需重新跨过接缝才能接管键鼠。
- **两种屏幕摆放方式。** 不同尺寸的屏幕可以两端对齐，也可以自定义错位。DualDesk 会记住布局，不改动系统显示设置。
- **局域网传输。** 支持新复制的文本（最多 256 KiB）和 PNG 图片（最多 4 MiB）。可在 Mac 查看 Windows 画面，也可发送单个不超过 64 MiB 的文件，下载版需在接收电脑确认。尚不支持跨机拖动应用窗口。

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

**[当前开发版](docs/releases.md)（未发布）** 新增 Windows 查看 Mac 屏幕的实验功能。在 Windows 托盘选屏，首次在 Mac 核对并允许，需要 macOS 屏幕录制权限。操作画面还需双方启用键鼠共享。同一时间只能选择一个查看方向。[验证范围](docs/validation-3.md#build-29-windows-查看-mac-屏幕)。

点 Mac 菜单栏图标或右键点 Windows 托盘图标打开快捷面板，直接切换适配的双屏、恢复桌面和识别屏幕。Mac 还可以选屏查看或开启临时扩展。两端都能单独暂停画中画控制，保留边缘跨屏。Mac 检测到 Deskflow 时释放键鼠，画中画转为只看。退出 Deskflow 后复查运行状态，按原授权恢复键鼠。交接前核对两块屏幕的身份和已保存的布局。切到 Windows 后，Mac 内屏的返回提示 6 秒后隐藏。按 ⌃⌥⌘1 切回，按 ⌃⌥⌘0 再次显示提示。正常回切不弹窗。回切后若仍黑屏，按 ⌃⌥⌘0 打开内屏救援。仅适配的接线可手动重建 HDMI 输出，需另行点击。见[快捷菜单](docs/guides/devices.md#屏幕快捷菜单)。

**构建 18** 画板按设备名称和编号显示屏幕。首次允许后记住指定屏幕、交接模式和文件接收目录。停止操作保留许可，取消权限或解除配对可清除。

**构建 17** 双向键鼠就绪后，点击画中画即可操作，移出或按 Esc 恢复跨屏。构建 16 在设备中心集成可选的 1.0 显示器适配。首次允许后可切换双屏和使用临时扩展，见[接线与回退](docs/guides/devices.md#21-适配接线的软件交接与临时扩展)。

**2.3.0-alpha.7 · 构建 14** 开放双 Windows 和双 Mac 试用，支持双向跨屏、剪贴板和单文件传输。两种组合均已通过[本机回环测试](docs/validation-3.md#同系统双机试验)，仍待同系统双机实测。画中画和窗口控制区仍需一台 Mac 与一台 Windows 电脑。[上一预发布版](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0-alpha.6)
