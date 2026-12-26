# HarborOS 工程化强制标准

本文件是 `HarborOS` 工程规范的唯一权威入口，适用于内核、SDK、桌面前端、可安装软件包（`.hpkg`）、测试与部署。仓库代理入口见 [AGENTS.md](AGENTS.md)，项目概览见 [README.md](README.md)。

## 一、 五大创世架构铁律

1. **基座 100% Native AOT 零反射与纯微内核边界**：
   - `kernel/` 下全部可执行工程强制启用 `<PublishAot>true</PublishAot>`，类库工程启用 `<IsAotCompatible>true</IsAotCompatible>`，全仓开启 `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`（包含 `IL2xxx` / `IL3xxx` 裁剪与 AOT 静态分析警告清零）。
   - Web 路由统一采用 `WebApplication.CreateSlimBuilder` + **Minimal APIs**；JSON 序列化统一使用 `System.Text.Json` 编译期源生成（`[JsonSerializable]` 派生 `JsonSerializerContext`）。
   - **严禁在 `kernel/` 与 `sdk/` 引入 `Microsoft.EntityFrameworkCore*`、`ControllerBase` MVC 反射路由、`Quartz.NET` 或未标注 AOT 安全的动态反射序列化**。
   - **微内核与应用业务彻底解耦**：`kernel/Harbor.HostBridge` 与 `kernel/Harbor.HostAgent` 仅承载通用宿主机受控原语（进程执行、PTY、磁盘、防火墙、网络快照、APT 等），严禁耦合任何第三方或系统应用业务代码（如 Ladder 分流逻辑完全归属 `apps/harbor-ladder/`）。软件间协作统一通过 `manifest.json` 的 `services` 声明与内核跨应用服务总线（`GET /sdk/v1/services`、`/sdk/v1/services/{targetAppId}/{serviceId}` 及 `:81` `/api/desktop/services`、`/api/apps/{appId}/_service/{serviceId}`）经能力授权透明代理，内核零目标应用业务类型。

2. **Vue 3 原生桌面、真系统 `.hpkg` 软件包与 `:82` 跨源沙箱**：
   - `web/` 桌面外壳（`web/apps/shell`）、共享组件库（`web/packages/ui`，含 `vxe-table` `useVbenVxeGrid`、`FormModal`、`AppIcon` 多层 `harbor:*` 矢量图标、`MotionTransition` / `useMotion` GSAP 动效、`theme.css`）以及位于 `apps/system/` 下的 22 项系统 `.hpkg` 软件包（17 项纯前端 `backend: null` 包含 `harbor-store` + 5 项全栈 Native AOT 后端包 `local-files`、`object-storage`、`host-terminal`、`host-gateway`、`host-backup`）统一使用 **Vue 3 + Pinia + Vue Router** 构建。
   - **系统 `.hpkg` 白名单与启动自动播种**：微内核内置 `SystemPackageWhitelist`（受保护 22 项系统应用 ID 白名单，禁止卸载、支持 `.hpkg` 升级与出厂预置包回退）与 `SystemPackageSeeder`。启动初始化时扫描 `SystemPackagesDirectory` 中经受信任发布者签名的白名单 `*.hpkg`，自动解包至 `public-packages/{appId}/{version}/` 与 `private-apps/{appId}/{version}/` 并授予清单声明能力；桌面目录与软件中心直接从 `installed_apps` 动态读取 `widgets`、`fileHandlers`、`intents`、`commands`、`services`、`locales`。`:82` 统一经 `/packages/{appId}/{version}/...` 只读分发全部已安装系统包与第三方 `.hpkg` 前端，全栈后端经 `client.appBackend.request(...)` 按需唤醒 UDS 进程。
   - 视觉严格遵循 Windows 11 Fluent Design 双模语义 CSS Token 与 `gsap`（`^3.15.0`）合成层克制动效；浏览器本地缓存启用 OPFS SQLite（安全上下文），并在纯 HTTP IP 下自动平滑降级为 IndexedDB / 内存，实时双写同步至内核 `os_core.db`。

3. **极简 OS 权限模型**：
   - 彻底废除应用内行级、列级、字段脱敏与按钮级权限目录（`module.jsonc`）。
   - 系统仅执行三项 OS 级访问控制：
     1. **`user_app_grants`（用户 ↔ 软件访问开关）**：管理员默认可用全部软件；普通用户仅能看见并调用已授权的系统工具与 `.hpkg` 软件，软件内部业务逻辑由软件自身自治。
     2. **`app_capability_grants`（软件 ↔ 系统 SDK 能力开关）**：`.hpkg` 在 `manifest.json` 声明所需系统能力（如 `secrets.read`、`ai.invoke`、`workspace.rw`、`host.docker`、`notifications.send`），经软件中心批准后方可经 `/run/harbor/kernel-sdk.sock` 调用。
     3. **Sudo 短时提权**：宿主机高危特权写操作强制核验账号 `allow_sudo = 1` 与短时提权会话。

4. **双模访问兼容（IP 远程/局域网直连 + 可选开机直进桌面）**：
   - 系统默认以无头后台服务运行（零 X11/Chromium 强依赖），同时支持 **`http://<局域网或远程IP>:81` 调试/运维访问** 与 **`deploy/kiosk-optional/` 开机直进 Chromium 全屏桌面**（两者可在同一主机同时并用）。
   - **三源动态 Host/IP 派生**：`:81`（Shell 与受控 API）、`:82`（`.hpkg` 静态沙箱，自动剥离 Cookie/Authorization 且物理隔离后端二进制）、`:83`（60 秒单次加密票据兑换的本地开发预览代理）。`GET /desktop-config.json` 必须按当前请求实际 `Host`（或显式 `PublicOrigin`）动态派生 `:82` 与 `:83` 地址，**严禁硬编码下发 `127.0.0.1`**。
   - **非安全上下文（`http://<IP>`，`!window.isSecureContext`）强制兼容**：前端严禁裸调在纯 HTTP IP 下为 `undefined` 的 `crypto.randomUUID()`、`crypto.subtle`、`navigator.clipboard` 与 OPFS，统一走 `@harbor/app-sdk` / `@harbor/ui` 兼容封装；纯 HTTP 请求下会话 Cookie 不附加 `Secure` 属性，WebAuthn/Passkey 不可用时自动平滑回退密码 + TOTP。

