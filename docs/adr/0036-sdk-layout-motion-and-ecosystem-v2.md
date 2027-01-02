# 0036 前后端 SDK 中间版本升级、标准布局与动效体系及全量应用重构

状态：已采纳（关联变更：`@mistyberry/desktop-sdk 1.2.0`、`MistyBerry.AppSdk 0.3.0`、`MistyBerry.Sqlite 0.3.0`、`MistyBerry.Vector 0.2.0`、`MistyBerry.Inference 0.2.0`、`MistyBerry.Packager`、`docs/schemas/manifest.schema.json`、全量 22 项系统包与 8 款独立全栈应用中间版本升级）。补充 [0001 保持应用制品与内核源码隔离](0001-artifact-boundary.md)、[0002 显式请求身份、私库写入与独立制品](0002-request-and-release.md)、[0005 应用注册文件库](0005-file-libraries.md) 与 [0026 MCP 受控工具](0026-mcp-tools.md)。

## 背景和约束

在完成微内核三源隔离、显式请求身份、静态零反射 MCP 网关与主脑前置能力收口（[ADR 0035](0035-mind-prerequisites-wave2-pulse-worktree-onnx-forge.md)）后，全仓 22 项受保护系统 `.mbpkg` 软件包与 8 款官方独立全栈应用在长期演进中暴露出四类跨层工程缺口：

1. **前端布局碎片化、重复双标题、页内散落提示条与过渡反馈不一致**：各应用各自手写左右分栏、顶部标签或主从双栏骨架，部分窗口内部仍渲染与宿主 `WindowFrame` 标题栏重复的顶部 `<h1>` 应用名横幅，或在页面 DOM 内手写错误/成功提示横幅（`.banner` / `.alert` / 常驻完成提示条）与自建弹窗；窄窗下缺少统一的可收缩仅图标侧栏（Collapsible Icon-Only Rail）与键盘方向键无障碍导航；视图切换与异步请求缺少统一的 GSAP 合成层页面切换过渡和并发防闪烁加载态。
2. **前端 SDK 门面边界、强类型通信与预览调试体验不足**：完整 `createDesktopClient()` 同时暴露供系统管理包调用的 20 余项系统私有管理接口，缺少面向第三方应用的精简公开门面；`client.appBackend` 缺少结构化异常、超时/取消信号、二进制负载收发、强类型 JSON 方法与 `GET`/`POST` 流式 SSE 解析器；`createTranslator` 不支持命名参数插值；`startDesktopPreview` 缺少交互式双模、强调色、语言与窗口/小组件形态热切换工具条。
3. **后端异步上下文身份丢失隐患、宿主样板重复与可测试性缺口**：`MistyBerryKernelSdkClient` 此前缺少接口抽象与内存单元测试桩；当后端任务进入 `Channel<T>` 或后台异步队列脱离当前请求 `HttpContext` 时，依赖请求期上下文极易丢失委托任务令牌或调用链追踪标识；各应用 `Program.cs` 重复手写 Unix 域套接字绑定、JSON 源生成链注册、网关身份解析、中英双语错误映射、文件库挂载以及 MCP 工具参数递归字典序 SHA-256 摘要计算。
4. **打包脚手架硬编码与静态契约校验缺口**：`MistyBerry.Packager` 脚手架模板硬编码了历史预发布版本号（`0.2.0-dev.2` / `1.1.0-dev.3`），缺少纯前端包（`--frontend-only`）与嵌入式 SQLite 包（`--with-sqlite`）模板，也未提供标准 `manifest.schema.json` 导出与构建前工程静态预检子命令。

上述升级必须严格遵守 [AGENT.md](../../AGENT.md) 的架构铁律：
- **100% Native AOT 零反射**：严禁引入反射序列化、动态控制器路由或 `Assembly.Load*` / `Activator.CreateInstance`，所有新增 JSON 契约必须注册至 `JsonSerializerContext`。
- **零隐式调用方身份（Zero Ambient Authority）**：严禁使用 `AsyncLocal` 隐式猜测或回退至“最后一个用户”（禁止 `CallerOrLast`），后台任务必须显式持有内核签发并剥离 Sudo 状态的委托任务身份。
- **同仓物理隔离与不可变制品**：`apps/*` 仅允许锁定消费 `.artifacts/sdk/` 导出的版本化制品，历史已发布制品必须保留以保障可追溯与兼容验证。
- **纯 HTTP 兼容、全栈双语 i18n 与 Fluent 视觉动效**：前端严禁裸调 `crypto.randomUUID()` 或 `navigator.clipboard.writeText`，严禁硬编码色值或未接入 `t(...)` 的用户可见文案，动效仅允许操作合成层属性并尊重 `prefers-reduced-motion: reduce`。

