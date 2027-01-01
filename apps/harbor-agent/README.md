# Harbor Agent 1.7.0

Harbor Agent 是独立的 HarborOS 软件包。前端使用 Vue 3 和[桌面 SDK 1.2.3](web/vendor/harbor-desktop-sdk-1.2.3.tgz)。后端使用 .NET 11 Native AOT、Harbor.AppSdk 0.5.0 和 Microsoft.Data.Sqlite 11.0.1。

## Codex 编程工作台

首次部署时先更新内核并确认 [Harbor AI Runtime](../system/ai-runtime/README.md) 已激活，再安装 Harbor Agent 1.7.0。旧内核无法处理交互请求。回退时先降级应用。无需迁移私库表，应用重启会把未完成的本地轮次标为中断。内核能力要求和兼容范围见 [SDK 契约](../../docs/sdk.md#codex-工作区交互)。

1. 在项目目录中按路径、名称、默认模型搜索，按引擎筛选。置顶状态按账号保存。移除项目前先处理运行、等待审批和队列中的轮次。主项目的独立工作树需先移除。
2. 打开工作区，选择 Codex。运行过程中可发送追加指令。停止按钮先请求原生中断，若无响应再取消流。计划模式保持只读。可写模式下，核对命令、文件或本轮网络请求后决定是否放行。工作台显示工具进度、命令输出、变更、计划和模型用量，长输出会截断。
3. 在会话库中搜索对话、改名、收藏或本地归档。本机历史只展示当前工作目录的原生线程，可预览、接续或从某一轮分叉。分叉保留对话上下文，不回滚 Git 文件。预览最多保存 500 条消息及 128000 个文本字符，工具、推理和附件不导入。重复导入同一线程会打开已有的本地会话。原生归档和恢复需要单独确认，并会影响同账号的其他 Codex 客户端。
4. 在 Codex 会话输入区打开项目 MCP，搜索服务和工具，选中工具后提交本轮任务。选中工具会提示模型使用它，不能保证模型一定调用或只调用该工具。实际执行沿用本机 Codex 的配置。计划模式会拒绝需要批准的工具调用。可写模式支持逐次确认无需填写字段的 MCP 请求，拒绝表单填报与外部授权跳转。账号级服务启停经过两阶段确认，影响该本机账号的所有项目。服务列表和工具目录仅向有权限的前台用户开放。
5. 在已有 Codex 会话使用压缩操作可发起原生上下文压缩。仅在 CLI 返回完成通知后判定完成。中断不撤销已经发生的文件修改。

要把同一技能或 MCP 服务配置给 Codex 和 agy，请在 [AI 配置 1.2.0](../system/ai-settings/web/README.md#首次同步) 中选择目标平台，预览并确认同步。需要登录时，按「认证管理」中的提示在同一 Linux 账号的终端完成。回到 Harbor Agent 后开启新会话，检查平台实际发现的工具。同步不会改变已有轮次的权限。

本版使用本机 Codex App Server。与 ChatGPT 云端普通聊天同步、任意 MCP 表单、外部授权页面、跨目录授权和内置浏览器自动化不在已验证能力内。应用不会把交互问题的回答直接写入事件库，所选工具、命令和模型输出可能包含敏感信息，避免在其中放入凭据。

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
- Codex 和 agy 统一经内核 AI 模块 `POST /sdk/v1/ai/cli/turns/stream`在内核核验的共享工作区中流式执行，由 [Harbor AI Runtime](../system/ai-runtime/README.md) 处理引擎协议与会话续接，内核处理预算门控、取消强杀与调用账本落库；应用本身不再通过 `host.exec` 直接拉起 CLI 进程。Claude 仅作本机可用性探测。
- `GET /sessions/{id}/stream?afterSeq=N` 从持久事件表继续发送，支持 `Last-Event-ID`。窗口通过队列版本和会话序号派发待发指令。终端使用桌面 SDK 签发的 WebSocket 票据，预览通过系统签发的单次引导地址打开。
- 工作台和编辑器的开发接口全部通过本应用后端转发。参考工作台的额外功能，如容器、SSH 密钥管理、语言服务器、调试适配器和浏览器自动化，未在此版本实现，对应调用返回 `501 unsupported`。
