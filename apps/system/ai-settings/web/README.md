# AI 配置

接入 AI 供应商并按供应商管理模型、能力与计费规则。归属 AI 服务，以独立工程构建，通过固定 SDK 与 Shell 通信。

## 业务行为

采用左右主从结构管理“供应商 → 所属逻辑模型”两层配置（左侧为带协议图标、模型计数与搜索的供应商列表，右侧为选中供应商的详情概览与模型表格）。供应商凭据使用密钥引用，读取不回显秘密；保存保留版本冲突处理，完成配置后仍需真实供应商联调。

相关业务见[AI 说明](../../../../docs/sdk.md)。权限、并发和持久化以服务端实际结果为准。

语音合成使用独立“火山语音”供应商协议, 官方基础地址为 `https://openspeech.bytedance.com/`, 密钥仍从现有密钥管理选择。模型当前支持 `seed-tts-2.0`, 管理员维护一至六十四个音色标识与显示名称。字符报价按精确字符串传输, 未配置时成本为未知。音色编辑沿用 `models` 字段权限, 报价及明确清除报价需要 `pricing` 编辑权限; 未提交报价时保留原值。仅保存模型配置不等于供应商账号已授权或配音生成成功。

## 清单与权限

| 项目         | 当前源码声明                                                                    |
| ------------ | ------------------------------------------------------------------------------- |
| 应用 ID      | `ai-settings`                                                                   |
| 包名 / 版本  | `@harbor/ai-settings` / `1.1.2`                                                |
| 菜单绑定     | `ai.settings`                                                                   |
| 启动权限模式 | `all`                                                                           |
| 启动权限     | `ai.settings/read`                                                              |
| 可选动作     | `ai.settings/edit`、`ai.model/read`                                             |
| SDK 制品     | [harbor-desktop-sdk-1.2.3.tgz](vendor/harbor-desktop-sdk-1.2.3.tgz) |

能力声明：`aiManagement`=`"settings"`。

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

遵守 [AGENT.md](../../../../AGENT.md)。独立复制构建见[模块工程](../../../../docs/packaging.md)，验证方式见[验证指南](../../../../docs/testing.md)。