## 备选方案与决定

### 方案比较

| 维度 | 备选方案 A：仅做局部预发布补丁，各应用继续自行维护骨架与网关 | 备选方案 B：后端引入 `AsyncLocal` 隐式透传身份，前端引入外部组件/动画库 | 最终决定（方案 C）：发布前后端正式中间版本 SDK，内置标准布局/动效/显式作用域客户端与零反射宿主套件，全量重构 30 款应用 |
| --- | --- | --- | --- |
| **安全性与身份边界** | 手写请求头透传易遗漏错误码与语言协商 | `AsyncLocal` 在跨后台队列/线程池复用时存在串号与隐式越权隐患，违背 Zero Ambient Authority | `WithDelegatedTask` / `WithCallerTrace` 返回显式不可变作用域视图，`UseMistyBerryGateway` 统一核验并输出双语错误 |
| **Native AOT 与包体积** | 样板代码在 13 个 C# 后端工程中重复维护 | 第三方反射框架触发 `IL2xxx` / `IL3xxx` 警告甚至运行期崩溃 | 100% 编译期源生成与零反射静态编排，内置零反射内存测试桩 |
| **UI 一致性与开发灵活性** | 双标题、窄窗截断与闪屏加载难以根除 | 破坏 Windows 11 Fluent 双模 Token 与唯一 GSAP 动画引擎约束 | 提供 4 套标准布局组件与 `AppPageTransition` / `useAppLoading`，既支持开箱即用，也支持专业工作台按同一 Token 自由搭建 |
| **生态可验证性** | 旧预发布号（`-dev.*`）长期混用，脚手架产出即过时 | 外部依赖增加离线洁净室构建与锁文件审计复杂度 | 统一升至语义化中间版本，动态发现制品版本并配套 `manifest.schema.json` 与 `mistyberry-packager check` |

因此决定采纳**方案 C**，具体架构决策如下：

### 1. 前端 SDK `@mistyberry/desktop-sdk 1.2.0`

- **多布局组件体系（`@mistyberry/desktop-sdk/ui/layout`、根入口及 `@mistyberry/desktop-sdk/ui/*.vue` 导出）**：
  - `AppSidebarLayout`：主推左右垂直 Tab 布局并内置**可收缩仅图标侧栏模式（Collapsible Icon-Only Rail）**。接收 `items: readonly AppNavItem[]`，支持 `v-model`、`v-model:collapsed`、`collapsible`（默认 `true`）、`persistenceKey`、`autoCollapseWidth`（默认 `640px` 窄窗自动收缩）、`sidebarWidth`（默认 `204px`）与 `collapsedWidth`（默认 `52px`）。收缩态隐藏分组文字与标题，仅居中渲染 `16px` / `18px` 偶数尺寸 `AppIcon`，单按钮命中区 `>= 36×36px`（满足 WCAG 2.2 `24×24px` 要求），提供双语 `aria-label`、`title` 悬停提示与显式折叠/展开切换按钮，支持键盘 `ArrowUp` / `ArrowDown` / `Home` / `End` 导航；当前激活项左侧渲染 `3px × 16px` `var(--accent)` 药丸指示条（仅过渡 `transform` 与 `background-color`，严禁对 `width` 做连续帧回流动画）；右侧顶部提供可选 `40px–44px` `#toolbar` 上下文工具栏插槽，彻底消除重复窗口标题的 `<h1>`。
  - `AppTopTabsLayout`（顶部 `40px–44px` 紧凑水平标签栏 + `#actions` 插槽）、`AppSplitPaneLayout`（主从双栏列表-详情，`collapseBreakpoint` 默认 `600px` 窄窗切换单列）、`AppSinglePageLayout` + `AppContextBar`（单页工作台与 `#left` / `#center` / `#right` 三段式 `40px–44px` 上下文工具栏）以及 `useAppLayout` 组合函数。推荐应用优先复用标准布局，特殊专业工作台可按同一套 CSS Token 自行搭建。
