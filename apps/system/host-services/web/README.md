# MistyBerry Services

监控并管理宿主机的 `systemd` 服务，查看 PID、CPU 使用率、内存占用、开机自启状态和单元配置。可手动刷新或每 3 秒、5 秒自动采样。

左侧可折叠图标导航轨提供服务状态筛选，右侧顶部工具栏保留单行搜索与系统操作。点击“开机自启”列头，依次切换为已启用优先、未启用优先和默认的常用置顶排序。服务端对所有筛选结果排序后分页，同一状态按服务单元名排列。

行内“日志”直接显示当前服务的 `journalctl` 日志。“重启”仅对具有控制权限的用户显示。“更多”提供配置查看，并根据服务状态和权限显示启动或停止、重载、启用或禁用自启。控制操作需要 `host.service/control` 和有效的 Sudo 提权会话。

## 清单与权限

| 项目        | 当前源码声明                                                                    |
| ----------- | ------------------------------------------------------------------------------- |
| 应用 ID     | `host-services`                                                                 |
| 包名 / 版本 | `@mistyberry/host-services` / `1.3.4`                                               |
| 菜单绑定    | `host.service`                                                                  |
| 应用图标    | `mistyberry:host-services`                                                          |
| 启动权限    | `host.service/read`                                                             |
| 可选动作    | `host.service/control`                                                          |
| 能力声明    | `hostServices: true`                                                            |
| SDK 制品    | [mistyberry-desktop-sdk-1.2.3.tgz](vendor/mistyberry-desktop-sdk-1.2.3.tgz) |

## 命令

```sh
corepack pnpm install --frozen-lockfile
corepack pnpm lint
corepack pnpm format:check
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```
