# Release history · 更新记录

[English](README.md) · [简体中文](README.zh-CN.md) · [Versioning / 版本管理](docs/releases.md)

## 2.3.0 · Build 69 · 2026-12-23

[Download / 下载](https://github.com/Hero13rine/DualDesk/releases/tag/v2.3.0) · [Test coverage / 验收范围](docs/validation-3.md#230-正式版)

- Transfer files and folders in either direction, paste on demand and drop onto the desktop, Finder or File Explorer. Choose separate destinations for single files and batches. Pair only your own trusted computers.
- 双向发送文件与文件夹，按需粘贴，跨屏拖到桌面、Finder 或资源管理器。单文件和批量任务可分别指定接收目录。仅配对自己管理的可信电脑。
- Optional display handoff may leave the Mac external screen black. Keep the lid open and use **⌃⌥⌘0** for recovery. Third-party application drops are deferred to 2.3.x.
- 可选的显示器交接在回切 Mac 时仍可能黑屏。保持开盖，按 **⌃⌥⌘0** 打开[内屏救援](docs/guides/devices.md#21-适配接线的软件交接与临时扩展)。第三方应用内拖放留到 2.3.x。

### Development history · 开发记录

- Build 68 keeps the Windows desktop extended until the Mac checks HDMI on return. Either device can stop waiting. A timeout or disconnect still releases the desktop. The black screen recurred on Builds 67 and 68.
- Build 68 调整双屏回切顺序，Mac 先核对 HDMI，Windows 再收回横屏。两端可立即结束等待，超时或断线仍各自恢复。Build 67 的画中画光标通过实测，Build 68 回切仍会偶发黑屏。

- Build 67 waits briefly for the Mac external display mode to settle before switching back to HDMI. The picture viewer keeps the arrow cursor when macOS requests a text cursor update.
- Build 67 从 Windows 双屏返回时先等待 Mac 外屏模式稳定，再尝试切回 HDMI。Mac 画中画更新光标时保持箭头。

- Build 66 packages 2.3.0-alpha.8 for local testing on Mac and Windows. Desktop, Finder and File Explorer drops are in scope. Direct drops into third-party apps move to 2.3.x.
- Build 66 为本地候选 2.3.0-alpha.8，双端压缩包和源码快照来自同一提交。2.3.0 验收桌面、Finder 和资源管理器落点。第三方应用内拖放移到 2.3.x。

- Build 65 keeps the edge indicator hidden until the system confirms a supported file drag at the seam. This includes dragging a file back from Windows with a Mac mouse.
- Build 65 修复按左键就亮投送线的问题，包括用 Mac 鼠标操作 Windows 时的误触。只有可传文件拖到接缝并通过系统确认，才显示投送提示。

- Build 64 reduces input delays on slow links by alternating picture and file blocks when both devices agree. Unchanged status messages take less work to process.
- Build 64 在慢连接上经双方确认后轮流传画面和文件，减少键鼠等待。内容相同的状态消息可复用上次的编解码结果。

- Build 63 reduces delays between file blocks when picture-in-picture is off. It reuses transfer buffers, cuts empty input messages on Mac and avoids building a full device snapshot on Windows when Esc is up.
- Build 63 减少未开画中画时文件分块之间的等待，复用传输缓冲区，减少 Mac 本机的空键鼠消息。Windows 未按下 Esc 时省去紧急停止轮询中的设备状态快照。

- Build 62 keeps the Mac drag strip hidden on clicks. System file paste requires a fresh Ctrl+V or ⌘V without extra modifiers. Closing the Mac paste provider cancels only its pending request.
- Build 62 修复 Mac 普通单击显示拖放条的问题。系统文件粘贴要求重新按下 Ctrl+V 或 ⌘V，不附带其他修饰键。Mac 粘贴辅助进程退出时只取消本次未完成的取件。

- Build 61 keeps the local Finder drag at the screen edge and retains movement while the system recognizes the drag. A Mac mouse controlling Windows can drag files from the Windows desktop back to the Mac.
- Build 61 修复 Finder 拖影从本机另一侧穿行的问题，保留系统识别拖动期间的越界位移。用 Mac 鼠标操作 Windows 时，可从 Windows 桌面把文件拖回 Mac。

- Idle drag detection reuses existing mouse handling. Quiet shared-input sessions send fewer empty requests and wake on input from either computer.
- 空闲时复用键鼠检查，停用单独的拖放计时器。键鼠共享空闲时减少空请求，任一电脑有输入即可唤醒通信。

- Build 60 fixes local file drags from Explorer, reduces pauses while dragging and keeps the badge from jumping at the screen midpoint. Dropping in empty Finder list space works with a selected row.
- Build 60 修复从资源管理器拖不出普通文件的问题，减少拖动停顿，提示框经过屏幕中线时保持跟随。Finder 列表中已选中一项时仍可拖到空白处。

- Build 59 copies files directly to the desktop or folder under the pointer on release. Enable two-way dragging once on each computer. Multiple selections arrive as individual items. Direct sends retain their own folders.
- Build 59 支持跨屏拖到桌面和文件夹，松手复制，无需预选目录或瞄准卡片。多选直接放入，同名另存。两端可分别一键开启双向拖放。普通发送的接收目录保持独立。

- Build 58 separates everyday sharing controls from General, Files, Displays and Scenes settings. Pairing trusts all current sharing features on that computer. Existing pairs keep their previous choices until explicitly upgraded.
- Build 58 将配置移入「通用、文件、屏幕、场景」。新配对一次信任当前协同功能，已有配对可分别在两端升级。保留本机停止与单项撤销。

- Build 57 lets you choose, change or clear per-device folders for single files and batches independently. File clipboard and cross-screen drag settings are unchanged.
- Build 57 可在接收电脑上提前选择、单独更换或停用单文件和批量自动接收目录。文件剪贴板和跨屏拖放设置保持不变。

- Build 56 checks whether Windows received a remote pointer move between samples before allowing a crossing. This prevents the last remote step from starting a return trip after control has changed hands.
- Build 56 修正 Windows 将接收到的最后一步移动认成本机跨屏的问题。判断移动来源，取消按接管时间推算的等待。

- Build 55 sends the landing position with shared pointer entry, processes input before the ownership notification and removes the Windows return cooldown. Idle rounds finish cancelling their input wait before the next round.
- Build 55 让双向键鼠共享同时交付进入和首个落点，先处理指针再通知界面。修正空闲唤醒竞争、Mac 普通触边被当作系统悬停的情况和 Windows 静止光标的隐藏时机，移除 Windows 回穿后的固定等待。
- Build 54 wakes idle shared input on an incoming frame and carries motion through screen edges. The Mac file panel skips updates caused only by switching pointer control. Clipboard lifetime is unchanged.
- Build 54 让空闲键鼠会话收到消息就提前响应。Mac 过界和双端返回按剩余移动量调整落点。Mac 文件面板跳过单纯键鼠交接引起的更新，剪贴板有效期不变。
- Build 53 reclaims verified partial files and staged folders left by interrupted cross-screen drags on restart. Recovery checks the original grant and directory identity without storing paths in journals.
- Build 53 补充跨屏拖放异常退出后的临时文件与批量目录清理。重启解锁后核对拖放许可与目录身份，不留路径明文，不改动无关同名文件。

- Build 52 keeps the last pointer position and protects the local drop surface during cancellation. Native event tests use synthetic input.
- Build 52 修复快速拖动停止时丢失最后位置和拖回时本机保护过早消失的问题。

- Build 51 allows opt-in batch drag for multiple files and folders. Retires staging before announcing a completed batch.
- Build 51 增加单独授权的多项和文件夹拖放，修复批量保存完成通知早于临时目录清理的问题。

- Build 50 adds optional Finder and File Explorer folder detection with a second check on release. Tests use synthetic window hits.
- Build 50 增加可选的 Finder 和资源管理器目录识别，松手时复查目录与窗口。实际桌面待验。

- Build 49 adds opt-in native file drag sources and a receiving card on the other computer. Physical gestures still need testing.
- Build 49 接入跨屏拖出单文件和临时接收卡片。两端单独开启，变绿后松手复制。实体拖动待验。

- Build 48 tests a single-file drag protocol with independent permissions and a second destination check at release. No desktop gesture yet.
- Build 48 验证跨屏单文件拖放协议。两端独立授权，松手后复查落点，尚未开放桌面拖动入口。

- Build 47 When both devices support it, combine routine heartbeats and idle sharing status to reduce the time before the next input frame.
- Build 47 两端都支持时合并普通心跳和共享状态，缩短等待下次键鼠输入的时间。

- Build 46 On restart, check every item in a staged folder before cleaning up an interrupted batch. Leave changed or unverified folders intact.
- Build 46 重新启动时逐项核对批量接收的临时目录。存在改动或证据不完整时保留整批。

- Build 45 reclaims verified partial files after an interrupted receive. Mac packing workers no longer leave named scratch files on forced exit.
- Build 45 接收异常退出后核验并清理未完成的单文件。Mac 打包进程强制退出时不再留下具名暂存文件。

- Build 44 adds a ten-minute manual retry for interrupted direct transfers. Check the destination first. Retrying starts a new transfer and keeps existing files.
- Build 44 直接发送中断后可在十分钟内手动重发。先检查接收目录，重发从头开始，保留同名文件。

- Build 43 starts file transfers with smaller chunks while sharing input. This limits short input stalls when bandwidth drops just as a file is accepted.
- Build 43 在键鼠共享期间用小块开始文件传输，缓解接收时带宽突降引起的输入停顿。

- Build 42 shows file speed and time remaining on both devices. Estimates pause during stalls and restart when data flows again. Verification and confirmation have separate states.
- Build 42 在两端显示文件速度和预计剩余时间。停流时撤下估值，恢复后重新估算，传完再提示校验或等待确认。

- Build 41 adds opt-in clipboard sharing for multiple files and folders. Select a destination on the device panel to request the contents. Native paste remains limited to one file.
- Build 41 增加可按方向开启的多项和文件夹剪贴板。选择设备页的粘贴目录后才传输内容，系统快捷键仍限单文件。

- Build 40 keeps shared input ready during slow idle exchanges. Held keys, drags and delayed operations still require a fresh input response.
- Build 40 减少空闲键鼠因通信轮次变慢而中断。持续按键、拖动与迟到的操作仍须核对完整输入响应。

- Build 39 adds batch transfers from the device panel. Choose several files or a folder and approve a separate receiving directory. Name conflicts keep both copies.
- Build 39 支持从设备页发送多个文件或文件夹。首次单独选择批量接收目录，同名保留两份。

- Build 38 adjusts file and picture block sizes while keyboard and mouse sharing is active. Transfers can take longer on slow links.
- Build 38 根据通信耗时调整文件和画面分块，降低同时传输时的键鼠超时风险。弱网文件传输可能更慢。

- Build 37 adds an opt-in Mac ⌘V experiment for one file. A separate helper waits for verified content while the device panel stays responsive. Finder still needs interactive testing.
- Build 37 增加 Mac 单文件 ⌘V 实验。独立进程等待校验结果，设备页仍能响应。Finder 兼容性待现场验证。

- Build 36 adds an optional Windows virtual file for Ctrl+V. Windows Shell component tests passed. Explorer still needs an interactive test.
- Build 36 新增 Windows Ctrl+V 文件粘贴实验，需在接收端单独开启。Shell 组件已验证，资源管理器仍待交互测试。

- Build 35 adds opt-in file copying. Choose Paste File in the receiving device panel to request a copy. Both devices must support it.
- Build 35 新增可按方向开启的文件剪贴板。启用后新复制一个文件，在接收设备页选择「粘贴文件…」才传输副本。

- Build 34 invalidates a keyboard scene preview if the picture session changes. Windows keeps scene drafts while file or picture status updates.
- Build 34 在键鼠场景预览后更换画面会要求重新确认。Windows 在画面和文件状态更新时保留场景草稿。

- Build 33 lets input and picture updates continue during large clipboard transfers. Both devices need the update. Mixed versions keep the previous transfer format.
- Build 33 修复大图片同步在慢连接上长时间阻塞键鼠的问题。双方支持时分轮传输，复制新内容或撤销授权会丢弃未完成的数据。与旧端连接仍沿用原格式。

- Build 32 waits for an active, unlocked Windows session before reconnecting. A new loopback test checks input release across clean exits, crashes and simulated interruptions.
- Build 32 在 Windows 启动、唤醒和恢复会话时核对当前桌面状态，确认已连接且解锁才恢复。新增双进程回环，覆盖正常退出、异常终止与模拟中断。

- Build 31 remembers the local picture-in-picture view-only setting on Windows and macOS before reconnecting. Existing profiles without a saved choice start in view-only mode. Edge sharing retains its own permissions.
- Build 31 修复画中画只看选择重启丢失。两端都在连接前恢复各自的设置，旧配置首次升级按只看处理，边缘跨屏保持独立。

- Build 30 adds experimental picture-in-picture between two Macs or two Windows PCs. Either device can request one existing screen. Control requires separate keyboard and mouse sharing. Screen selection and basic interaction were tested on one Windows pair. On Windows, restarting the app clears the view-only setting. Testing on two Macs is pending.
- Build 30 增加双 Mac、双 Windows 单屏画中画实验功能。任一端可发起，查看按设备和屏幕授权，操作另需双方开启键鼠共享。一组双 Windows 已实测选屏和基本操作，重启后只看选项会重置。双 Mac 待实测。

- Windows can request one Mac screen in a floating viewer. Mac approval and screen recording access are required. Interaction uses separately authorized shared input. Experimental. Screen capture and basic input were verified on one Mac and Windows pair.
- Build 29 增加 Windows 查看 Mac 屏幕的实验入口。首次按屏幕授权，键鼠控制另行授权。一组 Mac 与 Windows 双机已验证真实桌面采集和基本操作。

- Internal builds use a single increasing build number. Earlier previews remain available.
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
