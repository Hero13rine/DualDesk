# DualDesk 1.0.0

Mac 菜单栏和 Windows 控制面板协同切换同一台 HKC 显示器。Dell 竖屏留给 Windows。横屏画中画使用 Windows 的扩展桌面，不需要远程登录。

## 适用范围

此版本针对 Apple Silicon Mac、Windows x64、Dell P2317H（DEL40F4）和 HKC T2752Q（HKC2773）。Mac 走 HDMI，Windows 走 DP，设备实测输入源值分别为 1 和 3。Windows 直接调用系统显示配置 API，无需 PowerShell 或 BetterDisplay。请在可信局域网中使用。Mac 为本地临时签名，未公证，Windows EXE 未签名。

## 安装和升级

首次使用时，先在 Windows 设置中选择扩展桌面，将 Dell 设为主屏，竖向 1080×1920。将 HKC 横向 2560×1440 放在 Dell 左侧，顶部对齐。第一次点「Mac 主工作」会保存可恢复的双屏布局。旧版用户已处于仅 Dell 时，首次恢复会读取旧配置目录下的 dual.paths 和 dual.modes，校验后保存到 %LOCALAPPDATA%\DualDesk\dual.bin。不会修改原件。换显卡或更新驱动后若恢复失败，可在 Windows 设置中重新排好双屏再点「Mac 主工作」。

1. 解压 Mac 包，将 DualDesk.app 放进用户的 Applications 目录。首次启动填写 Mac 和 Windows 的局域网 IPv4 地址。退出后可在 `~/Library/Application Support/DualDesk/network.json` 调整，改完重新启动。原有签名密钥与 Windows 设备绑定继续使用。
2. 在 Mac 菜单右上角点「…」，导出 DualDesk.pair。它只包含 Mac 地址和公钥。放在 Windows EXE 旁边，或启动时手动选择。不要传输 controller.key。
3. 关闭画中画，退出旧版 Windows 托盘程序。运行 DualDesk-1.0.0.exe，确认指纹和 Mac「…」里一致后再配对。看到「Mac 已认证」即可从两边切换。关闭控制面板会留在托盘，单击图标重新打开。登录项绑定 EXE 路径，升级后如有需要请在新版重新勾选。Mac 的「…」可查看 Windows 版本，面板将显示本次请求是否由 Mac 确认。
4. Windows 面板上方的「Mac 主工作」「Windows 双屏」由 Mac 协调输入源与系统布局。下方「本机回退」只调整 Windows 输出，断网后可用，必要时用 HKC 物理按键选输入源。画中画期间请先关闭预览。
5. 回退时先退出新版，再启动原来的 0.6.1。无需删除配置、重置 Deskflow 或降低系统安全设置。

## 日常操作

- ⌃⌥⌘1 回到 Mac，选择 HDMI 并设为 Windows 仅 Dell。Windows 离线时仍尝试 HDMI。
- ⌃⌥⌘2 切换 Windows，核实双屏后才发送 DP，要求 Mac 内屏打开。内屏上显示切回按钮。Mac 会尝试临时停用本机 HKC 桌面，消除鼠标经过的不可见区域。切回时恢复 Mac 输出。若 Deskflow 正向 Windows 发送输入，请先将鼠标移回 Mac。
- 以上操作也可用菜单完成。显示器输入状态取自硬件读数，若画面不符，可用 HKC 实体按键选 HDMI 或 DP，再用 Windows 托盘操作。菜单右上方省略号提供配置和画中画联调，不保存画面。
- 分辨率菜单优先列出现有 2048 × 1152 HiDPI 75 Hz，需内屏活动。变更后 15 秒内确认。亮度松手写入并读回。输入源由 DDC 读回。
- ⌥⌘P 打开或关闭画中画。Windows 0.4.1 及以上且处于 Mac 工作模式时优先横屏。点击“查看 Dell”可查看原竖屏。0.5 及以上显示实时帧率，点击画面开始控制，移出或按 Esc 释放。旧代理保留只看和单击模式。关闭窗口终止流。
- 自动切换默认关，手动切换会关闭它。未完成实机插拔、信号丢失和锁屏验证，日常建议先用手动模式。

## 横屏画中画日常操作

