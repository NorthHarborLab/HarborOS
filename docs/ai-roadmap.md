# Harbor AI 七阶段开发计划

本文统一 Harbor AI Runtime、AI 配置和 Harbor Agent 的阶段编号。先完成 P0，再顺序推进 P1。拆分内核、发布基础应用和管理界面是支撑工作，不单独占用阶段。每次交付都按实际请求路径和测试证据更新进度。能在菜单中选择某项能力，不能证明后端已完成执行。

## 原始实施顺序

| 阶段 | 主要工作 | 优先级 | 基线核对 |
| --- | --- | --- | --- |
| 第一阶段 | 纯净 API、模型协议抽象、能力发现、统一事件契约 | P0 | 部分完成 |
| 第二阶段 | 完整 agy ACP 接入，兼容现有 Codex App Server | P0 | 部分完成 |
| 第三阶段 | 统一 Skill、MCP 注册中心和授权同步 | P0 | 部分完成 |
| 第四阶段 | 多模态附件、代码引用、会话与项目管理 | P1 | 部分完成 |
| 第五阶段 | Harbor Browser 编程自动化与可视化验证 | P1 | 待集成 |
| 第六阶段 | OpenCode、DeepSeek Harness、Cursor 适配 | P1 | 待接入 |
| 第七阶段 | 完善 Harbor 自研 Harness、多 Agent 协作和生产验收 | P1 | 有基础能力，待整体验收 |

## 基线核对

本次核对使用 Harbor Agent 1.8.0、Harbor AI Runtime 1.2.0、AI 配置 1.2.0 的源码及候选包。版本指交付件，用户可自行选择安装时间。前三阶段的目标如下。

### 一、纯净 API 与统一协议

- 已实现。[引擎注册](../apps/system/ai-runtime/server/Engines.cs)和[能力定义](../apps/system/ai-runtime/management/EngineDefinition.cs)管理 Codex、agy 和 OpenAI 兼容协议。模型走内核网关，密钥和预算留在内核。[模型轮次](../apps/harbor-agent/server/ModelTurns.cs)分开单条原文与编程助手，直连不注入系统指令、历史、Skill、MCP 或工作区工具。
- 待补齐。统一模型和原生 CLI 的可消费事件语义、工具状态、用量与唯一终态。让调用方依据实际发现的输入能力决定能否发送，而非根据平台名称推测。为未知能力、断流和错误建立契约测试。

### 二、agy ACP 与 Codex App Server

- 已实现。[发现](../apps/system/ai-runtime/server/Discovery.cs)和[隔离执行](../apps/system/ai-runtime/server/Streaming.cs)已使用 ACP。Codex 支持原生会话、审批、提问、追加指令、压缩、历史、分叉和工具目录。见 [Codex 交互边界](sdk.md#codex-工作区交互)。
- 待补齐。[工作区启动路径](../kernel/Harbor.Kernel/SystemTools/AiCliService.Runtime.cs)仍使用 agy 单向输出。需要双向 ACP 初始化、创建与恢复会话、按能力选择模型和模式、增量与工具更新、权限请求、取消、断线处理以及可用的历史操作。每次依据引擎声明协商，不虚构平台没有的功能。隔离模式必须保持只读。Codex App Server 路径需回归。

### 三、Skill 与 MCP 注册和授权

- 已实现。[本机管理库](../apps/system/ai-runtime/management.md)和 [AI 配置](../apps/system/ai-settings/web/README.md)共用清单、平台差异、预览与同步。已处理目标选择、冲突、撤回、管理员身份及写入确认。Agent 提供管理入口。
- 待补齐。把资源对每个平台的授权状态、实际落地情况、差异和撤销结果展示为可核对的闭环。区分用户批准的配置同步、原生登录和每次工具执行审批。只同步允许的配置和凭据引用，不复制 OAuth 令牌、登录状态或私钥。验证拒绝、撤权、外部变更和跨账号隔离。

### 四、上下文与工作区

- 已实现。项目绑定、默认引擎和模型、工作树、项目筛选置顶、会话管理、排队、侧聊和原生历史已有入口。附件、引用存在界面组件，但 [Agent 的提交路径](../apps/harbor-agent/server/Sessions.cs)仍拒绝非空输入。
- 待补齐。让用户在发送前检查图片、文本、文件及行范围和对话摘录。验证来源、账号、工作区、大小、内容版本和接收引擎，支持删除、失败重试和重开核对。原生模型按能力使用结构化输入，直连保持仅发送显式文本。补齐项目与会话的保存、搜索、恢复、归档及并发保护，覆盖主区和侧聊。

### 五至七、后续验收范围

- 第五阶段由浏览器接收显式授权，按工作区隔离操作并展示页面、截图、交互结果和验证记录。已有端口预览只覆盖打开页面。
- 第六阶段按具体平台验证安装、登录、模型、输入、操作、计费、取消与恢复，加入引擎目录后才能宣称已接入。
- 第七阶段在[编程助手和受控派工](../apps/harbor-agent/README.md)上完善上下文策略、补丁和测试、任务协作、资源与费用控制。真实账号、真实平台、生产升级与回退需要独立验收。

## 证据和交付

[交互测试矩阵](testing.md#harbor-agent-工作区交互验收)列出验收入口。[模型轮次契约](sdk.md#harbor-agent-模型轮次)、[引擎与同步决策](adr/0056-runtime-engine-adapters.md)、[管理界面决策](adr/0057-ai-settings-management.md)和[会话策略决策](adr/0058-agent-api-modes.md)记录各组件边界。

Agent 1.8.0 已通过 371 项前端测试、原生套接字冒烟、两项内核 CLI 流测试和包验签。在隔离桌面上，真实内核和 Runtime 调用回环模拟模型，核对了两次直连原文、助手指令与历史、读文件及工具回传、六个配置入口。未用生产账号发起付费推理。不能把这些结果计作完整 ACP、多模态或生产验收。
