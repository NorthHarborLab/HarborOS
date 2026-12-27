# HarborOS 工程开发与运维手册

本手册是 [AGENT.md](../AGENT.md) 的配套操作指南，面向 AI 代理与开发者提供可直接执行的架构索引、编码规范、`.hpkg`/SDK 锁文件流程、安全防线清单、前端兼容性规范与生产部署步骤。

---

## 1. 仓库分层与物理隔离地图

| 目录 | 定位与职责 | 构建/隔离约束 |
| --- | --- | --- |
| `kernel/Harbor.Kernel` | Native AOT 主微内核宿主（`:81` / `:82` / `:83`、Minimal APIs、SDK UDS 服务、事件总线、MCP 网关、包管理） | `<PublishAot>true</PublishAot>`，位于 `HarborOS.slnx` |
| `kernel/Harbor.HostAgent` | root 特权宿主机守护进程（`/run/harbor/host-agent.sock`） | `<PublishAot>true</PublishAot>`，**仅允许引用 `Harbor.HostBridge`** |
| `kernel/Harbor.HostBridge` | 零反射宿主机受控原语库（进程、PTY、磁盘、防火墙、网络、APT） | 基础库零内部反向引用，**严禁混入应用业务代码** |
| `kernel/Harbor.Sqlite` | 统一嵌入式 SQLite（WAL）访问层与写门控 | 唯一允许直接实例化 `SqliteConnection` / `SqliteCommand` 的工程 |
| `kernel/Harbor.Crypto` | 密码学原语库（Shamir 秘密分片、分区信封加密、节点身份密钥） | 基础库零内部反向引用 |
| `sdk/Harbor.AppSdk` | 对外应用后端 SDK 与 `manifest.json` 契约 | **零内核实现引用**，打包导出至 `.artifacts/sdk/nuget/` |
| `sdk/Harbor.Packager` | `.hpkg` 脚手架、开发会话与 Ed25519 归档打包工具 | Native AOT 独立 CLI |
| `apps/system/` | 22 项受保护系统 `.hpkg` 软件包源码与 `build-system-hpkgs.sh` | **禁止**加入 `HarborOS.slnx` 与 `web/pnpm-workspace.yaml` |
| `apps/*` | 7 项独立全栈 `.hpkg` 应用（`harbor-code`、`harbor-docker`、`harbor-db`、`harbor-apiman`、`harbor-devkit`、`harbor-ladder`、`harbor-agent`） | **禁止** `<ProjectReference>` 引用 `kernel/*` 或 `sdk/*` |
| `web/apps/shell` | Vue 3 桌面外壳、开始菜单、窗口管理与系统设置 | pnpm 工作区 |
| `web/packages/` | `ui`、`sdk`、`module-sdk`、`contracts`、`core`、`storage` | pnpm 工作区 |
| `tests/Harbor.Kernel.Tests` | 内核与基础库单元测试 | `IsTestProject=true` |
| `scripts/verify/` | Roslyn AST 门禁（`csharp-guard`）、离线沙箱校验、全量验收脚本 | CI/本地提交前强制执行 |
| `scripts/sdk/` | SDK 制品导出脚本（`export-sdk-artifacts.sh`） | SDK 变更后必跑 |
| `deploy/systemd/` | `harbor-host-agent.service`、`harbor-kernel.service` | 生产宿主托管单元 |
| `deploy/kiosk-optional/` | 可选 Debian 开机直进 Chromium 全屏桌面脚本 | 默认无需启用 |

### 编译期强制属性（`Directory.Build.props` / `Directory.Build.targets`）

- 统一目标框架：`net11.0`，RID：`linux-x64`。
- 默认开启：`Nullable=enable`、`TreatWarningsAsErrors=true`、`EnforceCodeStyleInBuild=true`、`Deterministic=true`、`RestorePackagesWithLockFile=true`、`GenerateDocumentationFile=true`、`InvariantGlobalization=false`。
- 非测试工程默认开启：`IsAotCompatible=true`、`EnableTrimAnalyzer=true`、`EnableSingleFileAnalyzer=true`、`EnableAotAnalyzer=true`。
- `EnforceHarborOsArchitectureBoundaries` MSBuild 目标在 `ResolveProjectReferences` 前自动拦截：
  - `kernel/` 与 `sdk/` 引入 `Microsoft.EntityFrameworkCore*` 或 `Quartz`；
  - `Harbor.Sqlite` / `Harbor.Crypto` / `Harbor.HostBridge` 反向引用其他内部工程；
  - `Harbor.HostAgent` 引用 `Harbor.HostBridge` 以外的工程；
  - `Harbor.AppSdk` 引用任何内核工程；
  - `apps/*` 通过 `<ProjectReference>` 引用 `kernel/*` 或 `sdk/*` 源码。

