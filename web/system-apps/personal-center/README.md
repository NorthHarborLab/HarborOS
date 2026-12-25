# 个人中心

维护本人资料、通知策略、密码、多因素认证、会话与受信任设备。归属 Identity 服务，以独立工程构建，通过固定 SDK 与 Shell 通信。

## 业务行为

可在个人资料编辑邮箱、联系手机和生日。个人资料与通知策略中的 Telegram 入口共用[绑定弹窗](src/components/TelegramBindModal.vue)。打开机器人私聊，点击开始或发送一次性口令。弹窗可见时每 4 秒检查一次，也可手动验证。绑定后显示昵称和用户名，可重新绑定或确认解绑。在“通知策略”按普通通知、重要警告、紧急告警设置桌面站内信、Telegram 和邮件。重置恢复最近一次读取或保存的设置。Android 短信网关待接入。

密码、MFA、会话与受信设备仅供本人维护，认证秘密不进入草稿或日志。

相关业务见[Identity 说明](../../../../../src/services/Harbor.Identity/README.md)。权限、并发和持久化以服务端实际结果为准。

## 清单与权限

| 项目            | 当前源码声明                                                            |
| --------------- | ----------------------------------------------------------------------- |
| 应用 ID         | `personal-center`                                                       |
| 工程包名 / 版本 | `@harbor/personal-center` / `1.1.37`                                    |
| 安装清单包名    | `@harbor/personal-center`                                               |
| 菜单绑定        | `system`                                                                |
| 启动权限模式    | `all`                                                                   |
| 启动权限        | 无业务动作声明；仍受当前身份与能力边界约束                              |
| 可选动作        | 无额外声明                                                              |
| SDK 制品        | [harbor-desktop-sdk-1.0.211.tgz](vendor/harbor-desktop-sdk-1.0.211.tgz) |

能力声明：`personalProfile`=`"edit"`、`selfService`=`true`。

来源为 [desktop-package.jsonc](desktop-package.jsonc)、[package.json](package.json)和[pnpm-lock.yaml](pnpm-lock.yaml)。这是源码版本，不代表目标环境已安装该版本。菜单显示、目录过滤与接口授权分别验证。

## 源码入口

[App.vue](src/App.vue) 应用入口；[main.ts](src/main.ts) 挂载；[src/api.ts](src/api.ts) SDK 调用；[src/components](src/components) 页面组件；[src/definitions](src/definitions) 类型、字段与列定义。修改沿用已有业务目录，不引用宿主或其他模块源码。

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

遵守 [AGENT.md](../../../../../AGENT.md)。独立复制构建见[模块工程](../../../../../docs/independent-management-modules.md)，验证方式见[验证指南](../../../../../docs/testing.md)。
