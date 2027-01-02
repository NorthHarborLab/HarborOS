# MistyBerry 桌面模块 SDK（`@mistyberry/desktop-sdk`）

当前基线版本为 **`3.0.0`**。现行架构契约、版本兼容矩阵与决策见 [SDK 契约](../../../docs/sdk.md)、[软件包生命周期（`.mbpkg` + `manifest.json`）](../../../docs/packaging.md)、[前端规范](../../../docs/frontend.md)、[UI 视觉设计规范](../../../docs/ui-design-system.md)、[ADR 0036](../../../docs/adr/0036-sdk-layout-motion-and-ecosystem-v2.md) 与 [ADR 0039](../../../docs/adr/0039-zero-dependency-motion-engine.md)。

`@mistyberry/desktop-sdk` 是 `MistyBerry Desktop` 宿主外壳（`:81`）与所有 `.mbpkg` 软件包前端（`:82` 只读静态沙箱 / `:83` 本地预览代理）之间的唯一版本化契约边界。正式应用在各自 `web/vendor/mistyberry-desktop-sdk-3.0.0.tgz` 固定归档，通过 `pnpm-lock.yaml` 锁定依赖，并配合项目根目录 `manifest.json` 与 `mistyberry-packager` 构建签名生成 `.mbpkg` 安装包（历史 `desktop-package` CLI 与 `manifest.mjs` 仅保留作独立前端工具链向后兼容，新软件包统一使用 `.mbpkg` + `manifest.json` 规范）。

---

## 1. 快速开始与生命周期门面（`1.6.1`）

推荐独立应用优先使用 `useMistyBerryDesktop` + `createAppClient` + `useAppFeedback`：

```vue
<script setup lang="ts">
import { ref } from "vue";
import {
  AppSidebarLayout,
  SearchBox,
  createAppClient,
  createTranslator,
  useAppFeedback,
  useAppLoading,
  useMistyBerryDesktop,
  type AppNavItem,
} from "@mistyberry/desktop-sdk";
import "@mistyberry/desktop-sdk/theme.css";

const t = createTranslator({
  overview: { "zh-CN": "概览", "en-US": "Overview" },
  logs: { "zh-CN": "日志", "en-US": "Logs" },
  loadedCount: { "zh-CN": "共 {count} 条记录", "en-US": "{count} records" },
});

const client = createAppClient();
const { isReady } = useMistyBerryDesktop({ client });
const feedback = useAppFeedback(client);
const loading = useAppLoading({ delayMs: 100 });

const activeTab = ref("overview");
const keyword = ref("");
const navItems: AppNavItem[] = [
  { id: "overview", label: t("overview"), icon: "lucide:activity" },
  { id: "logs", label: t("logs"), icon: "lucide:history", badge: 3 },
];

async function refresh() {
  try {
    const data = await loading.withLoading(() =>
      client.appBackend.getJson<{ total: number }>("/summary"),
    );
    await feedback.tip.success(t("loadedCount", { count: data.total }));
  } catch (error) {
    await feedback.notifyError(error);
  }
}
</script>

<template>
  <AppSidebarLayout
    v-if="isReady"
    v-model="activeTab"
    :items="navItems"
    persistence-key="demo-sidebar"
    :loading="loading.visible.value"
  >
    <template #toolbar>
      <SearchBox v-model="keyword" compact @search="refresh" />
    </template>
    <div>...</div>
  </AppSidebarLayout>
</template>
```

- **`createAppClient(options?)` vs `createDesktopClient(options?)`**：
  - `createAppClient` 是面向第三方与通用 `.mbpkg` 开发者的精简公开门面，仅暴露通用应用能力（`appBackend`、`storage`、`window`、`dialogs`、`clipboard`、`intents`、`fileHandlers`、`widgets`、`tasks`、`commands`、`buckets`、`tip`、`message`、`notifications`、`reminders`、`theme`、`locale`、`timeZone` 等），隐藏 20+ 系统私有管理接口。
  - `createDesktopClient` 保持 100% 向后兼容，供 22 项受保护系统包继续使用。