Mac 主工作模式下按 ⌥⌘P。Dell 继续显示原桌面。选中 Windows 窗口后用 Windows 键 + Shift + → 将它移进横屏，反向用 ← 移回。也可以从 Dell 的右缘拖过去。Deskflow 正在控制 Windows 时先把指针移回 Mac，再按 Mac 快捷键。

两端 0.5 及以上支持在画面中移动、左右键拖动、纵向滚动及输入文字。Mac 指针用于定位，视频没有独立的 Windows 光标。先点击要操作的窗口。键盘只发给该屏幕上的前台窗口，常用 ⌘C、⌘V、⌘A、⌘Z 映射到 Windows Ctrl 组合，使用 Windows 剪贴板。Esc 用于释放控制。拖出画面将松开鼠标，不能拖出画面去操作 Dell。全局快捷键、长按物理按键和游戏相对鼠标未实现。画面控制与 Deskflow 共用 Windows 指针，建议把浮窗放在远离跨屏边缘的位置。

取消浮窗“键鼠”即可只看，Windows 托盘可取消“允许画中画键鼠”停止输入，设置会保存。若启用了旧 EXE 登录启动，需要在新版托盘重新勾选。

Mac 模式从内屏向右依次是 HKC 和 Dell。Windows 双屏时从内屏向右依次是 Windows HKC 和 Dell。横屏预览时，Windows 在 Dell 右侧临时增加桌面，共用 HKC 的 DP 链路，实际显示保持 HDMI。预览窗口关闭后会收回扩展，直接切模式也会先退出横屏。桌面临时扩展依赖 HKC 双线连接。

两端 1.0 保留 2560×1440 原图，Dell 竖屏保留 1080×1920。底栏显示实际源图尺寸。需要读小字时点“放大 2×”，按住 ⌥ 拖动画面定位，再点“显示全部”还原。画面无变化时显示“静止”。如果仍显示 1280×720，请检查当前运行的 Windows 代理版本。诊断菜单的“测试横屏并恢复”测量 300 帧全量编码、传输、解码吞吐。静态时重复使用最近的纹理，不代表 300 个不同的桌面画面。

## 本地开发

Apple Silicon，Swift Command Line Tools，.NET 10 SDK 在 PATH 或 build/sdk。依次运行 ./build.sh、./test.sh 和 ./build-windows.sh。测试绑定 127.0.0.1，模拟拓扑和图像，不会切换真实屏幕。产物位于 build/DualDesk.app 与 build/windows/DualDesk-Windows.exe。交付到 Windows 时另命名为 DualDesk-1.0.0.exe，以保留旧版回退。应用为本地临时签名，EXE 为未签名的自包含 win-x64 程序，不用于公开分发。

可用 ~/Applications/DualDesk.app/Contents/MacOS/DualDesk --inspect --ddc 查看本机屏幕与最近一次后台状态。加 --preview 和未使用的 PNG 路径会导出菜单。第三方 [m1ddc](https://github.com/waydabber/m1ddc) 固定 13d3c78010cf0d6e04cbfd5875cf55c2eaa2d5c7，保留 MIT 许可。其 Apple Silicon 通信调用可能受系统更新影响。

[设计](docs/Design.md) · [实测进度](docs/Progress.md) · [Windows 交接](Windows/README.md)。两端不要同步私钥、缓存或设备配对文件。

## 实机回归

以下测试会改变实际输出，请先确保两端空闲、Mac 内屏打开、HKC 显示 HDMI，Windows 仅 Dell。先构建应用并退出 Mac 菜单栏程序，Windows 1.0 保持在线。测试期间不要同时启动其他 Mac 主控。

- `./test-hardware.sh --live 1` 验证一次 Windows 双屏和 Mac 主工作往返。最后的数字可设为 1 到 20。检测到近期键鼠活动会在下一轮前停止。
- `./test-hardware.sh --live-interrupt` 在临时横屏上持续解码约一分钟，随后直接退出测试进程。重新打开 Mac 应用，检查 Windows 是否自动恢复仅 Dell，HKC 是否仍为 HDMI。
- 每次测试结束后重新打开 Mac 菜单栏应用。如布局异常，优先用内屏上的 Mac 主工作快捷键或 Windows 面板本机回退，并检查 HKC 输入源。
