# 0043 MistyBerry Mind 主脑一期: Soma 四层神经门控, 多模态文字语音共生与桌面双态栖息

状态: 采纳。补充 [0004 统一本机 AI CLI 流式运行时](0004-unified-ai-cli-runtime.md), [0026 MCP 受控工具](0026-mcp-tools.md), [0033 统一桌面治理中心, 伴生浮层桥接与后台只读委托](0033-desktop-governance-and-companion-bridge.md), [0034 洁净室 MCP 桥接, 跨包受限子委托, 本地文本嵌入与 Forge 无网构建](0034-cleanroom-mcp-bridge-subdelegation-and-local-embeddings.md), [0035 主脑前置能力收口 Wave 2](0035-mind-prerequisites-wave2-pulse-worktree-onnx-forge.md) 与 [0042 MistyBerry Board 个人白板状态泳道与受控静态 MCP 服务](0042-mistyberry-board-whiteboard-and-mcp.md)。

## 背景和约束

在完成前置事件总线、账号级持久后台只读委托、伴生胶囊与云母浮层骨架、`MistyBerry.McpBridge` 洁净室桥接以及 `mistyberry-photos` / `mistyberry-agent` / `mistyberry-board` / `mistyberry-browser` 受控静态 MCP 能力后, 系统需要交付第一代主脑 `mistyberry-mind` (`apps/mistyberry-mind`), 同时提供 **A + C 组合交互形态** (桌面 `:81` 静谧琥珀全息伴生 HUD 与常驻云母伴随栏 + `:82` 硅基星冕声学共振球体工作台) 并原生支持**文字输入与语音对话双模无缝交流**。架构必须遵守 [AGENT.md](../../AGENT.md) 七大铁律:

1. **同仓物理隔离与锁文件不可变性**: `apps/mistyberry-mind` 作为第 11 款官方独立全栈 `.mbpkg` 应用, 不得加入 `MistyBerry.slnx` 或 `web/pnpm-workspace.yaml`, 仅消费 `.artifacts/sdk/` 已发布版本化制品 (`MistyBerry.AppSdk 0.3.0`, `MistyBerry.Sqlite 0.3.0`, `MistyBerry.Vector 0.2.0`, `@mistyberry/desktop-sdk 1.2.2`), 保持既有 32 项软件包的 SDK 制品归档字节与锁文件零扰动。
2. **断网零模型可用与防空转烧钱**: 主脑常驻进程 (`backend.lifecycle: "daemon"`) 严禁使用定时轮询唤醒大模型; 即使在无网络、未配置任何推理或语音模型时, 仍须确定性消费授权事件、原子推进游标与八大调质积分、执行去重冷却与“电子秤去皮 (Ground/Tare)”并响应文字与本地规则查询。
3. **内外双语隔离、三源麦克风权限与非安全上下文兼容**: 底层物理状态必须执行硬门控而非仅靠提示词扮演; `:82` 跨源窗口拾音受浏览器 `Permissions-Policy` 限制, 且局域网纯 HTTP (`!window.isSecureContext`) 下 `getUserMedia` 不可用, 必须保证文字交流、TTS 播报与降级提示在纯 HTTP 下零异常运行。

## 备选方案与决定

1. **内核 SDK 语音合成与转写受控网关 (`SdkAiSpeech.cs` + `AiSpeechSdkContracts.cs`)**
   - 在不改动 `MistyBerry.AppSdk 0.3.0` 归档字节的前提下, 于 `KernelSdkSocketHost` 新增 `GET /sdk/v1/ai/speech/models`、`POST /sdk/v1/ai/speech/synthesize` 与 `POST /sdk/v1/ai/audio/transcriptions` (强制核验 `ai.invoke` 能力与显式在途调用方账号, 拒绝隐式身份)。
   - 直接打通 `ai-settings` 已定义的 `SpeechSynthesis` (`volcengine-speech` `seed-tts-2.0` 音色列表及每千字符报价) 与 `openai-compatible` (`/audio/speech`、`/audio/transcriptions`) 协议, 按字符数或音频字节上限接入 `EvaluateAndEnterAiBudgetAsync` 预占并精确结算至 `ai_invocations` 账本; 未配置对应语音模型时显式返回 `503 speech_model_not_configured`, 供前端平滑回退浏览器原生语音引擎或纯文字对话。
