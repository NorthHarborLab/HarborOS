# MistyBerry 工程开发与运维手册

本手册是 [AGENT.md](../AGENT.md) 的配套操作指南，面向 AI 代理与开发者提供可直接执行的架构索引、编码规范、`.mbpkg`/SDK 锁文件流程、安全防线清单、前端兼容性规范与生产部署步骤。

---

## 开始工作

在仓库根目录阅读[强制标准](../AGENT.md)，按[变更类型](testing.md)确定验收范围。检查当前工作区，保留已有变更。以下为环境核对命令，不会启动服务。

```bash
git status --short
dotnet --version
node --version
pnpm --version
```

- Linux x64 原生发布需要 .NET 11 SDK、C/C++ 链接工具链和 zlib 开发文件。SDK 选择以 [global.json](../global.json) 为准。记录实际版本，不依赖开发机个人工具路径。
- Node.js 使用满足项目要求的受支持 LTS 版本，当前以 24 系列为基线。pnpm 以 [web/package.json](../web/package.json) 及各独立应用的 `packageManager` 为准。无网验证另需 Python 3 与 Bubblewrap。
- 除非另有说明，命令使用 Bash 并从仓库根目录运行。发布、安装、服务重启和密钥操作只在授权的相应环境进行。

## 1. 仓库分层与物理隔离地图

