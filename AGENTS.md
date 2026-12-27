# 仓库代理入口

在本仓库执行查询、修改、验证或部署前，请按以下顺序查阅工程文档。文档中的强制规范与用户最新明确指令同时适用，不得弱化或绕过。

1. [AGENT.md](AGENT.md) — **必读**：HarborOS 工程强制标准、架构红线、安全边界与门禁摘要。
2. [docs/engineering.md](docs/engineering.md) — 详细工程手册（目录分层、C# Native AOT 与 Roslyn 门禁、`.hpkg`/SDK 锁文件同步流程、安全开发守则、前端纯 HTTP 兼容与生产部署步骤）。
3. [docs/ui-design-system.md](docs/ui-design-system.md) — Windows 11 Fluent Design 双模视觉、组件与动效规范。
4. [README.md](README.md) — 项目概览与快速启动说明。

## 协作提醒

- 若仓库存在 `.codegraph/` 索引，源码结构探索优先使用 CodeGraph。
- 修改 C# 或前端代码后，按 [AGENT.md](AGENT.md) 与 [docs/engineering.md](docs/engineering.md) 执行对应静态门禁与测试验证。
- Git commit 消息统一使用中文，严禁暂存或提交被 `.gitignore` / `.git/info/exclude` 排除的本地私有文件或生产私钥。