---

## 2. C# Native AOT、扩展拆分与 Roslyn 门禁规范

### 2.1 模块化扩展约定（`partial` 与迁移）

为保持文件精简并降低并发修改冲突，向 `Harbor.Kernel` 新增能力时遵循以下布局：

1. **请求/响应契约**：在 `kernel/Harbor.Kernel/Contracts/<Feature>Contracts.cs` 定义 `record`，并声明 `public sealed partial class KernelJsonContext` 注册 `[JsonSerializable(typeof(...))]` 源生成元数据。
2. **HTTP 路由端点**：在 `kernel/Harbor.Kernel/SystemTools/<Feature>Endpoints.cs`（或 `Core/`）通过 `internal sealed partial class CoreApi` 挂载 Minimal APIs 路由。
3. **数据库变更**：按所属库将增量版本 SQL 迁移放入 `kernel/Harbor.Kernel/Migrations/{Core,Secrets,Ops,Ai}/`，禁止在业务代码中绕过 `Harbor.Sqlite` 直接操作数据库连接或命令。

### 2.2 三行中文 XML 文档注释规范

所有手写 C# 声明（不论 `public`、`internal`、`private`，包括字段、`const`、嵌套类型、枚举成员及测试类/方法）都必须编写中文 XML 文档注释：

- `<summary>` 严格采用三行格式（起始标签、中文正文、结束标签各占一行）；
- 注释必须位于所有特性（如 `[Fact]`、`[JsonSerializable]`）之前；
- 覆盖所有 `<param>`、`<typeparam>` 与非 `void` 的 `<returns>`；
- 使用英文半角标点，正文末尾不加句号。

示例：