- **统一 GSAP 合成层页面切换动画 `AppPageTransition`**：
  - 基于唯一动画引擎 `gsap` 与 `prefersReducedMotion()` 实现，支持 `pageKey`、`direction`（`"vertical" | "horizontal" | "fade"`，默认 `"vertical"`）与 `disabled`。
  - 仅操作合成层属性 `opacity` 与 `transform`（垂直 `y: 8 -> 0`、水平 `x: 10 -> 0`），离场 `power2.in`（`<= 100ms`）并置 `pointer-events: none`，入场 `power3.out`（`<= 180ms`），完整切换总时长严格控制在 **`<= 220ms`**；连续快速切换可立即中断不阻塞，结束执行 `clearProps: "transform,opacity,willChange"`；开启 `prefers-reduced-motion: reduce` 时跳过位移立即完成。
- **统一整体加载动画（`useAppLoading` + `AppLoadingOverlay` / `AppLoadingState`）**：
  - `useAppLoading(options?)` 采用并发引用计数与防闪烁延迟（默认 `delayMs: 100`），暴露 `isLoading`、`visible`、`text`、`start(label?)`、`stop()` 与 `withLoading<T>(promiseOrFn, label?)`，避免短时缓存请求造成遮罩闪烁或并发子请求提前撤掉加载态。
  - `AppLoadingOverlay` 提供窗口/容器级双模云母半透明遮罩、`800ms linear infinite` 环形 Spinner、双语默认文案与 `role="status"` / `aria-busy="true"` / `aria-live="polite"` 无障碍标注；`AppLoadingState` 提供区块级内嵌加载反馈。
- **客户端门面、强类型后端通信、国际化插值与预览调试栏**：
  - 新增 `useMistyBerryDesktop(options?)`（封装客户端初始化、`bindModuleTheme`、`client.ready()`、`window-opened` 监听、响应式 `context` / `mode` / `isWidget` / `locale` / `timeZone` / `isReady` / `error` 与组件卸载自动回收）、`useWindowIntent`、`useDesktopStorage` 与 `useAppFeedback(client?)`（统一封装 `tip.*`、`message.*` 及自动解析 `MistyBerryBackendError` / `Error` 并调用 `client.tip.error` 的 `notifyError(err, fallbackMessage)`）。
  - **强制统一宿主级反馈（严禁页内手写提示条与提示弹窗）**：所有系统包与独立应用**严禁**在应用页面（Page）内部手写成功/错误提示横幅（如 `.banner`、`.alert`、安装完成常驻提示卡片 strip）、页内挂载自建 `FeedbackToast` 或调用 `window.alert` / `confirm`；一切操作结果提示、异常反馈与二次确认交互必须统一通过 `useAppFeedback()` / `client.tip.*` / `client.message.*` 交由桌面外壳层统一弹出。软件中心（`mistyberry-store`）等队列任务仅允许在活跃下载/传输期间展示进度与暂停控制，终态（如安装成功或失败）一律触发桌面统一 Toast 并自动收起已完成项。
  - 新增面向第三方开发者的精简门面 `createAppClient(options?)`（仅暴露通用应用能力，隐藏 20+ 系统私有管理接口），同时保持 `createDesktopClient()` 100% 向后兼容供 22 项系统包使用。
  - 扩展 `client.appBackend`（Shell 宿主同步支持二进制负载与超时透传）：新增结构化异常 `MistyBerryBackendError`（包含 `status`、`code`、`message`），支持 `timeoutMs`、`signal?: AbortSignal`、`Uint8Array` / `ArrayBuffer` 请求体与 `requestBytes`，提供 `getJson<T>`、`postJson<T>`、`putJson<T>`、`deleteJson<T>` 以及基于 `createStreamTicket` + `fetch` 流逐帧解析的 `streamSse`（支持 `GET` 与 `POST`）。
  - 增强 `createTranslator` 支持类型安全占位符插值 `t("key", { count: 5 })`（兼容原有无参调用）并导出 `useDesktopFormatters()`；同步导出 `SquareSwitch`、`SearchBox`、`EmptyState`、`AppIcon`、`FormModal`、`EnumTag`、`CopyButton`、`MotionTransition` 等合规原子组件。
  - 升级 `@mistyberry/desktop-sdk/devtools` 的 `startDesktopPreview`：默认强调色修正为 `#0067C0`，新增可折叠浮动调试工具栏（一键热切换 Light/Dark、6 组预设强调色、`zh-CN`/`en-US`、`window`/`widget` 预览模式），完整实现 `feedback.tip` 与 `feedback.message` 的宿主级浮动预览渲染（禁止抛出 `PREVIEW_NOT_CONFIGURED`），并内置剪贴板、文件对话框、通知与 `appBackend.request` 的默认模拟回退。

