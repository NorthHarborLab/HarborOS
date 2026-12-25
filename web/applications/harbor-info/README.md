# Harbor Info

[Harbor Info](src/harbor-info/HarborInfoApp.vue) 是桌面框架应用，左侧为垂直标签栏，右侧显示所选页面。可用上下方向键、Home 和 End 切换标签。

- **服务状态**默认打开，通过 `systemStatus.get()` 读取宿主汇报的 10 个内嵌基础模块。刷新会重新统计就绪数量，未上报和未就绪的模块会显示排查提示。
- **安全策略**按需读取 [Identity](../../../../src/services/Harbor.Identity/README.md) 的登录、密码、会话、设备和提权策略。没有读取权限时仍可查看服务状态。编辑前预检字段权限，只提交已更改且获准的字段，保存后重新读取。编辑权限被收回时关闭编辑器，读取权限被收回时清除策略数据。

## 清单与权限

[应用清单](desktop-package.jsonc) 与 [工程配置](package.json) 声明 `@harbor/harbor-info@1.0.0`，通过[锁文件](pnpm-lock.yaml) 固定 [SDK 1.0.208](vendor/harbor-desktop-sdk-1.0.208.tgz)。

| 项目     | 声明                                                                        |
| -------- | --------------------------------------------------------------------------- |
| 应用     | `id: "harbor-info"`                                                         |
| 菜单     | `menuId: "identity.security"`                                               |
| 宿主能力 | `systemStatus: true`、`identityAdministration: "security"`                  |
| 启动权限 | `permissions: []`                                                           |
| 可选权限 | `optionalPermissions: ["identity.security/read", "identity.security/edit"]` |

启动仍需有效桌面会话和可见菜单。策略修改同时需要读取、编辑动作及对应字段授权。数据加载、权限变更和窗口状态由 [useHarborInfo](src/harbor-info/useHarborInfo.ts) 管理。

## 单模块命令

在本目录执行。开发服务器使用 `http://127.0.0.1:5721/`，直接打开时使用 SDK 模拟宿主。

```sh
corepack pnpm install --frozen-lockfile
corepack pnpm dev
corepack pnpm lint
corepack pnpm format:check
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```

也可在 `web/desktop` 执行 `corepack pnpm build:harbor-info` 单独构建。安装与验收见[应用包说明](../../PACKAGES.md)和[验证指南](../../../../docs/testing.md)。
