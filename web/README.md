# MistyBerry 桌面开发

Shell 管理会话、多窗口、桌面交互与受控跨源应用桥接。新开发从[前端规范](../docs/frontend.md)、[UI 设计](../docs/ui-design-system.md)和[应用包边界](PACKAGES.md)开始。桌面 SDK 的历史版本说明仅供前端 API 参考，安装与授权以[根规范](../AGENT.md)和实际应用清单为准。

登录页展示当前访问的主机地址，默认跟随系统明暗模式。面板右上角的切换按钮只影响本次登录界面。可用的登录方式由身份服务提供，按提示完成改密、验证器绑定或动态码验证。背景沿用 [desktop-config.json](apps/shell/public/desktop-config.json) 的 `loginPage` 配置，支持 `graphite-gateway`、`deep-mistyberry` 和 `quiet-console`。

右键桌面选择“添加小组件”，用方向键选择并确认。缩略图用于预览，不启动应用。系统监控来自 [host-monitor](../apps/system/host-monitor/manifest.json)。

部分小组件（例如聊天气泡）只显示内容。将指针移到上沿，拖动短横条可移动组件，点击可展开菜单，也可用 Tab 聚焦后按 Enter 打开菜单。菜单提供移除操作，支持详情或调整大小的组件还可展开详情或恢复默认大小。

## 目录与工程边界

| 路径                                                 | 职责                                                                                                               |
| ---------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------ |
| [apps/shell](apps/shell)                             | 认证与锁屏、桌面多窗口编排、跨源应用加载、受控业务 bridge 与内置工具                                               |
| [packages/contracts](packages/contracts)             | 跨窗口消息协议、能力声明与强类型业务 DTO                                                                           |
| [packages/core](packages/core)                       | 目录与跨源白名单校验、核心运行时辅助                                                                               |
| [packages/sdk](packages/sdk)                         | 宿主与模块客户端通信实现                                                                                           |
| [packages/module-sdk](packages/module-sdk/README.md) | 独立 `@mistyberry/desktop-sdk` 制品发布入口                                                                            |
| [packages/ui](packages/ui)                           | 共享 `useVbenVxeGrid`、`FormModal`、窗口控制与主题样式                                                             |
| [packages/storage](packages/storage)                 | OPFS SQLite 与受控内存本地持久化适配                                                                               |
| [applications](applications) 与 [system-apps](system-apps) | 前端示例与旧目录，不能作为正式系统包清单 |
| [scripts](scripts) / [tests](tests)                  | 模块自动发现、打包、工程独立性校验与单元/布局测试                                                                  |

pnpm 工作区只包含本目录下的 `apps/*` 与 `packages/*`。独立系统应用位于 [apps/system](../apps/system/)，各自维护依赖和锁文件。不得加入工作区或依赖 Shell 源码。

## 开发命令

在本目录（脚本兼容 `corepack pnpm` 与系统 `pnpm`）：

```bash
pnpm install --frozen-lockfile
pnpm dev
```

`pnpm dev` 仅启动 Shell。`pnpm dev:module`、`modules:check` 和 `scripts/application-catalog.mjs` 面向前端示例与旧目录。开发正式应用时进入对应 `apps/system/<id>/web/` 或 `apps/mistyberry-*/web/` 目录，按应用自有脚本运行。预览模拟宿主无法证明真实身份和数据库行为。

## 权限与通信

Shell 核对实例、会话与能力边界，管理员令牌不得传入 iframe。内核分别校验账号应用访问、应用 SDK 能力与高危写入所需的 Sudo。应用自身负责内部业务权限。详见[安全评审](../docs/security.md)。

## 页面组件与交互约定

- **统一业务表格**：复用 `useVbenVxeGrid`，保持真实服务端分页、受限容器高度、内部滚动与可靠错误提示；初次查询在组件真实挂载后触发。表格行操作复用 SDK 的 `table-row-actions` / `table-row-action` 原生文字样式并按实际获准文字自动扩宽操作列，实现见 [rowActions.ts](packages/ui/src/grid/rowActions.ts)。
- **统一编辑弹窗**：新增、编辑与带输入操作统一使用 `FormModal`（标题栏与操作栏固定、仅内容区滚动、可见录入项超过 6 个时在桌面端采用两列布局、重置恢复本次打开快照、提交期间禁止重复提交和关闭）。十进制金额与乐观并发版本均以精确字符串传输。
- **生命周期清理**：窗口最小化保留运行实例，窗口关闭时必须释放全部订阅、定时器、Worker 与临时对象 URL。

## 桌面操作

- 点击任务栏右下角时钟左侧的网络和扬声器图标，打开「主机快捷设置」。滑块调整当前 Linux 用户的默认输出音量，点击扬声器可静音或恢复，静音时仍可调整音量。点刷新可重新读取声音状态和扫描附近网络。
- 主机未检测到无线网卡时隐藏 Wi-Fi 图标和网络区域。无线网卡存在时，可使用面板顶部的 Wi-Fi 开关切换主机无线网络，开关旁显示「已开启」或「已关闭」。关闭会断开全部无线连接。要保留 Wi-Fi 开启状态，在列表选择「连接」或「断开连接」，按提示完成 Sudo 验证并确认。加密网络可输入密码，已有系统连接配置时可留空。更改的是运行 MistyBerry 的主机网络，远程访问可能中断。高危写入需通过[宿主机授权检查](../docs/security.md)。

