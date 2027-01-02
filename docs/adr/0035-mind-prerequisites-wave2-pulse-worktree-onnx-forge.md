# 0035 主脑前置能力收口 Wave 2: AI 预算配额脉冲, 受控派工工作树, 端侧中文 ONNX 向量与 Forge 沙箱外签名治理

状态: 已采纳 (关联变更: `MistyBerry.AppSdk 0.2.0-dev.6`, `mistyberry-agent 1.5.0`, `Core/0022_forge_builds.sql`, `MicaOverlayHost`, `GovernanceCenterModal`)

## 背景和约束

在 ADR 0032–0034 完成了潮汐调度, 进程树 RSS 硬限制, 统一治理中心骨架, 伴生浮层桥接, 账号级后台只读委托, 洁净室 `MistyBerry.McpBridge` 及 `mistyberry-agent 1.4.0` 派工接口骨架后, 进入 `mistyberry-mind` 主脑开发前仍存在以下前置闭环缺口:

1. 只读观察缺少统一的 AI 预算使用量与本机 CLI 配额摘要接口及对应后台只读 MCP 工具。
2. `GovernanceCenterModal` 尚缺 AI 待核对调用直结, 不可变异议意见查询与提交, Ulysses 时间锁 180s 冷静期与应急旁路 (Break-Glass) 交互仪式。
3. `mistyberry-agent` `/dispatch/tasks` 仍停留在 `queued` 占位状态, 尚未驱动真实后台执行, `git worktree` 物理隔离与 diff/rework 返工对比。
4. `local-cpu` 文本嵌入引擎缺少真实的开源中文 ONNX 模型制品与 WordPiece CPU 工作器。
5. `MicaOverlayHost` 尚未渲染提案富卡片 (照片短效预览网格, 代码差异/沙箱回执) 及桌面文件/窗口拖拽引用槽。
6. Autopoiesis 微应用工厂虽已完成 `bwrap --unshare-net` 无网构建验证, 仍缺少内核侧“沙箱外签名 + 审批票据 + 新鲜 Sudo 受控安装/回滚”编排闭环。

## 备选方案与决定

1. **System Pulse AI 预算与 CLI 配额摘要 (`MistyBerry.AppSdk 0.2.0-dev.6`)**:
   - 新增 `GET /sdk/v1/ai/budget-summary` 与 `MistyBerrySdkAiBudgetSummaryResponse`, 汇总 `ai_budget_policies` (`global`, `app:{id}`, `account:{id}`), 当日 UTC 已用/预占/未核对金额, 在途并发与非阻塞缓存的本机 CLI 配额窗口。
   - 新增静态 MCP 工具 `ai.quota` (`AllowBackgroundRead: true`), 目录由 33 扩展为 34 项, 严禁泄露密钥, token 或原始 prompt。
2. **Governance Center 闭环与 Ulysses Break-Glass 谓词**:
   - 新增 `GET /api/governance/audit/dissent` 只读跨月查询 `entry_kind='dissenting_opinion'`。
   - 在 `GovernanceService` 新增 `EvaluateUlyssesBreakGlass`: 强制管理员身份, 有效 Sudo 会话, 去首尾空白 >= 40 字符且去重非空白字符 >= 10 的实质理由, 以及精确确认码 `BREAK-GLASS:{timeLockId}`。默认构造函数仍保持 `(_ => false)` 兼容旧测试, HTTP 路由显式接入该谓词。
   - 前端提供 AI 待核对金额直结 (`PUT /api/system/ai/budgets/{id}/settlement`), 异议列表与提交表单, 以及 180s 禁用倒计时应急旁路仪式。
3. **MistyBerry Agent 1.5.0 真实受控派工与 Worktree 隔离**:
   - 保持按 `operationId` 幂等重放; 后台任务真实执行 `read-only-analysis` (`plan` 模式) 与 `isolated-worktree` (`git worktree add -b mistyberry-dispatch/{taskId} ... HEAD`, 绝不修改主工作分支)。
   - 执行完成后采集 `baseCommit`, `worktreeBranch`, `changedFilesCount`, `insertions`, `deletions`, `diffStat`, `diffSummary`, 新增 `GET /dispatch/tasks/{taskId}/rework` 对比基准与当前状态, 并通过 `SdkMcpAgentDispatch.cs` 白名单投影返回。
4. **端侧 CPU ONNX 中文文本向量制品 (`BAAI/bge-small-zh-v1.5`)**:
   - 采用与 `mistyberry-photos` 一致的零 Python Node.js + `onnxruntime-node` WordPiece 工作器 (`scripts/inference/text-embedding-worker.mjs`)。
   - 权重与词表通过 `scripts/inference/prepare-bge-small-zh.sh` 外置装配至 `/var/lib/mistyberry-os/models/bge-small-zh-v1.5/`, 记录真实 SHA-256 与 `dimension: 512`, **严禁将模型权重提交进 Git**。
5. **MicaOverlayHost 富卡片与拖拽引用**:
   - 安全解析 `proposal.actionPayloadJson`, 仅渲染受控相对路径 (`/api/...`, `/packages/...`) 的照片网格预览卡与代码差异/沙箱验证回执卡。
   - 新增拖拽引用目标区, 兼容 `application/x-mistyberry-ref`, `text/plain` 与本地文件元数据芯片, 全量遵循语义 CSS Token (零硬编码 hex 色值) 与双语 `i18n.ts`。
6. **Autopoiesis 沙箱外签名与治理安装/回滚 (`Core/0022_forge_builds.sql`)**:
   - 新增 `governance_forge_builds` 表与 `/api/governance/forge/{verify,builds,builds/{id}/sign-and-install,builds/{id}/rollback}` 端点。
   - `forge-sandbox-verify.sh` 增加 `--stage-out <dir>` 导出未签名产物; 校验其不含 `signature.json` 后创建 `forge.install` 审批票据。
   - 仅当审批票据为 `approved` 且管理员具备有效 Sudo 会话时, 才由内核进程在沙箱外读取 `LocalPublisherKeyStore` 调用 `MbpkgArchiveBuilder.PackDirectory` 签名并通过 `MbpkgPackageInstaller.InstallAsync` 安装; 回滚仅恢复旧版本已签名 `.mbpkg` 或卸载首次安装应用。

## 影响与验证

- 受影响组件: `MistyBerry.AppSdk` (`0.2.0-dev.6`), `MistyBerry.Kernel`, `MistyBerry.Agent` (`1.5.0`), Shell (`GovernanceCenterModal.vue`, `MicaOverlayHost.vue`), `scripts/verify/forge-sandbox-verify.sh`, `scripts/inference/*`, Playwright E2E (`notifications.spec.ts`, `governance-and-companion.spec.ts`)。
- 兼容与回退: `web/packages/*` 保持不变, npm SDK 产物字节不变; 线上升级前执行 SQLite 热备份与二进制备份, 不自动升级已安装的 `mistyberry-photos 0.8.0` / `mistyberry-agent 1.1.0`, 不修改现有应用能力授权, 不触碰 `/opt/mistyberry/ladder/`。
- 验证矩阵: C# XML/风格/AOT 门禁, `dotnet test MistyBerry.slnx`, `TidalBenchmarks`, 4 路 Native AOT 发布, Shell 全部前端校验与 Playwright 测试, `check-packages.mjs`, `verify-app.sh apps/mistyberry-agent/manifest.json`, `LocalTextEmbeddingTests` 真实语义相似度测试, 以及 `forge-sandbox-verify.sh --build-source --stage-out` 无网构建验证。
