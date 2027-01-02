# 0042 MistyBerry Board 个人白板状态泳道与受控静态 MCP 服务

状态: 采纳。补充 [0026 MCP 受控工具](0026-mcp-tools.md), [0028 操作审批与回执](0028-operation-receipts.md), [0033 统一桌面治理中心, 伴生浮层桥接与后台只读委托](0033-desktop-governance-and-companion-bridge.md) 与 [0036 前后端 SDK 中间版本升级、标准布局与动效体系及全量应用重构](0036-sdk-layout-motion-and-ecosystem-v2.md)。

## 背景和约束

开发者与主脑需要一款兼具无限画布空间排布与结构化任务状态流转的个人白板软件 `MistyBerry Board` (`apps/mistyberry-board`), 同时允许受信任的编排端通过内核静态 MCP 网关检索工作空间、匹配泳道并幂等创建或更新任务卡片与依赖连线。设计必须同时遵守 [AGENT.md](../../AGENT.md) 的核心边界:

1. **同仓物理隔离与零隐式身份**: `apps/mistyberry-board` 不得加入 `MistyBerry.slnx` 或 `web/pnpm-workspace.yaml`, 仅消费 `.artifacts/sdk/` 版本化制品; 后端所有工作空间、任务、便签、连线及图片附件均须严格按经内核网关核验的正整数 `accountId` 隔离, 并因其内置到期提醒周期任务显式声明 `backend.lifecycle: "daemon"`。
2. **画布拖拽与任务状态一致性**: 若自由画布分组与任务 `status` 彼此脱节, 用户拖入“已完成”泳道或主脑通过 MCP 更新任务状态后会出现视觉位置与统计计数不一致的分裂状态。
3. **二进制图片附件安全与防止主脑误删**: 允许上传伪装为图片的 SVG/HTML 会带来跨站脚本隐患; 向自动化工具暴露工作空间或任务硬删除接口则会造成不可逆的数据丢失风险, 且通用跨应用服务代理若不加绑定限制可能被调用方绕过单次 MCP 票据直接访问 `/mcp-service/*`。

## 备选方案与决定

1. **双向状态绑定泳道与自动排布引擎 (`MistyBerry.Board.Server`)**
   - 账号首次列出或匹配白板工作空间且无数据时, 原子初始化默认收件箱工作空间 (`isDefault: true`) 及水平排布的四条状态绑定泳道 (`todo`, `in_progress`, `blocked`, `done`), 同时支持 `boundStatus == null` 的自由分组框。
   - **双向同步规则**: 任务卡片创建或拖入绑定了 `boundStatus` 的同空间泳道时自动将 `task.status` 同步为该泳道状态; 当任务 `status` 变更且调用方未显式指定冲突分组时, 自动将卡片迁入同空间对应状态泳道并计算不重叠的纵向堆叠坐标 (按需自动扩展泳道高度); 进入 `done` 自动记录 `completedAtMs`, 离开 `done` 自动清空。
   - **图片魔数硬校验与时间提醒**: 任务图片上传限制单文件 `<= 8 MiB`、单任务最多 12 张, 强制核验 PNG、JPEG、GIF、WebP 真实文件头魔数并拒绝 SVG/HTML 伪装 (`400 invalid_image_format`), 下载响应强制附带 `X-Content-Type-Options: nosniff` 与账号归属核验; 常驻后台周期扫描到期未完成任务的 `remindAtMs` 并经 `IMistyBerryKernelSdkClient` 尽力投递桌面提醒。
2. **扩展多行字段约束并静态登记 7 项 `board.*` MCP 工具 (`McpToolCatalog.cs`)**
   - 在 `McpField` 中将非空无 `\0` 多行文本白名单由 `text` 扩展为 `text`、`description` 与 `checklistLines` (Schema 模式统一为 `^[\s\S]*$`, 执行期拒绝 `\0` 与纯空白文本), 以便传递多行 Markdown 任务描述与换行分隔的检查清单, 同时保持普通单行字段拒绝控制字符。
   - 静态目录由 37 项扩充至 44 项, 全部绑定 `Provider: "mistyberry-board"`, `Capability: "service.mistyberry-board.board-mcp"`, `Reusable: false`, **不向 MCP 暴露任何工作空间、任务、便签或图片的硬删除工具**:
     - 只读工具 (`AllowBackgroundRead: true`): `board.workspaces.match`, `board.workspaces.inspect`, `board.tasks.search`, 允许前台在途会话或有效后台只读委托租约在授权范围内检索候选空间、泳道快照与任务/图片元数据摘要。
     - 幂等写工具 (`AllowBackgroundRead: false`): `board.workspaces.create`, `board.tasks.create`, `board.tasks.update` (强制 `expectedRevision` 乐观锁), `board.tasks.link` (`depends_on` / `relates_to`, 拒绝自环与依赖环路), 仅限前台单次票据调用, 由内核统一注入已认证的 `callerAppId` 与 `batchId`, 按 `(accountId, operationId)` 幂等落库。
3. **`BoardMcpDispatchBinding` 防直连绕过、双次核权与白名单响应投影 (`SdkMcpBoard.cs` + `SdkAppServices.cs`)**
   - 在 `ProxyAppServiceAsync` 中拦截所有指向 `mistyberry-board` `board-mcp` 服务 (或要求 `service.mistyberry-board.board-mcp` 能力) 的跨应用代理请求: 缺少内核内存态 `BoardMcpDispatchBinding(Account, Method, SubPath)` 精确匹配的直接 SDK 调用一律返回 `403 app_access_denied`。
   - 转发前后两次复核账号活跃状态、双方软件安装启用状态、无 `DevSessions` 覆盖、`user_app_grants` 与 `mcp.tickets` / `mcp.invoke` / `service.mistyberry-board.board-mcp` 授权, 并在上游请求头强制剥离 `IsAdmin` 与 `SudoActive`。
   - 上游状态码统一映射 (`404` -> `not_found`, `400`/`409` -> `invalid_request`, `401`/`403` -> `access_denied`), 使用有界接收流与递归字段白名单投影剥离未知私有属性并将响应严格限制在 `<= 256 KiB`。

## 影响与验证

`McpToolCatalog` 静态工具总数由 37 项更新为 44 项; 新增 `kernel/MistyBerry.Kernel/Packages/SdkMcpBoard.cs`、`tests/MistyBerry.Kernel.Tests/McpBoardTests.cs` 与第 10 款官方独立全栈 `.mbpkg` 应用 `apps/mistyberry-board`, 同步更新工程文档与中英文首页。通过三项 Roslyn/AOT 静态门禁、`MistyBerry.Kernel` Linux x64 Native AOT 发布、内核白板 MCP 端到端单测 (覆盖多行字段、7 项工具路由、防直连绕过、后台委托读写分立、乐观锁冲突映射、256 KiB 溢出保护与白名单裁剪) 以及 `apps/mistyberry-board` 独立前后端测试与 `forge-sandbox-verify.sh` 无网洁净室验证。