- 点击任务栏时钟可在上方通知卡片中按来源查看有权读取的站内信。下方卡片显示实时时钟、日期、双历月视图和专注计时。点时间回到今天，点右侧箭头收起或展开月历，折叠时保留选中日期。选中有提醒的日期可打开当天备忘。任务栏时间旁的数字显示站内信未读数，点击数字或时间都可打开弹窗。展开消息可查看正文，有标记已读权限时会同步未读数。清理按钮默认仅移出已读消息，可选范围和权限见[桌面通知与角标](docs/notifications.md)。
- Sudo 提权期间，仅在任务栏显示剩余时间。点击倒计时可退出当前会话的提权模式。
- 右键桌面空白处，选择「图标和网格」。可选小、中、大图标，或拖动滑块预览。图标大小与网格宽高联动，宽高也可单独微调。「重置」还原本次打开时的值，「中图标」恢复默认的 54 px 图标和 96 × 104 px 网格。
- 点击「保存」将当前屏幕的图标、网格、位置、文件夹与小组件存入「桌面布局」，并实时双写到服务器 `desktop_storage_entries`。登录后自动从服务器加载全部个人应用数据到浏览器 OPFS SQLite 缓存。可在「开始菜单 → 应用数据」查看双写状态、重新加载缓存、重建本地缓存库或双端清理数据。按浏览器报告的屏幕分辨率分别保存，调整窗口大小只影响当前排列。
- 桌面空白区域仅在拖动图标时显示网格。从开始菜单进入「个性化」调整外观、主题色、**显示时区**（默认 `Asia/Shanghai`，支持 `system`、`UTC` 与全部 IANA 时区，实时广播 `timezone-changed` 事件至桌面与全部应用/小组件）、壁纸和锁屏密码（PBKDF2-SHA-256 校验值加密保存至服务器并支持修改）。使用临时内存存储时桌面会提示关闭后数据不保留。
- 双击窗口标题栏可切换最大化和还原。按住已最大化或磁吸窗口的标题栏拖动超过 6px，会按指针相对位置还原并继续移动。拖动与缩放期间暂停 iframe 的指针命中，松手后保存位置。
- 标题栏的窗口布局按钮可选择左右半屏和四象限共六种磁吸分屏布局。拖至屏幕四角的 24px 区域可预览相应象限。小于应用最小尺寸的布局会禁用。
- 启用了应用级设置的应用可通过 [`@mistyberry/desktop-sdk`](packages/module-sdk/README.md#窗口标题栏通用设置) 的 `useWindowSettings` 或 `client.window.setSettings` 在窗口标题栏统一展示设置齿轮按钮（位于“窗口布局”之前），未启用的应用不会显示设置图标。`Ctrl+K` 命令面板也会在当前窗口启用设置时提供“打开当前应用设置”。
- 点击任务栏上的应用按钮可切换窗口。在开始菜单中点击“新建浏览器标签页”可打开另一个桌面。新标签页沿用当前登录会话，从空桌面开始。每个标签页独立记录窗口、最小化状态和分屏位置，刷新后按当前账号权限恢复。直接在浏览器地址栏新开页面仍需登录。
- 打开开始菜单即可输入应用名或分类进行搜索。按全局快捷键 `Ctrl+K`（macOS 为 `Cmd+K`）搜索当前标签页的窗口、已授权应用和命令。使用方向键选择，回车执行。开发者快捷指令包括 `>port 3000`、`>edit /path`、`>term /path`、`>db /path.db`、`>http http://localhost:3000` 和 `>logs nginx`，仅在目标应用可用且已授权时执行。

[命令注册表](apps/shell/src/features/commands/commandRegistry.ts) 将快捷指令转换为启动参数。[跨应用意图](packages/contracts/src/intents.ts)负责传参，目标应用必须校验输入和实际授权。

## 实时事件与个人数据

- 服务端资源变更与通知摘要经单进程宿主 SSE 流汇聚至 `Shell`，仅携带变更提示或绝对未读计数，不作为客户端越权凭证。
- 浏览器支持 OPFS 时按账号、环境与应用隔离本地 SQLite 缓存，不支持或初始化失败时退回 IndexedDB / 内存后端。每次登录成功后一次性加载服务器行级加密存储快照（`GET /api/desktop/storage`）至本地 SQLite，界面、窗口布局、日历、备忘录、计算器、锁屏校验信息与全部独立管理模块的数据变更实时双写至本地与服务器（`POST /api/desktop/storage/mutate`）。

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

构建 Shell、SDK 与独立应用时分别记录产物。已有同版本 SDK 归档时不可重复打包。按[测试矩阵](../docs/testing.md)核对正式应用，按[部署手册](../docs/deployment.md)检查三源边界和签名制品。
