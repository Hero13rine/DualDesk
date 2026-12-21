# Third-party notices · 第三方声明

Copyright 2026 Hero13rine. DualDesk's own work is licensed under Apache-2.0.
The components below retain their original licenses. Keep the applicable notices with copies you distribute.

DualDesk 自有部分采用 Apache-2.0。以下组件沿用各自的许可。不同客户端包含的组件不同，再分发时请保留对应的许可和声明。

## macOS · Display switching / 显示器切换

The 1.0 and Devices Mac apps use [m1ddc](https://github.com/waydabber/m1ddc/tree/13d3c78010cf0d6e04cbfd5875cf55c2eaa2d5c7) (MIT) to select the monitor input.
The source and license are in `ThirdParty/m1ddc/`. The app includes `Contents/Resources/m1ddc-LICENSE`.

## Windows · Screen capture / 屏幕采集

The following licenses are in `ThirdParty/Windows/` in the source tree and `Notices/ScreenCapture/` in Windows packages that include these libraries.

| Component / 组件 | License / 许可 | Files / 文件 |
| --- | --- | --- |
| [SharpGenTools](https://github.com/SharpGenTools/SharpGenTools/tree/6990bcafe124a4c22515ad19cee5a081da8db67b) · `SharpGen.Runtime/2.4.2-beta`, `SharpGen.Runtime.COM/2.4.2-beta` | MIT | `SharpGenTools-LICENSE` |
| [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows/tree/9e609cb9439c9872aa1b339f177e40ec96f77239) · `Vortice.Direct3D11/3.8.3`, `Vortice.DirectX/3.8.3`, `Vortice.DXGI/3.8.3` | MIT | `Vortice.Windows-LICENSE` |
| [Vortice.Mathematics](https://github.com/amerkoleci/Vortice.Mathematics/tree/fa05ec6dcba48f3f7331791da6dc7f3d866b2ad6) · `Vortice.Mathematics/2.1.0` | MIT | `Vortice.Mathematics-LICENSE` |
| [NuGet wrapper](https://www.nuget.org/packages/TurboJpeg.Wrapper.Native.win-x64/3.2.1.4) · `TurboJpeg.Wrapper.Native.win-x64/3.2.1.4` | MIT | `TurboJpeg-LICENSE`, `TurboJpeg-NOTICES.md` |
| [libjpeg-turbo 3.2.1](https://github.com/libjpeg-turbo/libjpeg-turbo/tree/3.2.1) · `turbojpeg.dll` | BSD-3-Clause, IJG | `libjpeg-turbo-LICENSE.md`, `README.ijg` |

This software is based in part on the work of the Independent JPEG Group.

## .NET · Self-contained apps / 自包含应用

The 1.0 Windows client and both 2.x clients bundle [Microsoft .NET](https://github.com/dotnet/runtime) (MIT plus third-party notices).
Each archive's `Notices/` directory identifies the actual runtime packs and versions from the build manifest.

- macOS arm64 · `Microsoft.NETCore.App.Runtime.osx-arm64`
- Windows x64 · `Microsoft.NETCore.App.Runtime.win-x64`, `Microsoft.WindowsDesktop.App.Runtime.win-x64`

1.0 Windows 端和 2.x 两端随包提供 .NET 运行时。具体版本及许可见各自压缩包的 `Notices/` 目录。历史包的补充声明见对应版本的 GitHub 发布页。
