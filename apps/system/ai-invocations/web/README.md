# 调用与用量

查询工作台 AI 模型调用记录、令牌/媒体用量与估算成本账本。归属 `MistyBerry.AI` 模块，以独立前端工程构建，通过锁定版本 `@mistyberry/desktop-sdk` 与桌面 `Shell` 通信。

## 业务行为

- 查询当前登录账号权限范围内的模型调用明细、核心 KPI 指标（总调用请求与日均流量、调用成功率、总 Token 消耗与单次均量、Prompt Cache 输入缓存命中率、分币种已知总成本与计费覆盖率、多模态产出/活跃维度覆盖）以及多维交互式 ECharts 图表（每日调用量与成功率双轴趋势图、每日 Token 读写/缓存拆分趋势图、每日成本折线/堆叠柱状趋势图、来源/状态/Token 构成环形图、按模型/供应商/业务场景 Top 排行下钻图、单次调用详情耗时与 Token 构成微图），全部视图共享同一后端授权范围。
- “用量指南”展示今日与累计 API 账单，以及本机 Antigravity CLI 与 Codex CLI 的订阅配额。选择额度池可查看实际剩余、重置倒计时与用量节奏，可手动刷新余量。小组件分别更新账单和两个引擎。内核按账号、宿主 UID 与引擎缓存成功结果 45 秒，短暂空响应最多沿用三分钟内尚未重置的窗口，并标记缓存。
- 输入/缓存/输出 Token、图像张数（`images`）、语音计费字符数（`characters`）以及分币种估算成本均采用服务端精确十进制字符串传输，不在浏览器中用浮点数重算；缺少上游用量或单价时保持“未知”。
- 页面采用统一 `useVbenVxeGrid` 实现真实服务端分页与字段级投影。无费用或明细字段读取权限的账号自动隐藏受限卡片、图表维度与成本列（包括按模型、供应商、业务场景与按日聚合结果），只读聚合表不开放越权导出。

相关业务语义见 [AI 配置、演练场与调用账本](../../../../docs/sdk.md)。权限、并发与持久化以服务端实际裁决为准。

## 清单与权限

| 项目         | 当前源码声明                                                                    |
| ------------ | ------------------------------------------------------------------------------- |
| 应用 ID      | `ai-invocations`                                                                |
| 包名 / 版本  | `@mistyberry/ai-invocations` / `1.1.5`                                             |
| 菜单绑定     | `ai.invocation`                                                                 |
| 启动权限模式 | `all`                                                                           |
| 启动权限     | `ai.invocation/read`                                                            |
| 可选动作     | `ai.usage/read`                                                                 |
| SDK 制品     | [mistyberry-desktop-sdk-1.2.3.tgz](vendor/mistyberry-desktop-sdk-1.2.3.tgz) |

能力声明：`aiManagement`=`"invocations"`。

权威来源为 [desktop-package.jsonc](desktop-package.jsonc)、[package.json](package.json) 和 [pnpm-lock.yaml](pnpm-lock.yaml)。源码版本不代表目标运行实例已安装该版本；菜单显示、目录过滤与接口授权分别验证。

## 源码入口

[App.vue](src/App.vue) 应用入口；[main.ts](src/main.ts) 挂载；[src/domain](src/domain) 按业务组织的页面、API、组件与列/类型定义。修改沿用既有分层，不引用宿主或其他模块源码。

## 命令与验证

在本目录执行：

```sh
pnpm install --frozen-lockfile
pnpm lint
pnpm format:check
pnpm typecheck
pnpm test
pnpm build
pnpm package
```

本地预览使用 `pnpm dev`。`test` 未发现用例时记录为无用例，不能仅凭退出码 `0` 算作测试通过；打包完成不等于已安装或完成浏览器验收。

遵守 [AGENT.md](../../../../AGENT.md)。独立复制构建见[独立管理模块与 SDK](../../../../docs/packaging.md)，验证方式见[验证指南](../../../../docs/testing.md)。
