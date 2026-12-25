# AI 测试

按模型能力直接测试文字、视觉、翻译、向量与媒体生成能力。归属 AI 服务，以独立工程构建，通过固定 SDK 与 Shell 通信。

## 业务行为

采用左右结构组织测试台（左侧为带语义图标与可用模型计数的垂直能力标签栏，右侧为测试配置/会话历史与对话生成工作区），直接筛选满足所需能力的启用模型，不再依赖业务路由表。普通、流式和异步结果使用不同协议；未知结果不能自动重放，缺失用量不能当作零费用。

视频测试根据实际上游模型显示和校验整数秒范围：Seedance 1.0 Pro / Pro Fast 为 2–12 秒，2.0 系列为 4–15 秒，2.5 为 4–30 秒。自动选择跟随首个满足视频能力的启用模型；切换模型或恢复历史配置时保留原时长，越界会阻止提交并提示修改。服务端在解析实际模型后再次校验，拒绝请求不会创建生成任务。未识别的模型仍需核对供应商要求，界面通用范围不代表模型能力。

相关业务见[AI 说明](../../../../../docs/ai-admin-console.md)。权限、并发和持久化以服务端实际结果为准。

## 清单与权限

| 项目         | 当前源码声明                                                                                |
| ------------ | ------------------------------------------------------------------------------------------- |
| 应用 ID      | `ai-playground`                                                                             |
| 包名 / 版本  | `@harbor/ai-playground` / `1.0.41`                                                          |
| 菜单绑定     | `ai.model`                                                                                  |
| 启动权限模式 | `all`                                                                                       |
| 启动权限     | `ai.model/read`                                                                             |
| 可选动作     | `ai.embedding/invoke`、`ai.invocation/invoke`、`ai.media-test/create`、`ai.media-test/read` |
| SDK 制品     | [harbor-desktop-sdk-1.0.208.tgz](vendor/harbor-desktop-sdk-1.0.208.tgz)                     |

能力声明：`aiManagement`=`"playground"`。

来源为 [desktop-package.jsonc](desktop-package.jsonc)、[package.json](package.json)和[pnpm-lock.yaml](pnpm-lock.yaml)。这是源码版本，不代表目标环境已安装该版本。菜单显示、目录过滤与接口授权分别验证。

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

遵守 [AGENT.md](../../../../../AGENT.md)。独立复制构建见[模块工程](../../../../../docs/independent-management-modules.md)，验证方式见[验证指南](../../../../../docs/testing.md)。