### 2. 后端 SDK `0.3.0`（及配套基础库）与 `MistyBerry.Packager`

- **制品语义化中间版本对齐**：`MistyBerry.AppSdk` 升级至 `0.3.0`，`MistyBerry.Sqlite` 升级至 `0.3.0`，`MistyBerry.Vector` 升级至 `0.2.0`，`MistyBerry.Inference` 升级至 `0.2.0`。
- **`IMistyBerryKernelSdkClient` 抽象与显式身份作用域**：
  - 提取涵盖全部公开 SDK 能力的 `IMistyBerryKernelSdkClient` 接口并由 `MistyBerryKernelSdkClient` 实现。
  - 新增 `WithDelegatedTask(string delegatedTaskToken)` 与 `WithCallerTrace(string traceId)`，返回轻量级不可变作用域包装器，在该视图发起的所有 HTTP 与 WebSocket 请求上显式附加 `X-MistyBerry-Task-Token` 或 `X-MistyBerry-Trace-Id`，彻底解决后台 `Channel<T>` 与异步队列脱离 `HttpContextAccessor` 时的上下文丢失问题，坚守 Zero Ambient Authority。
  - 内部统一使用定长源生成 `JsonBody` 构造请求体，并对幂等 `GET` 请求在目标 UDS 首次唤醒瞬态连接失败（尚未发出任何请求字节）时提供 1–2 次安全短退避重试。
- **`MistyBerryAppHost` 零反射宿主套件**：
  - `MistyBerryAppHost.CreateAppBuilder(string[] args)`（保留 `CreateSlimSocketBuilder` 兼容）：存在 `MISTYBERRY_APP_SOCKET` 时监听标准 Unix 域套接字；仅当未设置 `MISTYBERRY_APP_SOCKET` 且未设置 `MISTYBERRY_APP_INSTANCE_TOKEN`、并显式配置 `MISTYBERRY_DEV_LISTEN_HTTP`（严格限定 `127.0.0.1` 或 `localhost` 回环地址）时，允许绑定本地 HTTP 端口执行脱离内核的独立开发调试。
  - `AddMistyBerryApp(params JsonSerializerContext[] jsonContexts)`：自动将业务 `JsonSerializerContext` 与 `MistyBerryAppSdkJsonContext.Default` 插入 `TypeInfoResolverChain`，注册 `MistyBerryAppRuntime`（`DataDir`、`IsKernelHosted`、`MaxMemoryMb`、`ResourceQuotaMode`）与 `IMistyBerryKernelSdkClient`（独立开发模式下可注册默认 `FakeMistyBerryKernelSdkClient`）。
  - `UseMistyBerryGateway(MistyBerryGatewayOptions? options = null)`：解析 `MistyBerryCallerIdentity` 存入 `HttpContext.Features`，统一拦截 `UnauthorizedAccessException`（`401 caller_required`）、`MistyBerrySdkException`（透传状态码与错误码）、`HttpRequestException`（`502 sdk_unavailable`）与超时 `OperationCanceledException`（`504 sdk_timeout`），按 `Accept-Language` 输出中英双语 `MistyBerrySdkErrorResponse`。
  - 配套提供 `HttpContext.GetMistyBerryCaller()`、`RequireMistyBerryAdmin()`、`RequireMistyBerrySudo()`、`MapMistyBerryLifecycleHooks(...)` 与强类型文件库端点扩展 `MapMistyBerryFileLibrary(...)`（`MistyBerryFileLibraryRoot` 已注册入 `MistyBerryAppSdkJsonContext`）。
- **`MistyBerryMcpCanonicalizer` 与零反射内存测试桩**：
  - `MistyBerryMcpCanonicalizer` 零反射实现 `JsonObject` 按键递归字典序紧凑 JSON 序列化与小写十六进制 SHA-256 计算（`ComputeArgumentDigest`、`BuildSingleToolScopeJson`），并提供单次票据便捷调用 `CallSingleTicketMcpToolAsync`。
  - 在 `MistyBerry.AppSdk.Testing` 命名空间内置 `FakeMistyBerryKernelSdkClient` 与测试请求头注入辅助，支持在不启动内核套接字的纯内存环境下对 `.mbpkg` 后端执行单元测试。
