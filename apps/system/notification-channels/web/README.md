# 通知配置

维护全局外部通知发送渠道与按通知级别的目标用户分配策略。归属 Notification 服务，通过固定版本 SDK 与 Shell 通信。

## 业务行为

“发送渠道”维护邮件 (SMTP) 和 Telegram 机器人。桌面站内信内置开启。配置只保存密钥库引用。具备目录读取权限时可选新记录，否则只能复用获准的已有渠道引用。测试默认只校验配置，取消勾选后会向指定目标实际发送消息。

“级别投递策略”按普通通知、重要警告、紧急告警分配活跃用户。候选卡片展示邮箱就绪状态和已绑定的 Telegram 昵称与用户名。未指定接收人时按启用的策略选择目标，个人通知策略决定接收渠道。关闭策略或清空分配可停止对应级别的自动分配。

相关业务见[Notification 接口](../../../../kernel/MistyBerry.Kernel/SystemTools/NotificationEndpoints.cs)。权限、并发和持久化以服务端实际结果为准。

## 清单与权限

| 项目        | 当前源码声明                                                                    |
| ----------- | ------------------------------------------------------------------------------- |
| 应用 ID     | `notification-channels`                                                         |
| 包名 / 版本 | `@mistyberry/notification-channels` / `1.1.2`                                      |
| 菜单绑定    | `notification.channel`                                                          |
| 启动权限    | `notification.channel/read`                                                     |
| 可选动作    | `notification.channel/edit`、`notification.channel/test`、`secret.vault/read`   |
| SDK 制品    | [mistyberry-desktop-sdk-1.2.3.tgz](vendor/mistyberry-desktop-sdk-1.2.3.tgz) |

能力声明：`notificationManagement`=`"channels"`。

来源为 [desktop-package.jsonc](desktop-package.jsonc)、[package.json](package.json) 和 [pnpm-lock.yaml](pnpm-lock.yaml)。这是源码版本，不代表目标环境已安装该版本。菜单显示、目录过滤与接口授权分别验证。

## 源码入口

[App.vue](src/App.vue) 应用入口；[main.ts](src/main.ts) 挂载；[src/domain](src/domain) 按业务组织的页面、API、组件和定义。修改沿用已有业务目录，不引用宿主或其他模块源码。

## 命令与验证

在本目录执行：

```sh
corepack pnpm install --frozen-lockfile
corepack pnpm lint
corepack pnpm format:check
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```

开发使用 `corepack pnpm dev`。test 未发现用例时记录为无用例，不能仅凭退出码 0 算作测试通过。打包不等于安装和浏览器实操完成。

遵守 [AGENT.md](../../../../AGENT.md)。独立复制构建见[模块工程](../../../../docs/packaging.md)，验证方式见[验证指南](../../../../docs/testing.md)。
