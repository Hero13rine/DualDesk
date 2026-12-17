# DualDesk 0.6.1 · Windows 控制面板预发布

- 双击启动 Windows 控制面板，关闭窗口后常驻托盘。单击托盘图标重新打开。
- 在线时可从 Windows 请求 Mac 主工作或 Windows 双屏，Mac 协调 HKC 信号与桌面布局。离线时可以单独恢复 Windows 输出。
- 画中画期间暂停面板切换。Windows 端的画中画键鼠许可会保留到下次启动。
- 配对信息移出安装包。首次使用请从 Mac 菜单右上角「…」导出 DualDesk.pair，放到 Windows EXE 旁，确认两端指纹一致后配对。旧版用户可保留原程序用于回退。

## 安装条件

Apple Silicon Mac 与 Windows x64。当前支持 Dell P2317H 和 HKC T2752Q 的特定双线组合。依赖已配置的本机 HKCDisplaySwitch/Switch.ps1 脚本，未随包提供。Mac 包为临时签名、未公证，Windows 程序未签名。请在可信局域网使用。

## 验证范围

Mac 菜单、旧代理重连和双端协议回环已验证。Windows 新版完成交叉编译，控制面板和 Windows 发起的双机切换待实机确认。上一版 2560×1440 双机全帧吞吐为 44 FPS，静态画面可复用纹理，实际帧率取决于内容与设备。
