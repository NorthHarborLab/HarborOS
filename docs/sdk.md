# SDK 契约与版本管理

## 区分制品

| 契约 | 定义位置 | 消费方 | 发布依据 |
| --- | --- | --- | --- |
| `Harbor.AppSdk` | [SDK 工程](../sdk/Harbor.AppSdk/) | 独立后端 | `.artifacts/sdk/nuget/` 中的版本化 NuGet 包及 `packages.lock.json` |
| `@harbor/desktop-sdk` | [公开导出](../web/packages/module-sdk/package.json) | 独立前端 | `.artifacts/sdk/npm/` 中带版本的 tgz，复制到应用 `web/vendor/` 后由 `pnpm-lock.yaml` 锁定 |
| 应用清单 | [HarborPackageManifest](../sdk/Harbor.AppSdk/HarborPackageManifest.cs) | Packager、内核、应用 | `manifest.json` 的 `schemaVersion` 与应用 `version` |
| UDS、HTTP、事件与工具 | [后端客户端](../sdk/Harbor.AppSdk/HarborKernelSdkClient.cs)、[桌面协议](../web/packages/contracts/) | 内核、Shell、应用 | 对外路径、字段、权限、错误码和行为的兼容性测试 |

应用版本、清单格式、SDK 版本与内核版本独立演进。禁止把 `@desktop/*`、工作区链接或 SDK 源代码路径泄露到交付包中。

## 版本规则

- SDK 遵循 [SemVer 2.0.0](https://semver.org/lang/zh-CN/)。稳定版的不兼容变更升主版本，兼容新增升次版本，兼容修复升补丁版本。`0.x` 阶段也必须记录破坏性变更，建议升次版本并同步迁移。开发制品用唯一预发布版本，例如 `0.2.0-dev.7`。
- 已发布的同名同版本内容不可变。校验摘要不符时停止，核查来源、构建输入与版本。禁止通过删除锁文件、覆盖已发布包或清空共享缓存来接受未知内容。
- 新字段优先可选，并定义省略、空值和默认值。删除或重命名、缩小取值范围、更改权限或错误语义、改变事件顺序保证前，应先提供迁移文档和弃用期。安全修复需提前中止旧行为时记录影响与替代方案，禁止兼容性降权。
- 错误响应使用稳定 `code` 和本地化 `message`，客户端仅依赖机器码。对写接口注明重复提交行为、超时、取消和并发版本冲突。新增能力由清单显式声明并经审批，升级不得自动扩大授权。

## 升级与验证

1. 对比公开 API、序列化上下文和线上协议。列出受影响应用、最低兼容内核与 SDK，并在[变更日志](../CHANGELOG.md)记录行为和迁移步骤。
2. 按[工程手册](engineering.md)构建制品，核对包内版本、来源提交与摘要。使用确切版本更新消费方，重新生成并审阅锁文件差异。
3. 至少验证下表适用的组合。每次发布填写实际版本号、验证命令和结果。未验证的组合不得宣称兼容。

| 内核 / Shell | 消费方 | 验收条件 |
| --- | --- | --- |
| 新版 | 仍受支持的上一版应用 | 缺少新增字段可用，既有授权、数据与错误语义保持一致 |
| 新版 | 新版应用 | 能力获批与拒绝路径、序列化、运行时调用及关闭清理通过 |
| 最低支持版本 | 新版应用 | 新能力明确降级或安装前报告不兼容，不得静默绕过检查 |
| 回退版本 | 升级后的数据与旧包 | 验证可读性，若不可逆则执行[恢复方案](deployment.md) |

前端在 `web/` 运行 `pnpm test:sdk`、`pnpm test:engineering`，另用实际锁定的归档独立类型检查和构建。后端执行锁定还原、受影响测试及 Native AOT 发布。静态类型检查不能替代真实 SDK 通信。

## 显式身份与版本迁移

参见 [ADR 0002](adr/0002-request-and-release.md)。本轮候选版本为 Harbor.AppSdk 与 Harbor.Sqlite `0.2.0-dev.1`、桌面 SDK `1.1.0-dev.2`。旧版应用缺少在途标识时将无法调用用户级接口。先升级 SDK 和消费方，再切换代理。后台回调使用内核注册的任务凭据，不保留用户提权。非浏览器写请求也须显式提供目标管理源的 Origin。

独立前端通过 `@harbor/desktop-sdk` 使用 `createTranslator`、`desktopLocale`、`resolveDesktopTimeZone`、`createFallbackUuid` 和 `copyTextToClipboard`。使用 `bindModuleTheme` 订阅并在销毁时释放监听。剪贴板失败提供手动复制提示。UUID 回退仅用于请求关联，不可作令牌。归档哈希变更时更新版本、消费者的 vendor 文件与锁，并保留仍被使用的旧制品。