```csharp
/// <summary>
/// 校验并解析软件包的最低依赖版本号
/// </summary>
/// <param name="versionText">待解析的 Debian 版本字符串</param>
/// <returns>合法时返回标准化版本字符串, 否则返回空值</returns>
[MethodImpl(MethodImplOptions.AggressiveInlining)]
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

所有控制流（`if`、`else`、`for`、`foreach`、`while`、`do`、`using`、`lock`、`fixed`）必须使用显式花括号 `{}`，文件统一使用文件级命名空间，并遵守根目录 `HarborOS.slnx.DotSettings`。

每次修改 C# 代码后运行：

```bash
bash scripts/verify/csharp-xml-comments.sh --roots kernel sdk tests apps
bash scripts/verify/csharp-style.sh --roots kernel sdk tests apps
bash scripts/verify/aot-boundary.sh
```

其中 `aot-boundary.sh` 会自动检查：
- 禁用 `Microsoft.EntityFrameworkCore` / `ControllerBase` / `Quartz` 等非 AOT 命名空间；
- 禁用 `Assembly.Load*`、`Activator.CreateInstance`、`AddControllers*`；
- 禁用在 `kernel/Harbor.Sqlite` 之外直接 `new SqliteConnection` / `new SqliteCommand`。

---

## 3. `.hpkg` 打包、`Harbor.AppSdk` 制品与锁文件同步

### 3.1 修改 `sdk/Harbor.AppSdk` 后的标准刷新流程（避免 `NU1403` 哈希冲突）

因为隔离应用通过本地 NuGet 源消费 `Harbor.AppSdk` 且开启了锁文件校验，修改 `sdk/Harbor.AppSdk` 后若直接重跑应用恢复，可能触发 `NU1403` 包内容哈希不一致。必须按以下顺序刷新：

1. **导出 SDK 制品并清理旧缓存**：
   ```bash
   bash scripts/sdk/export-sdk-artifacts.sh
   ```
   该脚本会重新打包 `.artifacts/sdk/nuget/Harbor.AppSdk.0.1.0.nupkg`，同步前端 `harbor-desktop-sdk-*.tgz` 至 `.artifacts/sdk/npm/`，并自动清理 `apps/*/server/obj/packages/harbor.appsdk`、`apps/system/*/server/obj/packages/harbor.appsdk` 以及 `~/.nuget/packages/harbor.appsdk`。
2. **刷新受影响隔离应用的 `packages.lock.json`**：
   ```bash
   dotnet restore <app>/server/<Project>.csproj \
     --configfile <app>/server/nuget.config \
     --force-evaluate
   ```
3. **验证应用在锁文件模式下可打包**：执行对应应用的 `build-hpkg.sh`，确认 `--locked-mode` 恢复及 Native AOT 构建均零错误通过。

### 3.2 系统 `.hpkg` 升级流程

1. 修改对应 `apps/system/<appId>/` 代码后，**必须递增 `manifest.json` 的 `version` 字段**，以便内核 `SystemPackageSeeder` 在启动或重载时识别新版本并自动升级。
2. 使用本地系统发布者密钥打包并签名（可指定 `--only` 加速单包重建）：
   ```bash
   bash apps/system/build-system-hpkgs.sh \
     /var/lib/harbor-os/system/local-publisher-private.pem \
     /var/lib/harbor-os/system/local-publisher-public.pem \
     /opt/harbor/os/system-packages \
     --only <appId>
   ```
3. 重启 `harbor-kernel.service`（或通过软件中心安装/更新）完成校验与解包激活。

### 3.3 `manifest.json` 关键字段约束

- `capabilities`：按最小权限原则声明所需内核能力（如 `secrets.read`、`ai.invoke`、`workspace.rw`、`host.exec`、`host.docker`、`notifications.send`）。
- `services`：向内核跨应用服务总线暴露受控 RPC 能力，避免硬耦合其他应用进程。
- `aptDependencies`：声明宿主机 Debian/Ubuntu APT 包名及可选 `minVersion`（遵循 `dpkg --compare-versions ge` 语义）；安装流程严格为 **验签 → 验 APT 版本 → 自动补装复验 → 解包激活**。
- `backend.headless`：无桌面窗口的纯后台服务设为 `true`。
- `backend.lifecycle`：默认 `"on-demand"`（配合 `backend.idleTimeoutSeconds` 自动休眠）。**凡在进程内运行周期性定时器的全栈包（如 `host-backup`），必须设为 `"daemon"` 或改由内核 Cron 回调驱动，严禁依赖按需休眠模式运行后台任务**。
- `backend.maxMemoryMb` / `backend.cpuQuotaPercent`：可选的后端资源配额约束。
- `locales`、`widgets`、`fileHandlers`、`intents`、`commands`：用于桌面多语言呈现与动态能力注册。

### 3.4 离线无网沙箱候选包验证（`forge-sandbox-verify.sh`）

对第三方或新构建的候选 `.hpkg` 目录/归档执行验签前静态隔离检查：

```bash
bash scripts/verify/forge-sandbox-verify.sh <candidate-dir-or-hpkg> \
  --mode <restricted-frontend|fullstack> \
  --baseline <old-manifest.json> \
  --report /tmp/forge-report.json
