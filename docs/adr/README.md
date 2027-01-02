# 架构决策记录

架构决策记录（ADR）保留影响多个模块或长期兼容性的选择及其依据。新增跨层依赖、变更身份边界、持久化格式、SDK 兼容性或发布信任模型时应建立记录。一般缺陷修复在 PR 中说明即可。

## 现有记录

- [0001 保持应用制品与内核源码隔离](0001-artifact-boundary.md)

- [0002 显式请求身份、私库写入与独立制品](0002-request-and-release.md)
- [0003 独立应用的后台运行与数据所有权](0003-app-storage-and-background.md)
- [0004 统一本机 AI CLI 流式运行时与分级门控](0004-unified-ai-cli-runtime.md)
- [0005 应用注册文件库](0005-file-libraries.md)
- [0006 相册媒体浏览、自动归类和定向共享](0006-photo-media.md)
- [0007 相册派生媒体和动态共享](0007-photo-library.md)
- [0008 相册整理、导入与受控检索](0008-photo-workflows.md)
- [0009 相册本地检测与私密相册](0009-photo-privacy.md)
- [0010 相册本地图文检索](0010-photo-semantic.md)
- [0011 原件元数据写回与单文件授权](0011-photo-writeback.md)
- [0012 手机照片单向原件备份与隔离审核](0012-photo-mobile-backup.md)
- [0013 相册按需下载中文搜图模型](0013-photo-model-download.md)
- [0014 相册后台并发与检查点](0014-photo-concurrency.md)
- [0015 后台许可采样与相册模型复用](0015-photo-execution.md)
- [0016 软件中心 JSON 包源](0016-store-json-index.md)
- [0017 相册后台分段计时与分页完整性](0017-photo-pipeline.md)
- [0018 相册图文索引重建与核权补足](0018-semantic-generation.md)
- [0019 软件源索引信任与续传](0019-repository-trust.md)
- [0020 用户发起的只读任务与回执](0020-agent-receipts.md)
- [0021 系统任务和工具票据按账号隔离](0021-task-owner.md)
- [0022 资源压力与后台让位](0022-resource-scheduling.md)
- [0023 本机 CPU 推理进程池](0023-cpu-inference.md)
- [0024 人物分层与纠错](0024-photo-people.md)
- [0025 视觉属性与场景标签](0025-scene-labels.md)
- [0026 MCP 受控工具](0026-mcp-tools.md)
- [0027 受限文件与任务工具](0027-file-task-tools.md)
- [0028 操作审批与回执](0028-operation-receipts.md)
- [0029 文件库批量操作与补偿](0029-library-compensation.md)
- [0030 相册恢复凭证](0030-photo-recovery.md)
- [0031 软件包激活和配套私库恢复](0031-package-recovery.md)
- [0032 后台活跃期抢占退让与进程树资源硬限制](0032-background-yielding-and-tree-limits.md)
- [0033 统一桌面治理中心, 伴生浮层桥接与后台只读委托](0033-desktop-governance-and-companion-bridge.md)
- [0034 洁净室 MCP 桥接, 跨包受限子委托, 本地文本嵌入与 Forge 无网构建](0034-cleanroom-mcp-bridge-subdelegation-and-local-embeddings.md)
- [0035 主脑前置能力收口 Wave 2: AI 预算配额脉冲, 受控派工工作树, 端侧中文 ONNX 向量与 Forge 沙箱外签名治理](0035-mind-prerequisites-wave2-pulse-worktree-onnx-forge.md)
- [0036 前后端 SDK 中间版本升级、标准布局与动效体系及全量应用重构](0036-sdk-layout-motion-and-ecosystem-v2.md)
- [0037 MistyBerry Ladder 宿主机网络速率历史](0037-ladder-rate-history.md)
- [0038 MistyBerry Browser 瞬态沙箱隔离与主脑受控治理](0038-mistyberry-browser-sandbox-and-mind-governance.md)
- [0039 内置零依赖合成层动效引擎替代 GSAP](0039-zero-dependency-motion-engine.md)
- [0040 宿主机物理网卡持久化管理、30 秒防失联回滚与内置 WireGuard 虚拟组网](0040-host-network-and-wireguard.md)
- [0041 MistyBerry Browser 自适应画面与单向视频](0041-browser-video.md)
- [0042 MistyBerry Board 个人白板状态泳道与受控静态 MCP 服务](0042-mistyberry-board-whiteboard-and-mcp.md)
- [0043 MistyBerry Mind 主脑一期: Soma 四层神经门控, 多模态文字语音共生与桌面双态栖息](0043-mistyberry-mind-phase1-and-voice-symbiosis.md)
- [0044 打包预检与系统包权限基线](0044-packager-system-policy.md)
- [0045 主脑事件恢复与只读交付](0045-mind-reliable-delivery.md)
- [0046 按能力选择 AI 渠道与核算调用](0046-ai-capability-routing.md)
- [0047 离线中文偏好范围分类](0047-offline-decision.md)
- [0048 按渠道授权线上决策](0048-online-decision.md)
- [0049 有界本地候选重排](0049-local-rerank.md)
- [0050 主脑只读任务与交付](0050-mind-readonly.md)
- [0051 主脑记忆与只读流程复用](0051-mind-memory.md)
- [0052 主脑受控执行与离线传承](0052-mind-local-workflows.md)
- [0053 主脑成长、资料整理和提醒审批](0053-mind-evolution.md)
- [0054 工作区 Codex 双向交互](0054-codex-interactions.md)
- [0055 独立的 MistyBerry AI Runtime 系统服务](0055-ai-runtime.md)
- [0056 引擎适配、手动激活与本机配置同步](0056-runtime-engine-adapters.md)
- [0057 在 AI 配置中管理本机引擎](0057-ai-settings-management.md)
- [0058 在 Agent 中分开模型直连和编程助手](0058-agent-api-modes.md)
- [0059 统一轮次与显式上下文](0059-ai-input-and-turns.md)
- [0060 MistyBerry Browser 双运行引擎](0060-browser-selkies.md)

