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

**[2.3.0](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0)** · 请在两台电脑上使用同一版正式包（Build 69）。应用界面为简体中文。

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

<details>
<summary>历史开发构建与验证范围</summary>

**Build 29** 新增 Windows 查看 Mac 屏幕的实验功能。在 Windows 托盘选屏，未全部信任时在 Mac 核对并允许，需要 macOS 屏幕录制权限。操作画面还需双方启用键鼠共享。同一时间只能选择一个查看方向。[验证范围](docs/validation-3.md#build-29-windows-查看-mac-屏幕)。

**Build 30** 还可试用双 Mac、双 Windows 画中画。两端均使用 Build 30 或更新版本，任一端可选另一台电脑的一块现有屏幕。未全部信任时首次在共享端按屏幕授权，操作需双方另开键鼠共享。任一端可停止。一组双 Windows 已实测双向查看和单向画中画操作，双 Mac 仅完成回环。详见[验收记录](docs/validation-3.md#build-30-同系统画中画)。

| 开发构建 | 使用方法 |
| --- | --- |
| 68 · [2.3.0-dev.68](docs/guides/acceptance.md#build-68) | 两端同版时先由 Mac 核对 HDMI，再由 Windows 收回横屏。实测仍偶发黑屏。 |
| 67 · [2.3.0-dev.67](docs/guides/acceptance.md#build-67) | 画中画光标通过实测。等待显示模式稳定后回切仍出现黑屏。 |
| 66 · [2.3.0-alpha.8](docs/guides/acceptance.md#build-66-alpha-8) | 本地候选，未公开发布。跨屏文件可放到桌面、Finder 或资源管理器。直接拖入第三方应用安排在 2.3.x。 |
| 65 · [跨屏投送线](docs/guides/devices.md#跨屏拖文件试验) | 单击、长按、选文字和拖窗口时不亮线。把可复制的文件拖到接缝，系统确认后才显示投送提示。 |
| 64 · [弱网下的输入响应](docs/validation-3.md#build-64-弱网下的输入响应) | 两端升级后，键鼠共享、画中画和文件传输同时运行时，慢连接上会自动轮流传画面和文件，减少输入等待。无需修改设置。 |
| 63 · [文件传输与资源占用](docs/validation-3.md#build-63-文件传输与资源占用) | 两端升级后直接发送即可。未开画中画时，文件分块之间减少等待。共享键鼠时仍可随时停止传输。 |
| 62 · [系统粘贴试验](docs/guides/devices.md#系统文件粘贴试验) | 单文件启用系统粘贴后，先按住 Windows 的 Ctrl 或 Mac 的 ⌘，再按 V。请勿同时按其他修饰键。Mac 普通单击不再唤起跨屏拖放条。 |
| 61 · [跨屏拖文件](docs/guides/devices.md#跨屏拖文件试验) | 开启键鼠共享，在两端「设置 → 文件」各点一次「双向拖放文件和文件夹」。拖到桌面、文件夹图标或文件列表空白处松手，无需选目录，同名另存。Build 61 让 Finder 拖影停在边缘，保留快速越界时的位移，也可用 Mac 鼠标把 Windows 桌面的文件拖回 Mac。 |
| 58 · [桌面与设备信任](docs/guides/devices.md#桌面与设置) | 只与自己的可信电脑配对。确认配对即允许查看全部屏幕、键鼠控制、剪贴板、文件和显示器交接。旧配对可在两端「设置 → 通用」各点一次「信任全部功能」。日常开关留在桌面，接收目录在「设置 → 文件」。 |
| 57 · [自动接收目录](docs/guides/devices.md#自动接收目录) | 在接收电脑的「自动接收」中，为单文件和多项分别预选或更换目录。停用其中一项后，下次收到这类文件时重新询问。 |
| 56 · [区分本机移动和远端落点](docs/validation-3.md#build-56-区分本机移动和远端落点) | 用同一只鼠标移入 Windows，稍停再回来。继续向屏内移动，确认光标不会跳回接缝，再换另一只鼠标复测。 |
| 55 · [光标交接](docs/validation-3.md#build-55-跨屏光标交接) | 轮流使用两台电脑的鼠标，慢速越界后立即折返，检查是否回弹、停顿或同时出现两支箭头。该版 Mac 鼠标实测仍有回弹。 |
| 54 · [跨屏响应](docs/validation-3.md#build-54-跨屏首步与回程) | 两端更新后，沿接缝中段移动鼠标，分别试慢速越界和快速返回。无需另开文件共享或重设剪贴板。 |
| 42、44–46 · [进度和恢复](docs/guides/devices.md#查看传输进度) | 查看速度与剩余时间。直接发送中断后先核对接收目录，10 分钟内可[手动重发](docs/guides/devices.md#中断后重新发送)。重启后自动清理能确认归属的[单文件和批量残件](docs/guides/devices.md#临时文件清理)。 |
| 40、43、47 · [键鼠响应](docs/validation-3.md#build-47-减少键鼠等待的通信轮次) | 两端更新后，空闲时较慢的通信不易打断就绪状态。开始传文件时先发小块。平时合并心跳和共享状态，减少输入等待。 |
| 39、41 · [多项和文件夹](docs/guides/devices.md#多文件和文件夹) | 从设备页发送或拖入，每批最多 256 MiB、4,096 项。另开[批量剪贴板](docs/guides/devices.md#粘贴多项和文件夹)后可在接收端点「粘贴到文件夹…」再传输。同名保留两份。 |
| 35–38 · [文件剪贴板](docs/guides/devices.md#文件剪贴板) | 在两端开启，复制一个不超过 64 MiB 的普通文件，在接收端点「粘贴文件…」。请求前只共享名称和大小。Build 38 在文件和画面并发时优先处理键鼠。 |
| 36–37 · [系统粘贴试验](docs/guides/devices.md#系统文件粘贴试验) | Windows 可单独开启 Ctrl+V，Mac 可单独开启 ⌘V。新文件引用会替换本机剪贴板。Mac 只用已有辅助功能许可。Finder 和资源管理器兼容性待实测。 |
| 32–34 · [恢复与场景](docs/guides/devices.md) | Windows 启动或唤醒时，确认当前会话已连接且解锁后再恢复。图片同步期间仍能处理输入。预览场景后若换过画面，请重新预览。关闭键鼠可保留画面。 |
| 31 · 画中画只看 | 两端各自记住选择。从旧版升级时默认只看。要操作画面，两端都需取消只看并开启键鼠共享。仍用 Build 30 的 Windows 设备每次重启后都要重新核对。 |

另见[集中验收清单](docs/guides/acceptance.md)和[隔离恢复测试](test-recovery.sh)。

点 Mac 菜单栏图标或右键点 Windows 托盘图标打开快捷面板，直接切换适配的双屏、恢复桌面和识别屏幕。Mac 还可以选屏查看或开启临时扩展。两端都能单独暂停画中画控制，保留边缘跨屏。Mac 检测到 Deskflow 时释放键鼠，画中画转为只看。退出 Deskflow 后复查运行状态，按原授权恢复键鼠。交接前核对两块屏幕的身份和已保存的布局。切到 Windows 后，Mac 内屏的返回提示 6 秒后隐藏。按 ⌃⌥⌘1 切回，按 ⌃⌥⌘0 再次显示提示。正常回切不弹窗。回切后若仍黑屏，按 ⌃⌥⌘0 打开内屏救援。仅适配的接线可手动重建 HDMI 输出，需另行点击。见[快捷菜单](docs/guides/devices.md#屏幕快捷菜单)。

**构建 18** 画板按设备名称和编号显示屏幕。首次允许后记住指定屏幕、交接模式和文件接收目录。停止操作保留许可，取消权限或解除配对可清除。

**构建 17** 双向键鼠就绪后，点击画中画即可操作，移出或按 Esc 恢复跨屏。构建 16 在设备中心集成可选的 1.0 显示器适配。首次允许后可切换双屏和使用临时扩展，见[接线与回退](docs/guides/devices.md#21-适配接线的软件交接与临时扩展)。

**2.3.0-alpha.7 · 构建 14** 开放双 Windows 和双 Mac 试用，支持双向跨屏、剪贴板和单文件传输。两种组合均已通过[本机回环测试](docs/validation-3.md#同系统双机试验)，仍待同系统双机实测。构建 14 的画中画和窗口控制区仍需一台 Mac 与一台 Windows 电脑。[上一预发布版](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0-alpha.6)

</details>
