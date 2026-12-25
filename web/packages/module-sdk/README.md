# 桌面模块 SDK（`@harbor/desktop-sdk`）

当前仓库 SDK 源码版本见 [package.json](package.json)，30 个仓内独立应用分别在 `vendor/` 固定 SDK 归档，用 `pnpm-lock.yaml` 锁定依赖。`@harbor/desktop-sdk` 是 `Harbor Desktop` 宿主与独立应用之间的唯一版本化边界，打包发布编译后的 JavaScript、TypeScript 类型声明、共享 Vue 3 组件、主题样式表与打包 CLI；具体业务页面不属于 SDK，消费工程无需接入桌面 workspace。

1.0.212 新增通用逻辑桶访问能力 `bucketStorage: "app-dir" | "full"`、强类型客户端 `client.buckets` 以及共享选择弹窗组件 `@harbor/desktop-sdk/ui/BucketPickerModal.vue`：`app-dir` 模式由 Shell 强制将操作隔离到 `appScope = <appId>` 子空间，禁止跨应用目录访问和跨卷宿主机直传；`full` 模式（供 `local-files` 等文件管理器使用）开放完整桶浏览、分片续传、Range 206 媒体流票据、即时 ZIP 下载票据、短期分享链接与 `local <-> bucket` 服务端直传。`storageManagement` 枚举收口为 `"local-files" | "object-storage"`，并正式退役 `storage-files`、`storage-providers`、`storage-buckets`。

1.0.207 的[清单校验](src/manifest.mjs)允许 [Harbor Info](../../applications/harbor-info/README.md)（`harbor-info`）在同时声明 `systemStatus: true` 和 `identityAdministration: "security"` 时，将 `identity.security/read` 放入 `optionalPermissions`。服务状态可单独查看，编辑安全策略还需 `identity.security/edit` 与字段授权。`identityAdministration` 仅支持 `security`。打包器拒绝已合并的旧应用 ID。

用户管理声明 `userManagement: true` 和入口权限 `identity.person/read`。调用 `client.users.sessions` 或 `client.users.devices` 时必传 `accountId`、`page` 和 `pageSize`。查询和导出分别受 `identity.session/read`、`identity.device/read` 的字段授权约束。`revokeSession(id)` 与 `revokeDevice(id)` 使用记录 ID 和对应资源的 `revoke` 权限。

`desktop-package.jsonc` 的 `icon` 字段支持 `lucide:<kebab-name>`、专属图形图标 `harbor:<app-id>` 以及包内相对路径 `.svg` / `.png` / `.webp` 图片文件，打包 CLI 会自动校验资源存在性与路径安全性。

`client.hostLadder` 对应系统应用代理与分流管理，需声明 `hostLadder: true` 和 `host.ladder/read`。编辑、诊断与发布分别检查 manage、inspect 和 network 权限。

## 公共导入入口

```ts
import { createDesktopClient, type DesktopContext } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@harbor/desktop-sdk/ui/grid";
import "@harbor/desktop-sdk/theme.css";
```

导出的 Vue SFC 由消费模块自身的 Vue / Vite 工具链编译；发布归档内的所有运行时与类型依赖必须完全闭合，禁止残留 `@desktop/*` 宿主内部别名或 `workspace:*` 引用。权威导出清单以 [src/index.ts](src/index.ts) 与 [package.json](package.json) 为准。

### 日期与区间

1.0.208 提供 [DatePicker](../ui/src/DatePicker.vue) 和 [DateRangePicker](../ui/src/DateRangePicker.vue)。根入口按需加载组件，也可以直接导入 `@harbor/desktop-sdk/ui/DatePicker.vue` 和 `@harbor/desktop-sdk/ui/DateRangePicker.vue`。

```vue
<script setup lang="ts">
import { ref } from "vue";
import { DatePicker, DateRangePicker, type DateRange } from "@harbor/desktop-sdk";
import "@harbor/desktop-sdk/theme.css";

const reminder = ref("");
const period = ref<DateRange>(["", ""]);
</script>

<template>
  <DatePicker v-model="reminder" mode="datetime" aria-label="提醒时间" />
  <DateRangePicker v-model="period" aria-label="查询日期" />
</template>
```

区间也可以分别绑定 `v-model:start` 和 `v-model:end`。默认值格式为 `YYYY-MM-DD`，启用 `mode="datetime"` 或 `enableTime` 后使用 `YYYY-MM-DDTHH:mm`，由调用方按业务时区转换。点击输入框打开日历，第二次选日提交区间。带时间时点击「确定」提交。清空返回空字符串，Esc 放弃临时选择。可选参数见 [calendarPicker.ts](../ui/src/calendarPicker.ts)。

## 桌面小组件

