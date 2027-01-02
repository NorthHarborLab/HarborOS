# 0039 内置零依赖合成层动效引擎替代 GSAP

状态：已采纳（关联变更：`web/packages/ui/src/motionEngine.ts`、`@desktop/ui/motionEngine`、`@mistyberry/desktop-sdk 1.2.1`、桌面 Shell 动效原语及配套设计/工程文档）。部分替代 [0036 前后端 SDK 中间版本升级、标准布局与动效体系及全量应用重构](0036-sdk-layout-motion-and-ecosystem-v2.md) 中的 GSAP 动画引擎选型；保留 0036 的标准布局、公开动效 API、时长/缓动参数、加载态与宿主反馈规范。

## 背景和约束

在 [ADR 0036](0036-sdk-layout-motion-and-ecosystem-v2.md) 中，桌面外壳与 `@mistyberry/desktop-sdk 1.2.0` 采用 `gsap`（`^3.15.0`）作为唯一 JS 动画引擎。后续审视依赖合规与包体边界时发现以下问题：

1. **专有许可合规风险**：`gsap` 使用 Webflow Standard "No Charge" 专有许可协议，并非 OSI 认证开源许可，在第三方集成、再分发或企业合规审计中会引入外部专有依赖边界。
2. **能力过度耦合与包体积冗余**：MistyBerry 桌面与 `.mbpkg` 前端严格遵循 [UI 视觉设计规范](../ui-design-system.md)，实际仅需短时合成层补间（`transform` 的 `translate3d` / `scale` 与 `opacity`，常规 `<= 260ms`、页面切换 `<= 220ms`）、标准多项式缓动（`power2.in` / `power2.out` / `power3.out`）、可中断覆盖、`clearProps` 内联样式清理、`prefers-reduced-motion` 跳过以及 Vue `Teleport` 卸载期安全收尾，不需要通用时间线或插件生态。
3. **兼容性与不可变制品约束**：
   - 必须 100% 保持既有公开 Vue 动效契约（`useMotion`、`MotionTransition`、`AppPageTransition`、`vInteractive`）、过渡时长、精确数学缓动曲线与 `prefers-reduced-motion` / `Teleport` 行为不变。
   - 依据 [SDK 契约](../sdk.md) 的同名同版本不可变原则，已发布的 `@mistyberry/desktop-sdk 1.2.0` 归档必须保持字节不变；移除 `gsap` 依赖须通过补丁版本 **`1.2.1`** 发布。
   - 引擎实现须通过 `web/scripts/build-sdk.mjs` 的纯 DOM 严格 TypeScript 编译配置（`strict`、`noUncheckedIndexedAccess`、`verbatimModuleSyntax`、零 Node 全局类型依赖）。

## 备选方案与决定

| 维度 | 备选方案 A：继续保留 `gsap` | 备选方案 B：引入其他第三方动画库或纯 CSS 过渡 | 最终决定（方案 C）：内置零依赖合成层 rAF 动效引擎并发布 SDK `1.2.1` |
| --- | --- | --- | --- |
| **许可与供应链** | 持续承担 Webflow 专有许可合规风险 | 第三方库仍增加外部供应链与锁文件维护面 | 零外部运行时依赖，彻底消除专有许可依赖 |
| **交互控制精度** | 完整，但大量高级特性闲置 | 纯 CSS 难以精确处理窗口拖拽中断、FLIP 几何还原与 Vue `Teleport` 离场回调同步 | 精准覆盖合成层补间、中断覆盖、FLIP 与 `Teleport` `finish()` 收尾 |
| **兼容与体积** | 携带完整外部运行时包体 | 需改写调用接口或妥协现有缓动语义 | 100% 保持公开 API、时长与数学缓动不变，显著精简工作区与 SDK 依赖树 |

因此决定采纳**方案 C**：