| 目录 | 定位与职责 | 构建/隔离约束 |
| --- | --- | --- |
| `kernel/MistyBerry.Kernel` | Native AOT 主微内核宿主（`:81` / `:82` / `:83`、Minimal APIs、SDK UDS 服务、事件总线、MCP 网关、包管理） | `<PublishAot>true</PublishAot>`，位于 `MistyBerry.slnx` |
| `kernel/MistyBerry.HostAgent` | root 特权宿主机守护进程（`/run/harbor/host-agent.sock`） | `<PublishAot>true</PublishAot>`，**仅允许引用 `MistyBerry.HostBridge`** |
| `kernel/MistyBerry.HostBridge` | 零反射宿主机受控原语库（进程、PTY、磁盘、防火墙、网络、APT） | 基础库零内部反向引用，**严禁混入应用业务代码** |
| `kernel/MistyBerry.Sqlite` | 统一嵌入式 SQLite（WAL）访问层与写门控 | 唯一允许直接实例化 `SqliteConnection` / `SqliteCommand` 的工程 |
| `kernel/MistyBerry.Crypto` | 密码学原语库（Shamir 秘密分片、分区信封加密、节点身份密钥） | 基础库零内部反向引用 |
| `sdk/MistyBerry.AppSdk` | 对外应用后端 SDK 与 `manifest.json` 契约 | **零内核实现引用**，打包导出至 `.artifacts/sdk/nuget/` |
| `sdk/MistyBerry.Packager` | `.mbpkg` 脚手架、开发会话与 ECDSA P-256 / SHA-256 签名打包工具 | Native AOT 独立 CLI |
| `apps/system/` | 24 项受保护系统 `.mbpkg` 软件包源码与 `build-system-mbpkgs.sh` | **禁止**加入 `MistyBerry.slnx` 与 `web/pnpm-workspace.yaml` |
| `apps/harbor-*` | 10 款[独立应用](../README.md#内置套件与官方-mbpkg-生态)，含 [MistyBerry Browser](../apps/harbor-browser/README.md) 与 MistyBerry Board | **禁止** `<ProjectReference>` 引用 `kernel/*` 或 `sdk/*` |
| `web/apps/shell` | Vue 3 桌面外壳、开始菜单、窗口管理与系统设置 | pnpm 工作区 |
| `web/packages/` | `ui`、`sdk`、`module-sdk`、`contracts`、`core`、`storage` | pnpm 工作区 |
| `tests/MistyBerry.Kernel.Tests` | 内核与基础库单元测试 | `IsTestProject=true` |
| `scripts/verify/` | Roslyn AST 门禁（`csharp-guard`）、离线沙箱校验、全量验收脚本 | 按[测试矩阵](testing.md)执行并记录覆盖范围 |
| `scripts/sdk/` | SDK 制品导出脚本（`export-sdk-artifacts.sh`） | 开发环境导出与正式发布的差异见第 3 节 |
| `deploy/systemd/` | `harbor-host-agent.service`、`harbor-kernel.service` | 生产宿主托管单元 |
| `deploy/kiosk-optional/` | 可选 Debian 开机直进 Chromium 全屏桌面脚本 | 默认无需启用 |

### 编译期强制属性（`Directory.Build.props` / `Directory.Build.targets`）

- 统一目标框架：`net11.0`，RID：`linux-x64`。
- 默认开启：`Nullable=enable`、`TreatWarningsAsErrors=true`、`EnforceCodeStyleInBuild=true`、`Deterministic=true`、`RestorePackagesWithLockFile=true`、`GenerateDocumentationFile=true`、`InvariantGlobalization=false`。
- 非测试工程默认开启：`IsAotCompatible=true`、`EnableTrimAnalyzer=true`、`EnableSingleFileAnalyzer=true`、`EnableAotAnalyzer=true`。
- `EnforceMistyBerryArchitectureBoundaries` MSBuild 目标在 `ResolveProjectReferences` 前对非测试项目执行检查。当前 [MSBuild 条件](../Directory.Build.targets)枚举部分包名，仍须复核包名前缀、传递依赖与源码引用。下列行为均被禁止。
  - `kernel/` 与 `sdk/` 引入 `Microsoft.EntityFrameworkCore*` 或 `Quartz`；
  - `MistyBerry.Sqlite` / `MistyBerry.Crypto` / `MistyBerry.HostBridge` 反向引用其他内部工程；
  - `MistyBerry.HostAgent` 引用 `MistyBerry.HostBridge` 以外的工程；
  - `MistyBerry.AppSdk` 引用任何内核工程；
  - `apps/*` 通过 `<ProjectReference>` 引用 `kernel/*` 或 `sdk/*` 源码。

---

## 2. C# Native AOT、扩展拆分与 Roslyn 门禁规范

### 2.1 模块化扩展约定（`partial` 与迁移）

为保持文件精简并降低并发修改冲突，向 `MistyBerry.Kernel` 新增能力时遵循以下布局：

1. **请求/响应契约**：在 `kernel/MistyBerry.Kernel/Contracts/<Feature>Contracts.cs` 定义 `record`，并声明 `public sealed partial class KernelJsonContext` 注册 `[JsonSerializable(typeof(...))]` 源生成元数据。
2. **HTTP 路由端点**：在 `kernel/MistyBerry.Kernel/SystemTools/<Feature>Endpoints.cs`（或 `Core/`）通过 `internal sealed partial class CoreApi` 挂载 Minimal APIs 路由。
3. **数据库变更**：按所属库将增量版本 SQL 迁移放入 `kernel/MistyBerry.Kernel/Migrations/{Core,Secrets,Ops,Ai}/`，禁止在业务代码中绕过 `MistyBerry.Sqlite` 直接操作数据库连接或命令。

### 2.2 三行中文 XML 文档注释规范

详见 [C# 编码与审阅规范](csharp.md)。所有手写 C# 声明（不论 `public`、`internal`、`private`，包括字段、`const`、嵌套类型、枚举成员及测试类/方法）都必须编写中文 XML 文档注释：

- `<summary>` 严格采用三行格式（起始标签、中文正文、结束标签各占一行）；
- 注释必须位于所有特性（如 `[Fact]`、`[JsonSerializable]`）之前；
- 覆盖所有 `<param>`、`<typeparam>` 与非 `void` 的 `<returns>`；
- 使用英文半角标点，正文末尾不加句号。

示例：

```csharp
/// <summary>
/// 移除最低依赖版本两端的空白, 版本合法性由调用方校验
/// </summary>
/// <param name="versionText">待解析的 Debian 版本字符串</param>
/// <returns>非空时返回去除两端空白的版本字符串, 否则返回空值</returns>
[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
private static string? NormalizeMinVersion(string? versionText)
{
    if (string.IsNullOrWhiteSpace(versionText))
    {
        return null;
    }

    return versionText.Trim();
}
```

### 2.3 显式花括号与 Roslyn 静态门禁

所有控制流（`if`、`else`、`for`、`foreach`、`while`、`do`、`using`、`lock`、`fixed`）必须使用显式花括号 `{}`，文件统一使用文件级命名空间，并遵守根目录 `MistyBerry.slnx.DotSettings`。

每次修改 C# 代码后运行：

```bash
bash scripts/verify/csharp-xml-comments.sh --roots kernel sdk tests apps
bash scripts/verify/csharp-style.sh --roots kernel sdk tests apps
bash scripts/verify/aot-boundary.sh
```

其中 `aot-boundary.sh` 默认仅扫描 `kernel` 和 `sdk`，按[验收矩阵](testing.md)补查应用、测试与变更工具。规则包括以下三类。
- 按项目架构禁止 `Microsoft.EntityFrameworkCore*`、MVC 控制器与 `Quartz`；
- 禁用 `Assembly.Load*`、`Activator.CreateInstance`、`AddControllers*`；
- 禁用在 `kernel/MistyBerry.Sqlite` 之外直接 `new SqliteConnection` / `new SqliteCommand`。

---

## 3. `.mbpkg` 打包、`MistyBerry.AppSdk` 制品与锁文件同步

### 3.1 构建、锁定与更新

按 [SDK 版本规则](sdk.md)确定版本和消费者。首次运行需要安装 Web 工作区依赖、锁定还原根解决方案。SDK 变更后必须导出并验证制品。仅在隔离的开发环境运行现有导出脚本。

```bash
dotnet restore MistyBerry.slnx --locked-mode
(cd web && pnpm install --frozen-lockfile)
bash scripts/sdk/export-sdk-artifacts.sh
```

[导出脚本](../scripts/sdk/export-sdk-artifacts.sh)从项目版本构建 MistyBerry.AppSdk、MistyBerry.Sqlite、MistyBerry.Vector、MistyBerry.Inference、[Runtime 管理库](sdk.md#ai-服务兼容性)与桌面 SDK，保留已有包源与用户缓存。管理库位于独立应用内，脚本单独锁定还原，再导出供 AI 配置与 MistyBerry Agent 后端使用。NuGet 在未签名阶段规范化归档条目和时间。仅需后端时可追加 `--nuget-only`。同名制品仅接受字节一致的结果，内容变更须升级版本并核验消费者锁。版本取自各自的 csproj 与桌面 SDK 的 package.json。归档与签名必须分阶段执行。

MistyBerry.AppSdk 当前版为 0.6.1。对仍锁定 0.3.0、0.4.0 或 0.5.0 的应用，导出脚本先核对本地源，再查 NuGet 缓存。缺失时按[脚本中的版本与提交映射](../scripts/sdk/export-sdk-artifacts.sh)在临时目录重建。三条路径均校验发布时的 SHA-512。浅克隆或无 Git 目录时应在 `.artifacts/sdk/nuget/` 或 NuGet 缓存预置相应原版归档。只更新选择升级的应用锁文件。

**仅在有意升级依赖时重算锁文件。** 先将已核验的制品放到消费方配置的本地源，并更新明确版本。以下以系统备份后端为例，其他应用替换项目路径。日常验证只执行最后的锁定还原。遇到 `NU1403` 先比对来源、版本和内容哈希，未查明原因前不得刷新锁。

```bash
(
  set -eu
  cd apps/system/host-backup/server
  dotnet restore MistyBerry.Backup.Server.csproj --configfile nuget.config --force-evaluate
  git diff -- packages.lock.json
  dotnet restore MistyBerry.Backup.Server.csproj --configfile nuget.config --locked-mode
)
```

前端升级时，先用 `openssl dgst -sha512 -binary "$ARCHIVE" | openssl base64 -A` 核对已导出的桌面 SDK 归档。`ARCHIVE` 指向 `.artifacts/sdk/npm/` 下对应版本的 tgz。在[桌面 SDK 发布记录](../web/desktop-sdk.lock.json)的 `archives` 中为新版本登记带 `sha512-` 前缀的结果，保留已发布版本的摘要。`applications` 按清单 ID 为每个带界面的应用锁定一个版本。只调整本次升级的应用，新增或移除前端时同步更新记录。

更新应用 `web/vendor/` 的版本化 tgz 与 `package.json`，再在该目录执行 `pnpm install --lockfile-only`，审阅 `pnpm-lock.yaml` 后用 `pnpm install --frozen-lockfile` 复验。在仓库根目录运行 `node web/scripts/check-packages.mjs` 核实当前导出及每个应用的依赖和归档。禁止将应用加入根工作区解决安装问题。

### 3.2 系统包与无网验证

系统包代码或清单变更必须递增 `manifest.json` 中的 `version`。按[软件包生命周期](packaging.md)核对依赖、签名、能力变更和回退。以下命令分别用于可信开发包演练和候选包无网静态复核。首次发布省略 `--baseline`。开发密钥与生产密钥必须隔离。

```bash
bash apps/system/build-system-mbpkgs.sh "$TEST_PRIVATE_PEM" "$TEST_PUBLIC_PEM" "$OUT_DIR" --only host-backup
bash scripts/verify/forge-sandbox-verify.sh "$CANDIDATE" --mode fullstack \
  --baseline "$OLD_MANIFEST" --report "$REPORT_DIR/forge.json"
```

Forge 检查归档路径、链接、部分源码引用、能力差异和适用的锁文件存在性。`restricted-frontend` 模式拒绝后端入口、APT 依赖及受限能力。静态检查不执行完整锁定构建，不能代替签名或启动验证。

## 4. 安全架构与内核服务开发守则

新增接口先确定调用主体、信任边界、能力、失败响应、审计和撤销行为。按[安全规范](security.md)逐条检查授权，按[存储规范](database.md)确认数据所有者。

1. **`HostAgent` 双重校验与凭据隔离**
   - `harbor-host-agent` 通过 `--socket /run/harbor/host-agent.sock --allow-uid <内核服务UID> --auth-token-file /run/harbor/host-agent.token` 启动，强制同时校验 `SO_PEERCRED` UID 与共享鉴权令牌。
   - `/run/harbor/host-agent.token` 权限固定 `0600 root:root`，仅经 `systemd` `LoadCredential=host-agent-token:/run/harbor/host-agent.token` 注入 `harbor-kernel.service` 的 `%d/host-agent-token`。
   - `AppProcessSupervisor` 拉起任何 `.mbpkg` 子进程时必须剥离该凭据及相关内核敏感环境变量。
2. **进程隔离与资源控制**
   - 使用 `cgroup v2`（`systemd-run --scope`）实施内存/CPU/进程数限制；使用 `bwrap` 运行无网或受限文件系统任务；配合 `TidalExecutionGate` 与 `host.process.control`（`SIGSTOP`/`SIGCONT`/`SIGKILL`）实现资源退让与强制止损。
3. **零隐式调用方身份（Zero Ambient Authority）**
   - `BackendLifecycle.cs` 内的 `lastCallers` 仅用于观测，**绝不得作为后台或 SDK 接口鉴权回退来源**。
   - SDK UDS 端点严禁轻信未经过内核核验的 `X-Harbor-Account-Id` 请求头；受托后台任务必须通过 `RegisterDelegatedCaller` 显式注册带 TTL 的任务令牌，并强制设置 `SudoActive = false`。
4. **跨端口 Cookie / CSRF 与 `:83` 预览代理**
   - RFC 6265 Cookie 不区分端口（同一主机不同端口虽跨源，Cookie 仍可共享），因此 `:81` 状态变更请求与 `:83` WebSocket 升级必须校验 `Origin`；`:83` 代理必须剥离请求 `Authorization` 与上游响应 `Set-Cookie`。
5. **密钥保护与硬件封存**
   - 应用调用外部带密钥 API 时优先使用 `Sentinel` 不透明密钥代理（`/sdk/v1/secrets/proxy`），代理层注入真实密钥、自动对响应中的密钥文本做 `••••` 脱敏，并阻断云元数据与链路本地地址（SSRF 防护）。
   - TPM 2.0 `MasterKeyProvider` 封存发生异常时遵循 fail-closed 策略，不得静默退回弱明文密钥。
   - 通用高敏密码学操作（Shamir 秘密分片、分区信封加密、节点身份密钥）统一复用 `kernel/MistyBerry.Crypto`。
6. **防篡改审计与治理门控**
   - `RollingAuditStore` 采用按月 SQLite 分库与 SHA-256 哈希链保存审计事件，禁止提供静默修改或删除历史记录的接口。
   - 高危/持久化变更通过 `GovernanceService` 时间锁与持久化同意票据（`/api/governance/*`）控制执行时机与授权凭据。
7. **事件总线、统一 SSE 推送与静态 MCP**
   - `KernelEventBus` 以 SQLite `os_event_log` 持久化低频业务事件；`os.*` 前缀主题仅允许内核发布，外部按授权只读。高频宿主机监控遥测与瞬态失效通知（如 `ai.usage`、`app.<appId>.changed`）走纯内存广播中心 `DesktopRealtimeHub`，禁止写入 `os_event_log`。
   - 统一 SSE 推送流（`/api/system/events/stream`、`/api/desktop/events/stream`）及原位动态订阅端点（`POST /api/desktop/events/subscription`）必须按订阅账号与软件授权过滤，并在下发前定期复核会话、管理员降权与应用撤权状态。应用与桌面小组件除主动点击刷新、首屏初始化和恢复可见同步外，实时数据统一通过该 SSE 通道获取，禁止定时轮询或自建常驻 SSE 连接（见[前端规范](frontend.md#实时数据刷新与统一-sse-推送约束)）。
   - `McpTicketAndGateway.cs` 采用静态零反射 JSON-RPC 路由与任务级 `McpCapabilityTicket`，严禁引入反射扫描。
8. **文件隐私边界（`local-files`）**
   - 目录树中的 `.harborignore` / `.nomedia` 标记文件（**包括 0 字节空文件**）必须无条件短路忽略其所在子树。
   - `local_file_privacy_exclusions` 规则必须在列目录、搜索、读取、传输、文件监听全链路统一生效，且按需惰性计算 `content_sha256`。
9. **AI 预算、调用诊断与 Embedding 错误语义**
   - [AI 运行时](../apps/system/ai-runtime/README.md) 独立发布。首次部署先准备工厂包与配套内核。兼容的模型或 CLI 协议升级只替换运行时包，不重启内核。活动调用期间升级返回 HTTP 409，待任务结束后重试。
   - 管理员可在“调用与用量”或“AI 配置”的左侧菜单选择“设置限额”，也可按 `Ctrl+K` 搜索“限额”。按全局、应用、账号或任务（应用及任务 ID）设置每日美元预算、单次输出 Token 上限和最大并发数。保存与删除需要提权，发生版本冲突时需重新加载。
   - 日预算按 UTC 零点重置，填 0 会阻止匹配的调用。多条策略同时生效，删除单条不会清除历史用量。计费调用需要匹配预算，委托任务还需自己的任务预算。这里不会修改上游订阅额度。
   - 内核 AI SDK 强制执行 `max_tokens` 上限裁剪与日预算配额校验（`ai_budget_policies`）。
   - 排查 `ai_upstream_failed` 时，按应用、时间和通道核对调用账本的 `errorCode` 与内核日志。`ai_http_400` 表示上游返回了 HTTP 400。若同次对话出现 `param_temperature`，先检查该模型的采样参数。CLI 的 `ai_io_failed` 仅说明 I/O 失败，不能单凭此码认定是网络分流问题。
   - 对话失败时只提取允许的参数名或错误分类，最多读取 8 KiB，限时 1 秒。其余情况记作 `unknown`。诊断记录不得包含提示词、密钥或上游错误正文。账本中的 `unconfirmed` 表示请求已发出但结算未确认，重试前先核对用量。
   - 未配置真实 Embedding 服务商时必须显式返回错误，**严禁**回退到伪造的 SHA-256 假向量。

---

## 5. Vue 3 前端、纯 HTTP 兼容与设计规范

- **适用范围**见[前端工程规范](frontend.md)。HTTP 用于本机与受控开发环境，生产入口使用 HTTPS/WSS。
- **视觉与动效权威文档**：[ui-design-system.md](ui-design-system.md)（Windows 11 Fluent Design 双模 CSS Token、`vxe-table` `useVbenVxeGrid`、`FormModal`、内置零依赖合成层动效引擎 `@desktop/ui/motionEngine` 与 `useMotion` / `MotionTransition` / `AppPageTransition` / `vInteractive`）。动效必须尊重 `prefers-reduced-motion` 与桌面设置中的“降低动画效果”。
- **输入隐私红线**：`PresenceSampler` 等桌面活跃度采样器仅记录状态与空闲时长等低敏信号，**严禁采集任何键盘具体按键内容**。
- **纯 HTTP（`http://<IP>`，`!window.isSecureContext`）强制兼容清单**：

| 浏览器能力 | 非安全上下文风险 | 强制替代方案 |
| --- | --- | --- |
| 剪贴板写入 | `navigator.clipboard.writeText` 为 `undefined` 或抛错 | 使用带 `document.execCommand("copy")` 兜底的封装 |
| UUID 生成 | `crypto.randomUUID()` 不存在 | Shell 从 `@desktop/core`、独立应用从 `@mistyberry/desktop-sdk` 调用 `createFallbackUuid()`。避免把封装函数安装为同名全局方法，否则会递归调用自身 |
| 客户端存储 | OPFS SQLite 不可用 | 自动平滑降级至 IndexedDB / 内存缓存并实时同步内核 |
| 鉴权与 Cookie | `Secure` Cookie 不发送、WebAuthn 不可用 | 纯 HTTP 不附加 `Secure`，平滑回退密码 + TOTP |

- **国际化（i18n）**：`zh-CN` 与 `en-US` 双语全覆盖，严禁在 Vue 3 模板硬编码未接入 `t(...)` 的文案；时间和数值统一结合 `locale` 与 `timeZoneId` 使用 `Intl` 格式化。
- **前端标准验证命令**（在 `web/` 目录下执行）：
  ```bash
  pnpm install --frozen-lockfile
  pnpm typecheck
  pnpm test
  pnpm modules:check
  pnpm lint
  pnpm build:shell
  ```
  `pnpm lint` 已启用 `--max-warnings=0`。`modules:check` 扫描旧目录，正式系统包需按[测试矩阵](testing.md)独立校验。

---

## 6. 测试验收与生产部署手册

里程碑提交前必须在隔离构建环境执行以下脚本。运行前阅读第 3 节缓存与产物替换说明。

```bash
bash scripts/verify/verify-mistyberry.sh
```

1. 对照[测试矩阵](testing.md)补查独立应用、系统包及前端 lint。记录实际测试数量和所有跳过项。旧目录前端构建不等于已生成正式签名系统包。
2. 按[打包规范](packaging.md)核对交付清单、签名与无网报告，按[部署手册](deployment.md)执行备份、切换、冒烟和回退。开发启动脚本不适用于生产。
3. 由维护者确认发布结果，更新[变更日志](../CHANGELOG.md)。生产环境 `/opt/harbor/ladder/` 始终独立，禁止覆盖或清理。
