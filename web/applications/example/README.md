# 桌面实验室

用于演示与自检 `Harbor Desktop` 通用 SDK、共享 UI 组件及应用生命周期边界，不承载具体生产业务数据维护。可在桌面环境中交互核验窗口控制、本地存储、消息反馈、模块通知、主题响应、权限快照、`useVbenVxeGrid` 与 `FormModal`。

## 清单与权限

| 项目                | 当前源码声明                                                            |
| ------------------- | ----------------------------------------------------------------------- |
| 应用 ID             | `desktop-example`                                                       |
| 工程包名 / 清单包名 | `@harbor/desktop-example` / `@harbor/desktop-example`                   |
| 源码版本            | `1.1.34`                                                                |
| 菜单绑定            | `laboratory`                                                            |
| 启动权限            | 无（空数组）                                                            |
| 可选动作            | `desktop.package/read`                                                  |
| SDK 制品            | [harbor-desktop-sdk-1.0.208.tgz](vendor/harbor-desktop-sdk-1.0.208.tgz) |

清单同时声明本人资料读取/编辑、服务状态只读摘要与模块范围通知能力，所有真实调用继续由桌面 `Shell` 与后端逐请求鉴权。权威声明见 [desktop-package.jsonc](desktop-package.jsonc)、[package.json](package.json) 与 [pnpm-lock.yaml](pnpm-lock.yaml)；不加入桌面 workspace，不直接导入宿主源码。

## 使用边界

- 在正式桌面 `Shell` 中运行时，实验室触发的资料保存等能力会访问真实后端接口；本地存储自检使用独立随机键前缀并在完成后自动清理，应用无法伪造全局生产通知或读取 bearer token。
- 独立 `pnpm dev` 使用显式模拟宿主，不能替代真实登录、数据库或跨源包安装验收。

## 本目录命令

```bash
pnpm install --frozen-lockfile
pnpm dev
pnpm format:check
pnpm lint
pnpm typecheck
pnpm test
pnpm build
pnpm package
```

工程规则见 [AGENT.md](../../../../AGENT.md)，独立构建与打包规范见 [独立管理模块与 SDK](../../../../docs/independent-management-modules.md) 与 [验证指南](../../../../docs/testing.md)。
