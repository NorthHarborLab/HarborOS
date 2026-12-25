# 桌面管理工程（Harbor Desktop）

`Harbor Desktop` 由 Vue 3 桌面 Shell、受控跨源 iframe 应用、[`@harbor/desktop-sdk`](packages/module-sdk/package.json) 和共享 UI 组件组成。`Shell` 统一管理认证会话、动态权限快照、多窗口工作区、任务与下载队列、实时通知角标以及加密个人数据同步；业务管理模块归属各自后端服务目录。当前仓库共发现 **32 个独立桌面应用工程**（30 个服务管理模块 + 2 个桌面框架应用），权威清单由 `scripts/application-catalog.mjs` 动态生成。

[Harbor Info](applications/harbor-info/README.md)（`harbor-info`）使用 SDK 1.0.208，在同一窗口提供服务状态与安全策略。运行 `pnpm dev:module harbor-info` 联调 Shell 和应用（端口 5721），运行 `pnpm build:harbor-info` 单独构建。

登录页展示当前访问的主机地址，默认跟随系统明暗模式。面板右上角的切换按钮只影响本次登录界面。可用的登录方式由身份服务提供，按提示完成改密、验证器绑定或动态码验证。背景沿用 [desktop-config.json](apps/shell/public/desktop-config.json) 的 `loginPage` 配置，支持 `graphite-gateway`、`deep-harbor` 和 `quiet-console`。

