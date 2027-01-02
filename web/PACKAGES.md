# 桌面应用与系统软件包

发布请遵循 [MistyBerry 软件包生命周期](../docs/packaging.md)。前端开发工具和系统安装器处理不同产物，二者不能互换。

| 场景 | 输入 | 产物或入口 |
| --- | --- | --- |
| 独立应用前端开发 | 应用 `web/package.json`、锁文件和 SDK 制品 | Vite 前端资源，通常位于 `web/dist/` |
| 旧桌面工具与示例 | `desktop-package.jsonc` | 旧工具生成的 `desktop-package.json` 或前端 ZIP，仅用于相应工具链 |
| MistyBerry 正式安装 | 应用根 `manifest.json`、前端资源和可选原生后端 | 发布者签名的 `.mbpkg`，由内核校验及激活 |

## 开发与验证

1. 从 [apps/system](../apps/system/) 或独立应用的根目录确认应用 ID、版本、入口和能力。不要根据旧前端模块目录推导系统包集合。
2. 在应用的 `web/` 目录核对 `@mistyberry/desktop-sdk` 的 `file:vendor/` 版本和锁文件。运行冻结安装、类型检查、测试和构建。精确步骤按应用声明的脚本与[测试矩阵](../docs/testing.md)执行。
3. 前端资源采用包内相对路径，图标遵循[图标规范](../docs/ui-design-system.md)。拒绝目录穿越、外部文件引用与越界符号链接。应用代码或清单变更必须递增正式版本。
4. 在无发布私钥的环境构建暂存内容。审核清单、后端依赖与能力差异，再使用独立签名和验证阶段。禁止把前端 ZIP 改名为 `.mbpkg`。

## 运行时协作

- Shell 与受控 API 位于 `:81`，包前端从 `:82/packages/{appId}/{version}/...` 只读加载。预览服务 `:83` 通过单次票据进入，不可作为正式包入口。地址按请求与受信任配置派生。
- `widgets`、`intents`、`fileHandlers`、`commands`、`services`、`locales` 通过清单注册。Shell 管理[窗口和桌面](README.md#桌面操作)，目标应用校验启动意图和消息来源。业务协作遵循授权后的跨应用服务契约。
- 账号能否启动应用、应用能调用哪些 SDK 能力、高危操作能否提权分别校验。前端显隐或旧协议的权限字段不能代替服务端授权。参阅[架构](../docs/architecture.md)与[SDK 兼容性](../docs/sdk.md)。