1. **内置零依赖合成层动效引擎（`web/packages/ui/src/motionEngine.ts` / `@desktop/ui/motionEngine`）**：
   - 基于共享单循环 `requestAnimationFrame`（无动画自动停止，无 `rAF` 环境自动回退 `setTimeout`）与 `WeakMap` 元素状态表实现，仅写入合成层属性 `transform`（`translate3d(x, y, 0)` / `scale(scaleX, scaleY)`）与 `opacity`，杜绝触发布局回流。
   - 精确复现 `linear`、`power2.in` / `power2.out` / `power2.inOut`、`power3.in` / `power3.out` / `power3.inOut` 多项式缓动曲线。
   - 导出 `animateElement`、`animateElementFromTo`、`clearMotionStyles`、`killElementMotion`、`finishElementMotion` 与 `MotionHandle`（`active`、`kill()`、`finish()`），支持 `overwrite: true | "auto"` 立即中断、`clearProps`（`transform` / `opacity` / `willChange` / `transformOrigin`）清理，以及组件作用域销毁时调用 `handle.finish()` 确保离场 `done()` 与 Vue `Teleport` 节点安全卸载。
2. **全量替换内部调用并冻结外部动画库引入**：
   - 将 `web/packages/ui/src/{useMotion.ts,pageTransition.ts,interaction.ts}` 与 `web/apps/shell/src/components/{WindowFrame.vue,MicaOverlayHost.vue}` 全部切换至内置引擎，对外 100% 保留 `useMotion`、`MotionTransition`、`AppPageTransition`、`vInteractive` 接口、时长与 `prefersReducedMotion()` 行为。
   - 从 `web/package.json`、`web/packages/module-sdk/package.json` 及工作区锁文件移除 `gsap`，后续禁止引入 `gsap` 或任何第二套第三方 JS 动画库。
3. **发布 `@mistyberry/desktop-sdk 1.2.1` 并保留 `1.2.0` 归档不可变**：
   - 将 `web/packages/module-sdk/package.json` 升级至 **`1.2.1`**，导出 `.artifacts/sdk/npm/mistyberry-desktop-sdk-1.2.1.tgz`；历史归档 `mistyberry-desktop-sdk-1.2.0.tgz` 保持字节不变以保障既有已锁定包的可复现构建。

## 影响与验证

- **受影响组件**：
  - 源码与依赖：`web/packages/ui/src/{motionEngine.ts,useMotion.ts,pageTransition.ts,interaction.ts}`、`web/apps/shell/src/components/{WindowFrame.vue,MicaOverlayHost.vue}`、`web/package.json`、`web/packages/module-sdk/package.json`、`web/pnpm-lock.yaml`、`.artifacts/sdk/npm/mistyberry-desktop-sdk-1.2.1.tgz`。
  - 规范与文档：[AGENT.md](../../AGENT.md)、[README.md](../../README.md)、[README.en.md](../../README.en.md)、[ui-design-system.md](../ui-design-system.md)、[frontend.md](../frontend.md)、[engineering.md](../engineering.md)、[sdk.md](../sdk.md)、[05-cortex-and-desktop.md](../blueprint/05-cortex-and-desktop.md) 与 [module-sdk README](../../web/packages/module-sdk/README.md)。
- **迁移与回退**：
  - `1.2.1` 对 `1.2.0` 公开 API 与行为 100% 向后兼容；独立 `.mbpkg` 应用升级时仅需同步 `web/vendor/mistyberry-desktop-sdk-1.2.1.tgz` 与 `pnpm-lock.yaml`，无需修改业务组件代码。
  - 若升级后发现动画兼容问题，既有应用可独立回退至保留的 `mistyberry-desktop-sdk-1.2.0.tgz` 归档与对应锁文件。
- **验证要求**：
  - 单元测试：`web/packages/ui/src/{motionEngine.test.ts,useMotion.test.ts,pageTransition.test.ts}` 与 `web/apps/shell/src/components/CompanionCapsule.test.ts`（基于真实内置引擎验证时长、缓动、中断、`clearProps`、`prefers-reduced-motion` 与 `Teleport` 卸载完成）。
  - 端到端与工程门禁：Playwright `web/tests/motion.spec.ts`，以及 `web/` 全量 `pnpm typecheck`、`pnpm lint`（`--max-warnings=0`）、`pnpm test`、`pnpm build:shell`、`node scripts/build-sdk.mjs` 与 `pnpm test:sdk`。
