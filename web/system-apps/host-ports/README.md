# MistyBerry Net（`host-ports`）

宿主机监听端口与进程归属巡检及 `:8082` 独立跨源本地 Web 开发服务预览桌面应用（`@mistyberry/host-ports@1.1.1`），隶属 `MistyBerry.Host` 服务，基于锁定版本 `@mistyberry/desktop-sdk@1.0.208` 制品独立构建，零 `@desktop/*` 宿主私有源码依赖。

## 核心功能

1. **42px 紧凑顶部上下文工具栏**：
   - **多维即时筛选**：复合搜索框（端口号、进程名、命令行、监听地址）、协议筛选（`全部` / `TCP` / `UDP`）、暴露范围筛选（`全部` / `仅本机回环` / `局域网·专网` / `全网卡公网`）及可一键清除的 `PID` 过滤胶囊。
   - **快速端口预览入口**：输入任意本机端口号（如 `3000`、`5173` 或 `5173/docs`）即可直接签发 `:8082` 短期引导票据并在右侧抽屉弹出 Web 预览，无需等待列表刷新。
   - **采样与提权控制**：支持 `手动` / `5s` / `15s` 自动采样刷新，以及短时 Sudo 提权状态倒计时展示与一键退出。
2. **顶部紧凑指标摘要条**：
   - 实时统计总监听数、TCP 监听数、UDP 绑定数、全网卡暴露数、仅本机回环数，并展示 `mistyberry-host-agent` 连接状态与 `:8082` 独立跨源预览源地址徽标。
3. **监听端口主表（`useVbenVxeGrid`）**：
   - 严格遵循组件挂载后（`onMounted`）触发首次查询，展示端口（等宽 `tabular-nums` + `isMistyBerryPort` 核心保护徽标）、协议与状态、监听地址与暴露分级标签、所属进程与可点击筛选 `PID`（未知跨用户进程时提示连接 `mistyberry-host-agent`）、所属用户、命令行与工作目录双行摘要。
   - 紧凑行操作（复用 SDK `.table-row-actions` / `.table-row-action`，直显高频动作，其余收纳至原生 `popover="auto"`「更多」按钮组）：
     - `打开目录`（行内直显）：进程 `workingDirectory` 非空时通过跨应用 Intent 唤起 `local-files`（`reveal-path`）。
     - `结束进程`（行内直显）：弹出紧凑 `FormModal`（`:maximizable="false"`）选择优雅终止 `SIGTERM` 或强制终止 `SIGKILL`；若跨用户进程返回 `403 sudo_elevation_required`，自动调用 `client.sudo.requestElevation` 提权并无缝重试。
     - `更多` 按钮组：
       - `Web 预览`：签发 60 秒短期 AES-256-GCM 票据并在右侧预览抽屉中弹出加载。
       - `新标签打开`：签发最新引导票据并通过 `window.open(ticket.bootstrapUrl, "_blank", "noopener,noreferrer")` 在独立浏览器标签打开。
       - `接口调试`：对 TCP 监听端口通过跨应用 Intent 一键唤起 `api-client`（`{ intent: "debug-http-endpoint", baseUrl: "http://127.0.0.1:<port>" }`）。
       - `反向代理`：通过 `open-proxy-port` 唤起 `host-gateway`，将 TCP 端口号传给 `upstreamPort`。
       - `防火墙规则`：通过跨应用 Intent 唤起 `host-firewall`（`prefill-firewall-port`）预填端口与传输协议。
4. **`:8082` 独立跨源 Web 预览右侧抽屉（Drawer）**：
   - 触发行内 `更多 -> Web 预览`、工具栏 `快速预览` 或跨应用 `preview-port` 意图时从右侧滑出弹出，支持点击遮罩、`Escape` 键或标题栏「关闭」按钮收起并恢复焦点。
   - 标题栏展示目标端口与 `三源隔离 :8082` 安全状态徽标，提供 `新标签打开` 与 `关闭`；抽屉内保留仿浏览器开发者工具地址栏（目标端口切换、相对子路径输入回车跳转、刷新预览、四档响应式视口预设 `自适应 100%` / `桌面 1280px` / `平板 768px` / `手机 390px`）。
5. **跨应用 Intent 协同**：
   - 在启动上下文（`context.params`）及运行期（`client.onWindowOpened`）统一通过 `parseAppIntent` 处理：
     - `focus-port`（`{ port?, pid? }`）：自动收起预览抽屉，带入 `pid` 或 `port` 筛选条件刷新主表并高亮目标端口。
     - `preview-port`（`{ port, path? }`）：签发 `:8082` 引导票据并在右侧预览抽屉弹出加载目标本地服务。

## 清单与权限声明

- 清单文件：[desktop-package.jsonc](desktop-package.jsonc)（`id: "host-ports"`，`menuId: "host.ports"`，`icon: "mistyberry:host-ports"`，`hostPorts: true`，默认窗口 `1260 x 800`，最小窗口 `820 x 520`）
- 格式化配置：[.oxfmtrc.json](.oxfmtrc.json)
- 必选权限：`host.ports/read`
- 可选权限：`host.ports/preview`（签发 `:8082` 本地端口跨源预览票据）、`host.ports/manage`（终止非保护端口归属进程）

## 代码结构

- 应用入口与样式：[src/main.ts](src/main.ts)、[src/App.vue](src/App.vue)、[src/host-ports/HostPortsApp.vue](src/host-ports/HostPortsApp.vue)、[src/host-ports/host-ports.css](src/host-ports/host-ports.css)
- SDK 能力与 Intent 封装：[src/host-ports/api.ts](src/host-ports/api.ts)、[src/host-ports/helpers.ts](src/host-ports/helpers.ts)
- 类型、常量、列与权限定义：[src/host-ports/definitions/types.ts](src/host-ports/definitions/types.ts)、[src/host-ports/definitions/constants.ts](src/host-ports/definitions/constants.ts)、[src/host-ports/definitions/columns.ts](src/host-ports/definitions/columns.ts)、[src/host-ports/definitions/permissions.ts](src/host-ports/definitions/permissions.ts)
- 界面组件：
  - [src/host-ports/components/PortsTopToolbar.vue](src/host-ports/components/PortsTopToolbar.vue)
  - [src/host-ports/components/PortsMetricsStrip.vue](src/host-ports/components/PortsMetricsStrip.vue)
  - [src/host-ports/components/PortsGridWorkspace.vue](src/host-ports/components/PortsGridWorkspace.vue)
  - [src/host-ports/components/PortPreviewWorkspace.vue](src/host-ports/components/PortPreviewWorkspace.vue)
  - [src/host-ports/components/PortTerminateModal.vue](src/host-ports/components/PortTerminateModal.vue)
- 单元测试：[src/host-ports.test.ts](src/host-ports.test.ts)

## 本地开发与验证命令

在模块根目录执行：

```bash
corepack pnpm install --frozen-lockfile
corepack pnpm format
corepack pnpm format:check
corepack pnpm lint
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```
