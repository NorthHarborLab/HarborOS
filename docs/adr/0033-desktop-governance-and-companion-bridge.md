# 0033 统一桌面治理中心, 伴生浮层桥接与后台只读委托

状态: 采纳。补充 [0026 静态 MCP 工具](0026-mcp-tools.md) 与 [0028 人工审批与操作回执](0028-operation-receipts.md)。

## 背景和约束

内核已提供 `/api/governance/*` 审批, 时间锁, 审计链, 包与服务补偿及 AI 预占对账端点, 但前端尚未建立统一桌面入口。同时, 常驻无窗口应用 (`mistyberry-mind` 前置条件) 无法在关闭 iframe 后持续更新任务栏胶囊状态或投递低打扰提议, 浏览器活跃度采样未上报聚合状态, 多数只读 MCP 工具仍硬性要求前台在途身份, 且内核缺乏主动周期性的亚健康 `os.*` 事件发射器。

为保持 `@mistyberry/desktop-sdk` (`1.1.0-dev.3`) 归档字节不变以避免刷新全部 30 个应用的 vendor 与锁文件, 桌面治理中心与伴生浮层交互全部置于 `web/apps/shell/src/` 内实现。

## 备选方案与决定

1. **统一治理中心与人工接管**
   - 内核新增 `GET /api/governance/overview` 与 `POST /api/governance/consents/{id}/manual-takeover`, 聚合待批与历史受控操作 (含自动到期推进与恢复边界说明), 待核销 `unconfirmed` AI 调用, 时间锁挑战及后台委托授权; 状态变更发布 `os.governance.updated`。
   - 桌面 Shell 新增双语 `GovernanceCenterModal.vue`, 联动 `useSudoStore` 与任务栏角标, 支持审批批准/拒绝/撤销, 代理凭证对账, 受控包/服务/导出检查与回退, 人工接管, AI 账单核销与后台只读委托管理。
2. **账号级持久后台只读委托**
   - Core 迁移 `0021_background_delegations.sql` 创建 `background_app_delegations`。
   - SDK `POST /sdk/v1/delegations/lease` (需 `delegation.background` 能力) 在验证未暂停, 未撤销, 未过期且账号与应用有效后签发 `SudoActive=false`, 最长 300 秒的任务令牌。
   - `McpTool` 新增 `AllowBackgroundRead`, 仅对 16 项纯只读无副作用工具开放后台委托调用, 且在签发, 执行和交付前实时复核委托记录仍有效。
3. **常驻伴生状态, 提议卡与聚合活跃度通道**
   - Ops 迁移 `0013_companion_and_presence.sql` 创建 `companion_states`, `companion_proposals` 与 `account_presence_states`。
   - 提议按 `(account_id, app_id, dedupe_key)` 唯一去重, `rejected` 与 `grounded` 状态阻止同基线重复弹窗; 用户决策通过 `POST /api/desktop/companion/proposals/{id}/decide` 落库并发射 `os.companion.decided`。
   - Shell `presenceSampler` 仅同步脱敏聚合态 (`active`/`idle`/`locked`, 空闲秒数与焦点布尔值), 严禁采集按键内容。关窗仅清除临时 iframe 伴生状态, 保留服务端常驻守护进程状态。
4. **内核主动亚健康事件发射器**
   - 新增 `SystemHealthEventMonitor` (支持 `EvaluateOnceAsync`), 带阶梯滞回与冷却不应期主动发射 `os.resources.pressure`, `os.health.storage` 与 `os.health.governance`, 不携带明文路径, 敏感内容或传感器隐私明细。

## 影响与验证

新增 Core `0021` 与 Ops `0013` 迁移, 扩展 `MistyBerry.AppSdk 0.2.0-dev.5`, 不改动 `web/packages/*`。通过内核集成测试 (治理总览, 人工接管, 委托暂停/撤权即时拦截, 提议接地去皮去重, 健康事件滞回) 与 Shell Vitest 组件测试及 `check:ui-messages` 验证。