右键桌面选择「添加小组件」，点击[小组件](packages/module-sdk/README.md#桌面小组件)缩略图或用方向键选中，再点「添加」。缩略图显示来源应用与默认占格，已添加的卡片不可重复选择。预览为静态示意，不会启动应用或订阅推送。[Harbor Resources](../../src/services/Harbor.Host/management/host-monitor/README.md) 提供 CPU、内存、磁盘和网卡实时上下行速率卡片。开发时运行 `corepack pnpm dev:module host-monitor --shell`，生产环境须同步升级桌面、目录服务、宿主机监控服务和应用包。

部分小组件（例如聊天气泡）只显示内容。将指针移到上沿，拖动短横条可移动组件，点击可展开菜单，也可用 Tab 聚焦后按 Enter 打开菜单。菜单提供移除操作，支持详情或调整大小的组件还可展开详情或恢复默认大小。

[用户管理](../../src/services/Harbor.Identity/management/user-management/README.md) 使用 SDK 1.0.208。Shell 通过 `client.users` 代理按账号查询和按记录撤销，`identityAdministration` 只开放安全策略。

[完整应用清单](../../docs/README.md#宿主10-个基础模块与-30-个管理模块)按所属服务列出各工程。Harbor Net（`host-ports`）可将 TCP 端口传入 [host-gateway](../../src/services/Harbor.Host/management/host-gateway/README.md) 预填上游，[Harbor Services](../../src/services/Harbor.Host/management/host-services/README.md) 可直接查看当前服务的日志。[host-backup](../../src/services/Harbor.Host/management/host-backup/README.md) 管理和校验系统快照。

## 目录与工程边界

| 路径                                                 | 职责                                                                                                               |
| ---------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------ |
| [apps/shell](apps/shell)                             | 认证与锁屏、桌面多窗口编排、跨源应用加载、受控业务 bridge 与内置工具                                               |
| [packages/contracts](packages/contracts)             | 跨窗口消息协议、能力声明与强类型业务 DTO                                                                           |
| [packages/core](packages/core)                       | 目录与跨源白名单校验、核心运行时辅助                                                                               |
| [packages/sdk](packages/sdk)                         | 宿主与模块客户端通信实现                                                                                           |
| [packages/module-sdk](packages/module-sdk/README.md) | 独立 `@harbor/desktop-sdk` 制品发布入口                                                                            |
| [packages/ui](packages/ui)                           | 共享 `useVbenVxeGrid`、`FormModal`、窗口控制与主题样式                                                             |
| [packages/storage](packages/storage)                 | OPFS SQLite 与受控内存本地持久化适配                                                                               |
| [applications](applications)                         | 桌面框架应用（[example](applications/example/README.md) 与 [Harbor Info](applications/harbor-info/README.md)） |
| [scripts](scripts) / [tests](tests)                  | 模块自动发现、打包、工程独立性校验与单元/布局测试                                                                  |

桌面 `pnpm` workspace 仅包含 `apps/*` 与 `packages/*`。各服务的 `management/*` 模块与 `applications/*` 均拥有独立的 `package.json`、`pnpm-lock.yaml` 与 `vendor/*.tgz` 锁定 SDK 制品，严禁直接导入宿主内部包或其他模块源码。全仓工程规范见 [AGENT.md](../../AGENT.md)。

## 开发命令

在本目录（脚本兼容 `corepack pnpm` 与系统 `pnpm`）：

```bash
pnpm install --frozen-lockfile
pnpm dev
```

`pnpm dev` 仅启动桌面 Shell。联调单个独立应用使用 `pnpm dev:module task-management`，联调全部应用使用 `pnpm dev:all`。工程边界检查与单包独立构建校验：

```bash
node scripts/application-catalog.mjs --json
pnpm modules:check
pnpm build:shell
pnpm check:independent-build --app task-management
```

独立应用的 `dev` 预览使用显式模拟宿主，不代表真实身份认证或数据库读写。连接单进程后端宿主联调见 [开发与单节点部署指南](../../docs/development.md)。

## 管理模块与纵深权限

- `Packages` 登记已安装桌面包与不可变版本文件索引；`Identity` 根据当前账号角色权限与菜单绑定过滤可启动应用目录。
- 模块清单声明必需启动权限、可选动作与宿主能力，`Shell` 在 `ready` 握手与每次桥接调用时核对运行实例、会话与能力边界；管理员令牌绝不传入 iframe，也不开放任意业务 URL 代理。
- 前端权限快照仅服务界面显隐，后端逐请求独立执行动态接口准入、资源动作、行范围与字段级读写校验，详见[桌面模块权限](../../docs/desktop-module-permissions.md)。

## 页面组件与交互约定

- **统一业务表格**：复用 `useVbenVxeGrid`，保持真实服务端分页、受限容器高度、内部滚动与可靠错误提示；初次查询在组件真实挂载后触发。表格行操作复用 SDK 的 `table-row-actions` / `table-row-action` 原生文字样式并按实际获准文字自动扩宽操作列，实现见 [rowActions.ts](packages/ui/src/grid/rowActions.ts)。
- **统一编辑弹窗**：新增、编辑与带输入操作统一使用 `FormModal`（标题栏与操作栏固定、仅内容区滚动、可见录入项超过 6 个时在桌面端采用两列布局、重置恢复本次打开快照、提交期间禁止重复提交和关闭）。十进制金额与乐观并发版本均以精确字符串传输。
- **生命周期清理**：窗口最小化保留运行实例，窗口关闭时必须释放全部订阅、定时器、Worker 与临时对象 URL。

## 桌面操作

- 点击任务栏右下角时钟左侧的网络和扬声器图标，打开「主机快捷设置」。滑块调整当前 Linux 用户的默认输出音量，点击扬声器可静音或恢复，静音时仍可调整音量。点刷新可重新读取声音状态和扫描附近网络。
- 主机未检测到无线网卡时隐藏 Wi-Fi 图标和网络区域。无线网卡存在时，可使用面板顶部的 Wi-Fi 开关切换主机无线网络，开关旁显示「已开启」或「已关闭」。关闭会断开全部无线连接。要保留 Wi-Fi 开启状态，在列表选择「连接」或「断开连接」，按提示完成 Sudo 验证并确认。加密网络可输入密码，已有系统连接配置时可留空。更改的是运行 Harbor 的主机网络，远程访问可能中断。入口按账号的声音和网络读取权限分别显示，依赖和授权见[宿主机快捷设置](../../src/services/Harbor.Host/README.md#桌面快捷设置)。

- 点击任务栏时钟可在上方通知卡片中按来源查看有权读取的站内信。下方卡片显示实时时钟、日期、双历月视图和专注计时。点时间回到今天，点右侧箭头收起或展开月历，折叠时保留选中日期。选中有提醒的日期可打开当天备忘。任务栏时间旁的数字显示站内信未读数，点击数字或时间都可打开弹窗。展开消息可查看正文，有标记已读权限时会同步未读数。清理按钮默认仅移出已读消息，可选范围和权限见[桌面通知与角标](docs/notifications.md)。
- Sudo 提权期间，仅在任务栏显示剩余时间。点击倒计时可退出当前会话的提权模式。
- 右键桌面空白处，选择「图标和网格」。可选小、中、大图标，或拖动滑块预览。图标大小与网格宽高联动，宽高也可单独微调。「重置」还原本次打开时的值，「中图标」恢复默认的 54 px 图标和 96 × 104 px 网格。
- 点击「保存」将当前屏幕的图标、网格、位置、文件夹与小组件存入「桌面布局」，并实时双写到服务器 `desktop_storage_entries`。登录后自动从服务器加载全部个人应用数据到浏览器 OPFS SQLite 缓存。可在「开始菜单 → 应用数据」查看双写状态、重新加载缓存、重建本地缓存库或双端清理数据。按浏览器报告的屏幕分辨率分别保存，调整窗口大小只影响当前排列。
- 桌面空白区域仅在拖动图标时显示网格。从开始菜单进入「个性化」调整外观、主题色、**显示时区**（默认 `Asia/Shanghai`，支持 `system`、`UTC` 与全部 IANA 时区，实时广播 `timezone-changed` 事件至桌面与全部应用/小组件）、壁纸和锁屏密码（PBKDF2-SHA-256 校验值加密保存至服务器并支持修改）。使用临时内存存储时桌面会提示关闭后数据不保留。
- 双击窗口标题栏可切换最大化和还原。按住已最大化或磁吸窗口的标题栏拖动超过 6px，会按指针相对位置还原并继续移动。拖动与缩放期间暂停 iframe 的指针命中，松手后保存位置。
- 标题栏的窗口布局按钮可选择左右半屏和四象限共六种磁吸分屏布局。拖至屏幕四角的 24px 区域可预览相应象限。小于应用最小尺寸的布局会禁用。
- 启用了应用级设置的应用可通过 [`@harbor/desktop-sdk`](packages/module-sdk/README.md#窗口标题栏通用设置) 的 `useWindowSettings` 或 `client.window.setSettings` 在窗口标题栏统一展示设置齿轮按钮（位于“窗口布局”之前），未启用的应用不会显示设置图标。`Ctrl+K` 命令面板也会在当前窗口启用设置时提供“打开当前应用设置”。
- 点击任务栏上的应用按钮可切换窗口。在开始菜单中点击“新建浏览器标签页”可打开另一个桌面。新标签页沿用当前登录会话，从空桌面开始。每个标签页独立记录窗口、最小化状态和分屏位置，刷新后按当前账号权限恢复。直接在浏览器地址栏新开页面仍需登录。
- 打开开始菜单即可输入应用名或分类进行搜索。按全局快捷键 `Ctrl+K`（macOS 为 `Cmd+K`）搜索当前标签页的窗口、已授权应用和命令。使用方向键选择，回车执行。开发者快捷指令包括 `>port 3000`、`>edit /path`、`>term /path`、`>db /path.db`、`>http http://localhost:3000` 和 `>logs nginx`，仅在目标应用可用且已授权时执行。

[命令注册表](apps/shell/src/features/commands/commandRegistry.ts) 将六种开发者快捷指令转换为目标应用参数。桌面与独立包共享 [13 项 DesktopAppIntent](../../docs/desktop-module-permissions.md#跨应用意图)，涵盖工作区、文件、终端、端口、防火墙、数据库、接口调试、代理与日志。冷启动和已打开窗口分别处理启动参数和打开事件。

## 实时事件与个人数据

- 服务端资源变更与通知摘要经单进程宿主 SSE 流汇聚至 `Shell`，仅携带变更提示或绝对未读计数，不作为客户端越权凭证。
- 浏览器支持 OPFS 时按账号、环境与应用隔离本地 SQLite 缓存，不支持或初始化失败时退回 IndexedDB / 内存后端。每次登录成功后一次性加载服务器行级加密存储快照（`GET /api/identity/auth/desktop-storage`）至本地 SQLite，界面、窗口布局、日历、备忘录、计算器、锁屏校验信息与全部独立管理模块的数据变更实时双写至本地与服务器（`POST /api/identity/auth/desktop-storage/mutate`）。

## 检查与生产构建

```bash
pnpm format:check
pnpm lint
pnpm typecheck
pnpm test
pnpm test:package-app
pnpm test:engineering
pnpm modules:check
pnpm build:sdk
pnpm test:sdk
pnpm build:shell
```

`build:shell` 构建桌面宿主静态产物（由 [deploy/Dockerfile](../../deploy/Dockerfile) 打包进 `Harbor.Workbench` 的 `wwwroot`，部署时务必排除开发态 `desktop-config.json` 与 `desktop-catalog.json`），不会自动改写 SDK 版本或重新打包 32 个独立应用。针对运行实例的双视口真实浏览器布局巡检可执行 `pnpm check:layout --live`（由 [check-layout-live.mjs](scripts/check-layout-live.mjs) 从标准输入读取单行 JSON 登录配置，不把口令写入命令行参数或配置文件）。

## 跨源包部署边界

[Workbench](../../src/hosts/Harbor.Workbench/README.md) 和 [Compose](../../deploy/compose.yaml) 的三端口配置将 Shell 与 API 放在 `:8080`。`DesktopPackages__PublicOrigin` 对应 `:8081` 无凭据包源，入口必须匹配 `allowedAppOrigins` 且与 Shell 跨源。`DevPreview__PublicOrigin` 对应 `:8082`，由 `host-ports` 经授权取得短期引导票据，兑换预览会话后转发 HTTP 与 WebSocket HMR。详见[部署配置](../../docs/development.md#三源与网络配置)和[应用包协议](PACKAGES.md)。
