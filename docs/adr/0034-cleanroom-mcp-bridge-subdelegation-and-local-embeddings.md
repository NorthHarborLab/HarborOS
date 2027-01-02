# 0034 洁净室 MCP 桥接, 跨包受限子委托, 本地文本嵌入与 Forge 无网构建

状态: 采纳。补充 [0004 统一 AI CLI 运行时](0004-unified-ai-cli-runtime.md), [0026 静态 MCP 工具](0026-mcp-tools.md) 与 [0023 本机推理进程池](0023-cpu-inference.md)。

## 背景和约束

`AiCliService` 的洁净室模式此前未向 `agy`/`codex` 挂载受控 MCP stdio 服务; 跨包派工缺少不可递归的受限子委托票据及 `MistyBerry Agent` 受控派工接口; 内核 `/sdk/v1/ai/embeddings` 仅支持远程 HTTP 提供商, 缺少无外网本地 CPU 文本向量化路径; `forge-sandbox-verify.sh` 仅做静态归档校验, 未支持断网洁净室锁定构建与单测。

为遵守 `Directory.Build.targets` 对 `kernel/` 基础库的零内部引用限制, 新增独立零依赖 Native AOT 桥接可执行工程放置于 `sdk/MistyBerry.McpBridge/`。

## 备选方案与决定

1. **洁净室 Native AOT MCP stdio 桥接器与撤票断路**
   - `sdk/MistyBerry.McpBridge` (`mistyberry-mcp-bridge`) 仅接收 `--socket <unix-socket>`, 在 `stdin`/`stdout` 与 Unix 域套接字间逐行转发受限 MCP JSON-RPC (上限 256 KiB), 不持有任何实例令牌或内核套接字路径。
   - `AiCliCleanroomMcpHost` 在每轮独占的 `sandboxRoot/mcp/mcp.sock` 上启动监听, 只挂载 `mistyberry-mcp-bridge` 与 `mcp.sock` 进入 `bwrap`, 仅放行 `initialize`, `notifications/initialized`, `ping`, `tools/list`, `tools/call` 并强制绑定该轮单张票据; 票据吊销, 耗尽或轮次取消时立即断开监听并清理套接字。
   - 当提供 `systemInstructions` 时, 在只读 `/workspace` 写入受控 `AGENTS.md` 统帅域重框规则。
2. **MCP 单层受限子委托票据与 `MistyBerry Agent` 派工服务**
   - Ops 迁移 `0014_mcp_subdelegation.sql` 增加 `parent_ticket_id` 与 `issuer_app_id`。
   - `POST /sdk/v1/tickets/subdelegate` 强制单层 (`parent_ticket_id IS NULL`), 工具与范围取子集, `MaxCalls` 与 `ExpiresAtMs` 不超过父票据剩余额度与期限, 核验目标应用及账号授权, 并在每次校验时复核父票据仍有效且支持父票/批次级联吊销。
   - `mistyberry-agent` 升级至 `1.4.0`, 声明 `services.tasks` (`/dispatch`), 新增 `read-only-analysis` 与 `isolated-worktree` 两种幂等派工模式, 内核静态目录新增 `agent.tasks.create`, `agent.tasks.status`, `agent.tasks.cancel` (工具总数增至 33 项)。
3. **通用端侧 CPU 文本 Embedding 与 Forge 离线构建**
   - `MistyBerry.Inference` (`0.1.0-dev.3`) 新增 `LocalTextEmbeddingManifest` 与 `LocalTextEmbeddingEngine`, 通过 `CpuInferencePool` 校验权重 SHA-256 与冷启动试向量 (维度, 有限值, L2 归一化) 并按账号复用。
   - `SdkAi.Embeddings` 支持显式配置的 `protocol == "local-cpu"` 模型 (零外发, 零成本记账); 未配置或 `mock` 仍严格返回 `503 embedding_model_not_configured`, 禁止生成伪造向量。
   - `scripts/verify/forge-sandbox-verify.sh` 新增可选 `--build-source`, `--sdk-dir`, `--nuget-cache`, 在 `bwrap --unshare-net` 断网洁净室内执行离线锁定还原, 测试, Native AOT 发布与原有静态边界复核。

## 影响与验证

新增 Ops `0014` 迁移与 `sdk/MistyBerry.McpBridge` 工程, `MistyBerry.AppSdk` 与 `MistyBerry.Inference` 分别升至 `0.2.0-dev.5` 和 `0.1.0-dev.3`, `mistyberry-agent` 升至 `1.4.0`。通过洁净室桥接与撤票断路测试, 子委托四重衰减与级联吊销测试, `local-cpu` 嵌入校验测试, Agent 冒烟与 Forge `--build-source` 实测验证。
