# MistyBerry Resources（`host-monitor`）

宿主机实时资源监控、进程调度与开机自启管理独立桌面应用（`@mistyberry/host-monitor` / `1.3.8`），隶属 `MistyBerry.Host` 服务管理模块，基于 `@mistyberry/host-monitor@1.3.8` 固定版本制品构建，不引用桌面宿主私有源码。

## 桌面资源监控

在桌面空白处右键选择「添加小组件 → 资源监控」，或用 MistyBerry Resources 顶栏的小组件按钮确认添加。每个布局只保留一张。拖动标题栏移动，拖动左下角或右下角缩放。两角不显示图标，鼠标移到角落时会变成斜向缩放指针。默认占 3 × 2 格，最小 2 × 2，最大 6 × 4。点击标题栏或展开按钮查看趋势、内存、磁盘与各网卡速率，再次点击即可收起。鼠标移入或移出不会改变详情的显示状态。点击 CPU、内存、磁盘或网络可以进入相应性能视图。按 Esc 或点击外部关闭详情，从卡片菜单移除小组件。

[资源卡片](src/host-monitor/components/ResourceWidget.vue) 和详情使用 SDK 的只读硬件摘要。Shell 在订阅时立即开始采样，无需等待事件流首帧。仅显示卡片时每 2 秒采样，MistyBerry Resources 打开后使用主窗口的频率和暂停状态。主窗口的进程、性能和用户视图消费同一条推送流，筛选或排序会更新订阅。断线时显示连接状态，由系统恢复推送。主窗口打开后若尚未收到首帧，会主动请求一次快照。实时数据先到时丢弃迟到的初始响应。手动刷新可再读取一次快照。启动项按需读取，收到相关变更时更新。详见[小组件接口](../../../../web/packages/module-sdk/README.md)。

## 功能与四大核心视图

1. **顶部 42px 实时状态控制栏 + 左侧可折叠导航轨**：
   - 顶栏实时展示整机 CPU 利用率、内存占用率与活跃网卡总上下行速率徽标（支持一键跳转对应硬件性能视图）、全局复合搜索框、Sudo 提权状态与倒计时、等宽采样间隔按钮（1、2、5 秒）、暂停 / 继续（保留上次间隔，按住键盘 `Ctrl` / `Pause` 仍可临时冻结）及立即刷新按钮。
   - 左侧导航栏支持展开与紧凑图标轨折叠切换，覆盖 `进程`、`性能`、`用户`、`启动应用` 四大视图。
2. **进程（Processes）与跨应用联动**：
   - 基于 `useVbenVxeGrid`（组件挂载后首载），支持按 **CPU %**、**内存 (RSS)**、**磁盘读写速率**、**PID**、**进程名称**、**线程数** 双向排序，并支持按运行状态（全部 / 运行中 / 睡眠 / 僵尸）与宿主机用户筛选。
   - CPU、内存与磁盘读写单元格采用明暗双模语义 Token 微透明度热力底色。
   - 名称列优先展示运行时托管的程序或脚本名，悬停或打开详情查看命令行。常用操作为「详情」和「结束任务」，端口、目录、优先级及强制结束收在「更多」。两种结束方式均需确认，未获管理权限时隐藏写操作。
   - 原生文字行操作（`.table-row-actions`）与右侧进程详情抽屉（`ProcessDetailDrawer`）联动操作：
     - `详情`：打开右侧只读详情抽屉（`client.hostMonitor.processDetail(pid)`），展示完整命令行、可执行文件路径、工作目录 `cwd`、关联 `systemd` 服务单元、打开文件句柄数 FD、常驻/虚拟/共享内存、累计 CPU 时长与启动时间。
     - `查看监听端口`：通过跨应用 Intent 唤起 `host-ports`（`{ intent: "focus-port", pid }`），聚焦定位该进程绑定的监听套接字。
     - `打开所在目录`：当进程详情 `cwd` 或可执行文件 `executablePath` 所在父目录非空时可用，通过跨应用 Intent 唤起 `local-files`（`{ intent: "reveal-path", path: targetDir }`）直接进入该进程工作目录或程序目录。
     - `优先级`：紧凑 `FormModal`（`:maximizable="false"`）调整 Linux `nice` 调度值（5 档预设或 `-20..19` 精确滑块）。
     - `结束任务`（`SIGTERM`）与 `强制结束`（`SIGKILL` 二次确认弹窗）：自动识别 `isProtected: true` 核心系统与 MistyBerry 守护进程并禁用防自杀操作；遇到跨用户进程返回 `403 sudo_elevation_required` 时自动唤起 `client.sudo.requestElevation` 提权后无缝重试。
