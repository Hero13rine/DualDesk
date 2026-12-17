# DualDesk 技术设计 · 2026-12-17

1.0 使用 Windows/Layout.cs 直接校验并应用 Windows 显示路径。旧脚本仅作历史参考。默认关闭自动化。Windows 请求随签名状态返回，Mac 校验状态后通过 OK1 或 NO1 加同一 UUID 签名回报。只有签名、请求号、时限均满足才更新面板。以下包含计划与验收标准，实测范围见 [进度](Progress.md)。

## 控制边界

Mac 菜单栏（SwiftUI / AppKit）持有用户目标。显示观察器用 NSScreen、CoreGraphics 和 IOKit；DDC 由独立适配器按需读取。Windows 登录代理只负责本机拓扑和查询。串流独立配对和启停。Deskflow 保持原配置。两台机器不共享命令行或凭据。

分别记录目标、Mac 活动屏、Windows 活动路径、HKC 实际画面（人工确认或经验证的输入源读数）、最后观测时间。失联或过期显示未知。显示器被枚举、配置校验成功、命令退出成功都不能证明画面切换。

## 1 · 设备与能力

按厂商 0x2163 和产品 0x2773 匹配，动态 displayID 只用于当次读。多个匹配拒绝操作。AppleCLCD2 的 Transport 为当前链路证据，字段缺失时显示未知。CoreGraphics 的逻辑尺寸和渲染缓冲区均不代表线缆实际时序。先保留 BetterDisplay 作为可选诊断，默认不轮询 DDC。

## 2 · 手动切换

Windows 使用登录用户会话，见 [SetDisplayConfig](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setdisplayconfig)。当前按 Deskflow 拓扑，Mac 在配置的本地地址监听 TCP 43680，仅接收指定 Windows 地址的连接。Windows 主动回连。每 2 秒查询状态，断开后重试连接，不重发更改。地址变化需更新本地配置，Mac 地址变化时重新导出配对文件。Deskflow 保留原端口。共享盘仅交付文件。

控制报文使用 P-256 签名，含时间、UUID 与白名单动作。Windows 使用用户核对指纹后固定的 Mac 公钥校验。未来超过 5 秒、历史超过 12 秒的请求拒绝，变更及预览 UUID 用本地独占建档去重。Windows 当前用户 CNG 生成签名密钥。Mac 对首个有效 Status 回包采用首次信任并固定公钥，之后按 UUID、签名和公钥核验。首连依赖可信局域网，控制元数据明文。Mac 私钥保存在用户 Library/Application Support/DualDesk 中，目录 0700、文件 0600。更换电脑先核对设备，按需重新配对。当前只供这对固定电脑使用。

