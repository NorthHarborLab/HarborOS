# Vue 3 与 TypeScript 前端规范

## 技术栈与边界

- 新增前端使用 Vue 3、TypeScript，优先使用 Composition API 和 `<script setup lang="ts">`。Shell 必须使用 Pinia 与 Vue Router。跨视图共享状态由 Pinia 管理，多视图导航使用 Vue Router。单视图组件优先维护局部状态，无需注册未使用的插件。参考 [Vue 状态管理](https://vuejs.org/guide/scaling-up/state-management.html)与[路由指南](https://vuejs.org/guide/scaling-up/routing.html)。
- Shell 在 `web/apps/shell`，内部别名以 [工作区配置](../web/tsconfig.json) 为准。独立应用仅从锁定的 `@mistyberry/desktop-sdk`（当前基线 **`3.0.0`**，通过应用 `web/vendor/mistyberry-desktop-sdk-3.0.0.tgz` 与 `pnpm-lock.yaml` 锁定，既有归档保持字节不可变）公开出口消费共享能力与 UI，禁止导入 `@desktop/*` 或跨目录读取宿主源码。确认当前制品确实导出所需符号。
- **客户端门面与生命周期封装**：
  - 独立应用优先调用 `useMistyBerryDesktop(options?)`，一站式完成客户端创建、`bindModuleTheme()` 主题变量同步、`client.ready()` 握手、`window-opened` 意图监听、响应式 `context` / `mode` / `isWidget` / `locale` / `timeZone` / `isReady` / `error` 暴露以及组件卸载时的自动清理；配套提供 `useWindowIntent` 与 `useDesktopStorage`。
  - 需直接创建底层客户端实例时，第三方与通用独立应用应优先使用精简公开门面 `createAppClient(options?)`（仅暴露通用应用接口，隐藏 20+ 系统私有管理接口）；23 项带界面的受保护系统包可继续使用完整 `createDesktopClient()`。
- 组件负责展示和交互，组合函数管理可复用行为，SDK 负责通信与类型。外部数据先以 `unknown` 接收并校验，禁止用宽泛类型断言代替协议校验。窗口关闭时回收订阅、计时器、Worker、对象 URL 和异步请求，防止状态写入下一个账号或窗口。
- 桌面桥接核验来源、实例、消息类型与能力。不得转发用户令牌或任意 URL。应用间打开窗口的意图不授予数据访问权。后端通过 SDK 或跨应用服务总线调用。

## 无标题栏窗口

默认由 Shell 绘制标题栏。需要自绘时按 [SDK 窗口契约](sdk.md#应用接管标题栏)探测 `windowFrame`，接管当前窗口并提供双语、键盘可达的最小化、最大化或还原、关闭入口。紧凑浮窗只占用申请的矩形区域。使用 `onFrameChanged` 同步用户通过任务栏恢复标题栏的操作，无需重新挂载 iframe。

可选的桌面浮动工具栏通过 `context.windowToolbar` 探测。普通无标题栏窗口调用 `client.window.setToolbar` 声明命令，Shell 负责拖动、键盘微调、固定和自动隐藏。最小化时隐藏，进入紧凑布局、恢复系统标题栏或断开应用连接时清除。参见 [0064](adr/0064-browser-desktop-controls.md)。

跨窗口拖动需另行探测 `context.windowDrag`。按下主指针时登记手势，待容器内窗口实际移动后再请求 Shell 移动外窗。松开、取消和失焦时结束手势。这样可以保留原生标签点击和拖动。参见[跨源拖动](adr/0065-browser-desktop-input.md#跨源拖动)。

## 标准布局、页面过渡、加载态与宿主级反馈

- **标准应用布局与原子控件**：推荐优先复用 `@mistyberry/desktop-sdk`（根入口、`@mistyberry/desktop-sdk/ui/layout` 或 `@mistyberry/desktop-sdk/ui/*.vue`）提供的 `AppSidebarLayout`（默认展开 `204px` / 收缩仅图标 `52px`，内置窄窗自动收缩、无障碍 Tooltip 与键盘方向键导航）、`AppTopTabsLayout`、`AppSplitPaneLayout`、`AppSinglePageLayout` 与 `AppContextBar`，**严禁在窗口内部重复渲染 `WindowFrame` 标题栏的应用名 `<h1>`**。特殊专业工作台（如多栏 IDE、伪终端或节点画布）可配合 `useAppLayout` 按同一套 CSS Token 自行搭建。方形开关、复合搜索框、空状态与业务表单弹窗优先复用 `SquareSwitch`、`SearchBox`、`EmptyState`、`FormModal`、`EnumTag`、`CopyButton` 与 `AppIcon`，详见 [UI 设计规范](ui-design-system.md)。
- **统一宿主级反馈与确认（严禁页内手写提示条/提示弹窗）**：**禁止**在应用页面内手写成功/错误提示横幅（Banner / Alert Strip，如 `.banner`、`.alert` 或任务完成后驻留顶部的 `[×]` 提示条）、页内自建 `FeedbackToast` 或调用 `window.alert` / `confirm`。所有操作结果提示、错误反馈与确认弹窗必须统一使用 `@mistyberry/desktop-sdk` 的 **`useAppFeedback(client?)`**（提供 `tip.*`、`message.*` 及自动解析 `MistyBerryBackendError` 的 `notifyError(err, fallbackMessage)`）或 `client.tip.*` / `client.message.*` 交由桌面宿主层弹出。活跃下载/传输队列仅在传输进行中显示进度条与暂停控制，终态一律触发宿主 Toast 并自动收起已完成项。
- **统一页面切换与防闪烁加载**：窗口内视图/Tab 切换统一使用 `AppPageTransition`（基于内置零依赖合成层动效引擎 `@desktop/ui/motionEngine`，总时长 `<= 220ms`，自动适配 `prefers-reduced-motion: reduce`，详见 [ADR 0039](adr/0039-zero-dependency-motion-engine.md)）；异步加载状态统一通过 `useAppLoading({ delayMs: 100 })` 引用计数控制器驱动 `AppLoadingOverlay`（整窗/容器级）或 `AppLoadingState`（区块级），避免短请求闪屏或并发子请求提前撤掉加载态。
- **强类型 `client.appBackend` 与错误处理**：调用本应用后端优先使用 `client.appBackend` 的 `getJson<T>`、`postJson<T>`、`putJson<T>`、`deleteJson<T>`、`requestBytes`（支持 `Uint8Array` / `ArrayBuffer` 请求体、`timeoutMs` 与 `AbortSignal`）以及支持 `GET` / `POST` 的 `streamSse` 流式生成器（基于 `createStreamTicket` 与 `fetch` 逐帧解析）。非 2xx 响应统一捕获 `MistyBerryBackendError`（或交由 `feedback.notifyError(err, fallback)` 处理），业务逻辑仅按稳定的 `error.code` 分支判断。
- **脱离内核的本地预览调试**：开发态入口可接入 `@mistyberry/desktop-sdk/devtools` 的 `startDesktopPreview()`，利用可折叠浮动调试工具条一键热切换 Light/Dark、6 组预设强调色（默认 `#0067C0`）、`zh-CN` / `en-US` 及 `window` / `widget` 预览模式，并直接预览宿主级浮动的 `feedback.tip` / `feedback.message`、剪贴板、对话框、通知与 `appBackend.request` 模拟回退。

## 实时数据刷新与统一 SSE 推送约束

面向桌面小组件（`widgets`）与全部应用窗口，**除用户主动点击刷新按钮、首次挂载初始化加载以及切回可见态同步外，一切实时数据与状态更新必须通过服务端 SSE 推送获取，严禁后台定时轮询**：

- **严禁后台盲目轮询**：禁止在小组件或应用业务页面中通过 `setInterval` 或成功后递归 `setTimeout` 周期性拉取列表、摘要、监控快照或状态接口。纯本地 UI 倒计时/时钟不得触发网络请求，且须在 `document.hidden` 时暂停刷新；仅允许在初始化请求失败且页面可见时进行有上限的指数退避重试，恢复正常后必须立即停止重试定时器。
- **坚持 Shell 单连接多路复用，禁止小组件自建常驻 SSE**：因系统支持纯 HTTP/1.1 直连（浏览器对同源存在 6 个并发连接上限），由桌面 Shell 维护全局唯一 1 条统一 SSE 连接（`/api/system/events/stream` / `/api/desktop/events/stream`，服务端声明 `X-MistyBerry-Stream-Capabilities: monitor,notification,invalidation`），经 `postMessage` 桥接分发至各窗口与 `:82` 沙箱小组件。独立小组件**严禁**自行建立常驻 `EventSource` 或长连接 SSE；仅在交互式一次性任务流（如 AI 对话输出、构建/容器实时日志）期间使用 `client.appBackend.streamSse`，任务结束或组件卸载时必须立即中止释放。
- **按数据类型接入对应 SSE 通道**：
  1. **高频宿主机监控遥测**：统一调用 `client.hostMonitor.subscribe(...)` 消费 Shell 转发的 `event: monitor` 帧；切换频率或开关窗口时由 Shell 调用 `POST /api/desktop/events/subscription` 原位更新，不重连 SSE，亦不发起周期性 HTTP 快照轮询（仅在兼容旧内核缺少 `monitor` 能力头时自动降级）。
  2. **站内信与角标**：由 Shell 统一接收 `event: notification` 帧并更新收件箱与未读数，应用通过 SDK 通知订阅接口监听。
  3. **业务数据与小组件状态刷新**：订阅 `client.on("data-invalidated", ...)`（消费内核推送的 `data.changed` 与纯内存节流 `event: invalidate` 帧）：
     - 独立 `.mbpkg` 后端通过 `/api/apps/<appId>/...` 完成 2xx 写请求（`POST`/`PUT`/`PATCH`/`DELETE`）后，内核写代理自动按账号隔离并节流推送 `app.<appId>.changed`；小组件监听 `resource.startsWith("app.<appId>")` 即可按需同步，无需额外声明 `events.bus` 能力；
     - AI 调用与配额变动由内核按 2 秒合并窗口推送 `ai.usage`；其他跨应用持久化事件按 `KernelEventBus` 授权主题推送。
- **可见性感知与卸载清理**：小组件与实时视图必须同时监听 `client.widgets.onVisibilityChange`（小组件场景）与 `document.visibilitychange`，在隐藏期间抑制自动刷新，恢复可见时按需同步一次；在 `onBeforeUnmount` 中释放全部事件监听与异步请求。

## 运行环境与国际化

| 场景 | 必须验证 |
| --- | --- |
| HTTPS 与受控 HTTP | 分别测试 Shell 和跨源 iframe。严禁裸调 `crypto.randomUUID()`、`crypto.subtle` 与 `navigator.clipboard.writeText`，统一使用 SDK 导出的 `createFallbackUuid` 与 `copyTextToClipboard`。复制失败允许手工复制并显示提示。加密能力不可用时明确停用相关功能，不得用弱随机数或明文替代 |
| 存储 | 安全上下文优先 OPFS SQLite，初始化失败或不可用时降级 IndexedDB 或内存（可复用 `useDesktopStorage`）。校验账号隔离、服务端同步、重新登录恢复和写入失败提示 |
| 多语言与插值 | 默认 `zh-CN`，同时维护 `en-US`。标签、对话框、校验、错误、空状态、折叠按钮与图标辅助技术可读名称全部使用 `createTranslator` 生成的 `t(...)`，动态参数使用类型安全占位符插值 `t("key", { count })`。用户输入、技术标识与原始日志保留原文 |
| 时间与数字 | 优先使用 `useDesktopFormatters()`（或绑定当前 `locale` 的 `Intl.NumberFormat` 及绑定当前 `timeZoneId` 的 `Intl.DateTimeFormat`）。跨时区、夏令时与切换后已经打开的窗口必须验证。禁止把浏览器默认时区当作桌面偏好 |
| 隐私与交互 | `PresenceSampler` 不记录具体键值。双主题、标准布局、键盘顺序、焦点恢复、缩放、动效与对比度遵循 [UI 设计规范](ui-design-system.md) |

`@mistyberry/desktop-sdk` 提供 `copyTextToClipboard`，调用方必须处理返回的失败状态。其他缺失能力先通过 [SDK 版本流程](sdk.md)补全公开契约（详见 [ADR 0036](adr/0036-sdk-layout-motion-and-ecosystem-v2.md)）。禁止假定 Shell 的全局兼容补丁自动覆盖独立应用。

## 表格首屏加载

桌面 SDK `1.2.0+` 的 [Grid 代理](../web/packages/ui/src/grid/api.ts)将 `proxyConfig.autoLoad` 设为 `false`。使用 `useVbenVxeGrid` 时，应用负责首次查询。仅设置 `autoLoad: true` 或在父组件中等待一次 `nextTick()`，可能在侧栏布局、权限或条件分支就绪前错过首次渲染。

- **从接口读取列表**。在授权就绪后渲染表格，通过表格组件的 `@vue:mounted` 调用 `query()` 或 `reload()`。条件渲染的每个标签页分别处理。参考[备份包与方案](../apps/system/host-backup/web/src/components/BackupWorkspace.vue)。
- **先加载目录，再显示表格**。请求完成和表格挂载两条路径都检查另一方是否已就绪。复用已加载的目录，避免重复请求。参考[终端主机列表](../apps/system/host-terminal/web/src/App.vue)。
- **实时订阅**。订阅建立后若尚无数据，主动请求首个快照。切换查询、撤销权限或收到新帧后，丢弃失效请求的返回值。参考[资源监控](../apps/system/host-monitor/web/src/host-monitor/HostMonitorApp.vue)。

验收时从开始菜单打开应用，等待实际数据行或经接口确认的空结果。小组件在线、导航计数和表头出现都不足以证明表格已加载。见[桌面首屏验收](testing.md#桌面首屏验收)。

## 提交前检查

执行[测试矩阵](testing.md)中对应的工作区与独立应用检查（在 `web/` 运行 `pnpm typecheck`、`pnpm lint`、`pnpm test`、`pnpm check:ui-messages`、`pnpm test:sdk`，并在受影响独立应用的 `web/` 目录运行 `pnpm install --frozen-lockfile && pnpm build`）。变更公共组件时至少验证 Shell 与一个独立消费应用。附带生效主题、语言、访问协议、窗口尺寸和可复现步骤，截图使用脱敏数据。
