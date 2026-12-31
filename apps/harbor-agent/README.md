# Harbor Agent 1.6.5

Harbor Agent 是独立的 HarborOS 软件包。前端使用 Vue 3 和[桌面 SDK 1.2.3](web/vendor/harbor-desktop-sdk-1.2.3.tgz)。后端使用 .NET 11 Native AOT、Harbor.AppSdk 0.3.0 和 Microsoft.Data.Sqlite 11.0.1。

## 构建和验收

在 HarborOS 根目录运行以下命令。构建需要已导出的 NuGet SDK、可用的本机 NuGet 回退缓存、Node.js 24 和 pnpm 10。

```bash
bash scripts/verify/csharp-xml-comments.sh --roots apps/harbor-agent/server
bash scripts/verify/csharp-style.sh --roots apps/harbor-agent/server
bash scripts/verify/aot-boundary.sh --roots apps/harbor-agent/server
bash apps/harbor-agent/build-hpkg.sh
node apps/harbor-agent/tests/smoke.mjs
pnpm --dir apps/harbor-agent/web test
```

无参数构建会生成 `stage/`，其中包含静态前端、清单、原生后端和 SQLite 运行库。也可将 `HARBOR_STAGE_PARENT` 指向一个空目录，生成独立的 `harbor-agent/` 候选。可把候选内的 `server/linux-x64/harbor-agent-server` 路径作为 smoke 脚本的首个参数。发布签名按[软件包流程](../../docs/packaging.md)另行处理。

`tests/smoke.mjs` 从暂存目录启动原生后端，在应用的 `.local/` 下创建临时 Git 仓库和 Unix 套接字。用本机 Git 验证文件、提交、检查点和只读派工前后的状态，以模拟内核验证握手时序、预算拒绝、重复请求和状态变动。测试结束时删除临时目录。真实引擎授权、桌面票据和宿主机访问仍依赖安装环境。

## 只读派工

1.6.5 修复了 `read-only-analysis` 在创建请求结束后才尝试打开 CLI 流的问题。Agent 在当前前台请求内等待内核校验工作区、身份和预算并返回流响应头。握手失败直接返回失败回执。成功时先返回 `running`，后台仅消费已打开的流，不保存身份、票据或令牌。调用方通过 `agent.tasks.status` 领取结果。

创建和首次领取时分别用当次身份解析共享工作区，核对路径、登记时间与 Git 状态摘要。工作区必须支持 `git status --porcelain=v2 --branch --untracked-files=all`。状态变化、无法核验、CLI 没有成功终帧或没有正文时，任务不能提供成功证据。检查覆盖分支、提交、索引与工作树状态、未跟踪文件名。已修改文件继续改动但状态不变、忽略文件等情况无法据此识别。只读约束仍由内核 CLI 的 `plan` 模式执行。

## 运行方式

- 内核提供 `HARBOR_APP_SOCKET`、`HARBOR_KERNEL_SDK_SOCKET`、`HARBOR_APP_INSTANCE_TOKEN` 和 `HARBOR_APP_DATA_DIR`。后端检查网关注入的调用者身份。项目设置、会话、事件、待发指令、检查点和审阅保存在私有的 `agent.db`。
- 项目根目录来自 OS 共享工作区。移除主项目会注销共享登记，保留原始仓库文件。并行工作树使用 Git 创建和移除。
- 选择 HarborOS AI 后，可按轮次开启只读工具或直接编辑。直接编辑允许模型在本轮读写工作区。写入前获取文件租约并检查版本，完成或失败后释放租约。
- Codex 和 agy 统一经内核 AI 模块 `POST /sdk/v1/ai/cli/turns/stream`在内核核验的共享工作区中流式执行，由内核统一处理协议解析、会话续接、预算门控、取消强杀与调用账本落库；应用本身不再通过 `host.exec` 直接拉起 CLI 进程。Claude 仅作本机可用性探测。
- `GET /sessions/{id}/stream?afterSeq=N` 从持久事件表继续发送，支持 `Last-Event-ID`。窗口通过队列版本和会话序号派发待发指令。终端使用桌面 SDK 签发的 WebSocket 票据，预览通过系统签发的单次引导地址打开。
- 工作台和编辑器的开发接口全部通过本应用后端转发。参考工作台的额外功能，如容器、SSH 密钥管理、语言服务器、调试适配器和浏览器自动化，未在此版本实现，对应调用返回 `501 unsupported`。
