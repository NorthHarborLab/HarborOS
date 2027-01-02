# MistyBerry 工程文档

先读 [AGENT.md](../AGENT.md) 了解七项核心架构铁律与强制门禁。代理另读 [AGENTS.md](../AGENTS.md)。开发与运维从[工程手册](engineering.md)进入，项目介绍见[中文](../README.md)和[英文](../README.en.md)首页。

## 按任务查阅

| 要做的事 | 先看 | 交付时检查 |
| --- | --- | --- |
| 理解调用链或调整模块边界 | [整体架构](architecture.md) | [架构决策与模板](adr/README.md) |
| 修改任何手写 C#，含工具与测试 | [C# 编码与审阅](csharp.md) | 注释、样式、AOT、写门控和实际受影响的测试 |
| 修改数据库或隐私过滤 | [数据访问与迁移](database.md) | 旧库升级、子树排除、恢复与回退 |
| 开发 Shell、组件、独立前端 | [Vue 与 TypeScript](frontend.md) | [UI、键盘、对比度和动效](ui-design-system.md) |
| 改动通信协议、SDK 或依赖 | [SDK 与兼容性](sdk.md) | [制品导出与锁文件](engineering.md) |
| 离线判断中文偏好范围 | [模型导入、启用与回退](offline-decision.md)、[独立实测](testing.md#离线分类验收) |
| 接入线上决策服务 | [渠道授权与协议](online-decision.md)、[回环验收](testing.md#线上决策验收) |
| 主脑只读派工与验收 | [操作指南](../apps/mistyberry-mind/README.md#0117-只读派工与验收) · [费用与授权边界](adr/0075-mind-dispatch-receipts.md) | [升级与回退](deployment.md#主脑只读派工与验收台) · [逐轮回执与验收台](testing.md#主脑逐轮回执与验收台) |
| 主脑成长与资料 | [设计边界](adr/0053-mind-evolution.md)、[应用说明](../apps/mistyberry-mind/README.md) | [成长与资料验收](testing.md#主脑成长与资料验收) |
| 受控执行与离线交接 | [主脑工作台](adr/0052-mind-local-workflows.md)、[探索舱](../apps/mistyberry-browser/README.md)、[离线恢复](../sdk/MistyBerry.Ark/README.md) | [测试矩阵](testing.md#工作台与离线交接验收) |
| 本地重排与主脑复核 | [排序范围](adr/0049-local-rerank.md)、[派工与唤醒](adr/0050-mind-readonly.md)、[项目记忆和流程复用](adr/0051-mind-memory.md) | [主脑原生跨应用验收](testing.md#主脑原生跨应用验收) |
| 配置和验证 AI 候选路由 | [路由决策](adr/0046-ai-capability-routing.md)、[SDK 契约](sdk.md#候选路由)、[配套升级](deployment.md#候选路由配套升级)与[端到端验收](testing.md#候选路由验收) |
| 开发或验收主脑 | [工作台与语音](../apps/mistyberry-mind/README.md) · [事件恢复与只读交付](adr/0045-mind-reliable-delivery.md) | [滚动与波形](testing.md#主脑对话工作台验收) · [原生跨应用](testing.md#主脑原生跨应用验收) |
| 开发或验收相册 | [相册使用与研发进度](mistyberry-photos.md) · [整理与受控检索](adr/0008-photo-workflows.md) · [私密相册](adr/0009-photo-privacy.md) · [本地搜图](adr/0010-photo-semantic.md) · [模型下载](adr/0013-photo-model-download.md) · [原件写回](adr/0011-photo-writeback.md) · [手机备份](../apps/mistyberry-photos/mobile/README.md) | [相册浏览、归类和共享](testing.md#相册浏览归类和共享) |
| 开发、签名、升级应用 | [软件包生命周期](packaging.md) | 实际包集合、能力差异、无网报告与验签 |
| 规划 AI 能力与核对进度 | [七阶段开发计划](ai-roadmap.md) | [当前交付核对](ai-roadmap.md#当前交付核对) · [第六阶段](ai-roadmap.md#第六阶段的引擎接入) · [第七阶段](ai-roadmap.md#第七阶段的编程助手与团队) · [离线联测](testing.md#新引擎离线联测) |
| 选择编程助手或 API 直连 | [MistyBerry Agent](../apps/mistyberry-agent/README.md#选择会话引擎) · [模型轮次](sdk.md#mistyberry-agent-模型轮次) | [交互验收](testing.md#mistyberry-agent-工作区交互验收) |
| 管理 AI 引擎与跨平台同步 | [AI 配置](../apps/system/ai-settings/web/README.md) · [Runtime 命令](../apps/system/ai-runtime/management.md) | [升级与回退](deployment.md#ai-配置-120-升级与回退) · [权限边界](adr/0057-ai-settings-management.md) · [验收](testing.md#ai-配置的本机管理) |
| 使用 Agent 验证开发页面 | [操作步骤](../apps/mistyberry-agent/README.md#验证开发页面) · [审阅与隔离](adr/0061-agent-browser-verification.md) | [升级顺序与权限](deployment.md#agent-开发页面验证升级) · [本机部署记录](ai-roadmap.md#第五阶段的本机部署记录) |
| 分批更新系统和五个应用 | [顺序与依赖](deployment.md#内核桌面和五个应用的分批升级) | [归档摘要和验证范围](testing.md#五个应用的本地源验收) |
| 多浏览器协作 | [配对和安装扩展](../apps/mistyberry-browser/README.md#连接扩展) · [主脑选择器](../apps/mistyberry-mind/README.md#0113-选择浏览器) | [连接边界](adr/0071-browser-connect.md) · [升级](deployment.md#升级到-browser-0214-与-mind-0113) |
| 安装或验证 MistyBerry Browser | [浏览器运行条件](../apps/mistyberry-browser/README.md) · [隔离与接管](adr/0038-mistyberry-browser-sandbox-and-mind-governance.md) | [升级流程](deployment.md#浏览器双引擎与主脑升级) · [界面对照](../apps/mistyberry-browser/design-qa.md) · [联测与验收](testing.md#mistyberry-browser-与主脑协作验收) · [文件选择和会话授权](adr/0067-browser-desktop-portal.md) · [桌面环境和会话诊断](adr/0070-browser-desktop-diagnostics.md) |
| 订阅或发布软件仓库 | [JSON 包源与优化计划](software-repositories.md) · [包源决策](adr/0016-store-json-index.md) | [元数据、图标、地址与签名安装](testing.md#软件中心-json-包源) |
| 修改授权、代理或高危操作 | [安全开发与评审](security.md) | 失败与撤销路径、审计及敏感数据隔离 |
| 发起审阅、准备里程碑 | [测试与验收矩阵](testing.md) | [贡献指南](../CONTRIBUTING.md)、[变更日志](../CHANGELOG.md) |
| 生产升级或故障恢复 | [部署与回退](deployment.md) | 备份、恢复演练、双服务及三源冒烟 |
| 从旧实例迁入业务数据 | [独立安装边界](adr/0074-mistyberry-identities.md) | [逐项核对账号、应用数据、授权和定时任务](deployment.md#旧实例数据迁移与验收) |

## 协作与维护

- 安全问题请按 [SECURITY.md](../SECURITY.md) 私下报告。协作行为见 [CODE_OF_CONDUCT.md](../CODE_OF_CONDUCT.md)。授权条款以 [LICENSE](../LICENSE) 为准。
- 规范描述应达到的行为。现有脚本与实现的限制在相应章节独立标注。新增规范应给出适用范围、检查方法和失败处理，避免多处复制易变数字。
- 修改目录、端口、配置键、协议或打包流程时，同步检查根规范、专题、两种语言的首页和命令示例。旧模块资料不得覆盖本索引中的现行要求。