- Mac 模式在明确识别 HKC 和链路后将输入选为 1，再请求 Dell，出错重查。Windows 模式先核对内屏再请求 Restore，必须收到 Dual 才将输入选为 3。读取输入失败时尝试回到 HDMI，若之前仅 Dell 则恢复原状。写入限于 HKC2773、DP → HDMI、上限 3、当前值 1 或 3 的本机组合。未使用标准 15/17。内屏提供回切按钮和全局快捷键。
- 切换到 Windows 后，Mac 使用独立子进程及应用生命周期的 CoreGraphics 配置，临时停用 HKC 输出。参考 [displayplacer](https://github.com/jakehilborn/displayplacer) 的私有 CGSConfigureDisplayEnabled 接口。无需永久写入。父进程关闭管道、崩溃、内屏变为非活动时尝试恢复；系统升级后接口可能变化。若暂停失败仍保留 DDC 操作并提示。主动停用时屏蔽自动切换事件。下一条是早期实验设想，当前未启用定时回切。
- 暂停实验前要求内屏开盖、活动且可操作，Dell 可见。保存布局，独立守护进程预置 15 秒回退，先验证重连动作和主程序崩溃恢复。未在内屏确认即恢复，启动时处理遗留事务。恢复失败用 OSD 选 HDMI、重插 Mac 线，Windows 本地运行已核实的 Dell 操作。禁用持续性更改和整机睡眠模拟断屏。
- Mac 用 SMAppService 登录项，Windows 用当前用户登录任务，两者显式开关。启动只同步，超时查状态，禁止盲目重试或反向补偿。

## 3 · 自动化

默认关闭。手动覆盖优先，直到用户恢复自动。记录唤醒、睡眠、会话与显示变化，主动停用带事务标记。稳定接入 4 秒后才可请求 Dell。活动且解锁时结合物理链路消失及屏幕移除持续 12 秒才考虑 Restore，先实测切源导致的热插拔与拔线是否可区分。无法区分仅提示。离开可显式触发，断网、锁屏、睡眠、主动停用不推断离开。唤醒或重连先重查，丢弃旧事件。每次只允许一个事务，冷却 35 秒，冲突暂停。以上时间为待调参数。用事件回放覆盖乱序、重复、抖动、双端重启。

## 4 · 自由画中画

0.3.0 直接用 Windows GDI 采集本机 Dell 屏幕缩到 540 × 960 JPEG，按需打开 Mac 43681 接收回连。签名控制报文传送临时 ECDH 公钥，SHA-256 派生 AES-GCM 密钥，偶数计数器发请求，奇数计数器回帧。原生 NSPanel 负责置顶、透明度、全屏和快捷键。默认关闭点击转发，无音频和键盘注入。没有引入远程登录。真实帧率和坐标精度待测。

0.4.0 的横屏方案使用 Windows [SetDisplayConfig](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setdisplayconfig) 临时重排扩展桌面，避免增加驱动。横屏流为 1280×720，帧使用相同认证加密通道。仅在窗口存在时扩展；屏幕关闭前可把应用移回 Dell。若需拔掉 HKC 仍保留横屏，或 Windows 同时需要三块屏幕，应另评估 [IDD](https://learn.microsoft.com/en-us/windows-hardware/drivers/display/indirect-display-driver-model-overview)。

后续可用 [Sunshine](https://github.com/SunshineStream/Sunshine) 与 [Moonlight Qt](https://github.com/moonlight-stream/moonlight-qt) 验证 GTX 1060 编码、Mac 解码、Dell 竖屏坐标、本地同时可用且不锁屏。先只看，由 Deskflow 操作。交互模式必须实测能限制 Deskflow 越界并在失焦时释放按键，否则保持只看。独立客户端窗口无法保证由 Mac 主程序设置透明度和层级。

需要完全控制时评估 moonlight-common-c 的许可、配对和维护成本，原生 VideoToolbox + Metal + NSPanel，窗口支持移动缩放、浮动、透明度、快捷键隐藏和全屏。[RustDesk](https://github.com/rustdesk/rustdesk) 可作共享桌面对照，需另验局域网策略和延迟。后续再测签名虚拟横屏，单独保存拓扑，退出还原，避免遗留不可见桌面。

## 5 · 显示控制

参考 [MonitorControl](https://github.com/MonitorControl/MonitorControl) 与 [BetterDisplay](https://github.com/waydabber/BetterDisplay)。公开 API 优先。Apple Silicon 用户态 DDC 后端隔离版本差异，实机与现有读数对照。亮度先读范围、微调、读回、还原。切源先人工切换建立双端原始值对应表，再做有回退的写入测试。断开须确认真的停止信号。无可靠实现则保留手动 OSD，不改系统安全策略。

## 6 · 日用版边界

Mac/DeskProfile.swift 读取本机网络配置，管理端口、硬件标识、传输类型和 DDC 值。Windows/Pair.cs 在运行时读取配对文件，公钥不进入发布包。DeskTopology 根据签名矩形核对真实左右顺序，不依赖 SwiftUI。DeskSwitch 负责切换，OutputLease 保管临时停屏，Player 管理窗口，Stream 传输帧。窗口关闭后等旧流退出，查到 Dell 再处理排队的模式命令。Windows 0.4.1 优先用 [ChangeDisplaySettingsExW](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-changedisplaysettingsexw) 仅移动次屏，保留 SetDisplayConfig 后备路径。

外部共存清单（本机读取版本，上游链接为许可证核对入口）

- [Deskflow 1.27.0.0](https://github.com/deskflow/deskflow/blob/master/LICENSE)，上游 LICENSE 为 GPL 第 2 版。由现有服务独占跨机输入。未来如统一启停，先核实目标版本 deskflow-core 的参数、配置和进程归属，避免第二个服务争用 24800。
- [LinearMouse 0.13.0](https://github.com/linearmouse/linearmouse)，上游 MIT。保留用户配置与系统授权，DualDesk 不接管加速度、滚轮或全局鼠标钩子。
- m1ddc 作为独立助手随包，固定提交和 MIT 声明见 README 与应用 Resources。以上两个外部应用无代码拷贝或打包。未来分发前按实际引入版本另核对许可、源码与声明要求。当前不变更外部进程的登录项。

## 7 · 0.5 低延迟画中画

签名 Status 中的 fast- 前缀表示支持 LivePip 和 LiveAux。保留旧协议兼容。先完成密钥协商和首个加密包校验，再改变 Windows 布局。每次连接重新生成密钥，视频和输入分别使用奇数和偶数计数器。视频最多允许三个尚未确认的帧。目标 60 Hz，GDI StretchBlt 缩图，失败退回全尺寸采集后缩图。仍采用 JPEG，不需要安装编码器。窗口帧率按交付给 AppKit 的帧数计算，测速文件记录解码吞吐、JPEG 有效载荷与相邻帧间隔的 95 分位，均不等于物理显示延迟。

输入固定 5 字节，经认证加密后 21 字节。0 开始，3 移动，4/5 左键，6/7 右键，8 Unicode，9 限定虚拟键，10 帧确认，11 滚动，12 UTF-16 代理对，13 释放。只合并相邻移动，不跨越按下、松开或其他事件。按键按下和释放在同一次 SendInput 中提交。Mac 端只在画面第一响应者获得焦点且用户点击接管后转发。窗口失焦、移出、关闭时释放。Windows 接收循环独立于采集，停止或超时会尝试松开本会话按下的鼠标键。系统指针为 Windows 共享资源，未与 Deskflow 建立互斥协议。不得声称已实现系统级隔离。

## 8 · 0.6 清晰度与带宽

优先 [Desktop Duplication](https://learn.microsoft.com/en-us/windows/win32/direct3ddxgi/desktop-dup-api) 按矩形匹配输出。首次采集失败、旋转与尺寸不符时回退 GDI 原尺寸读取。四个等高区域并行使用 libjpeg-turbo 4:4:4、质量 89 编码。DDH1 帧头带源宽高，每区长度为零表示复用已解码区域。静止时发单字节心跳，避免把重复画面计入窗口 FPS。流保留原先的认证加密和帧确认机制。Swift 解码前检查尺寸、包长与缓存存在性。Mac 放大只裁剪显示区域，远端指针按视口反算，不改变 Windows 分辨率。

依赖为 Vortice.Direct3D11 3.8.3 与 TurboJpeg.Wrapper.Native.win-x64 3.2.1.4，许可证和声明位于 ThirdParty/Windows。默认测试覆盖分区帧、复用、心跳和损坏帧。test-canvas.sh 另验窗口缩放、输入与放大定位。Tests/Stroke.c 使用本地 libturbojpeg 对合成单像素线条测试亮度对比度，不测 Windows GPU 或真实桌面。

## 9 · 0.6.1 Windows 控制面板

上方操作只允许 Dell 和 Restore。Windows 在一次签名状态响应中携带选择，等待超过 9 秒即丢弃，失联清空。Mac 忽略初次信任时的请求，后续须校验身份与本次 UUID、会话处于解锁前台、没有画中画和较新的本机手动操作。通过后复用 Mac 手动切换流程。控制面板显示 Windows 实际屏幕状态，无法单独证明 HKC 物理输入。下方本机恢复直接走原有固定动作并跳过远程协调，不开放新的监听端口。
