# MistyBerry 工程化强制标准

本文件是 `MistyBerry` 工程规范的唯一权威入口，适用于微内核、宿主机守护进程、SDK、桌面前端、可安装软件包（`.mbpkg`）、测试与部署。完整索引见 [docs/README.md](docs/README.md)，详细操作步骤与避坑指南见 [docs/engineering.md](docs/engineering.md)，前端视觉规范见 [docs/ui-design-system.md](docs/ui-design-system.md)，代理入口见 [AGENTS.md](AGENTS.md)，项目概览见 [README.md](README.md)。

## 如何执行本规范

- **必须、须、禁止、严禁、不得**表示硬性要求。**应当、应、建议**表示默认做法，偏离时在审阅记录中写明理由与验证结果。**可以**表示可选。用词参考 [RFC 8174](https://www.rfc-editor.org/rfc/rfc8174.html)，中文含义以本段为准。
- 本文规定边界，专题文档规定操作与验收。README、示例、历史实现和脚本输出不能改变强制规则。现状与要求不一致时记录缺口，禁止把未覆盖项写成通过。涉及架构或对外契约的调整应先写[架构决策记录](docs/adr/README.md)，同步更新规范、迁移方案和验证依据。
- 审阅从[按变更选择检查](docs/testing.md)开始。**核心架构铁律与 C# 全量注释、显式花括号、写门控及静态门禁均不得以开发方便、改动量小、成员私有或仅供测试为由豁免。** 纯文档修改检查引用、示例、命令与变更范围。

## 一、核心架构铁律

1. **100% Native AOT 零反射与纯微内核边界**
   - `kernel/` 下可执行工程强制启用 `<PublishAot>true</PublishAot>`，类库工程启用 `<IsAotCompatible>true</IsAotCompatible>`，全仓（`net11.0` / `linux-x64`）开启 `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`（零 `IL2xxx` / `IL3xxx` 裁剪与 AOT 静态分析警告）。零反射是 MistyBerry 的项目约束。不得用关闭分析器、批量抑制警告或仅运行普通构建替代 Native AOT 发布验证。
   - Web 路由统一采用 `WebApplication.CreateSlimBuilder` + **Minimal APIs**；JSON 序列化统一使用 `System.Text.Json` 编译期源生成（`[JsonSerializable]` 派生 `JsonSerializerContext`）。
   - **严禁**在 `kernel/` 与 `sdk/` 引入 `Microsoft.EntityFrameworkCore*`、`ControllerBase` MVC 反射路由、`Quartz.NET` 或未标注 AOT 安全的动态反射序列化/程序集加载（如 `Assembly.Load*`、`Activator.CreateInstance`）。
   - **微内核与应用业务彻底解耦**：`kernel/MistyBerry.HostBridge` 与 `kernel/MistyBerry.HostAgent` 仅承载通用宿主机受控原语（进程执行、PTY、磁盘、防火墙、网络快照、APT 等），严禁耦合任何第三方或系统应用业务代码。应用间协作统一通过 `manifest.json` 的 `services` 声明与内核跨应用服务总线经能力授权透明代理。

2. **静态零反射 MCP、持久事件总线与统一 SSE 实时推送**
   - 内核提供基于任务级 `McpCapabilityTicket` 的静态零反射 JSON-RPC MCP 网关（`/sdk/v1/mcp/rpc`），**严禁**引入反射式工具发现（如 `WithToolsFromAssembly()`）。
   - `KernelEventBus` 将低频持久化事件写入 SQLite `os_event_log`；`os.*` 为内核保留只读主题，禁止外部伪造发布。高频瞬态遥测（宿主机监控）与瞬态失效通知（如 `ai.usage`、`app.<appId>.changed`）必须走纯内存广播中心（`DesktopRealtimeHub`），**严禁**写入 `os_event_log` 造成写放大。所有事件查询与 SSE 实时推送必须按账号权限过滤，并在推送前复核会话吊销、管理员降权与应用授权撤销。
   - **应用与小组件实时数据强制走统一 SSE**：桌面 Shell 维护唯一 1 条多路复用 SSE 连接（`/api/system/events/stream` / `/api/desktop/events/stream`，通过 `POST /api/desktop/events/subscription` 原位更新监控订阅），经 `postMessage` 向窗口与 `:82` 小组件分发 `monitor`、`notification`、`data.changed` 与 `invalidate` 事件。**除用户主动点击刷新、首屏初始化及切回可见态同步外，严禁小组件或应用使用 `setInterval` / 固定周期 `setTimeout` 后台轮询业务数据，也严禁单个小组件各自建立常驻 SSE 连接**（详见[前端规范](docs/frontend.md#实时数据刷新与统一-sse-推送约束)）。

3. **Vue 3 原生桌面、系统 `.mbpkg` 生态与三源隔离**
   - `web/` 桌面外壳（`web/apps/shell`）、共享组件库（`web/packages/ui`）以及 `apps/system/` 下的 23 项带界面的系统 `.mbpkg` 软件包（16 项纯前端包含 `mistyberry-store`，7 项全栈 Native AOT 后端包包含 `ai-settings`、`local-files`、`object-storage`、`host-terminal`、`host-network`、`host-gateway`、`host-backup`）统一采用 **Vue 3 + TypeScript**，标准状态管理和路由技术栈为 **Pinia + Vue Router**。Shell 必须同时使用两者。独立应用存在跨视图共享状态或多视图路由时分别使用对应库，单视图工具和无状态共享组件无需注册未使用的插件。详见[前端规范](docs/frontend.md)。
   - 微内核通过 `SystemPackageWhitelist` 与 `SystemPackageSeeder` 管理受保护的 24 项系统包，含无窗口常驻服务 [MistyBerry AI Runtime](apps/system/ai-runtime/README.md)（禁止卸载、支持 `.mbpkg` 签名升级与出厂预置包回退），桌面目录与软件中心直接从 `installed_apps` 动态读取 `widgets`、`fileHandlers`、`intents`、`commands`、`services`、`locales`。
   - **三源物理隔离与动态 Host/IP 派生**：`:81`（Shell 与受控 API）、`:82`（`.mbpkg` 只读静态沙箱，剥离 Cookie/Authorization 且隔离后端二进制）、`:83`（60 秒单次票据本地开发预览代理）。`GET /desktop-config.json` 必须按校验后的请求 `Host` 或显式配置 `MistyBerry:PublicPackageOrigin`、`MistyBerry:PublicDevPreviewOrigin` 动态派生 `:82`/`:83` 地址，**严禁硬编码下发 `127.0.0.1`**。

4. **极简 OS 权限模型与零隐式调用方身份（Zero Ambient Authority）**
   - 废除应用内行级、列级、字段脱敏与按钮级权限目录（`module.jsonc`），系统仅执行三项 OS 级访问控制：
     1. **`user_app_grants`（用户 ↔ 软件访问开关）**：管理员默认可用全部软件；普通用户仅能访问已授权的系统工具与 `.mbpkg` 软件。
     2. **`app_capability_grants`（软件 ↔ 系统 SDK 能力开关）**：`.mbpkg` 在 `manifest.json` 声明所需能力（如 `secrets.read`、`ai.invoke`、`workspace.rw`、`host.docker`、`notifications.send`），经批准后方可经 `/run/mistyberry/kernel-sdk.sock` 调用。
     3. **Sudo 短时提权**：宿主机高危写操作强制核验 `allow_sudo = 1` 与短时提权会话。
   - **严禁隐式调用方身份**：SDK UDS 端点必须区分应用身份、在途用户与委托任务。不得在缺少显式认证上下文时推断唯一在途账号或回退至“最后一个用户”（禁止 `CallerOrLast` 式隐式回退），也不得轻信未校验的 `X-MistyBerry-Account-Id` 请求头；后台任务必须使用经内核显式注册并剥离 Sudo 状态的委托任务身份。

5. **宿主机特权桥接、隔离与安全防线**
   - `HostAgent` 强制同时执行 `SO_PEERCRED` UID 校验与共享鉴权令牌校验（`--auth-token-file /run/mistyberry/host-agent.token`，`0600 root:root`）。该令牌仅通过 `systemd` `LoadCredential=host-agent-token:/run/mistyberry/host-agent.token` 注入 `mistyberry-kernel.service`，`AppProcessSupervisor` 启动任何 `.mbpkg` 子进程时必须剥离该凭据环境变量。
   - **进程隔离与资源配额**：后端与受控任务支持 `cgroup v2`（`systemd-run --scope`）、Bubblewrap（`bwrap`）无网洁净室、`TidalExecutionGate` 调度门控与 `host.process.control`（`SIGSTOP`/`SIGCONT`/`SIGKILL`）。
   - **防 CSRF 与代理头部清洗**：因 RFC 6265 Cookie 跨端口共享，`:81` 状态变更请求与 `:83` 预览 WebSocket 升级必须执行严格 `Origin` 校验；`:83` 代理必须剥离 `Authorization` 与上游 `Set-Cookie`。
   - **密钥、硬件封存与防篡改审计**：外部凭据调用优先走 `Sentinel` 不透明密钥代理（`/sdk/v1/secrets/proxy`，响应自动脱敏并阻断云元数据/链路本地地址）；TPM 2.0 `MasterKeyProvider` 封存遵循 fail-closed 原则；`RollingAuditStore` 采用 SHA-256 哈希链防篡改；高危自治操作遵循 `GovernanceService` 时间锁与持久化同意票据。

6. **同仓物理隔离、`.mbpkg` 生命周期与数据/隐私自治**
   - `apps/*` 不得加入根 `MistyBerry.slnx` 或 `web/pnpm-workspace.yaml`，严禁通过 `<ProjectReference>` 或相对路径引用 `kernel/*`、`sdk/*` 或 `web/apps/shell` 源码，仅消费导出的 `.artifacts/sdk/` 版本化制品。
   - `.mbpkg` 后端支持 `backend.headless: true`（无界面后台服务）与 `backend.lifecycle: "daemon"`（常驻模式）。**凡运行内部周期调度器的软件包（如 `host-backup`）必须声明 `backend.lifecycle: "daemon"` 或交由内核定时回调，禁止依赖 `idleTimeoutSeconds` 自动休眠**。
   - **APT 依赖强约束**：依赖宿主机命令或系统组件的 `.mbpkg` 必须在 `manifest.json` 的 `aptDependencies` 声明包名及可选 `minVersion`（`dpkg --compare-versions ge` 语义）；安装时严格执行 **先验签 → 验 APT 版本 → 自动补装并复验 → 解包激活**。
   - **文件隐私与 AI 边界**：`local-files` 必须对目录树中的 `.mistyberryignore` / `.nomedia`（包括空文件）无条件短路，并在列表、搜索、读取、传输、监听全链路统一强制执行 `local_file_privacy_exclusions`。AI SDK 强制执行 `max_tokens` 裁剪与日预算配额（`ai_budget_policies`）；未配置 Embedding 提供商时返回真实错误，禁止返回伪造假向量。
   - **数据库自治**：T0 内核仅使用 5 类本地嵌入式 SQLite（WAL）数据库（`os_core.db`、`os_secrets.db`、`os_ops.db`、`os_ai.db`、`os_audit_YYYY_MM.db`，审计库按月分片）。业务重型数据库由用户通过 APT/Docker 自行部署并引用密钥库连接。

7. **双模访问、纯 HTTP 兼容与全栈国际化（i18n）**
   - 默认以无头 `systemd` 服务运行，同时兼容 `http://<IP>:81` 直连与 `deploy/kiosk-optional/` 开机直进桌面。HTTP 仅用于本机或受控开发网络。生产和公网访问必须使用 HTTPS/WSS，保留三源隔离，详见[安全开发规范](docs/security.md)。
   - **非安全上下文（`!window.isSecureContext`）强制兼容**：前端严禁裸调 `crypto.randomUUID()`、`crypto.subtle`、`navigator.clipboard.writeText` 与未降级 OPFS，Shell 经 `@desktop/core`、`@desktop/sdk`、`@desktop/ui` 等内部包使用兼容封装，独立应用仅消费 `@mistyberry/desktop-sdk` 公开制品；纯 HTTP 会话 Cookie 不附加 `Secure`，WebAuthn 不可用时平滑回退密码 + TOTP。
   - **UI 与隐私采样**：遵循 [docs/ui-design-system.md](docs/ui-design-system.md)（Fluent 双模 Token 与内置零依赖合成层动效引擎 `@desktop/ui/motionEngine` / `useMotion`，尊重 `prefers-reduced-motion`）；`PresenceSampler` 严禁采集任何键盘具体按键内容。
   - **全栈 i18n**：内置 `zh-CN`（默认）与 `en-US` 双语字典；**严禁在 Vue 3 组件模板**、交互提示或系统工具目录中硬编码未接入 `t(...)` 的用户可见文案。日期、时间与数值结合当前 `locale` 与 `timeZoneId` 使用 `Intl` 格式化；后端统一返回稳定错误码 `code` 与按 `Accept-Language` / `preferred_locale` 本地化的 `message`。

## 二、C# 编码规范、锁文件与强制门禁

- **扩展拆分约定**：`KernelJsonContext` 与 `CoreApi` 均为 `partial`；新增功能优先创建独立 `Contracts/<Feature>Contracts.cs`、`SystemTools/<Feature>Endpoints.cs` 与 `Migrations/<Db>/` 脚本，避免堆叠大文件与合并冲突。
- **锁文件与引用边界**：`Directory.Build.props` 强制 `RestorePackagesWithLockFile=true`、`TreatWarningsAsErrors=true`、`GenerateDocumentationFile=true`；`Directory.Build.targets` 在编译期拦截跨层违规引用。依赖变更必须同步更新 `packages.lock.json`（隔离应用同步流程见 [docs/engineering.md](docs/engineering.md)）。
- **显式花括号与命名空间**：所有 `if`、`else`、`for`、`foreach`、`while`、`do`、`using`、`lock`、`fixed` 执行体必须使用显式花括号 `{}`；统一使用文件级命名空间并遵守 `MistyBerry.slnx.DotSettings`。
- **全量三行中文 XML 文档注释（含私有成员与测试类）**：所有手写 C# 声明（含 `private`、`internal`、字段、`const`、嵌套类型、测试方法）均须提供三行 `<summary>` 中文注释，起始标签、中文正文、结束标签各占一行，位于全部特性（如 `[Fact]`、`[JsonSerializable]`）之前。每个顶层标签独占一行，逐个参数提供 `<param>`、逐个泛型参数提供 `<typeparam>`、非 `void` 返回值提供 `<returns>`。使用英文半角标点，正文末尾不加句号。逻辑变更必须同步更新注释，审阅时核验意图、约束及副作用，详见 [C# 规范与示例](docs/csharp.md)。
- **Roslyn AST 与数据库写门控**：所有 C# 修改必须通过以下检查（禁止在 `kernel/MistyBerry.Sqlite` 之外直接 `new SqliteConnection` / `new SqliteCommand`）：
  ```bash
  bash scripts/verify/csharp-xml-comments.sh --roots kernel sdk tests apps
  bash scripts/verify/csharp-style.sh --roots kernel sdk tests apps
  bash scripts/verify/aot-boundary.sh
  ```
  第三条命令默认只扫描 `kernel` 和 `sdk`。其他目录同样受写门控约束，必须按[验收矩阵](docs/testing.md)补查。应用私有库的访问边界见[数据规范](docs/database.md)。
- **全量验收与离线候选包验证**：
  - 里程碑提交前执行 `bash scripts/verify/verify-mistyberry.sh`，另核验实际系统包、独立测试和签名产物，详见[测试与验收](docs/testing.md)。
  - 候选 `.mbpkg` 无网洁净室检查：`bash scripts/verify/forge-sandbox-verify.sh <candidate-dir-or-mbpkg>`（发布者签名私钥严禁挂载进构建或验证沙箱）。

## 三、Git 与本地文件卫生

- Git commit 消息统一使用**中文**，保持提交范围精准。
- 严禁暂存或提交被 `.gitignore` / `.git/info/exclude` 排除的本地私有文档、临时产物或生产私钥（如 `*.pem`、`*.key`）。
- 生产环境 `/opt/mistyberry/ladder/` 与旧实例的 Ladder 目录均为独立运行目录，部署与清理脚本**严禁删除或覆盖**该目录。

## 四、协作与交付

- 按[贡献指南](CONTRIBUTING.md)提交验证证据。敏感问题使用[私下报告渠道](SECURITY.md)，不得在公开工单、补丁、日志或截图披露凭据。
- 正式发布的 SDK 与软件包同一版本内容不可变。变更必须记录兼容范围，按 [SDK 契约](docs/sdk.md)与[软件包流程](docs/packaging.md)重新发版并同步锁文件。
- 生产变更前必须准备经过校验的备份、回退版本与恢复方案。遵循[部署手册](docs/deployment.md)，不得用开发启动脚本代替生产部署。
