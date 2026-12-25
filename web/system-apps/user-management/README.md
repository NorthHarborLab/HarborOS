# 用户管理

管理系统用户的账号、资料与访问权限。归属 Identity 服务，以独立工程构建，通过固定 SDK 与 Shell 通信。

## 业务行为

维护管理员资料、角色、状态并按权限解锁、重置或归档。最高管理员创建、密码和 MFA 重置分别授权，不作为登录排错默认操作。

[左侧用户目录](src/components/UserDirectoryPane.vue)每页显示 20 人，支持搜索、归档范围、高级筛选与服务端排序。使用方向键、Home 或 End 切换当前页用户。刷新与保存保留当前页，选中用户离开结果集时选中首项。

[右侧全景档案](src/components/UserDetailPane.vue)由概览头卡、基本资料与联系方式、宿主机 Linux 账号、角色与访问控制、登录活动与安全治理组成。详情区可用宽度不足 600px 时四张卡片改为单列。切换用户直接读取列表已授权的字段，打开编辑弹窗时重新获取详情和编辑权限。

概览头卡直接显示获准的编辑与启用或停用操作。“更多”按权限提供用户会话、信任设备、解锁、重置密码、重置 MFA 和归档。归档用户只保留获准的查询入口。按 Esc 关闭菜单并回到触发按钮。

[会话与设备弹窗](src/components/UserGovernanceModal.vue) 可从“更多”或安全治理卡片打开，固定查询所选账号，支持分页、刷新、导出与详情。列和详情取快照可见字段与返回字段的交集。二次确认后以记录 ID 撤销，成功后刷新当前页。撤销被拒时保留可读记录，读取被拒时清除记录。

相关业务见[Identity 说明](../../../../../src/services/Harbor.Identity/README.md)。权限、并发和持久化以服务端实际结果为准。

## 清单与权限

| 项目         | 当前源码声明                                                                                                                                                                                                                                                                                                                       |
| ------------ | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 应用 ID      | `user-management`                                                                                                                                                                                                                                                                                                                  |
| 包名 / 版本  | `@harbor/user-management` / `1.2.0`                                                                                                                                                                                                                                                                                                |
| 菜单绑定     | `identity.person`                                                                                                                                                                                                                                                                                                                  |
| 启动权限模式 | `all`                                                                                                                                                                                                                                                                                                                              |
| 启动权限     | `identity.person/read`                                                                                                                                                                                                                                                                                                             |
| 可选动作     | `identity.person/create`、`identity.person/edit`、`identity.person/archive`、`identity.person/reset-password`、`identity.person/reset-mfa`、`identity.person/unlock`、`identity.person/create-highest`、`identity.role/read`、`identity.session/read`、`identity.session/revoke`、`identity.device/read`、`identity.device/revoke` |
| SDK 制品     | [harbor-desktop-sdk-1.0.208.tgz](vendor/harbor-desktop-sdk-1.0.208.tgz)                                                                                                                                                                                                                                                            |

能力声明：`userManagement`=`true`。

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
