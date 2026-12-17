# DualDesk 1.0.0

适用于这套 Apple Silicon Mac、Windows x64、Dell P2317H 和 HKC T2752Q 双线桌面。HKC 用 HDMI 接 Mac，用 DP 接 Windows。请在可信局域网配对。Mac 应用为临时签名，未公证，Windows EXE 未签名。

## 安装和升级

1. 关闭画中画，退出两端旧版，保留旧文件。把解压后的 DualDesk.app 放到 Mac 用户的 Applications 目录并打开。Windows 将 DualDesk-1.0.0.exe 放在固定位置。
2. 首次使用时在 Mac 填写两端内网 IPv4 地址，点「…」导出 DualDesk.pair，放在 Windows 程序旁。启动 EXE，核对两端配对指纹再确认。升级时可沿用配对。原先启用 Windows 登录启动的用户请在新路径重新勾选。
3. 新设备请先在 Windows 设置中启用扩展，Dell 主屏竖向 1080×1920，HKC 2560×1440 在左侧且顶部对齐。按「Mac 主工作」保存原布局。旧版仅 Dell 用户可沿用 HKCDisplaySwitch 保存的双屏配置。1.0 直接调用 Windows 显示 API，不运行旧脚本。
4. Mac 菜单和 Windows 面板都可切换模式。Windows 请求会显示 Mac 的确认结果。Mac 菜单「…」可检查 Windows 版本和布局。

## 日常使用

- ⌃⌥⌘1 回到 Mac，⌃⌥⌘2 让 Windows 使用双屏。切到 Windows 前请保持 Mac 内屏打开。需要时可在内屏点击「切回 Mac」。
- ⌥⌘P 切换画中画。Dell 保持使用，临时横屏位于 Dell 右侧。可用 Windows 键 + Shift + 方向键移动窗口。点入画面控制鼠标和键盘，移出、失焦或按 Esc 释放。修复了 Windows 端将键盘输入作为鼠标事件发送的问题。Deskflow 与画中画共用指针，请避免同时操作。
- 断线时 Windows 面板「本机回退」可单独恢复输出，必要时按 HKC 实体按键选择 HDMI 或 DP。驱动变化导致恢复失败时，按安装第 3 步重新保存。回退软件可退出两端后启动 0.6.1，旧配置与脚本保留。
- 自动切换默认关闭，手动切换会关闭自动化。物理拔线和整机睡眠唤醒仍需进一步观察。横屏复用 DP，依赖两根线保持连接。暂不支持其他显示器组合。