- **`useMistyBerryDesktop(options?)`**：自动完成客户端初始化、`bindModuleTheme()` 订阅、`client.ready()` 握手、`window-opened` 监听、响应式 `context` / `params` / `mode` / `isWidget` / `locale` / `timeZone` / `isReady` / `error` 暴露以及组件卸载清理；配套提供 `useWindowIntent` 与 `useDesktopStorage`。
- **`useAppFeedback(client?)`（强制宿主级反馈）**：严禁在应用页面内手写成功/错误提示横幅（`.banner` / `.alert`）、自建页内 `FeedbackToast` 或调用 `window.alert` / `confirm`；所有操作提示、异常反馈与确认弹窗必须统一通过 `useAppFeedback`（`tip.*`、`message.*`、`notifyError`）交由桌面宿主层渲染。

---

## 2. 标准布局、页面过渡与整体加载态

可在根入口 `@mistyberry/desktop-sdk`、`@mistyberry/desktop-sdk/ui/layout` 或 `@mistyberry/desktop-sdk/ui/*.vue` 按需导入：

- **`AppSidebarLayout`**：主推左右垂直 Tab 布局，默认展开 `204px`、**可收缩仅图标模式（Collapsible Icon-Only Rail）`52px`**，支持 `v-model`、`v-model:collapsed`、`persistenceKey`、`autoCollapseWidth`（默认 `640px` 窄窗自动收缩）、`>= 36×36px` WCAG 命中区、双语 Tooltip / `aria-label`、键盘 `ArrowUp` / `ArrowDown` / `Home` / `End` 导航、左侧 `3px × 16px` `--accent` 药丸指示条（仅合成层 `transform` 过渡）以及右侧无重复 `<h1>` 双标题的 `#toolbar` 插槽。
- **`AppTopTabsLayout`**：顶部 `40px–44px` 紧凑水平标签栏 + `#actions` 插槽 + 内容区。
- **`AppSplitPaneLayout`**：主从双栏列表-详情布局（`collapseBreakpoint` 默认 `600px` 窄窗自动折叠为单列切换视图）。
- **`AppSinglePageLayout` + `AppContextBar`**：单页紧凑工作台与 `#left` / `#center` / `#right` 上下文工具栏。
- **`useAppLayout`**：无头布局控制器，支持专业工作台按同一套 CSS Token 自由搭建。
- **`AppPageTransition`**：基于内置零依赖合成层动效引擎（`@desktop/ui/motionEngine`，`1.2.1` 起移除 `gsap` 依赖）与 `prefersReducedMotion()` 的页面切换过渡（`direction?: "vertical" | "horizontal" | "fade"`，离场 `100ms power2.in`、入场 `180ms power3.out`，总时长 `<= 220ms`，快速切换可立即中断并自动 `clearProps`）。
- **`useAppLoading` + `AppLoadingOverlay` + `AppLoadingState`**：支持并发引用计数与默认 `100ms` 防闪烁延迟的加载控制器与双模无障碍加载组件。
- **合规原子组件**：`SquareSwitch`（`18×18px` 方形开关同行左对齐）、`SearchBox`（外层唯一边框与 `:focus-within` 复合搜索框）、`EmptyState`、`AppIcon`、`FormModal`、`EnumTag`、`CopyButton`、`MotionTransition`、`DatePicker`、`DateRangePicker`、`TimeZoneSelect`、`CronExpressionInput`、`BucketPickerModal` 与 `@mistyberry/desktop-sdk/ui/grid`（`useVbenVxeGrid`）。

---

### 应用绘制标题栏（1.3.0）

握手后先检查 `context.windowFrame`。缺少该值时沿用桌面标题栏。仅当应用已准备好提供关闭入口时才隐藏系统控件。可用 SDK 的 `WindowControls` 组件绑定窗口操作。

```ts
if (context.windowFrame) {
  const stop = client.window.onFrameChanged(renderFrame)
  renderFrame(await client.window.setFrame({ header: false, compactSize: { width: 600, height: 56 } }))
  // 卸载时执行 stop()
}
```

