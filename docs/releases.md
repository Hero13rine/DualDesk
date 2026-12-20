# Versioning · 版本与发布

[Release history / 更新记录](../CHANGELOG.md) · [English](../README.md) · [简体中文](../README.zh-CN.md)

**Choose by workflow.** Use the 2.0 preview for keyboard, mouse and clipboard sharing. Keep stable 1.0 for monitor switching and picture-in-picture. The two apps use separate identity stores and cannot pair with one another.

**按使用场景选版本。** 双向键鼠和剪贴板使用 2.0 预览版，显示器交接和画中画仍用 1.0 正式版。两者分别配对，不能互相连接。新客户端改变了配对、配置和操作方式，因此使用新的主版本号。

| Identifier / 标识 | Meaning / 含义 |
| --- | --- |
| `v2.0.0-preview.1` | Product tag for the first 2.0 preview. 首个 2.0 预览版。后续预览递增末位，正式发布时去掉预览后缀。 |
| `v1.0.0` | Stable release for the [original display setup](guides/1.0.md). 新版预览期间继续保留 Latest。 |
| `3.3.6` | Planning milestone. 研发阶段号，仅用于需求、设计和历史验证。 |
| `V10` | Input protocol revision. 键鼠协议按实际兼容性协商，独立于产品版本。 |

The historical tag [devices-v3.3.6-preview](https://github.com/Hero13rine/DualDesk/tree/devices-v3.3.6-preview) predates the PR #2 fixes. Keep it for reproducibility. 历史标签保留原指向，不能用它替代审计修复后的预览包。

## 维护者发布流程

1. 从最新 `main` 新建短期分支。每个 PR 只处理一个主题，已合并的分支不再叠加新版本。通过 PR 将改动合入 `main`。
2. 在发布 PR 中更新 [Devices/Directory.Build.props](../Devices/Directory.Build.props) 的产品版本和递增构建号，同时更新两份首页的下载链接与[更新记录](../CHANGELOG.md)。不兼容的产品变更升主版本，兼容功能升次版本，兼容修复升补丁版本。旧的 `package.sh` 只用于 1.0。
3. 在干净的 Apple Silicon Mac 检出目录验证候选提交。合并后在实际合并提交重新运行下列命令，参数换成本次标签。需要 Swift 命令行工具、.NET 10 SDK 和 Python 3。脚本只在本地构建，不部署、不推送。
4. 核对 `build/dist/<版本>/` 内两个压缩包、签名说明和 `SHA256SUMS.txt`。两端应包含 [LICENSE](../LICENSE) 和[第三方声明](../THIRD_PARTY_NOTICES.md)。新增或升级依赖时，按实际分发内容核对来源与许可，同步更新声明和[打包检查](../scripts/package-notices.py)。解压后对照 `BUILD.txt` 的提交号与版本，确认两端一致。分别记录合成测试与双机实测的范围。
5. 发布获准后，为通过验证的合并提交创建带注释的 `v<版本>` 标签，只推送本次标签。预览版在 GitHub 标记为 Pre-release，保留上一正式版的 Latest。上传校验文件和两端压缩包后，从发布页重新下载核对。已发布的标签与文件不覆盖，修复另发新版。

```sh
./package-devices.sh v2.0.0-preview.1
```

产品版本由 .NET 项目和 macOS 构建脚本共用。Mac 的 `CFBundleShortVersionString` 只存数字，完整预览号见菜单和 `DualDeskVersion`。Windows 的产品版本附带提交号。反馈时请提供菜单版本、系统和复现步骤，不要上传配对文件、剪贴板内容或私钥。
