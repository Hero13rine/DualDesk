# Security policy · 安全政策

**[Report a vulnerability privately / 私密报告漏洞](https://github.com/Hero13rine/DualDesk/security/advisories/new)**

Use GitHub's private form for suspected unauthorized pairing, input after sharing stops, unexpected disclosure of clipboard or screen data, or file access beyond the approved location. If unsure, report privately first. Keep details out of public issues and pull requests.

如发现未经确认的配对、停止共享后仍能控制键鼠、剪贴板或画面意外泄露、文件访问超出授权范围等情况，请使用上方私密入口。暂时无法判断时也请先私下报告，避免在公开 Issue 或 PR 中披露细节。

## What to include · 报告内容

- **Environment / 环境** — OS, full DualDesk version and build on each computer. 两端的操作系统、完整版本号和构建号。
- **Conditions / 触发条件** — Which side initiated the action, pairing state and permissions granted. 操作方向、配对状态和双方已授予的权限。
- **Impact / 影响** — What you expected, what happened and who could be affected. 预期行为、实际结果和可能受影响的用户或数据。
- **Reproduction / 复现** — Minimal steps on devices you control, using synthetic data. 仅使用有权测试的设备和合成数据，提供最少复现步骤。

Even in a private report, omit private keys, pairing files and codes, real clipboard contents, screenshots, audio, user files and unredacted logs. If the form is unavailable, open an [issue](https://github.com/Hero13rine/DualDesk/issues/new/choose) asking only for a private contact, without vulnerability details.

即使是私密报告，也请勿附上私钥、配对文件或核对码、真实剪贴板内容、截图、音频、用户文件或未经脱敏的日志。若入口不可用，可在 [Issues](https://github.com/Hero13rine/DualDesk/issues/new/choose) 中仅请求私下联系方式，不要描述漏洞。

## Versions and response · 版本与处理流程

We accept reports for the 2.x clients, including prereleases, and the separate 1.0 display utility. If you found a problem on an older build, include its version. We prioritize issues affecting current builds. Fixes for older releases are assessed individually.

我们接受 2.x 客户端（含预发布版）和独立的 1.0 显示器工具的安全报告。在旧版上发现问题也请注明版本。优先处理影响当前版本的问题，是否为旧版单独修复按影响评估。

The maintainer will acknowledge the report, assess impact and discuss remediation and disclosure privately. Please coordinate publication until a fix or mitigation is available. Credit is optional and requires your consent. There is no guaranteed response time or bounty.

维护者会确认收到报告，评估影响，私下沟通修复进度与披露时间。请等修复或缓解措施可用后再协调公开。仅在征得报告者同意后署名致谢。项目暂不承诺固定响应时限或漏洞奖金。
