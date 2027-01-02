# MistyBerry Board（个人白板）

`mistyberry-board` 是 MistyBerry 的独立全栈个人白板与任务编排软件包（`.mbpkg`），结合自由画布空间、绑定任务状态的泳道（Status-Bound Swimlanes）、图片二进制附件、时间提醒常驻轮询与受内核静态 MCP 网关管控的主脑协同接口（`board-mcp`）。

## 核心特性

1. **账号级零隐式身份隔离**：所有工作空间、泳道、任务卡片、便签、依赖连线、MCP 幂等回执与磁盘图片附件均按内核网关核验后的 `AccountId` 严格物理隔离。
2. **默认收件箱与状态泳道双向联动**：账号首次访问或检索工作空间时原子初始化默认「收件箱 / Inbox」及四条水平状态泳道（`todo`、`in_progress`、`blocked`、`done`）。任务拖入绑定状态的泳道自动同步状态与 `completedAtMs`；修改任务状态自动迁移至匹配状态泳道并按无重叠垂直槽位排布（必要时自动扩展泳道高度）。
3. **二进制图片附件魔数校验**：上传附件严格核查前导魔数（PNG、JPEG、GIF、WebP，单张上限 8 MiB、单任务最多 12 张），拒绝伪装的 SVG、HTML 或空载荷，读取时强制下发 `X-Content-Type-Options: nosniff`。
4. **常驻时间提醒与实时 SSE 同步**：以 `backend.lifecycle: "daemon"` 运行周期提醒扫描器，在 `remindAtMs` 到期时幂等标记并经 `IMistyBerryKernelSdkClient` 投递桌面通知，同时通过 `/events/stream` SSE 向同账号在线白板窗口实时推送变更事件。
5. **受控静态 MCP 服务（`/mcp-service/*`）**：为内核 `board.*` 静态工具提供工作空间语义评分匹配、快照检视、任务搜索及基于 `(account_id, operation_id)` 的幂等创建、乐观锁更新与依赖图防环连线，不暴露硬删除接口。

## 本地验证

```bash
bash scripts/verify/csharp-xml-comments.sh --roots apps/mistyberry-board
bash scripts/verify/csharp-style.sh --roots apps/mistyberry-board
bash scripts/verify/aot-boundary.sh --roots apps/mistyberry-board
dotnet restore apps/mistyberry-board/server -r linux-x64 --locked-mode
dotnet publish apps/mistyberry-board/server -c Release -r linux-x64 --no-restore
dotnet restore apps/mistyberry-board/tests --locked-mode
dotnet test apps/mistyberry-board/tests -c Release --no-restore
(cd apps/mistyberry-board/web && pnpm typecheck && pnpm test && pnpm build)
./apps/mistyberry-board/build-mbpkg.sh
```
