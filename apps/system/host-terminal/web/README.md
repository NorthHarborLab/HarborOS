# MistyBerry Terminal

提供支持自定义初始工作目录 `cwd` 的本机 Linux `openpty` 交互式伪终端、短时 Sudo `root` 特权伪终端、受控远程 Linux 主机资产纳管、非交互 SSH 连通性与 TOFU（Trust On First Use）公钥指纹核验、跨应用目录/主机唤醒联动以及多标签 `@xterm/xterm` SSH 终端工作台。归属 `MistyBerry.Host` 服务，以独立前端工程构建，通过固定版本 SDK 与桌面 Shell 通信。

后端以常驻模式运行，关闭窗口后仍可继续已提交的SFTP 传输任务。任务状态保存在进程内，服务重启后无法续跑。

## 主机总览与会话

- 常规启动停留在「主机总览」，不创建本机连接。左侧按分组浏览，右侧搜索主机名、地址、用户名等。窄窗口将用户和地址合并为 SSH 地址，系统信息可悬停查看。
- 点击「连接」或侧栏主机名新建 SSH 标签。同一主机可以打开多个独立会话。切回总览保留会话，关闭最后一个标签回到总览。下述跨应用请求仍直接打开目标会话。
- 「本机终端」只打开普通会话。具备连接权限和 AllowSudo、且 HostAgent 在线时，在已连接的本机标签内点击「提权」。由桌面处理密码和按需 MFA 验证，已有有效短时授权时复用。成功后在新标签打开 `root@localhost`，原普通会话保持不变。取消验证不会新建特权标签。终端模块不解析命令行中的 sudo 或代收密码。
- 倒计时表示桌面授权的剩余时间。点击「退出提权」撤销授权并关闭本窗口所有 root 标签。单独关闭标签只释放对应终端。

## 清单与权限

| 项目        | 当前源码声明                                                                                                                        |
| ----------- | ----------------------------------------------------------------------------------------------------------------------------------- |
| 应用 ID     | `host-terminal`                                                                                                                     |
| 包名 / 版本 | `@mistyberry/host-terminal` / `1.4.4`                                                                                                   |
| 菜单绑定    | `host.terminal`                                                                                                                     |
| 启动权限    | `host.terminal/read`                                                                                                                |
| 可选动作    | `host.terminal/connect`、`host.remote/manage`、`host.sftp/read`、`host.sftp/write`、`host.sftp/transfer`、`storage.local-file/read` |
| 能力声明    | `hostTerminal: true`、`hostSftp: true`                                                                                              |
| SDK 制品    | [mistyberry-desktop-sdk-1.2.3.tgz](vendor/mistyberry-desktop-sdk-1.2.3.tgz)                                                     |

## 跨应用 Intent 联动

- **`open-local-cwd`（`{ cwd }`）**：在启动上下文 `context.params` 与运行期 `client.onWindowOpened` 解析 `parseAppIntent(params)`，自动新建并聚焦一个以 `cwd` 为初始目录的本地终端标签页（标签页标题与悬浮提示展示 `本地 · <目录名>`，并通过 `client.hostTerminal.createTicket({ targetKind: "local", cwd, ... })` 创建票据）。
- **`open-remote-host`（`{ hostId }`）**：在已加载的受控远程 Linux 主机目录中匹配 `id === hostId` 的主机档案，立即新建并聚焦对应的远程 SSH 终端标签页。
- **接收 `open-remote-files`（`{ hostId?, remotePath?, localPath? }`）**：当由外部应用（如 `local-files`）触发时，自动预置本机目录并切换至对应远程 SSH 标签页同时展开底部 SFTP 文件传输面板；左侧主机列表、总览表行操作和终端顶栏的 **`文件传输`** 按钮均直接展开/收起底部 SFTP 面板，支持本机/远程搜索、拖拽双向断点续传、在线文本编辑（ETag）与 `chmod`；若远程 SSH 服务器未启用或不支持 SFTP 子系统（HTTP `501 sftp_subsystem_unsupported`），面板会明确告警并保留 SSH 终端正常使用。

## 代码结构

- [src/App.vue](src/App.vue)：紧凑上下文工具栏、左右分栏工作区、多标签终端生命周期调度、跨应用 Intent 唤醒处理、Sudo 自动提权与远程主机总览 `useVbenVxeGrid`
- [src/components/HostSidebar.vue](src/components/HostSidebar.vue)：普通本机入口与可折叠的 SSH 分组树
- [src/useTerminalTabs.ts](src/useTerminalTabs.ts)：固定总览与本机、SSH 标签的创建、切换和关闭
- [src/components/TerminalTabPane.vue](src/components/TerminalTabPane.vue)：单标签 `@xterm/xterm` + `@xterm/addon-fit` 实例、60 秒一次性票据 WebSocket JSON 帧泵送、自适应 `ResizeObserver` 与内联 TOFU / 断连提示
- [src/components/RemoteHostFormModal.vue](src/components/RemoteHostFormModal.vue)：双列布局远程 Linux 主机新增/编辑弹窗（强制绑定密钥库加密凭据引用，零明文凭据输入）
- [src/components/TofuFingerprintModal.vue](src/components/TofuFingerprintModal.vue)：首次连接 TOFU 指纹核验与公钥变更告警确认弹窗
- [src/components/ProbeResultModal.vue](src/components/ProbeResultModal.vue)：远程主机 SSH 连通性、系统内核指标与指纹探测快照弹窗
- [src/definitions/terminalProtocol.ts](src/definitions/terminalProtocol.ts)：前后端 WebSocket JSON 帧编解码器、会话状态机与 TOFU 指纹提取规则
- [src/definitions/hostHelpers.ts](src/definitions/hostHelpers.ts)：主机分组/关键字筛选、自定义 `cwd` 标签页标题与票据构造、Intent 解析、表单校验与 Sudo 自动提权辅助逻辑
- [src/definitions/terminalTheme.ts](src/definitions/terminalTheme.ts)：随 MistyBerry 明暗主题实时切换的 Fluent Light / Charcoal Dark 终端 ANSI 16 色调色板适配器

## 命令

```sh
corepack pnpm install --frozen-lockfile
corepack pnpm format
corepack pnpm format:check
corepack pnpm lint
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```