公共客户端类型为 `DesktopWidgetClient` 和 `DesktopHostMonitorClient`。应用包可在 `desktop-package.jsonc` 的 `widgets` 数组声明最多 16 个小组件。每项提供唯一的 `id`、`name`、`icon` 和 `minSize`、`defaultSize`、`maxSize`，尺寸以 `{ columns, rows }` 表示，两个方向各为 1 至 12 的整数且最小值 ≤ 初始值 ≤ 最大值。可选的 `popover` 使用像素宽高，宽度 240 至 960，高度 180 至 960。卡片与浮层复用应用入口，各自独立握手。

从 SDK 1.0.189 起，每个小组件可单独声明 `contentOnly: true`。省略或设为 `false` 时保留标准卡片。开启后，桌面隐藏标题栏、展开和菜单按钮，不绘制卡片底色、边框或阴影，iframe 使用整个可用区域。上沿悬停或键盘聚焦时显示拖动柄，点击可管理组件。详情浮层仍保留标题和关闭按钮。安装前需同步升级支持此字段的软件包服务（`Harbor.Packages`）、身份服务和桌面 Shell。

从 SDK 1.0.190 起，`snapToGrid` 控制拖动时是否吸附网格。省略或设为 `true` 时按格放置，其他图标和小组件会避让。设为 `false` 时，拖动标题栏或纯内容模式的上沿拖动柄可按像素移动，松手后保存位置。自由摆放的小组件可以覆盖图标和其他小组件，窗口缩小时会限制在桌面可用范围内。该选项独立于 `contentOnly`，尺寸仍按格数设置。安装前需要支持该字段的软件包服务（`Harbor.Packages`）、身份服务和桌面 Shell。

下面的聊天气泡大小固定为一格，可以自由拖动。

```json
{
  "id": "chat-notices",
  "name": "Harbor Chat",
  "icon": "lucide:messages-square",
  "contentOnly": true,
  "snapToGrid": false,
  "minSize": { "columns": 1, "rows": 1 },
  "defaultSize": { "columns": 1, "rows": 1 },
  "maxSize": { "columns": 1, "rows": 1 },
  "popover": { "width": 286, "height": 180 }
}
```

在 `context.mode === "widget"` 时，让 iframe 内的 `html`、`body` 和应用根容器背景透明。用带可访问名称的按钮绘制气泡，并在点击时调用 `client.widgets.openApp()`。保持 `widget-popover` 与普通窗口各自的背景和布局。

以下示例对应 Harbor Resources。

```ts
const client = createDesktopClient();
const context = await client.ready();
if (context.mode === "window") {
  const available = await client.widgets.list();
  // 在用户操作时调用 await client.widgets.add(id) 或 remove(id)，宿主会请求确认。
} else if (context.widget?.id === "resource-monitor") {
  const detail = context.mode === "widget-popover";
  const stop = await client.hostMonitor.subscribe({ interval: 2000 }, (frame) => {
    if (frame.kind === "summary") render(frame.sample, detail);
    if (frame.kind === "status") showStatus(frame.state);
  });
  // 卸载时先 stop()，再 client.destroy()。
}
```

`context.widget` 包含格数和实际可用像素宽高。用 `client.widgets.onResize`、`onVisibilityChange` 订阅尺寸和可见性，返回值用于取消监听。卡片可调用 `openPopover()`、`closePopover()` 或 `openApp(params?)` 打开所属应用。卡片与浮层只能读取授权数据，不开放存储写入、跨应用跳转、进程操作和提权。普通资源变更沿用 `client.dataLinks.subscribe` 和 `subscribeConnection`，由宿主按应用声明和当前权限过滤。

`client.hostMonitor.subscribe(options, listener)` 要求清单声明 `hostMonitor: true` 和 `host.monitor/read`。每个实例只有一个活动订阅，返回的 Promise 解析为取消函数。主窗口可传 `query` 控制进程筛选和排序，`interval` 为 1000、2000、5000 毫秒或 0（暂停）。卡片和浮层不能提交进程查询，只接收 `summary` 与 `status`。主窗口接收 `snapshot` 与 `status`。1.0.178 增加可选的硬件传感器 `sensors` 和网卡 `isPhysical`。小组件摘要的 `networks` 仅含名称、链路状态、环回与硬件标记和实时收发速率。每个桌面标签页复用现有 SSE 连接，按主窗口档位采样，仅有卡片时使用 2000 毫秒。最后一个订阅释放后停止上游采样。监控不占用身份和通知游标，断线后直接接收最新样本，不轮询快照接口。

## 宿主桥接能力