3. **性能（Performance）**：
   - 前端保留最近 60 秒内最多 60 个真实采样点，按时间戳定位并限制曲线不超出相邻采样值范围，使用纯语义 CSS Token 与 `currentColor` SVG 绘制平滑 60 秒实时滚动面积图。
   - 左侧硬件分项子列表（每项带实时微型 SVG 缩略波形）：**CPU**、**内存**、**GPU**、**温度**、每块物理**磁盘**和可见的**网卡**。
   - **温度与 GPU**：HostAgent 从 Linux hwmon 读取温度，缺失时尝试 thermal zone。DRM 显卡显示设备、驱动、温度及可用的忙碌百分比和显存。未公开的读数显示为「—」。连接旧版代理且允许本地降级时，Linux 工作台用自身权限从本机 sysfs 补齐温度、显卡和网卡硬件标记。小组件只补网卡，不读取传感器。工作台与宿主机设备视图不一致时应同步升级 HostAgent。
   - **CPU 面板**：支持右上角一键切换 **“总体利用率大图”** 与 **“逻辑处理器多核并行波形网格（`CPU 0` .. `CPU N-1`）”**，下方展示频率、负载均衡（`1m / 5m / 15m`）、进程/线程数、每秒上下文切换与中断数、正常运行时间（`天:时:分:秒`）及核心拓扑。
   - **内存面板**：60 秒趋势图 + **水平内存组成比例条**（使用中 / 缓冲区 Buffers / 页缓存 Cached / 空闲 Free 悬停提示精确字节与占比）及可用内存、共享内存、已提交 Swap 明细。
   - **磁盘面板**：读写速率双曲线 + 活动时间曲线、读写 IOPS、物理容量及挂载分区使用率列表。
   - **网络面板**：默认只显示带 sysfs 设备关联的非环回网卡。主窗口保存「显示虚拟网卡」偏好，按环境、账号与应用向同源小组件同步开关。小组件独立启动时仅显示物理网卡，主窗口打开后同步当前偏好。汇总仅计入已启用的非环回接口，开启虚拟网卡可能重复计入转发流量。面板显示收发吞吐（`↓ Rx` / `↑ Tx`）双曲线、IPv4/IPv6、MAC、链路速度、MTU 与累计收发流量包数。
4. **用户（Users）**：
   - 基于 `useVbenVxeGrid` 按宿主机 Linux 用户聚合活跃进程数、总线程数、合计 CPU % 与内存占比；行操作 `查看进程` 一键跳回“进程”视图并自动按该用户名过滤。
5. **启动应用（Startup Apps）**：
   - 基于 `useVbenVxeGrid` 对接 `startupItems()` 与 `toggleStartup()`，展示宿主机 `systemd` 服务自启状态、运行态、CPU 与内存占用；行操作 `启用自启` / `禁用自启` 自动联动 Sudo 提权。

## 权限与清单边界

- 清单文件：[desktop-package.jsonc](desktop-package.jsonc)（`id: "host-monitor"`，版本 `1.3.8`，`menuId: "host.monitor"`，`hostMonitor: true`，默认窗口 `1220 x 780`，最小 `920 x 600`）
- SDK 制品：[mistyberry-desktop-sdk-1.2.3.tgz](vendor/mistyberry-desktop-sdk-1.2.3.tgz)
- 格式化配置：[.oxfmtrc.json](.oxfmtrc.json)
- 必选权限：`host.monitor/read`
- 可选权限：`host.monitor/manage`（配合 `client.sudo` 短时提权控制跨用户进程与 `systemd` 自启单元）

## 代码结构

- 应用入口与样式：[src/main.ts](src/main.ts)、[src/App.vue](src/App.vue)、[src/host-monitor/HostMonitorApp.vue](src/host-monitor/HostMonitorApp.vue)、[src/host-monitor/host-monitor.css](src/host-monitor/host-monitor.css)
- SDK API 与环形图表引擎：[src/host-monitor/api.ts](src/host-monitor/api.ts)、[src/host-monitor/telemetry.ts](src/host-monitor/telemetry.ts)、[src/host-monitor/helpers.ts](src/host-monitor/helpers.ts)
- 类型、常量、列与权限定义：[src/host-monitor/definitions/types.ts](src/host-monitor/definitions/types.ts)、[src/host-monitor/definitions/constants.ts](src/host-monitor/definitions/constants.ts)、[src/host-monitor/definitions/columns.ts](src/host-monitor/definitions/columns.ts)、[src/host-monitor/definitions/permissions.ts](src/host-monitor/definitions/permissions.ts)
- 视图与交互组件：
  - [src/host-monitor/components/MonitorTopToolbar.vue](src/host-monitor/components/MonitorTopToolbar.vue)
  - [主视图与侧栏导航](src/host-monitor/HostMonitorApp.vue) 使用 SDK 的 `AppSidebarLayout`。
  - [src/host-monitor/components/ProcessesWorkspace.vue](src/host-monitor/components/ProcessesWorkspace.vue)
  - [src/host-monitor/components/ProcessDetailDrawer.vue](src/host-monitor/components/ProcessDetailDrawer.vue)
  - [src/host-monitor/components/ProcessTerminateModal.vue](src/host-monitor/components/ProcessTerminateModal.vue)
  - [src/host-monitor/components/ProcessPriorityModal.vue](src/host-monitor/components/ProcessPriorityModal.vue)
  - [src/host-monitor/components/PerformanceWorkspace.vue](src/host-monitor/components/PerformanceWorkspace.vue) 与 [SensorPanel.vue](src/host-monitor/components/SensorPanel.vue)
  - [src/host-monitor/components/SvgTrendChart.vue](src/host-monitor/components/SvgTrendChart.vue)
  - [src/host-monitor/components/UsersWorkspace.vue](src/host-monitor/components/UsersWorkspace.vue)
  - [src/host-monitor/components/StartupWorkspace.vue](src/host-monitor/components/StartupWorkspace.vue)
- 单元测试：[src/host-monitor.test.ts](src/host-monitor.test.ts)

## 本地开发与验证命令

在 `src/services/MistyBerry.Host/management/host-monitor` 目录执行：

```bash
corepack pnpm install --frozen-lockfile
corepack pnpm format:check
corepack pnpm lint
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```
