# Harbor Mind（主脑一期）

`harbor-mind` 是 HarborOS 第一代硅基共生主脑独立全栈 `.hpkg` 软件包（参考 [ADR 0043](../../docs/adr/0043-harbor-mind-phase1-and-voice-symbiosis.md)），采用 **A + C 双态协同界面**：

- **形态 C（`:81` 桌面空间伴生态）**：桌面底部悬浮等高线文字/语音对话舱 + 右侧可钉住的云母伴随栏，不抢夺当前代码或终端窗口焦点。
- **形态 A（`:82` 硅基星冕共振球体工作台）**：搭载零依赖 60fps `<canvas>` 星冕声场球、**文字多行输入与语音对讲/免提 VAD 一体化交流台**、富交互回执卡片（工作树 Diff、相册缩略图、个人白板任务、双屏/四象限空间编排）、右侧 `Soma Bus` 八大硅基调质遥测轨、透明记忆水晶墙、五维性格调校与 `mind-sanctuary` 随笔阅览室。

## 架构与隐私边界

1. **同仓物理隔离**：不加入根 `HarborOS.slnx` 与 `web/pnpm-workspace.yaml`，仅消费 `.artifacts/sdk/` 版本化 SDK 制品。
2. **断网零模型可用**：常驻后端（`backend.lifecycle: "daemon"`）以 `Harbor.Sqlite` 写门控维护私有 `mind.db`（WAL）。即使完全断网且未配置外部模型，仍能确定性消费授权事件、推进游标与八大调质、执行“电子秤去皮（Ground/Tare）”并响应文字指令。
3. **声学礼仪与非安全上下文兼容**：遵循 `0.5s` 柔和呼吸前奏音、精炼语音结论与屏幕富卡片分离、`23:00–07:00` 声学宵禁、开口即打断（Barge-in），并在纯 HTTP（`!window.isSecureContext`）下零异常平滑回退文字输入与音频播报。