省略 `compactSize` 回到常规尺寸，传入 `{ header: true }` 恢复系统标题栏。调用 `minimize()`、`maximize()`、`restore()`、`moveBy(dx, dy)` 和 `close()` 仅作用于当前窗口。根据状态的 `header`、`compact`、`maximized` 切换界面，用户可从任务栏恢复标题栏。窗口关闭仍由桌面处理未保存确认。

## 3. 强类型 `client.appBackend` 与双语格式化

- **`client.appBackend`**：
  - `getJson<T>(path, options?)`、`postJson<T>(path, body?, options?)`、`putJson<T>(path, body?, options?)`、`deleteJson<T>(path, options?)`
  - `requestBytes(pathOrInput, options?)`（支持 `Uint8Array` / `ArrayBuffer` 二进制请求体与二进制响应）
  - `streamSse<T>(path, options?)`（基于 `createStreamTicket` + `fetch` 流逐帧解析标准 SSE，支持 `GET` 与 `POST`）
  - 全面支持 `timeoutMs`、`signal?: AbortSignal`，非 2xx 自动抛出包含 `status`、`code`、`message` 的 `MistyBerryBackendError`。
- **国际化与纯 HTTP 兼容**：
  - `createTranslator` 支持无参 `t("key")` 与类型安全占位符插值 `t("key", { count: 5 })`。
  - `useDesktopFormatters()` 提供响应式绑定当前桌面 `locale` 与 `timeZone` 的 `Intl` 数字、百分比、货币、日期时间与相对时间格式化。
  - 纯 HTTP（`!window.isSecureContext`）下统一使用 `createFallbackUuid` 与 `copyTextToClipboard`，严禁裸调 `crypto.randomUUID()` 或 `navigator.clipboard.writeText`。

---

## 4. 本地开发预览（`@mistyberry/desktop-sdk/devtools`）

`startDesktopPreview` 默认采用 `#0067C0` Windows 蓝强调色，提供可折叠浮动调试工具条（一键热切换 Light/Dark、6 组预设强调色、`zh-CN` / `en-US`、`window` / `widget` 模式），内置宿主级浮动 `feedback.tip` / `feedback.message` 预览渲染以及 `clipboard.*`、`dialogs.*`、`notifications.*`、`appBackend.request` 友好模拟回退。

---

## 5. 构建与核验

在 `web/` 目录执行：

```bash
pnpm typecheck
pnpm lint
pnpm test
node scripts/build-sdk.mjs
pnpm test:sdk
```

构建产物位于 `web/.artifacts/sdk/mistyberry-desktop-sdk-3.0.0.tgz`（正式跨层导出统一执行仓库根目录 `bash scripts/sdk/export-sdk-artifacts.sh` 写入 `.artifacts/sdk/npm/`，同名同版本归档严格不可变，保留既有 `1.2.0` 归档）。

### 桌面浮动工具栏（1.4.0）

普通无标题栏窗口先检查 `context.windowToolbar`。调用 `client.window.setToolbar(items)` 替换工具栏，传入空数组移除。每项有唯一的 id、title、本地图标名 icon，可选 label、pressed 及一层 menu（id 和 title）。最多 8 个按钮，每个菜单最多 32 项。使用 `client.commands.onExecute` 接收所属窗口的命令。桌面负责移动、固定、隐藏及最小化时的可见性。旧 Shell 可继续在应用内绘制。

### 跨窗口拖动（1.5.0）

无标题栏应用可在 `context.windowDrag` 为真时调用 `client.window.drag({phase, pointerId, screenX, screenY, x, y})`。坐标使用整数 CSS 像素，`x` 和 `y` 是最初按下时的应用内位置。主指针按下时发送 `prepare`，确认属于窗口拖动后按帧发送 `move`，抬起时发送 `finish`，不移动时发送 `cancel`。屏幕坐标取对应事件的当前位置。Shell 可以接续越过应用边界的输入，只移动该窗口，不回传桌面指针信息。旧桌面使用 `moveBy`。