5. **同仓物理隔离与数据库自治**：
   - `apps/*` 不得加入根 `HarborOS.slnx` 或 `web/pnpm-workspace.yaml`，严禁通过 `<ProjectReference>` 或相对路径引用 `kernel/*` 与 `web/shell/*` 源码，仅消费构建导出的 `.artifacts/sdk/` 版本化制品。
   - T0 内核仅使用 5 个本地嵌入式 SQLite（WAL）数据库（`os_core.db`、`os_secrets.db`、`os_ops.db`、`os_ai.db`、`os_audit_YYYY_MM.db`）；`.hpkg` 软件默认使用私有数据目录，重型软件由用户通过系统 `Harbor Apt` 或 `Harbor Docker` 安装外部 PostgreSQL / MySQL / Redis 后自行管理连接（密码按 `os_secrets.db` 引用取用）。
   - **`.hpkg` 系统级 APT 软件包与版本依赖强约束**：所有依赖宿主机命令行或系统组件的 `.hpkg` 软件包必须在 `manifest.json` 的 `aptDependencies` 中显式声明 Debian/Ubuntu 软件包名及可选最低版本约束 `minVersion`（遵循 `dpkg --compare-versions ge` 语义）。内核在安装 `.hpkg` 时遵循**先验签、再核验宿主机 APT 依赖与版本、未满足时自动调用特权 `HostAgent` 执行非交互 `apt-get` 安装/升级并二次核验版本达标、最后解包激活**的严格顺序；依赖补齐未达标时拒绝半成品安装。

6. **全栈原生国际化（i18n）强制支持**：
   - 全仓内置 **`zh-CN`（简体中文，默认）** 与 **`en-US`（English）** 完整双语字典并支持扩展任意 BCP-47 语言标识；严禁在 Svelte 5 组件模板、交互提示或系统工具目录中硬编码未接入 `t(...)` 字典的单一语言用户可见文案。
   - 桌面 Shell 与 T0 系统工具支持**免刷新实时语言与时区同步**，同时向全部打开的 `:82` 窗口广播事件；时间、日期与数值统一结合当前 `locale` 与桌面 `timeZoneId` 使用 `Intl` 标准格式化。
   - `.hpkg` 清单 `manifest.json` 支持 `locales` 多语言名称与描述映射；微内核后端 API 统一返回稳定机器错误码 `code` 并依据请求 `Accept-Language`（及用户持久化的 `preferred_locale`）通过零反射字典返回本地化 `message`。

## 二、 C# 编码规范与强制门禁

- Git commit 消息统一使用中文。
- **工程锁文件与引用边界**：`Directory.Build.props` 强制启用 `RestorePackagesWithLockFile=true` 与 `TreatWarningsAsErrors=true`；依赖变更必须更新 `packages.lock.json`，验收执行 `dotnet restore HarborOS.slnx --locked-mode`。`Directory.Build.targets` 在编译期拦截跨层违规引用（基础库零反向引用、`Harbor.HostAgent` 仅引用 `Harbor.HostBridge`、`Harbor.AppSdk` 零内核实现引用、`apps/*` 零源码 `ProjectReference`）。
- **控制流显式花括号与清理配置**：所有 `if`、`else`、`for`、`foreach`、`while`、`do`、`using`、`lock`、`fixed` 执行体必须使用显式花括号 `{}`，禁止省略单语句花括号；统一使用文件级命名空间与共享 Rider 配置 `HarborOS.slnx.DotSettings`。
- **全量三行中文 XML 文档注释（含私有字段与测试类）**：所有手写 C# 声明（不区分可见性，覆盖类型、嵌套类型、构造函数、方法、属性、索引器、字段、`const`、事件、枚举成员及测试方法，包括 `private` 与 `internal`）均必须提供中文 XML 文档注释：
  - `<summary>` 必须采用起始标签、中文正文、结束标签各占一行的三行格式，且所有 XML 文档注释必须位于声明的全部特性（如 `[Fact]`、`[JsonSerializable]`）之前；
  - 每个顶层标签独占一行，所有参数提供 `<param>`，泛型参数提供 `<typeparam>`，非 `void` 返回值提供 `<returns>`；C# 注释使用英文半角标点，正文末尾不加句号。
- **Roslyn AST 静态门禁**：所有 C# 改动必须执行并通过：
  - `bash scripts/verify/csharp-xml-comments.sh`（全量三行中文注释与参数/返回标签完整性检查）
  - `bash scripts/verify/csharp-style.sh`（显式花括号与 XML 标签行格式检查）
  - `bash scripts/verify/aot-boundary.sh`（拦截非 AOT 反射/MVC/EF/Quartz 命名空间，并强制业务代码统一通过 `Harbor.Sqlite` 写门控访问数据库，禁止在 `kernel/Harbor.Sqlite` 之外直接 `new SqliteConnection` / `new SqliteCommand`）
- **一键全量验收**：里程碑提交前执行 `bash scripts/verify/verify-harbor-os.sh`，确认 Roslyn 三项门禁、`--locked-mode` 构建、`dotnet test HarborOS.slnx`（实际执行测试数 > 0）以及 Linux x64 Native AOT 单文件发布全部零警告通过。
