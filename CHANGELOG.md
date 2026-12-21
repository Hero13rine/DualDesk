# Release history · 更新记录

[English](README.md) · [简体中文](README.zh-CN.md) · [Versioning / 版本管理](docs/releases.md)

## Unreleased · 未发布

- Windows can request one Mac screen in a floating viewer. Mac approval and screen recording access are required. Interaction uses separately authorized shared input. Experimental, pending live desktop validation.
- Build 29 增加 Windows 查看 Mac 屏幕的实验入口。首次按屏幕授权，键鼠控制另行授权。真实桌面采集和操作仍待验收。

- Internal builds use a single increasing build number. Public downloads remain at 2.3.0-alpha.7.
- 从 Build 28 起，内部交付仅递增构建号，正式发布单独管理。历史预览包继续保留。

## 2.3.0-alpha.20 · Unreleased / 未发布

- Build 27 replaces the permanent Mac return bar with a small six-second hint. Return with ⌃⌥⌘1 or recall the hint with ⌃⌥⌘0. A normal HDMI check no longer asks for confirmation.
- 构建 27 切到 Windows 双屏后，Mac 内屏右上角显示 6 秒「切回 Mac」小窗。按 ⌃⌥⌘1 返回，按 ⌃⌥⌘0 重新显示小窗。正常回切和收回临时扩展时不再要求确认画面。

## 2.3.0-alpha.19 · Unreleased / 未发布

- Build 26 rechecks running applications after wake and during use. This lets Mac resume previously authorized input when a Deskflow exit notification is missing or incomplete.
- 构建 26 修复 Mac 退出 Deskflow 后仍然暂停键鼠的问题。启动、运行和唤醒时核对应用状态，保留原有授权和只看选择。

## 2.3.0-alpha.18 · Unreleased / 未发布

- Build 25 releases input when Mac detects Deskflow. Picture-in-picture stays open for viewing. Diagnostics include the 95th percentile and longest interval between decoded frames.
- 构建 25 在 Mac 检测到 Deskflow 时释放键鼠，保留画中画和原有设置。300 帧检查增加解码帧间隔第 95 百分位和最长等待时间。

## 2.3.0-alpha.17 · Unreleased / 未发布

- Build 24 scopes display handoff to the verified screens and their layout. A replacement display needs new consent. Windows checks the saved layout before cleanup. Software input switching remains limited to the verified monitor and wiring.
- 构建 24 按屏幕身份、排列和模式记住交接许可。Windows 可从已验证的布局读取主屏和共享横屏的位置及尺寸，回退时也会核对原设备。只有已适配的接线可以软件切源。

## 2.3.0-alpha.16 · Unreleased / 未发布

- Build 23 checks HDMI stability separately from visual confirmation. Mac starts paused in a locked session. The Windows tray explains layout readiness and rechecks it after wake without applying a layout.
- 构建 23 在回切后连续检查 HDMI，内屏可确认画面或打开救援。Mac 锁屏启动时暂停连接。Windows 托盘显示布局准备状态，唤醒后只核验布局。实体黑屏仍待复测。

## 2.3.0-alpha.15 · Unreleased / 未发布

- Build 22 adds a built-in display shortcut for manual HDMI recovery. The shortcut alone cannot cycle the output. The black screen still needs a physical retest. Picture-in-picture now discards cancelled text composition and releases held keys when the foreground window leaves the selected screen.
- 构建 22 在 Mac 内屏增加救援面板。⌃⌥⌘0 只打开面板，需手动点击才会重建 HDMI 输出。黑屏根因未定，待实机复测。画中画取消候选词时不再发送拼音，按键未抬起时也会检测前台窗口换屏并释放。

## 2.3.0-alpha.14 · Unreleased / 未发布

- Build 21 adds an independent panel on the built-in display, fixes Windows accessibility toggles and checks the recovery path before changing custom HiDPI modes.
- 构建 21 增加内屏快捷面板，修复 Windows 辅助功能切换只看时未同步的问题。切换可能消失的自定义 HiDPI 前，保护进程必须先核实正在运行的 BetterDisplay 可读取原模式。构建 20 回滚失败，勿用其调整分辨率。

## 2.3.0-alpha.13 · Unreleased / 未发布

- Build 20 restores the native Mac panel, adds a Windows tray panel and local layout recovery, and checks the selected screen before forwarding picture-in-picture keyboard input.
- 构建 20 恢复 Mac 双主操作和显示器设置，Windows 托盘加入本机布局准备及回退。画中画支持只看、中文提交、应用快捷键、放大平移与帧率记录。切双屏前等待预览结束和临时布局恢复。验收范围见[对照表](docs/screen-parity.md)。

## 2.3.0-alpha.12 · Unreleased / 未发布

- Build 19 adds shared display actions to the Mac menu bar and Windows tray. Stale menu clicks expire when the session or layout changes.
- 构建 19 在 Mac 菜单栏和 Windows 托盘提供屏幕快捷操作。切换连接、布局或请求后，旧菜单操作失效。

## 2.3.0-alpha.11 · Unreleased / 未发布

- Build 18 remembers screen access, handoff modes, port bindings and file destinations per paired device. The board uses device names and screen numbers.
- 构建 18 按配对设备记住屏幕、交接模式、接口绑定和文件接收目录。画板标识设备及屏幕编号，首次扩展同时说明画面范围。旧版单次许可不自动升级。

## 2.3.0-alpha.10 · Unreleased / 未发布

- Build 17 lets an authorized shared pointer interact directly with the Windows picture. Leaving the image, Esc and focus loss release control.
- 构建 17 支持双向键鼠就绪时直接点击画中画。移出、Esc 或失焦后释放按键并恢复跨屏，保留原共享开关。

## 2.3.0-alpha.9 · Unreleased / 未发布

- Build 16 keeps both display controls available after a refused request and reports Windows recovery failures.
- 构建 16 修复拒绝交接后入口消失的问题，增加 Windows 布局恢复失败提示。

## 2.3.0-alpha.8 · Unreleased / 未发布

- Build 15 adds opt-in switching and temporary picture-in-picture on the validated 1.0 wiring. Other displays retain manual handoff.
- 构建 15 补齐 2.1 的指定接线适配。双端确认后调整布局，按需切源或临时扩展。2.3 文件协同仍未验收完成。

## [2.3.0-alpha.7](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0-alpha.7) · Pre-release / 预发布

- Build 14 adds experimental two-way input and single-file transfers between two Windows PCs or two Macs. Both combinations passed loopback tests. Physical pairs remain unverified.
- 构建 14 开放双 Windows 和双 Mac 测试。画板按本机与已连接设备区分屏幕，双方开启后可交替跨屏，也可单独同步文本、图片或确认收发单文件。两种组合已通过回环测试，待实机验收。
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