```

该脚本基于 `bwrap --unshare-net --unshare-pid --clearenv` 执行检查：
- 仅挂载最小只读系统目录，**发布者签名私钥绝不挂载进构建或验证沙箱，也严禁出现在候选包内**；
- 校验压缩包无路径穿越、无符号链接、无 `EF Core` / `ControllerBase` / `Quartz` / 源码跨层引用；
- 在 `restricted-frontend` 模式下拒绝任何后端入口、`aptDependencies` 以及高危 `host.*` / `sudo.*` / `secrets.write` 能力；
- 校验存在锁文件并输出能力变更差异（`capabilityDiff`）。

---

## 4. 安全架构与内核服务开发守则

1. **`HostAgent` 双向鉴权与凭据隔离**
   - `harbor-host-agent` 通过 `--socket /run/harbor/host-agent.sock --allow-uid 1000 --auth-token-file /run/harbor/host-agent.token` 启动，强制同时校验 `SO_PEERCRED` UID 与共享鉴权令牌。
   - `/run/harbor/host-agent.token` 权限固定 `0600 root:root`，仅经 `systemd` `LoadCredential=host-agent-token:/run/harbor/host-agent.token` 注入 `harbor-kernel.service` 的 `%d/host-agent-token`。
   - `AppProcessSupervisor` 拉起任何 `.hpkg` 子进程时必须剥离该凭据及相关内核敏感环境变量。
2. **进程隔离与资源控制**
   - 使用 `cgroup v2`（`systemd-run --scope`）实施内存/CPU/进程数限制；使用 `bwrap` 运行无网或受限文件系统任务；配合 `TidalExecutionGate` 与 `host.process.control`（`SIGSTOP`/`SIGCONT`/`SIGKILL`）实现资源退让与强制止损。
3. **零隐式调用方身份（Zero Ambient Authority）**
   - `BackendLifecycle.cs` 内的 `lastCallers` 仅用于观测，**绝不得作为后台或 SDK 接口鉴权回退来源**。
   - SDK UDS 端点严禁轻信未经过内核核验的 `X-Harbor-Account-Id` 请求头；受托后台任务必须通过 `RegisterDelegatedCaller` 显式注册带 TTL 的任务令牌，并强制设置 `SudoActive = false`。
4. **跨端口 Cookie / CSRF 与 `:83` 预览代理**
   - RFC 6265 Cookie 不区分端口（`:81` / `:82` / `:83` 同源主机共享），因此 `:81` 状态变更请求与 `:83` WebSocket 升级必须校验 `Origin`；`:83` 代理必须剥离请求 `Authorization` 与上游响应 `Set-Cookie`。
5. **密钥保护与硬件封存**
   - 应用调用外部带密钥 API 时优先使用 `Sentinel` 不透明密钥代理（`/sdk/v1/secrets/proxy`），代理层注入真实密钥、自动对响应中的密钥文本做 `••••` 脱敏，并阻断云元数据与链路本地地址（SSRF 防护）。
   - TPM 2.0 `MasterKeyProvider` 封存发生异常时遵循 fail-closed 策略，不得静默退回弱明文密钥。
   - 通用高敏密码学操作（Shamir 秘密分片、分区信封加密、节点身份密钥）统一复用 `kernel/Harbor.Crypto`。
6. **防篡改审计与治理门控**
   - `RollingAuditStore` 采用按月 SQLite 分库与 SHA-256 哈希链保存审计事件，禁止提供静默修改或删除历史记录的接口。
   - 高危/持久化变更通过 `GovernanceService` 时间锁与持久化同意票据（`/api/governance/*`）控制执行时机与授权凭据。
7. **事件总线与静态 MCP**
   - `KernelEventBus` 以 SQLite `os_event_log` 持久化；`os.*` 前缀主题仅供内核只读发布。SSE 推送流（`/api/system/events/stream`、`/api/desktop/events/stream`）必须按订阅账号权限过滤并在事件下发前复核管理员权限状态。
   - `McpTicketAndGateway.cs` 采用静态零反射 JSON-RPC 路由与任务级 `McpCapabilityTicket`，严禁引入反射扫描。
8. **文件隐私边界（`local-files`）**
   - 目录树中的 `.harborignore` / `.nomedia` 标记文件（**包括 0 字节空文件**）必须无条件短路忽略其所在子树。
   - `local_file_privacy_exclusions` 规则必须在列目录、搜索、读取、传输、文件监听全链路统一生效，且按需惰性计算 `content_sha256`。
9. **AI 预算与 Embedding 错误语义**
   - 内核 AI SDK 强制执行 `max_tokens` 上限裁剪与日预算配额校验（`ai_budget_policies`）。
   - 未配置真实 Embedding 服务商时必须显式返回错误，**严禁**回退到伪造的 SHA-256 假向量。

---

## 5. Vue 3 前端、纯 HTTP 兼容与设计规范

- **视觉与动效权威文档**：[ui-design-system.md](ui-design-system.md)（Windows 11 Fluent Design 双模 CSS Token、`vxe-table` `useVbenVxeGrid`、`FormModal`、GSAP `useMotion` / `MotionTransition`）。动效必须尊重 `prefers-reduced-motion` 与桌面设置中的“降低动画效果”。
- **输入隐私红线**：`PresenceSampler` 等桌面活跃度采样器仅记录状态与空闲时长等低敏信号，**严禁采集任何键盘具体按键内容**。
- **纯 HTTP（`http://<IP>`，`!window.isSecureContext`）强制兼容清单**：

| 浏览器能力 | 非安全上下文风险 | 强制替代方案 |
| --- | --- | --- |
| 剪贴板写入 | `navigator.clipboard.writeText` 为 `undefined` 或抛错 | 使用带 `document.execCommand("copy")` 兜底的封装 |
| UUID 生成 | `crypto.randomUUID()` 不存在 | 使用 `@harbor/sdk` / `@harbor/ui` 提供的兼容生成器 |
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
  注：`pnpm lint` 已启用 `--max-warnings=0`。

---

## 6. 测试验收与生产部署手册

### 6.1 分项测试与一键全量验收

```bash
# 一键全量验收（Roslyn 门禁、前端检查/测试/构建、.NET 锁定构建/测试、Native AOT 发布、SDK 导出、全量隔离 .hpkg 构建）
bash scripts/verify/verify-harbor-os.sh

# 单独运行 .NET 内核测试
dotnet test HarborOS.slnx --no-build

# 单独运行独立全栈系统包/应用单元测试（按需指定项目）
dotnet test apps/system/local-files/tests/Harbor.Files.Server.Tests.csproj
dotnet test apps/system/host-backup/tests/Harbor.Backup.Server.Tests.csproj
dotnet test apps/harbor-code/tests/Harbor.Code.Server.Tests.csproj
```

### 6.2 生产目录布局

| 路径 | 内容与说明 |
| --- | --- |
| `/opt/harbor/os/` | `harbor-kernel`、`libe_sqlite3.so`、`wwwroot/`（Shell 产物）、`system-packages/`（签名系统 `.hpkg`） |
| `/opt/harbor/host-agent/` | `harbor-host-agent` 单文件 AOT 可执行程序 |
| `/opt/harbor/ladder/` | 独立运行目录，**部署与清理过程中严禁删除或覆盖** |
| `/var/lib/harbor-os/` | SQLite 持久化数据库、系统本地发布者密钥、已安装应用与私有数据目录 |
| `/run/harbor/` | `host-agent.sock`、`host-agent.token`（`0600 root:root`）、`kernel-sdk.sock` |
| `/etc/systemd/system/` | 部署自 `deploy/systemd/harbor-host-agent.service` 与 `deploy/systemd/harbor-kernel.service` |
| `/etc/nginx/conf.d/harbor-sites.conf` | 反向代理配置（如域名到 `127.0.0.1:81`） |

### 6.3 生产更新与冒烟检查清单

1. 完成 Native AOT 发布（`Harbor.Kernel`、`Harbor.HostAgent`）与 `web/apps/shell/dist` 构建，若改动了系统 `.hpkg` 则同步重新签名打包至 `/opt/harbor/os/system-packages/`。
2. 原子替换目标二进制与静态资源（避开 `/opt/harbor/ladder/` 与 `/var/lib/harbor-os/` 数据），如 `deploy/systemd/*.service` 有变更则同步安装并执行 `sudo systemctl daemon-reload`。
3. 依次重启服务并确认状态：
   ```bash
   sudo systemctl restart harbor-host-agent.service harbor-kernel.service
   systemctl is-active harbor-host-agent.service harbor-kernel.service
   ```
4. **必做安全与可用性冒烟检查**：
   - 确认未携带 `host-agent.token` 直连 `/run/harbor/host-agent.sock` 被拒绝（返回 `403` / `host_auth_token_invalid`）；
   - 确认 `http://127.0.0.1:81/desktop-config.json` 与 `http://<服务器IP>:81/desktop-config.json` 按请求 `Host` 动态返回 `:82`/`:83` 地址且无硬编码 `127.0.0.1`；
   - 确认 `journalctl -u harbor-host-agent -u harbor-kernel -n 50 --no-pager` 无启动崩溃、权限异常或迁移失败。
