# Release history · 更新记录

[English](README.md) · [简体中文](README.zh-CN.md) · [Versioning / 版本管理](docs/releases.md)

## [2.3.0-alpha.7](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0-alpha.7) · Pre-release / 预发布

- Build 14 adds experimental two-way input and single-file transfers between two Windows PCs or two Macs. Both combinations passed loopback tests. Physical pairs remain unverified.
- 构建 14 开放双 Windows 和双 Mac 测试。画板按本机和对方区分屏幕，双方开启后可交替跨屏，也可单独同步文本、图片或确认收发单文件。两种组合已通过回环测试，待实机验收。
- 同系统连接旧版时保留剪贴板。画中画和窗口控制区仍限 Mac 与 Windows 组合。

## [2.3.0-alpha.6](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0-alpha.6) · Pre-release / 预发布

- Includes Windows screen viewing on Mac, local presets, manual handoff and confirmed single-file transfers up to 64 MiB.
- 包含 Windows 到 Mac 的画中画、本机场景、手动交接和单文件确认收发（最多 64 MiB）。

- Build 13 ignores stale idle heartbeats without extending the session. Mac now reports queue and receive timeouts separately. Build 12 was a Mac diagnostic copy.
- 构建 13 丢弃积压的空闲心跳，不为会话续期。Mac 分别提示主线程排队超时和接收超时。构建 12 仅作 Mac 诊断。

## 2.3.0-alpha.4 · Unreleased / 未发布

- Build 11 wakes picture transfers on demand, budgets capture time and adapts the number of blocks per round. Build 10 was an internal timing probe.
- 构建 11 调整采集节奏和画面分轮调度，保留每 64 KiB 的撤权检查与旧端兼容。构建 10 仅作内部分段计时。构建 11 双机并发时仍观察到 Mac 输入中断，稳定性验收未通过。

## 2.3.0-alpha.2 · Unreleased / 未发布

- Build 9 limits picture traffic to 64 KiB per round when both peers support it. Older peers keep the original frame format.
- 构建 9 在双方支持时分轮传输画面，让键鼠和剪贴板在帧内获得处理机会。保留原超时和配对格式。

## 2.3.0-alpha.1 · Unreleased / 未发布

- Build 8 starts the 2.3 file sharing line. It carries forward the local preview.7 features and pairing format. The earlier builds keep their original identifiers.
- 构建 8 启用按功能划分的版本号，沿用本地 preview.7 的功能与配对格式。2.1 屏幕协同、2.2 场景与配置已并入当前源码，均未单独发布。
- Since the published 2.0 preview, development builds have added picture-in-picture, manual display handoff, local presets and single-file transfers. See [validation notes](docs/validation-3.md) for limitations.
- 相比已发布的 2.0 预览版，开发版新增画中画、手动显示器交接、本机场景及单文件收发。文件粘贴仍在规划中。参见[版本对照](docs/releases.md#历史版本对照)和[验收记录](docs/validation-3.md)。

## [2.0.0-preview.1](https://github.com/Hero13rine/DualDesk/releases/tag/v2.0.0-preview.1) · Preview / 预览版

- Pair one Mac and one Windows PC. Share either keyboard and mouse, text and images independently. Arrange screens on either computer.
- Includes the compatibility, input recovery and control permissions fixes from [PR #2](https://github.com/Hero13rine/DualDesk/pull/2). Check the version in the Mac menu bar or Windows tray menu.
- Keep 1.0 installed if you use its monitor switching or picture-in-picture. This app has separate settings and pairing records.

- 一台 Mac 和一台 Windows 电脑配对，在任一端排列屏幕。两端的键鼠都能跨屏，文本和图片可以分别开启。
- 包含 [PR #2](https://github.com/Hero13rine/DualDesk/pull/2) 的旧端兼容、输入中断恢复和控制区授权修复。可在 Mac 菜单栏或 Windows 托盘菜单核对版本。
- 仍需切换显示器或使用画中画时请保留 1.0。新版使用独立的设置和配对记录。

## [1.0.0](https://github.com/Hero13rine/DualDesk/releases/tag/v1.0.0) · Stable / 正式版

Monitor switching and picture-in-picture for a specific dual-computer desk. [Setup and recovery](docs/guides/1.0.md).

针对特定双机接线的显示器交接与画中画。见[安装和回退](docs/guides/1.0.md#安装和升级)。

## [0.6.1](https://github.com/Hero13rine/DualDesk/releases/tag/v0.6.1) · Preview / 预览版

Earlier Windows control panel preview. [Windows 控制面板预览说明](docs/Release-0.6.1.md)。
