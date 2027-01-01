# Harbor AI Runtime 本机管理（1.1 起）

软件中心安装或升级 `ai-runtime` 后，在需要同步的 Linux 账号下运行。示例沿用默认数据目录，要求当前用户有权执行这个已安装程序。其他用户可使用受信发布者提供的同版本工具。禁止用 sudo 代替目标账号运行。管理命令独立于常驻进程，常驻服务和模型没有写入入口。1.2.0 起还可使用[AI 配置的受控管理页](../ai-settings/web/README.md)。两个入口共用归属记录，操作前请核对完整清单。Harbor Agent 的技能目录与原生工具仍通过原 SDK 发现。

## 能力边界

| 通道 | 执行和会话 | 本机管理 |
|---|---|---|
| Codex | App Server，模型和额度、技能、历史、归档、分叉、续接、追加消息、中断、审批及工具目录 | `~/.codex/skills` 和 `~/.codex/config.toml`，HTTP 可引用令牌环境变量 |
| agy | 工作区、洁净室与发现统一使用 ACP，支持按能力续接、历史、分叉、审批、取消、命令、模式、模型与用量 | `~/.gemini/config/skills` 和 `~/.gemini/config/mcp_config.json` |
| 原生 API | 内核已配置的 OpenAI 兼容模型，支持流式响应和工具调用 | 只使用本次请求显式提供的消息和工具，不加载 CLI 配置、技能或 MCP，不追加默认提示词 |

`engines` 列出静态支持范围。具体模型、权限和可用性仍依赖本机安装与登录。结构化分类是独立的显式操作。兼容 API 的其他厂商可以走已有供应商及模型路由，需分别验证实际字段、用量和限额。未实现 Cursor 和 DeepSeek 专属 CLI。引擎入口在 [Engines.cs](server/Engines.cs)，配置格式在 [McpFormats.cs](management/McpFormats.cs)。新实现按操作注册处理函数。新增受特权约束的执行器须单独核验宿主身份和启动策略。

## 配置一次，同步到多个平台

已经在[桌面管理清单](../ai-settings/web/README.md#首次同步)中维护资源时，先用下方的 `list` 检查托管范围。命令行从指定的文件读取清单，桌面从应用私有目录读取清单。两个入口都按完整清单同步。切换入口前先补齐要保留的项目，尤其要检查预览里的撤回项。

从仓库根目录复制[示例目录](examples/)到自己的私有配置目录。示例使用保留的无效域名，实际应用前必须替换为自己信任的地址，或将 `mcp` 设为空数组。保留这份配置作为后续更新的一处来源。工具不在后台轮询文件。

```bash
runtime=/var/lib/harbor-os/private-apps/ai-runtime/1.3.0/linux-x64/harbor-ai-runtime
"$runtime" engines | jq
"$runtime" list | jq
config="$(mktemp -d "$HOME/harbor-ai.XXXXXXXX")"
cp apps/system/ai-runtime/examples/* "$config/"
profile="$config/profile.json"
"$runtime" plan "$profile" | jq
```

检查源文件、命令参数、目标和预览。将预览给出的 `revision` 复制给下面的命令。提交前会重读配置和源文件。若文件变化，必须重新预览。再次执行 `plan` 应显示空的 `changes`。

```bash
read -r -p '输入已核对的 revision ' revision
"$runtime" apply "$profile" "$revision"
"$runtime" list | jq
"$runtime" plan "$profile" | jq
```

- 清单必须包含 `schema: 1`、`skills` 和 `mcp`。每次提交完整期望状态。每条记录都显式选择 `targets`。移除一个目标会撤回该端托管项。删除某条记录会撤回所有端的该项。只检查托管项，`list` 不包含其他手动安装的资源。
- 技能 `source` 为清单目录下的 Markdown 文件，顶端需要单行 `name` 和 `description`，名称须和声明一致。用 `variants` 覆盖某个平台的正文。附属文本文件通过 `files` 数组逐项声明，例如 `["references/rules.md", "scripts/check.sh"]`。相对路径从各自入口所在目录计算。仅支持 `references`、`assets`、`scripts` 下的受限文本格式，脚本按私有文本写入，不自动执行。
- 远程 MCP 使用 HTTPS 或回环 HTTP，拒绝 URL 账号、查询参数和片段。Codex 独有的 `bearerTokenEnv` 填环境变量名。agy 无法等价映射时，预览会拒绝整个配置。stdio 示例见下方。命令由原生 CLI 后续启动，仅使用可信程序。清单不接收任意环境、请求头或 OAuth 令牌，切勿将秘密作为普通参数写入。
- 管理器将归属及摘要保存在 `~/.config/harbor-ai-runtime/managed.json`。两个平台分别保留既有配置。符号链接、同名条目、外部改写或不支持的目标会使操作失败。先备份原生配置，检查手动改动后再决定合并方案。单文件原子替换，普通写入错误按相反顺序撤回。断电和并发外部修改仍需人工核对。回退 Runtime 版本不会自动修改用户配置。
- 变更后在新会话中确认。按需运行 `codex mcp list`、`agy mcp list`，在 AI 配置中手动刷新发现结果。该流程不授权登录，不传递账号令牌，也不会自动把平台工具暴露给洁净室。使用非默认主目录、企业托管配置或自定义技能位置时，请先检查目标路径。

```json
{
  "name": "local-docs",
  "targets": ["agy", "codex"],
  "command": "/usr/local/bin/docs-mcp",
  "args": ["--stdio"]
}
```

平台格式参见 [Codex MCP](https://developers.openai.com/codex/mcp/)、[Codex Skills](https://developers.openai.com/codex/skills/)、[Antigravity MCP](https://antigravity.google/docs/mcp/) 和 [Antigravity Skills](https://antigravity.google/docs/skills/)。