2. **独立常驻 `mistyberry-mind`、私有 `mind.db` 与 `Soma Bus` 四层物理门控 (`apps/mistyberry-mind/server`)**
   - 采用 `MistyBerry.Sqlite` 写门控管理 `mind.db` (WAL), 所有表均按 `(account_id, auth_generation)` 严格隔离; 后台事件消费统一通过 `LeaseBackgroundDelegationAsync` 获取短时 `SudoActive = false` 委托令牌并在落库与投递提议前复核授权代次。
   - 实现四层神经结构 (`L0` 断路反射 -> `L1` 事件游标积分 -> `L2` 潜意识击穿门控 -> `L3` 意识脑核) 与八大硅基调质 (`VitalFlux`, `EntropyCharge`, `FaultSpike`, `OverclockSurge`, `NoveltySpark`, `EnigmaCharge`, `SyncResonance`, `ConsolidationDebt`, `ScarImpedance`), 代码级硬编码四大物理保护阀: 受体阶梯不应期、提议上报即泄压 `70%`、用户拒绝/去皮重设 `mind_tare_baselines` 零点、S 型 `150%` 饱和与赢家通吃单通道闸门; 当 `VitalFlux < 25%` 时物理夹紧单轮 `MaxTokens` 并禁止派生并发工兵。
   - 支持 **API 脑核**、**CLI 统帅洁净室脑核** (`bwrap` 空白只读工作区 + `MistyBerry.McpBridge`)、**Hybrid 混合分工** 及 **离线规则脑核** 四态热切, 会话记忆主权留在 `mind.db`, 并遵循内外双语隔离与五维先天性格底色 (`60%` 刚性锚定 + `±35%` 阻尼偏移)。
3. **A + C 双态协同界面、文字 + 语音全双工交流与《声学礼仪》 (`apps/mistyberry-mind/web` + `web/apps/shell`)**
   - **形态 C (`:81` 桌面伴生态)**: 升级 `MicaOverlayHost.vue` 并新增悬浮空间对话舱 `CompanionVoiceHud.vue`, 同时支持**多行文字输入直接对话**、拖拽文件/窗口引用芯片、按住对讲 (PTT) 与免提端侧能量 VAD, 遵循“绝不强抢当前代码窗口键盘焦点”礼仪。
   - **形态 A (`:82` 硅基星冕工作台)**: 复用 `AppSidebarLayout` 可收缩图标轨与零双标题 `AppContextBar`, 中央搭载零外部依赖 60fps `<canvas>` 硅基星冕共振球体 (开启 `prefers-reduced-motion` 自动降级为静态几何星环)、双通道消息流 (富文本 + 相册/工兵 Diff/白板/空间编排卡片)、底部**多行文字输入与语音一体化控制台** (`Enter` 发送文字、`Space`/按钮语音对讲、静音文字模式一键切换), 右侧常驻 Soma 八大调质实时遥测轨, 另含透明记忆水晶墙、五维性格调校与 `mind-sanctuary` 随笔室。
   - **声学礼仪与跨源媒体策略**: Shell `mediaPolicy` 仅在当前账号获准打开已安装 `mistyberry-mind` 同源入口时授予 `microphone 'src'; autoplay 'src'; on-device-speech-recognition 'src'`; 代码强制执行 `0.5s` WebAudio 柔和呼吸前奏音、`spokenBrief` (精炼口语结论) 与 `screenCards` (代码/图表上屏) 双路分离、`locked` 锁屏及 `23:00–07:00` 声学宵禁自动静音字幕态、开口即打断 (Barge-in) 以及 `!window.isSecureContext` 纯 HTTP 零报错回退文字/音频上传模式。

## 影响与验证

`MistyBerry.Kernel` 新增 `AiSpeechSdkContracts.cs` 与 `SdkAiSpeech.cs`; 新增独立全栈应用 `apps/mistyberry-mind` 及专属矢量图标 `mistyberry:mistyberry-mind`; `web/apps/shell` 扩展伴生文字/语音对话舱与 `mistyberry-mind` 媒体策略; `web/scripts/check-packages.mjs` 登记 `mistyberry-mind`。通过三项 Roslyn/AOT 静态门禁、`MistyBerry.Kernel` 与 `mistyberry-mind-server` Linux x64 Native AOT 发布、内核语音网关单测、主脑断网零模型事件重放与去皮单测、前后端 Vitest/ESLint/TypeScript/双语词条门禁及 `forge-sandbox-verify.sh` 无网洁净室验证。