- [0061 在独立浏览器沙箱验证工作区页面](0061-agent-browser-verification.md)
- [0062 在 Browser 选择容器引擎时准备镜像](0062-browser-image-build.md)
- [0063 应用按窗口接管标题栏](0063-window-frame.md)
- [0064 浏览器原生窗口操作与桌面浮动工具栏](0064-browser-desktop-controls.md)
- [0065 浏览器桌面拖动和显式文本传递](0065-browser-desktop-input.md)
- [0066 个人浏览与主脑协作分开启动](0066-browser-session-mode.md)
- [0067 浏览器会话授权与桌面文件选择](0067-browser-desktop-portal.md)
- [0068 新增原生 ACP 编程引擎](0068-native-acp-engines.md)
- [0069 编程助手审阅与目标协作](0069-agent-harness.md)
- [0070 浏览器桌面环境和会话诊断](0070-browser-desktop-diagnostics.md)
- [0071 浏览器扩展与多设备协作](0071-browser-connect.md)

- [0072 MistyBerry 品牌迁移](0072-mistyberry-brand-migration.md)
- [0073 雾莓软件包名称与签名域](0073-mbpkg-package-format.md)
- [0074 MistyBerry 独立身份与全新安装](0074-mistyberry-identities.md)
- [0075 主脑派工、交付与逐轮费用](0075-mind-dispatch-receipts.md)

## 新建记录

按下一个可用四位编号创建 `NNNN-short-name.md`，在本页加链接。提案不自动改变根规范。已采纳决策发生变化时新增替代记录，双向链接并保留原背景。

```markdown
# NNNN 决策标题

状态（提议、采纳、废弃或被替代）与关联变更

## 背景和约束
写明使用场景、现有边界与失败后果。

## 备选方案与决定
按兼容性、安全、维护成本和可验证性比较，说明取舍。

## 影响与验证
列出受影响的组件、迁移顺序、测试、回退方法和相关文档。
```
