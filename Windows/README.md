# Windows 代理 · 0.6.1

启动 DualDesk-0.6.1.exe，普通用户即可，目标为这台 GTX 1060 台式机。程序驻留系统托盘，右键可切换登录启动、使用 Dell、恢复 Windows 双屏或退出。先取消登录启动后可删除 EXE，保留原脚本。旧控制台版在同一设备上仍可通信，升级时先关闭旧窗口。

1. 核实 %LOCALAPPDATA%\HKCDisplaySwitch\Switch.ps1。当前按位置参数传递 Check、Dell、TestRestore、Restore，使用系统 Windows PowerShell，沿用本机执行策略。先核对参数定义、退出码、校验副作用、原恢复布局。若脚本需命名参数，请改 Program.cs 的固定调用并重建，避免更改原件。
2. Screens.cs 使用 EnumDisplayDevicesW 和 EnumDisplaySettingsW，要求主屏 DEL40F4 为竖屏，扩展屏只能是横向 HKC2773。若出现 Blocked，先核实驱动枚举和主屏方向，不能放宽为任意显示器。双屏精确位置仍由已有脚本负责。
3. 联调先看只读状态，确保内屏和 Dell 能操作。再保留 Mac 信号测试 Restore、观察 HKC OSD、记录 0x60 和活动路径。用 Dell 返回，复查 Deskflow。若不自动切源用显示器实体菜单。失败不自动重试。
4. 画中画实测竖屏方向、坐标、断开与重连。0.5 点击接管，移出释放，测试目标窗口焦点、拖动、中文输入、断网松键及 Windows 托盘禁用。保持现有 Deskflow 设置。

构建不再嵌入配对信息。首启前从 Mac 导出 DualDesk.pair，核对指纹后保存到 %LOCALAPPDATA%\DualDesk\controller.pair。需要更换主控时先退出程序，备份并移走旧的 controller.pair，再手动导入新的配对文件。首连在可信局域网完成。见 [安装说明](../README.md)。

## 横屏联调

仅在初始为 Dell 时上报 DellWide 能力。WidePip 请求携带临时公钥。只在会话期间复用 HKC 的 DP 输出。执行 Restore 后读取活动路径，临时将横屏原点设为 (Dell 宽度, 0)，先校验再应用，不保存到显示数据库。退出恢复原位置再执行 Dell。异常退出后重启新版检查 wide.pending。重点检查 Windows 端单击和鼠标跨屏、帧宽高、断网恢复条件。Windows 实机结果见进度。

### 0.4.1

签名状态回包使用 DellWide2、Dual、Wide 等状态名，后面用 ~ 分隔最近横屏步骤与当前屏幕矩形。只报告尺寸和原点。0.4 三次首帧前断开，准确异常未知。新版按硬件 ID 读取当前坐标，优先用 ChangeDisplaySettingsExW 的 DM_POSITION 临时调整次屏，失败再尝试 SetDisplayConfig，全程保留原脚本。新 Mac 可识别旧代理，并保留竖屏能力。新版 EXE 应与新版 Mac 配合。登录启动绑定 EXE 路径，原先启用的需要在新版托盘重新勾选。

### 0.6

状态前缀 fast-hd- 表示新版。SharpHD 和 SharpPV 分别为临时横屏和主屏采集，BenchHD 为全帧测速。诊断 dx444 表示 DXGI + TurboJPEG，gdi 表示回退 GDI，jpg 表示兼容编码路径。诊断末尾两项为 DXGI 成功取帧次数和最近 30 次循环的平均采集编码时间（含等待）。打包 EXE 时保留原生库自解压和 ThirdParty/Windows 对应的声明。切回 0.5 时可继续用旧协议，但仅支持半尺寸输入。
