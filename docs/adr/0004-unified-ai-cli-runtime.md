# 0004 统一本机 AI CLI 流式运行时与分级门控

状态为提议，适用于内核 AI 服务、`MistyBerry.AppSdk` 与所有调用本机 CLI 引擎的独立应用。

## 背景和约束

此前引擎探测、目录发现、扩展管理与只读单轮文本生成（`/sdk/v1/ai/cli/complete`）已收口至内核 `AiCliService`，但 `mistyberry-agent` 的多轮流式编程会话仍借 `host.exec` 经 `OpenProcessStreamWebSocketAsync` 自行拉起 `agy stream-json` 与 `codex app-server`，并在结束后事后调用 `/sdk/v1/ai/cli/invocations` 补报账本。该分裂导致协议实现分叉、预算门控与进程强杀难以统一，也不利于未来 `mistyberry-mind` 复用同一套受控 CLI 洁净室通道。

## 决定

- **统一流式 CLI 端点**：在内核 SDK 网关新增 `POST /sdk/v1/ai/cli/turns/stream`（`text/event-stream`，需 `ai.invoke` 能力），由 `MistyBerry.AppSdk 0.2.0-dev.3` 提供 `StreamAiCliTurnAsync`、`MistyBerrySdkAiCliTurnRequest` 与 `MistyBerrySdkAiCliTurnEvent`。底层 `agy` / `codex` 进程启动、跨 UID 降权、协议解析、取消强杀与调用账本落库全部收口至内核 `AiCliService`。
- **双形态运行模式与工作区鉴权**：
  - `workspace` 模式必须传入 `workspaceId`，由内核查 `sdk_workspaces` 校验账号归属与工作区能力（`plan` 需 `workspaces.read`，写模式需 `workspaces.rw`），严禁应用提交任意宿主机目录路径。
  - `cleanroom` 模式忽略工作区，由内核基于 Bubblewrap（`bwrap`）创建空白只读 `/workspace` 与隔离 `/cleanroom/home`，默认拒绝原生文件写入与终端权限请求，并预留 `systemInstructions` 供后续主脑等受控编排场景使用。
- **分级预算门控（方案 A，统一覆盖 `/sdk/v1/ai/cli/turns/stream` 与 `/sdk/v1/ai/cli/complete`）**：
  - 后台委托任务（携带 `taskId`、受托任务令牌或缺少在途用户身份）必须同时具备有效的 `ai_cli_reservations` 正数上限（支持按 `(engine, model)` 精确匹配或回退 `model='default'`）与对应预算策略，否则返回 `403 ai_budget_required`。
  - 在途用户的交互式调用（包括流式研发会话与 `mistyberry-code` / `mistyberry-agent` 无状态单轮提交说明生成）若已配置 `ai_cli_reservations` 正数上限，强制走原子预占与并发门控；未配置预占价格上限时，仍按已配置的并发与日限策略限流并允许执行，同时由内核统一向 `ai_invocations` 写入真实令牌与耗时账本，不再依赖应用事后补报。
- **兼容与弃用策略**：`/sdk/v1/ai/cli/invocations` 暂时保留以兼容尚未升级的 `MistyBerry.AppSdk 0.2.0-dev.2` 消费方；新版本 `mistyberry-agent` 迁移至 `/sdk/v1/ai/cli/turns/stream` 后停止调用该事后补报端点，并不再借 `host.exec` 拉起 AI CLI。

## 验证与回退

按[SDK 规范](../sdk.md)导出 `MistyBerry.AppSdk 0.2.0-dev.3`（保留 `0.2.0-dev.2`），更新 `mistyberry-agent` 锁文件，通过内核单元测试验证权限校验、越权工作区拦截、引擎停用、分级预算、流式事件归一化与取消强杀，并通过 `mistyberry-agent` 独立打包、冒烟测试及全部 Roslyn/AOT 门禁。回退时恢复旧版 `mistyberry-agent` 包，内核保留的旧接口维持兼容。
