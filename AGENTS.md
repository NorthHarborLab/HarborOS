# 仓库代理入口

在本仓库执行查询、修改、验证或部署前，请按以下顺序查阅工程文档。文档中的强制规范与用户最新明确指令同时适用，不得弱化或绕过。

1. [AGENT.md](AGENT.md) — **必读**：MistyBerry 工程强制标准、架构红线、安全边界与门禁摘要。
2. [docs/README.md](docs/README.md) — 文档总索引（按任务查阅适用的专题规范与验收范围）。
3. [docs/engineering.md](docs/engineering.md) — 详细工程手册（目录分层、C# Native AOT 与 Roslyn 门禁、`.mbpkg`/SDK 锁文件同步流程、安全开发守则、前端纯 HTTP 兼容与生产部署步骤）。
4. [docs/ui-design-system.md](docs/ui-design-system.md) — **前端 UI 视觉与交互设计规范**（Windows 11 Fluent Design 双模 Token、字体排版、按钮/表单/表格、核心界面布局、图标与内置零依赖合成层动效）。
5. [README.md](README.md) — 项目概览与快速启动说明。

## 协作提醒

- 若仓库存在 `.codegraph/` 索引，源码结构探索优先使用 CodeGraph。
- 修改任何手写 C# 声明时遵守 [C# 审阅规范](docs/csharp.md)，包括私有成员与测试。不得删除或简化三行中文 XML 注释来规避门禁。
- 按 [AGENT.md](AGENT.md) 与[测试矩阵](docs/testing.md)执行对应检查，说明已验证、失败和未执行项。只改文档时核对链接、命令及示例，不启动部署。
- Git commit 消息统一使用中文，严禁暂存或提交被 `.gitignore` / `.git/info/exclude` 排除的本地私有文件或生产私钥。
