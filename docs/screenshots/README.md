# MistyBerry 界面截图

当前截图来自雾莓重新构建后的实际界面，而非对旧截图进行文字替换。

- 登录界面来自本机隔离运行的新版内核与 Shell，未使用真实账号。
- 桌面、软件中心、资源监控、系统状态及 AI 配置由 Playwright 使用构建产物和模拟账号、模拟数据生成；展示的资源值、健康状态与软件列表并非真实主机记录。
- Browser 0.2.15 和 Mind 0.1.14 来自当前候选包的界面验收，使用模拟会话、设备及网页。
- 过去版本的截图保留在 Git 历史中。

准备当前 Shell 与应用候选包后，可在 `web/` 中设置 `MISTYBERRY_BRAND_SCREENSHOTS=1`、`MISTYBERRY_LIVE_URL`（公开登录页）和 `MISTYBERRY_STAGE_PARENT`（候选包父目录），运行：

```bash
pnpm test:browser tests/brand-screenshots.spec.ts tests/ai-settings-runtime.spec.ts --workers=1
```

Browser 与 Mind 的复测见[界面验收](../../apps/mistyberry-browser/design-qa.md)。