1.0.169 新增工作区隔离任务。`devWorkbench.previewIsolatedAgent(workspaceId, input)` 接收 `DesktopDevIsolatedInput`，包括 16 个随机字节生成的 32 位小写十六进制 runId、引擎 agy 或 codex、指令和 1 至 16 个相对路径。用户核对管理员配置、网络策略和文件清单后，用相同输入和预览版本调用 `runIsolatedAgent(workspaceId, input, revision)`，用 `cancelIsolatedAgent(workspaceId, runId)` 取消。三个操作均需 `dev.project/read`、`dev.project/isolated` 和 `dev.editor/read`。应用不可提交执行命令、凭据或连接参数。仅返回已选文件的文本变更和运行输出。写回需另外核对文件版本并具备编辑器写入权限。

1.0.168 的 `devWorkbench.workspaceContainer` 返回 `DesktopDevContainer`，新增可选的 `transport`。缺失或 `local` 表示本机容器，`ssh` 表示由宿主机解析的远程容器。`host` 为主机名，`root` 始终指本地工作树，远程容器的 `directory` 由管理员单独映射，文件不会与本地自动同步。连接仍调用六参数的 `containerTerminal`，使用最近预览的 `revision`，由 Shell 在签票前后核对目标和权限。远程检查失败会终止连接。应用不能指定主机、连接地址或凭据。

1.0.167 支持 `devWorkbench.extensions(workspaceId, "agy", "hook")` 只读查询。Shell 在请求前后核对 `dev.session/read`、`dev.session/execute`、`dev.session/extensions` 和 `dev.session/agy-hooks`。Codex 的 `dev.session/hooks` 权限独立生效。agy 目录仅提供事件、来源等元数据，`enabled` 表示组配置，`trustStatus` 固定为 `unknown`，不代表命令已获信任或实际执行。agy 钩子不支持启停、安装或移除。