- **`MistyBerry.Packager` 动态版本发现、Schema 导出与静态预检**：
  - 修复 `AppScaffolder` 旧版本号硬编码，动态从 `.artifacts/sdk/nuget/` 与 `.artifacts/sdk/npm/` 解析最新 SDK 制品版本并渲染脚手架模板，模板默认采用新布局、加载态、`AddMistyBerryApp` + `UseMistyBerryGateway`、三行中文 XML 注释与无私钥 `build-mbpkg.sh`。
  - `mistyberry-packager new` 新增 `--frontend-only`（生成 `backend: null` 纯前端包）与 `--with-sqlite`（自动引入 `MistyBerry.Sqlite 0.3.0` 与嵌入式迁移骨架）。
  - 新增 `mistyberry-packager schema <output-file>`（生成 Draft 2020-12 清单 JSON Schema 并落盘至 `docs/schemas/manifest.schema.json`）与 `mistyberry-packager check <project-dir>`（静态核验清单合法性、入口文件、锁文件存在性与常见违规项）。

### 3. 全量 30 款应用重构与中间版本号递增

- 全仓 22 项受保护系统包（`apps/system/*`）与 8 款官方独立全栈应用（`apps/mistyberry-*`）统一升级消费 `@mistyberry/desktop-sdk 1.2.0` 与 `MistyBerry.AppSdk 0.3.0`（及按需依赖的 `MistyBerry.Sqlite 0.3.0`、`MistyBerry.Vector 0.2.0`、`MistyBerry.Inference 0.2.0`），更新各自 `web/vendor/`、`pnpm-lock.yaml` 与 `packages.lock.json`。
- 全面清理窗口内重复 `WindowFrame` 标题的顶部 `<h1>` 双标题以及页内手写错误/成功提示横幅（统一改走 `useAppFeedback` / `client.tip.*` / `client.message.*` 宿主弹窗与轻提示），统一接入标准布局（或专业工作台等价 Token 布局）、`AppPageTransition` 页面过渡、`useAppLoading` 防闪烁加载与 `MistyBerryAppHost` 网关，并将全部 30 款软件包的 `manifest.json` 版本号按语义化中间版本递增（`X.Y.Z` -> `X.(Y+1).0`）。

## 影响与验证

- **受影响组件**：`web/packages/{ui,contracts,sdk,module-sdk}`、`web/apps/shell`（`appBackend` 二进制/超时桥接）、`sdk/{MistyBerry.AppSdk,MistyBerry.Vector,MistyBerry.Inference,MistyBerry.Packager}`、`kernel/MistyBerry.Sqlite`、`docs/schemas/manifest.schema.json`、`.artifacts/sdk/{npm,nuget}`、全量 `apps/system/*`（22 项）与 `apps/mistyberry-*`（8 项），以及规范文档 [ui-design-system.md](../ui-design-system.md)、[sdk.md](../sdk.md)、[frontend.md](../frontend.md)、[packaging.md](../packaging.md)。
- **迁移顺序与回退策略**：
  1. 第一阶段：完成前后端 SDK 与 `MistyBerry.Packager` 升级，通过全部静态门禁与单元测试后运行 `bash scripts/sdk/export-sdk-artifacts.sh`，在保留 `.artifacts/sdk/` 既有历史归档包的前提下导出 `1.2.0` / `0.3.0` / `0.2.0` 新制品。
  2. 第二阶段：分批升级 22 项系统包与 8 款独立应用，刷新锁文件、递增中间版本号（`X.(Y+1).0`），执行无私钥 `stage/` 构建、`forge-sandbox-verify.sh` 离线校验与独立签名验签。
  3. 回退方案：由于历史 SDK 制品与线协议完全向后兼容，单个应用升级异常时可独立回退至上一签名 `.mbpkg` 版本与对应备份快照；生产部署严禁触碰 `/opt/mistyberry/ladder/` 独立运行目录。
- **验证要求**：
  - C# 门禁：`csharp-xml-comments.sh`、`csharp-style.sh`、`aot-boundary.sh` 零违规，`dotnet test MistyBerry.slnx -c Release`（含 `AppSdkOverhaulTests`）全绿，`MistyBerry.Kernel` 与 `MistyBerry.Packager` `linux-x64` Native AOT 发布零警告。
  - 前端门禁：`pnpm typecheck`、`pnpm lint`（0 警告）、`pnpm test`、`pnpm check:ui-messages`、`pnpm build:shell` 与 `pnpm test:sdk` 全绿。
  - 脚手架与软件包验收：`mistyberry-packager new` 四种模板组合（默认全栈、`--frontend-only`、`--with-sqlite`、`--headless --daemon`）、`mistyberry-packager schema`、`mistyberry-packager check` 及全量 30 款候选 `.mbpkg` 的离线洁净室与验签校验全部通过。
