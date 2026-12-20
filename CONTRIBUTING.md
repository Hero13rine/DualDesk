# Contributing to DualDesk · 参与贡献

[简体中文](#中文指南) · [Security / 安全报告](SECURITY.md)

We welcome reports, testing on two computers, translations, documentation fixes and code. Write in English or Chinese.

## Where to start

- **Something broke?** [Search existing issues](https://github.com/Hero13rine/DualDesk/issues) or [report a bug](https://github.com/Hero13rine/DualDesk/issues/new?template=bug_report.yml). Include the OS, full version and build on each computer, the direction of sharing and the shortest steps that reproduce the problem.
- **Have an idea?** [Describe your workflow](https://github.com/Hero13rine/DualDesk/issues/new?template=feature_request.yml), what you do today and what you wish were easier. Discuss major features, protocol changes and rewrites before starting. Small fixes can go straight to a pull request.
- **Suspect unauthorized access or data exposure?** [Report it privately](SECURITY.md). Use synthetic data in examples. Keep keys, pairing records, personal files, clipboard contents, screen captures and raw logs out of public posts and commits.

## Build and test

Fork the repository and create a short-lived branch from the latest `main`. For the 2.x clients, use an Apple Silicon Mac with Swift command line tools, the .NET 10 SDK and Python 3. Run from the repository root.

```sh
DUALDESK_LOCAL_ONLY=1 ./build-devices.sh
./test-devices.sh "$PWD/build/DualDeskDevices.app/Contents/Helpers/DeskLink"
```

This builds both clients locally and runs loopback and synthetic tests. For protocol changes, also run `./test-preview-compat.sh` with the `v2.0.0-preview.1` tag available. For the separate 1.0 utility, see the [display guide](docs/guides/1.0.md). Hardware tests can switch the physical display input.

## Open a pull request

1. Keep one change per PR. Explain the problem, why you chose this fix and link any related issue.
2. Add regression tests for behavior changes. For permissions, input or connection changes, check both clients, older peers, denial, disconnection and local recovery. Each computer must be able to stop sharing locally.
3. List commands, results and gaps. Separate simulated tests from real Mac–Windows tests. For documentation, check links and rendering. Keep both READMEs in sync.
4. Follow the [versioning rules](docs/releases.md#版本管理规范). Routine changes need no version bump. For a release, run `./test-versions.sh` and follow the [delivery checklist](docs/releases.md#每次交付必须核对).
5. Submit only work you have the right to contribute under [Apache-2.0](LICENSE). Record the source, version and license of added dependencies or assets in [third-party notices](THIRD_PARTY_NOTICES.md) and check the archives.

## 中文指南

欢迎反馈问题、参与双机测试、翻译、改进文档或提交代码。中英文均可。

- **遇到问题**　先[搜索已有讨论](https://github.com/Hero13rine/DualDesk/issues)，再[提交故障报告](https://github.com/Hero13rine/DualDesk/issues/new?template=bug_report.yml)。写清两端实际运行的系统、完整版本号和构建号、共享方向及最短复现步骤。
- **提出建议**　[描述使用场景](https://github.com/Hero13rine/DualDesk/issues/new?template=feature_request.yml)、现有做法和期望效果。新增大功能、调整协议或重写架构前先讨论。小修复可以直接提 PR。
- **疑似越权或数据泄露**　请[私下报告](SECURITY.md)。示例使用合成数据。公开讨论和提交中请勿包含密钥、配对记录、个人文件、真实剪贴板内容、屏幕截图或原始日志。

### 构建与验证

Fork 仓库，从最新 `main` 创建短期分支。开发 2.x 需要 Apple Silicon Mac、Swift 命令行工具、.NET 10 SDK 和 Python 3。在仓库根目录执行[上面的两条命令](#build-and-test)，本地构建两端并运行回环和合成测试。

协议变更还需保留 `v2.0.0-preview.1` 标签，运行 `./test-preview-compat.sh`。独立的 1.0 工具见[显示器交接指南](docs/guides/1.0.md)。硬件测试会改变实际显示输出。

### 提交 PR

1. 一次解决一个问题，写清原因、改法和关联 Issue。
2. 行为变化补回归测试。涉及权限、输入或连接时，检查两端实现、旧端兼容、拒绝、断线和本机恢复。两台电脑都应能随时停止共享。
3. 写清测试命令、结果和未测项，区分模拟、回环与双机实测。文档改动检查链接和排版，首页中英文同步。
4. 遵循[版本管理规范](docs/releases.md#版本管理规范)。日常改动无需升版。交付新包时运行 `./test-versions.sh` 并按[交付清单](docs/releases.md#每次交付必须核对)核验。
5. 确认有权按 [Apache-2.0](LICENSE) 提交自己的贡献。引入第三方依赖或素材时，将来源、版本和许可写入[第三方声明](THIRD_PARTY_NOTICES.md)，并检查成品包。
