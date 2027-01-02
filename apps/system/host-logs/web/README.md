# 系统日志

[`@mistyberry/host-logs@1.2.4`](package.json) 是 MistyBerry.Host 的独立桌面应用。菜单 `host.logs` 通过 [清单](desktop-package.jsonc) 声明 `hostLogs` 能力和 `host.logs/read` 权限。应用通过 [mistyberry-desktop-sdk-1.2.3.tgz](vendor/mistyberry-desktop-sdk-1.2.3.tgz) 访问宿主，在握手前订阅主题。未获授权时不加载日志或工具链，权限撤销时关闭当前视图并停止轮询。

## 使用

- **日志流** 默认查询近 1 小时的全部级别，按时间从新到旧展示本次返回的最多 200 条。服务单元来自 `hostLogs.sources()`。级别为包含更严重日志的阈值，时间范围可选 15 分钟、1 小时、6 小时、24 小时和 7 天。输入消息关键词后按回车或点击「查询」，按不区分大小写的字面子串匹配。刷新按钮重新读取服务单元和日志。
- 行内显示本地时间，点击或用键盘展开可查看原始时间、服务、进程、完整消息与游标。勾选「实时跟踪」后每 3 秒请求一次最新结果，跳过在途轮询，临时网络故障或服务不可用时保留上次结果并自动重试。访问被拒绝时清空结果并停止跟踪。关闭跟踪、切换视图或卸载会停止轮询。导出文本仅包含当前返回的日志，未加载的历史记录不在文件中。
- **工具链与包源** 使用 `hostLogs.toolchains()` 返回的采集时间、系统信息、就绪计数和分类。探测范围涵盖 .NET、Node.js、pnpm / Corepack、Python、uv、Git、Docker、OpenSSH、OpenSSL、agy、codex、Caddy、Nginx、Go 和 Rust。已安装项可复制可执行路径，缺失项可打开 `host-packages` 或 `host-terminal`，由桌面校验目标应用权限。模块不执行安装命令。npm、pip、NuGet 的源摘要和配置路径只读展示。
- 冷启动参数或已打开窗口收到 `{ intent: "open-service-logs", unitName?: string, search?: string }` 后，切回日志流，重置为近 1 小时、全部级别，按给定条件查询。未出现在活跃清单中的指定单元也会保留在下拉选项中。

## 结构化查看与维护

日志流按本地时间、级别、服务单元、进程与 PID、消息对齐。窄窗口仅显示时分秒，悬停或展开可查日期。[正文着色](src/host-logs/message.ts)区分错误与警告、成功提示、请求方法、状态码、地址和耗时。展开可看完整正文及分栏排列的字段，服务自带的消息对象会提取正文和附加字段。点击「查看原文」可核对原始消息，导出保留原文。

[日志维护](src/host-logs/components/JournalMaintenance.vue)额外需要可选权限 `host.logs/manage`、完整日志读取权限、有效 Sudo 提权和支持日志维护的 [HostAgent](../../../../kernel/MistyBerry.HostAgent/Program.cs)。操作作用于本机默认 Journald 命名空间的全部服务，与当前查询范围无关。

- 「备份」调用 `POST /api/host/logs/backup`，将 Journal Export 数据压缩为 `.export.gz` 文件。成功后显示宿主机路径和压缩字节数。备份保存在 `/var/backups/mistyberry-journal`，目录权限为 0700，文件权限为 0600。备份包含原始日志，未加密，需由主机管理员妥善保管和转移。目录额度为 4 GiB，空间不足、空日志或超时均不会发布未完成的文件。
- 「清理」默认保留 30 天并先备份，可选择其他保留期。勾选确认后才可提交。若勾选了先备份且备份失败，界面停止清理。`POST /api/host/logs/cleanup` 接受 `{ "retainDays": 30, "confirmed": true }`，保留天数允许 1 至 3650。代理按文件清理已超期的归档日志，不强制轮转，不删除活动文件或备份。成功表示命令执行完成，实际释放空间取决于符合条件的文件。
- 更新时同步发布 Host、HostAgent 和桌面 Shell，并安装新版应用包。只授予 `host.logs/read` 的账号仍可使用日志流与工具链页签。
- 「自动计划」弹窗（[LogScheduleModal.vue](src/host-logs/components/LogScheduleModal.vue)）通过窗口标题栏设置入口打开，使用 `GET/PUT /api/host/logs/maintenance-policy` 自行配置日志定时清理与宿主日分区维护计划，同步托管至 `MistyBerry.Tasks`（`mistyberry-host.logs-cleanup` / `mistyberry-host.partitions`，任务中心仅只读展示）。

## 工程入口

[启动入口](src/main.ts) 加载 [主视图](src/host-logs/HostLogsApp.vue)（左侧可折叠图标导航轨与右侧紧凑工具栏/内容区）和 [样式](src/host-logs/host-logs.css)。[SDK 适配](src/host-logs/api.ts) 负责权限、日志接口和窗口跳转。[日志组件](src/host-logs/components/JournalWorkspace.vue) 使用 [查询与轮询逻辑](src/host-logs/useJournal.ts)。[工具链组件](src/host-logs/components/ToolsWorkspace.vue) 按需加载，[包源表](src/host-logs/components/RegistryGrid.vue) 通过 SDK Grid 展示同一份快照中的完整包源列表，无远程分页。

## 本地验证

在本目录使用 package.json 声明的 pnpm 版本执行以下命令。仓库外复验时复制本目录的源文件、隐藏配置、锁文件与 vendor 制品，排除 node_modules、dist 和 .artifacts 后执行同一组命令。

```bash
corepack pnpm install --frozen-lockfile
corepack pnpm lint
corepack pnpm format:check
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```

打包生成 `host-logs-1.2.4.zip`，构建产物不随源码提交。开发服务器通过 `corepack pnpm dev` 启动，默认端口 5758，可用 `MISTYBERRY_MODULE_PORT` 覆盖。直接打开仅启动 SDK 本地预览，默认没有宿主权限。真实数据与跨应用联动需要在提供对应能力的 MistyBerry 桌面中打开。