1.0.166 增加 `devWorkbench.extensionLifecycle(workspaceId, engine, kind, name, operation, reviewId)`。操作为 install 或 remove，首次使用 null 预览，回传返回的标识确认，成功后返回 null。仅对 agy 和 Codex 的 mcp 与 plugin 开放。Shell 核对读取、执行、目录、管理和安装权限，目录条目的 lifecycle 指出可申请的操作。install 项尚未安装，不能启停。不得向接口传递命令、路径或凭据。见[受控安装与移除](../../../../src/services/Harbor.DevAgent/README.md#扩展安装与移除)。

1.0.164 增加 `devWorkbench.mergeTeam`，支持同项目团队的本机 Git 合并预览与确认。确认需要本次预览的票据，冲突或无需合并时不提供票据。调用方需要项目读取与管理、会话读取、执行和目标权限，涉及自定义引擎时还需相应权限。

1.0.162 的 `devWorkbench.sessionGoal` 仅对 schedule 接受可选布尔值 offline。显式 true 申请服务端单轮授权。响应必须含预约时间且明确确认该模式。旧版本默认仅提醒，在线自动推进仍取决于窗口内的授权。见[预约推进](../../../../src/services/Harbor.DevAgent/management/dev-workbench/README.md#预约推进)。

1.0.161 增加 `devWorkbench.approveDocument`。工作区和接收模型必须匹配，提交预览引用或明确不提供正文的决定。拒绝本轮仍调用 approveAction。Shell 在发送和接收时确认项目读取、会话读取与执行、自定义 AI、审批及编辑器读取权限。见[文档请求审批](../../../../src/services/Harbor.DevAgent/README.md#文档请求审批)。

1.0.160 增加 [协作审阅](../../../../src/services/Harbor.DevAgent/README.md#协作审阅)。`devWorkbench.createReview` 接受来源、选区、意见及可选邀请。`listReviews` 区分 sent 和 received，仅发起人可按来源筛选。`reviewThread` 打开原文、回复、解决、重开或撤销，写操作必须携带修订号。Shell 在请求前后核对动作，收到的审阅只允许打开和回复。需要目录 40 和配套 Shell。

1.0.159 增加 `devWorkbench.handoffSession`，提交来源引擎、预览选区、模型、独立指令、事件序号及幂等标识。会话详情出现 `segment` 事件后，普通发送和入队应传最后一次已加载的分段序号。首次切换前省略。旧标签页被拒绝时，请重新加载会话并让用户核对目标，不要自行改写序号重试。

1.0.158 增加 `devWorkbench.approveKnowledge`。模型提出检索后，应用通过 projectKnowledge 读取当前知识并交给操作者选择。仅向[审批接口](../../../../src/services/Harbor.DevAgent/README.md#模型请求知识检索)传会话与审批标识、项目、接收模型、预览版本和最多 4 个条目标识，空数组表示不发条目并继续。拒绝使用 approveAction 明确提交 false。

1.0.157 增加 `devWorkbench.workspaceContainer` 和 `containerTerminal`，工作台只提交项目、工作区、预期根目录、预览版本和终端尺寸。Shell 复核[开发容器绑定](../../../../src/services/Harbor.DevAgent/README.md#开发容器)及当前权限，用服务端返回的目标申请容器票据，只向应用返回限定的 WebSocket 地址。

1.0.156 为 `devWorkbench.extensions` 和 `changeExtension` 增加 Codex 专用 hook 类型。Shell 校验 dev.session/hooks、引擎与目录范围，只转发受限元数据。启停沿用账号级两步确认，详见[目录 36](../../../../src/services/Harbor.DevAgent/README.md#codex-钩子)。

1.0.155 增加 `devWorkbench.listWorkflows`、`previewWorkflow` 和 `runWorkflowStep`，需配套 [DevAgent 目录 35](../../../../src/services/Harbor.DevAgent/README.md#项目工作流)。独立应用必须逐次展示并确认步骤。提交只接受名称、版本、序号、会话游标和幂等请求编号。Shell 在调用前后复核会话与编辑器权限，禁止以工作流请求传入正文或工具。

1.0.154 增加 `devWorkbench.changeExtension(workspaceId, engine, kind, name, enabled, reviewId)`，目录条目可携带 manageable。配套 [DevAgent 目录 34](../../../../src/services/Harbor.DevAgent/README.md#账号级扩展变更)。Shell 在请求前后复核 dev.session 的 read、execute、extensions、extensions-manage。首次传 null 返回确认码，确认成功返回 null。应用应在两次调用之间展示全账号影响并要求用户明确确认，失败后刷新。

1.0.153 增加 `devWorkbench.createShare`、`listShares`、`viewShare` 和 `revokeShare`。对接 [DevAgent 目录 33](../../../../src/services/Harbor.DevAgent/README.md#受限分享)。新建只接受已预览的引用、接收账号、有效分钟数和请求编号。方向仅接受 sent 或 received。发件用 dev.share/manage，收件用 dev.share/read。Shell 分别检查调用前后授权、结果编号、列表游标和只读正文边界。

1.0.152 增加 `devWorkbench.mcpTools(workspaceId)`，按需读取[项目 MCP 工具](../../../../src/services/Harbor.DevAgent/README.md#项目-mcp-工具)。每项仅含 name、description、revision。原生创建或直接发送可带 `mcpTool: { name, revision }`。使用 `approveMcp(sessionId, approvalId)` 明确批准一次，拒绝仍使用 approveAction。Shell 在调用前后核对 dev.session 的 read、execute、approve 和 mcp。执行超时或结果不明时应先核对服务收据。

1.0.151 增加 `devWorkbench.extensions(workspaceId, engine, kind)`。engine 仅取 agy 或 codex，kind 仅取 mcp 或 plugin。返回工作区、引擎、类型和条目数组。每条只含 name、transport 和 enabled。Shell 检查目录范围、标识、重复项、通信类型和状态，调用前后均检查 [DevAgent 目录 30](../../../../src/services/Harbor.DevAgent/README.md#本机扩展目录) 的 dev.session/read、execute 和 extensions。单次请求独立超时，不接收任何命令行参数。

1.0.150 增加 devWorkbench.forge(workspaceId, query) 和 writeForge(workspaceId, command)，对接 [DevAgent 目录 29](../../../../src/services/Harbor.DevAgent/README.md#代码托管)。调用方声明 dev.project/read、dev.project/forge，可选 dev.project/forge-write。查询使用 targets、issue、pull、run，编号为字符串，平台原生页不推算总数。写入先 preview，再用相同内容和当次 ticket 调用 confirm。Shell 前后核对授权，拒绝不匹配的仓库、工作区、确认与流水线编号。不要向 iframe 传递平台凭据。

1.0.148 增加 projectTeam(projectId, command)，支持 snapshot、save、pause、resume、clear，服务端返回[项目团队配置和当前版本](../../../../src/services/Harbor.DevAgent/README.md#混合团队)。成员只传 sessionId、workspaceId、engine 和可选的前置成员 after。修改需 revision。1.0.149 允许 advanceGoal 的第六个可选参数 teamRevision 与 automatic 组合。轮次受理时仍须逐次通过服务端版本、权限、目标、依赖、Git 冲突和预算检查。旧 Shell 会拒绝组合请求，不会退回普通会话推进。

1.0.147 的 sessionGoal 支持 [schedule](../../../../src/services/Harbor.DevAgent/README.md#预约推进)，需同时传 revision、expectedSequence 和 delaySeconds。scheduledFor 为服务端预约时刻。scheduled 等待触发，due 表示可尝试推进，missed 表示需要重新核对。首次发言前的预约通知允许 noticeSequence 为 0，打开对应会话即可。自动推进授权仅保存在应用窗口。

1.0.146 扩展[任务通知定位](../../../../src/services/Harbor.DevAgent/README.md#任务通知)。scope 为 notice 时必须传 noticeEventId 字符串，取自当前应用收件箱的消息引用。返回结果中只有这一类查询可提供 noticeSequence，客户端使用它在原会话中定位。

1.0.145 增加 devWorkbench.taskCenter(query)，为[任务中心](../../../../src/services/Harbor.DevAgent/README.md#任务中心)提供授权后的分页结果。查询需指定 page、pageSize、scope、goals 和 custom。Shell 在返回结果前复核申请的全部权限。

1.0.144 增加 devWorkbench.sessionGoal(sessionId, command) 和 advanceGoal(sessionId, clientRequestId, goalRevision, expectedSequence, automatic)。前者管理目标，后者用当前会话发起一轮只读分析。两者均需 dev.session/goal、read 和 execute。请求与停止条件见[会话目标](../../../../src/services/Harbor.DevAgent/README.md#会话目标)。

1.0.143 增加 devWorkbench.projectKnowledge(workspaceId, projectId, command) 以及创建、发送和入队的 knowledge 选项。读取、保存、删除由 Shell 核对项目与工作区，派发只允许项目、版本、目标引擎、模型和有序标识。权限与使用限制见[项目知识](../../../../src/services/Harbor.DevAgent/README.md#项目知识)。

1.0.142 为浏览器报告增加可选 trace。每条只包含预定义 name 与非负整数 micros，按工作进程运行顺序交付，旧版报告可缺省。Shell 核对操作类型、阶段顺序和总时限。详见[运行耗时](../../../../src/services/Harbor.DevAgent/management/dev-workbench/README.md#运行耗时)。

1.0.141 增加 devWorkbench.liveSessionBrowser(sessionId, workspaceId, approvalId, command)，只用于本轮[会话浏览器审批](../../../../src/services/Harbor.DevAgent/README.md#实时浏览器)。首次提交时由 Shell 签票，后续沿用审批号、私有控制标识和序号。会话、工作区、审批号或控制标识不符均拒绝交付。需要 dev.session/read、execute、approve、browser 和 host.ports/preview，自定义 AI 还需 dev.session/custom。

1.0.140 增加 devWorkbench.liveBrowser(workspaceId, clientRequestId, command)，供[实时浏览器](../../../../src/services/Harbor.DevAgent/README.md#实时浏览器)逐条发送已确认命令。仅 start 可附带计划，必须开启截图。Shell 代取票据，后续请求携带私有控制标识和上一条成功响应的序号。每轮检查项目、独立浏览器和端口预览权限。暂停时拒绝携带图片的响应。发生超时或冲突不要重发。

1.0.139 增加 devWorkbench.runBrowser(workspaceId, clientRequestId, plan)，在[独立浏览器](../../../../src/services/Harbor.DevAgent/README.md#独立浏览器)复核后调用。项目与会话的授权独立。Shell 在签票前后和返回报告前检查 dev.project/read、dev.project/browser 和 host.ports/preview，并核对报告的工作区、请求号与步骤。调用者不能自行传入票据。申请超时后不要自动重试。

1.0.138 将原生会话的单轮 browserPreview 扩展到自定义 AI。创建自定义 AI 会话需明确指定支持工具的模型、plan 模式、native、clientRequestId 和消息。续聊还需 expectedSequence。禁止与 workspaceTools 同传或加入待发。自定义 AI 的报告交付还要核对 dev.session/custom。devWorkbench.approveBrowser(sessionId, approvalId, plan) 只接收已复核的端口、路径、步骤、许可的 POST 路径和截图选择。[协议校验](../sdk/src/devWorkbench.ts)拒绝自带票据或任意脚本。[Shell](../../apps/shell/src/features/devWorkbench/bridge.ts)在签票前、签票后及返回报告前复核 dev.session/read、execute、approve、browser 和 host.ports/preview。仅 Shell 取得 Host 签发的票据，返回的 session 和 report 分开处理，常规会话解析不会携带私有报告。详见[本轮浏览器预览](../../../../src/services/Harbor.DevAgent/management/dev-workbench/README.md#本轮浏览器预览)。

1.0.136 新增 devWorkbench.gitCheckpoints、createCheckpoint、previewCheckpoint、restoreCheckpoint 和 deleteCheckpoint。项目所有者需 dev.project/read 与 dev.editor/read，变更还需 dev.session/execute，恢复再检查 dev.editor/write。恢复使用预览返回的文件快照 ID 和版本，删除使用分组 ID。参见[检查点](../../../../src/services/Harbor.DevAgent/management/dev-workbench/README.md#工作区检查点)。

1.0.135 增加 devWorkbench.workspaceTerminal(projectId, workspaceId, expectedRoot, cols, rows)。需要 dev.project/read、host.terminal/read、host.terminal/connect。Shell 根据项目重新加载工作区，核对选定路径后才向 Host 申请普通本地终端，返回由桌面主源生成的单次连接地址。使用此方法不需要声明 hostTerminal，不开放远程主机或提权选项。

1.0.134 允许 dev-workbench 同时声明 devWorkbench 和 devEditor，保留 dev.project/read 必需权限，dev.editor/read 可选。独立代码编辑器继续要求 dev.editor/read。

1.0.133 为自定义 AI 增加 sandbox 模式、previewTask 及 approveAction 的 task 参数。隔离运行和结果回传分别核对预览版本。

1.0.132 增加 previewEdit 和 approveAction 的 editRevision 参数。自定义 AI 编辑需 workspaceTools、accept-edits、dev.editor/write 及逐项确认。

1.0.131 增加自定义 AI 的 workspaceTools 能力和单轮显式选择。发送或排队还需 dev.editor/read、dev.session/approve，服务端逐次复核并等待审批。

1.0.130 增加 custom 引擎与 harbor-ai 协议。发现、创建要求额外的 dev.session/custom、read 和 execute。选择固定模型后以 plan 模式对话，禁止使用项目默认引擎、原生历史、推理强度和加速档代替模型选择。

1.0.129 增加 inspectWorkspaceFile 和 downloadWorkspacePart。检查文件时取得整件和分片摘要，下载指定分片时提交对应摘要。打开前将整件摘要作为 openRevision 重新校验，随后只向 code-studio 发送 open-workspace 意图。均要求 dev.session/read、dev.session/execute 和 dev.editor/read。

1.0.128 增加 inspectAttachment，返回工作表名、压缩包文件名或文档段数、页数。previewAttachment 和轮次引用接受 sheet、word、pdf、archive。工作表用 section、cells 选择单个矩形区域，压缩包用 section 指定文本成员。页码、段落和行号均为从一开始的闭区间。

1.0.127 在 devWorkbench 中新增 listAttachments、beginAttachment、uploadAttachmentPart、completeAttachment、downloadAttachmentPart、cancelAttachment 和 previewAttachment。会话与队列接收最多四项预览后的 attachments 元数据。分片为 256 KiB，附件读写均需会话读取与执行权限。

1.0.126 新增 `client.devWorkbench.previewQuote` 和原生首轮、续聊、入队的 `quotes`。会话引用要求 `dev.session/read` 和 `dev.session/execute`。片段位置为从零起算的 UTF-16 偏移及长度。只传预览返回的引用元数据，每轮最多 4 项，派发时重新校验。

1.0.125 新增 `client.devWorkbench.sourceCandidates` 和 `previewSource`。工作区引用要求 `dev.editor/read` 和 `dev.session/execute`。先选择相对路径及可选的起止行号，检查预览内容，再将返回的 `reference` 加入原生首轮、续聊或待发的 `references` 数组。最多 8 项。引用发生变化时会拒绝派发，需重新预览。目录仅提供条目清单。

1.0.124 新增 `client.devWorkbench.organizeSession` 和 `searchMessages`。整理会话同时需要读取、执行权限和所有权。使用列表或详情中的 `organizationRevision` 逐次提交 `organizationEdits` 允许的单字段修改。消息搜索使用工作区与可选的 `beforeSessionId` 游标，按会话返回首个命中的事件序号和摘要。过滤后当前页可能为空，请以服务端游标判断是否还有结果。

1.0.123 新增 `client.devWorkbench.nativeHistory`、`previewHistory`、`connectHistory` 和 `compactSession`。前三项绑定工作区和引擎，预览仅返回对话文本。导入和分支需提交预览版本，Codex 支持通过 `throughTurnId` 选择分支点。压缩需确认当前事件序号，可能产生推理用量。均要求 `dev.session/execute`，历史操作还要能读取会话。

1.0.122 增加 `client.devWorkbench.turnQueue(sessionId, command)` 和 `dispatchQueuedTurn(sessionId, clientRequestId, queueRevision, expectedSequence)`，要求 `dev.session/execute`。使用 `snapshot` 读取快照，`enqueue`、`up`、`down`、`cancel`、`pause` 和 `resume` 均携带当前版本。队首派发只传标识、版本与事件游标，实际提示词和模型选项以服务端待发记录为准。权限、队列顺序或游标变化后应先核对状态。

1.0.121 增加 `client.devWorkbench.answerInput(sessionId, inputId, answers)` 和 `steerTurn(sessionId, turnId, clientRequestId, prompt)`，两者使用 `dev.session/execute`。问题从会话状态事件 `dev.input.requested` 获取，`dev.input.closed` 关闭对应问题。回答按题目原顺序传二维字符串数组，整组跳过传空数组。引导使用用户消息携带的工作台轮次标识以及单次发送的 32 位小写十六进制标识。宿主和 DevAgent 目录需同步升级。

1.0.120 为研发工作台的 `createSession` 首轮和 `sendTurn` 续聊增加可选 `clientRequestId`。同一逻辑提交使用同一组 32 位小写十六进制字符，续聊可传非负安全整数 `expectedSequence`。两种请求的提示词上限均为 64000 个 UTF-16 代码单元。旧版宿主升级前不应发送这些新参数。`sessionDetail` 的 `turns` 返回轮次、起止序号、状态和时间，旧历史可能为空。

1.0.119 新增 `client.devWorkbench.discoverEngine(workspaceId, engine)`，需 `dev.session/execute`。返回当前工作区的模型、推理强度、模式、输入类型、加速档、技能或命令及额度快照。创建会话和发送轮次可传 `native` 与 `serviceTier`，旧调用无需修改。详见 [研发工作台](../../../../src/services/Harbor.DevAgent/management/dev-workbench/README.md)。

- 客户端封装窗口控制、受控业务 API 调用、权限快照（`permissions`）、本地键值/草稿存储（`storage`）、主题同步、桌面通知与角标、轻量提示反馈、后台任务/文件下载、命令面板注册以及资源生命周期管理。
- `Shell` 将每次桥接调用严格绑定至当前运行实例的 `appId`、登录会话、环境与清单声明能力；模块无法自定义任意 HTTP URL，也无法读取管理员 JWT。
- `permissions.can` / `canView` / `canEdit` 仅用于前端交互显隐，服务端逐请求独立执行权威授权。本地 `storage` 按命名空间隔离并遵守容量与 TTL 约束，禁止写入口令或令牌等敏感认证材料；应用关闭时自动释放已登记的订阅、定时器、Worker 与临时对象 URL。

### 宿主机能力（1.0.169）

在清单中将相应能力设为 `true`，并把读取权限写入 `permissions`。写操作还需在清单声明对应的 `manage` 权限并获得授权。

| 客户端               | 读取权限            | 读取方法                                                                                                       | 管理方法                                                                                                                                                                                                                                                                                                                   |
| -------------------- | ------------------- | -------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `client.hostGateway` | `host.gateway/read` | `overview()`、`renderConfig(engine)`                                                                           | `createSite(input)`、`updateSite(id, input)`、`deleteSite(id, version)`、`generateSelfSigned(input)`、`importCertificate(input)`、`issueAcmeCertificate(input)`、`renewCertificate(id, version?)`、`updateCertificateRenewal(id, input)`、`deleteCertificate(id, version)`、`apply(engine)`（`builtin \| caddy \| nginx`） |
| `client.hostLogs`    | `host.logs/read`    | `sources()`、`query(query?)`、`toolchains()`                                                                   | `host.logs/manage` 和 Sudo 提权后可调用 `backup()`、`cleanup({ retainDays, confirmed: true })`                                                                                                                                                                                                                             |
| `client.hostBackup`  | `host.backup/read`  | `list()`、`listTargets()`、`listPlans()`、`verify(backupId, input?)`、`createDownloadTicket(backupId, input?)` | `browseFs(path?)`、`create(input?)`、`delete(backupId)`、`createPlan(input)`、`updatePlan(planId, input)`、`deletePlan(planId)`、`runPlan(planId)`（TPM 2.0 解封核验/解密同样要求 `host.backup/manage`）                                                                                                                   |

网关 ID 使用字符串，更新站点时在输入中提供数值型 `version`。下载票据中的 `downloadUrl` 已解析到 Shell 的源，可直接下载。跨应用调用可通过 `openAppIntent` 将 `open-proxy-port` 发给 `host-gateway`，将 `open-service-logs` 发给 `host-logs`。

## 跨应用打开窗口

[Shell](../../README.md#桌面操作) 管理左右与四象限六布局磁吸分屏、当前标签页的窗口和 `Ctrl+K` 开发者命令。`@harbor/desktop-sdk@1.0.192` 导出 [DesktopAppIntent](../contracts/src/intents.ts) 的 13 个变体。以从服务管理打开日志为例，在已有桌面客户端的模块内调用

```ts
import { openAppIntent } from "@harbor/desktop-sdk";

await openAppIntent(client, "host-logs", {
  intent: "open-service-logs",
  unitName: "nginx.service",
});
```

目标模块对启动参数和 `client.onWindowOpened` 传入的参数使用 `parseAppIntent`。无效输入返回 `null`。发起方显式指定目标应用，意图不授予管理权限。[参数与目标矩阵](../../../../docs/desktop-module-permissions.md#跨应用意图)列出所有路由。

## 窗口标题栏通用设置

从 SDK `1.0.197` 起，宿主 `WindowFrame` 为启用了设置能力的应用统一在标题栏右侧（`窗口布局` 按钮之前）显示设置齿轮按钮，未启用设置的应用不会显示设置图标。应用无需在主界面重复摆放设置按钮。

```ts
import { ref } from "vue";
import { createDesktopClient } from "@harbor/desktop-sdk";
import { useWindowSettings } from "@harbor/desktop-sdk/ui/useWindowSettings";

const client = createDesktopClient();
const settingsOpen = ref(false);

useWindowSettings(client, {
  enabled: true,
  open: settingsOpen,
  label: "维护计划",
});
```

也可直接通过 `client.window.setSettings({ enabled, active, label })`、`client.window.onSettings(listener)` 或 `client.window.configureSettings({ enabled, active, label, onOpen })` 手动控制。按权限动态显示时，向 `enabled` 传入 getter 或 `computed` 即可。

## 共享 Grid、FormModal 与通用时间/Cron/时区组件

- **日期适配通用 API（UTC0 → 用户时区，1.0.198）**：根入口 `@harbor/desktop-sdk` 及 `@harbor/desktop-sdk/ui/dateTime` 均导出 `parseUtcDate`（自动将无时区后缀的 ISO 字符串按 UTC0 解析）、`formatUtcToDesktopDateTime`、`formatUtcToDesktopDate`、`formatUtcToDesktopTime`（支持毫秒）、`formatDesktopRelativeTime`、`formatUtcToDatetimeLocal`、`parseDatetimeLocalToUtcIso`、`isValidIanaTimeZone`、`listSupportedIanaTimeZones` 及响应式 `useDesktopTimeZone`。
- **Cron 表达式组件（1.0.198）**：`@harbor/desktop-sdk/ui/CronExpressionInput.vue` 支持 Quartz（5/6/7 段）与 Unix（`dialect="unix-5-6"`，5/6 段无 `?`）双语法、常用预设、可视化编辑（按间隔 / 每天 / 每周 / 每月 / 分段微调）、中文语义说明及按执行时区与用户桌面时区的下次触发时间预览；纯函数引擎由 `validateCronExpression` / `describeCronExpression` / `getNextCronOccurrences` 等导出。
- **时区选择组件（1.0.198）**：`@harbor/desktop-sdk/ui/TimeZoneSelect.vue` 提供可搜索 IANA 时区 Combobox（支持中文城市别名、偏移量筛选、键盘导航、快捷填入当前桌面时区 / UTC、可选实时时间预览与 `includeSystem` 模式）。
- **其他通用工具（1.0.198）**：`formatBytes`、`formatCountdownMmSs`、`formatDurationSeconds`、`copyTextToClipboard` 与 `@harbor/desktop-sdk/ui/CopyButton.vue`。
- **密钥中心与 `secret.vault` 权限对齐（1.0.200）**：`secretManagement` 清单校验使用 `secret.vault/read`，并扩展 `secretManagement` 桥接契约以支持随身 U 盘加密设备（检测/锁定/解锁/绑定/解绑）、保护等级升级及 SSH CA 配置与签发吊销。
- `useVbenVxeGrid` 提供统一刷新、权限过滤后的当前页导出、列显隐设置、视图持久化以及原生文字行操作自动扩宽能力；业务模块通过强类型 `proxyConfig` adapter 返回真实服务端分页结果与 `total`，无读取权限的字段由表格自动剔除且无法从本地列偏好恢复。多张结构相近的表格须显式指定唯一 `persistenceKey`。
- `FormModal` 统一承载固定标题栏/底部操作栏、内容区独立滚动、最大化切换、提交期间防重入锁定及草稿恢复入口；消费模块负责绑定受控 `model`、声明字段校验规则并保持唯一校验通过后的提交路径，仅在服务端持久化成功后清理对应草稿。

## 独立开发预览

`startDesktopPreview` 为单模块 `pnpm dev` 提供显式模拟宿主，支持按需注入模拟权限快照与桥接处理器；未配置的能力调用直接抛出明确错误，不伪装成真实认证或数据库持久化，生产构建也不会自动混入预览桩。

## 构建、自测与不可变升级

在 `web/desktop` 目录执行：

```bash
pnpm build:sdk
pnpm test:sdk
```

构建输出 `harbor-desktop-sdk-<version>.tgz`（脚本通过 `web/desktop/scripts/pnpm-command.mjs` 自动兼容 `corepack pnpm` 与系统 `pnpm`）。升级 SDK 时必须递增 [package.json](package.json) 版本号，严禁覆盖既有版本归档，且仅在明确需要新能力的独立应用中显式替换 `vendor/*.tgz` 并执行冻结安装与仓库外独立构建验证。工程规范见 [独立管理模块与 SDK](../../../../docs/independent-management-modules.md) 与 [AGENT.md](../../../../AGENT.md)。
