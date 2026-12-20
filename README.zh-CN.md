<p align="center">
  <img src="Assets/AppIcon.svg" width="104" height="104" alt="">
</p>

<h1 align="center">DualDesk</h1>

<p align="center">
  <strong>多台电脑，一个工作空间。</strong><br>
  在同一局域网内，让 Mac 和 Windows 电脑共享键鼠和剪贴板。
</p>

<p align="center">
  <a href="README.md">English</a> ·
  <a href="#下载">下载</a> ·
  <a href="#快速开始">快速开始</a> ·
  <a href="https://github.com/Hero13rine/DualDesk/issues">反馈问题</a> ·
  <a href="LICENSE"><img src="Assets/license.svg" alt="Apache-2.0"></a>
</p>

![操作示意：在 Mac 复制文字，鼠标越过屏幕接缝后，在 Windows 粘贴](Assets/workspace.svg)

把鼠标移过屏幕边缘，就能在另一台电脑上接着打字。两边的键鼠都能发起跨屏。如果只想粘贴链接或图片，单独打开剪贴板就够了。

## 下载

**[2.3.0-alpha.6](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0-alpha.6)** · 请在两台电脑上使用同一版预览包。应用界面为简体中文。

| 电脑 | 下载 |
| --- | --- |
| Apple Silicon Mac · macOS 14 及以上 | [macOS arm64 压缩包](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0-alpha.6/DualDesk-2.3.0-alpha.6-macOS-arm64.zip) |
| Windows · x64 | [Windows x64 压缩包](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0-alpha.6/DualDesk-2.3.0-alpha.6-Windows-x64.zip) |

Mac 应用采用临时签名，未公证。Windows 程序未签名。请先核对 [SHA-256 校验值](https://github.com/Hero13rine/DualDesk/releases/download/v2.3.0-alpha.6/SHA256SUMS.txt)，在可信局域网内试用，并保留两端的本机操作方式。

需要切换显示器输入源？[正式版 1.0.0](https://github.com/Hero13rine/DualDesk/releases/tag/v1.0.0) 适用于[特定显示器和接线](docs/guides/1.0.md#适用范围)，独立运行，配对和配置与新版分开。

## 快速开始

分别解压两个安装包，在 Mac 打开 `DualDeskDevices.app`，在 Windows 运行 `DualDeskDevices.exe`。

1. **配对一次。** 两端都打开「添加设备」，在一端选择对方。核对全部 10 位码，完全一致后分别确认。
2. **按需共享。** 两端打开相同的开关。可以先只开「文本剪贴板」，新复制一段文字，在另一台电脑上粘贴。「图片剪贴板」和「键鼠共享」都能单独开关。
3. **需要跨屏时排好屏幕。** 先退出其他键鼠共享工具，按提示在 Mac 上授予辅助功能权限。拖动两组屏幕，让画板与桌面实际摆放一致。松开按键和鼠标按钮，越过绿色接缝即可接管，移回来就能继续操作本机。

**停止共享**时，在 Mac 菜单栏或 Windows 托盘选择「停止并断开」。关闭主窗口后仍会共享。接收内容会替换本机剪贴板，复制敏感信息前请暂停同步。

## 使用特点

- **一次连接一台电脑。** 任一端都能发起连接，每项共享都要双方同意。重连后需重新跨过接缝才能接管键鼠。
- **两种屏幕摆放方式。** 不同尺寸的屏幕可以两端对齐，也可以自定义错位。DualDesk 会记住布局，不改动系统显示设置。
- **局域网传输。** 支持新复制的文本（最多 256 KiB）和 PNG 图片（最多 4 MiB）。可在 Mac 查看 Windows 画面，也可发送单个不超过 64 MiB 的文件，由对方确认接收。尚不支持跨机拖动应用窗口。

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

**2.3.0-alpha.6 · 构建 13** 包含[画中画、手动交接、本机场景与单文件发送](docs/guides/devices.md)。两端均使用构建 11 或更高版本时，画面就绪可唤醒发送端，有剪贴板数据待传时画面让出本轮。混用旧端时保留原传输限制。构建 13 的 Mac 端可丢弃排队过久的空闲心跳，仍保留输入超时和按键释放保护。详见[产品路线](docs/releases.md#产品路线)和[验证范围](docs/validation-3.md)。

本开发分支增加了 Mac 与 Mac、Windows 与 Windows 之间的剪贴板、单文件和双向键鼠试验。两组均已做[本机回环验证](docs/validation-3.md#同系统双机试验)，尚未完成同系统双机实测。下载包不含这次适配。
