# 任务管理

管理周期任务、执行器与执行历史。归属 Tasks 服务，以独立工程构建，通过固定 SDK 与 Shell 通信。

## 业务行为

管理注册执行器、固定周期/Cron、时区、参数、启停和手动运行。不能指定任意 URL；revision 与 appliedRevision 分开，远程执行按至少一次调用设计。

相关业务见[Tasks 说明](../../../../../src/services/Harbor.Tasks/README.md)。权限、并发和持久化以服务端实际结果为准。

## 清单与权限

| 项目         | 当前源码声明                                                                                                                                                                          |
| ------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 应用 ID      | `task-management`                                                                                                                                                                     |
| 包名 / 版本  | `@harbor/task-management` / `1.2.6`                                                                                                                                                   |
| 菜单绑定     | `task.schedule`                                                                                                                                                                       |
| 启动权限模式 | `all`                                                                                                                                                                                 |
| 启动权限     | `task.schedule/read`                                                                                                                                                                  |
| 可选动作     | `task.schedule/create`、`task.schedule/edit`、`task.schedule/delete`、`task.schedule/run`、`task.executor/read`、`task.executor/create`、`task.executor/edit`、`task.executor/delete` |
| SDK 制品     | [harbor-desktop-sdk-1.0.208.tgz](vendor/harbor-desktop-sdk-1.0.208.tgz)                                                                                                               |

能力声明：`scheduledTaskManagement`=`true`。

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
