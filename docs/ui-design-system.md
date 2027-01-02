# MistyBerry Desktop UI 视觉设计规范（Windows 11 Fluent Design）

本规范以 **Windows 11 Fluent Design System（WinUI 3）** 为视觉基线，定义 `MistyBerry` / `MistyBerry Desktop` 的字体排版、明暗双模颜色 Token（含暗色中性炭黑规范）、按钮交互状态、模块磁贴与图标体系、圆角与海拔层次以及动画效果规范（Fluent Motion）。

> **强制适用声明**：本规范由 [AGENT.md](../AGENT.md) 强制引用，并收录于 [文档索引](README.md)。后续每次新增或修改桌面 Shell、共享 UI 包、`@mistyberry/desktop-sdk`、`apps/system/` 系统应用或任意 `apps/mistyberry-*` 全栈 `.mbpkg` 界面时，必须遵循本规范；架构边界、安全与工程门禁仍以 [AGENT.md](../AGENT.md) 和 [engineering.md](engineering.md) 为准。

---

## 1. 定位与适用范围

| 适用层 | 仓库路径 | 视觉承接机制 |
| --- | --- | --- |
| 桌面外壳（Shell） | `web/apps/shell/` | 引用 `@desktop/ui/theme.css`、`web/shared.css`、`appAppearance.ts` 与桌面主题状态 |
| 共享 UI 与主题包 | `web/packages/ui/src/` | 唯一 CSS Token、标准应用布局（`layout/*`）、组件样式、Lucide / `mistyberry:*` 图标、内置零依赖合成层动效引擎、页面切换与加载态原语源（`theme.css`、`theme.ts`、`AppIcon.vue`、`appIcons.ts`、`icons/`、`menuIcons.ts`、`FormModal.vue`、`WindowControls.vue`、`EnumTag.vue`、`SquareSwitch.vue`、`SearchBox.vue`、`EmptyState.vue`、`grid/vxe-grid.css`、`motionEngine.ts`、`useMotion.ts`、`MotionTransition.vue`、`AppPageTransition.vue`、`useAppLoading.ts`、`AppLoadingOverlay.vue`、`AppLoadingState.vue`、`interaction.ts`） |
| 模块 SDK | `web/packages/sdk/`、`web/packages/module-sdk/` | 通过 `useMistyBerryDesktop()` 或 `bindModuleTheme()` 接收宿主 `mode` 与 `accentColor`，注入 `data-theme` 与 `--accent` 变量，对外导出 `@mistyberry/desktop-sdk`（`1.2.0+`，当前基线 `1.2.1`） |
| 系统应用（22 项）与官方全栈套件（8 项） | `apps/system/*`、`apps/mistyberry-*` | 通过锁定版本 `@mistyberry/desktop-sdk` 制品复用同一套 Token、标准布局与共享组件 |

**规则优先级**：
1. 与既有工程约束（如 `FormModal` 布局、方形开关、`useVbenVxeGrid`、原生文字行操作 `.table-row-actions` / `.table-row-action`）同时适用、不得削弱。
2. 禁止在业务模块中自行引入第二套主题变量体系、圆角风格或与 Fluent Design 冲突的高饱和暗色配色。

---

## 2. Windows 11 桌面视觉原则

### 2.1 材质分层（Material Layering）

| 材质层 | 使用场景 | 浅色模式参考 | 暗色模式参考 |
| --- | --- | --- | --- |
| **Mica（云母底板）** | 应用窗口底层背景、桌面主容器、模态窗大底板 | `#F3F3F3`（`--canvas`），低透明度融合壁纸氛围 | `#202020`（`--canvas`），中性炭黑，严禁纯黑 `#000000` |
| **Acrylic（亚克力浮层）** | 任务栏、开始菜单、搜索命令面板、通知中心、右滑抽屉、悬浮 Tooltip | `rgb(252 252 252 / 85%)` + `backdrop-filter: blur(24px) saturate(180%)` + `1px solid rgb(0 0 0 / 6%)` | `rgb(32 32 32 / 82%)` + `backdrop-filter: blur(24px) saturate(180%)` + `1px solid rgb(255 255 255 / 8%)` |
| **Solid Layering（卡片实面层级）** | 数据表格区、设置分组卡片、表单弹窗主体、控件内部 | `#FFFFFF`（`--surface`）配 `#E5E5E5` 细边 | `#272727`（`--surface`）/ `#2C2C2C`（`--surface-elevated`）配 `rgb(255 255 255 / 8%)` 亮边 |

### 2.2 无障碍与对比度底线

- 正文文本与背景对比度 **≥ 4.5:1**（WCAG AA）。
- 大字（18pt 常规或 14pt 粗体，约 24 CSS px 或 18.67 CSS px 粗体，中文采用等效字号）可以使用 **≥ 3:1**。必要图标、控件关键边界和状态指示对相邻颜色至少 **3:1**。18px 粗体默认按普通文字验收。参照 [WCAG 2.2](https://www.w3.org/TR/WCAG22/#contrast-minimum)。
- 必须保留 `@media (forced-colors: active)` 高对比度模式适配（如滚动条与焦点框）。
- 必须尊重 `@media (prefers-reduced-motion: reduce)`，减弱非必要位移动效。
- 使用原生语义控件，为图标按钮提供可翻译的可访问名称。输入框关联标签、错误和提示，异步状态可被辅助技术感知，禁止仅靠颜色表示成败。
- 必须能用键盘完成主要任务。Tab 顺序与操作流一致，焦点可见且不被浮层遮挡。模态框打开后焦点进入并留在框内，提供可访问的关闭路径，关闭后返回触发器或合理的后继位置。
- 验证文本放大至 200% 后仍可阅读和操作。对于小图标和紧凑控件，检查实际命中区而非图标尺寸，满足 [WCAG 2.2 目标尺寸](https://www.w3.org/TR/WCAG22/#target-size-minimum) 的 24×24 CSS px 或规定的间距等例外条件。

---

## 3. 字体与排版规范（Typography）

### 3.1 标准字体栈

```css
:root {
  /* 主无衬线字体栈（WinUI 3 Variable 优先，兼顾 macOS/Linux 中文回退） */
  --font-sans: "Segoe UI Variable", "Segoe UI", "PingFang SC", "Microsoft YaHei UI",
    "Microsoft YaHei", Inter, system-ui, -apple-system, sans-serif;

  /* 等宽字体栈（ID、版本号、SHA-256、证书指纹、JSON、SQL/代码、日志） */
  --font-mono: "Cascadia Code", "JetBrains Mono", Consolas, "SFMono-Regular",
    ui-monospace, monospace;
}
```

- **数字排版规则**：桌面时钟、角标计数、分页总数、金额/小数字符串、统计报表与表格数值列必须启用 `font-variant-numeric: tabular-nums`，避免数据刷新时水平抖动。
- **渲染约束**：保留 `font-synthesis: none; text-rendering: optimizeLegibility; -webkit-font-smoothing: antialiased;`，不引入粗暴的全局伪粗体。
- **等宽使用边界**：实体 ID、版本摘要（SHA-256）、密钥/证书指纹、配置键、路由路径、时间序列与 JSON 编辑器使用 `var(--font-mono)`；普通标题、按钮、表单 label 统一使用 `var(--font-sans)`。

### 3.2 字阶表（WinUI 3 Type Ramp 与 MistyBerry 场景映射）

| 层级 | 字号 | 行高 | 字重 | 字距 | 适用场景 |
| --- | --- | --- | --- | --- | --- |
| **Display** | `clamp(48px, 5vw, 72px)` | `1.0` | `600`（时钟可用 `400`） | `0.04em` | 桌面欢迎大时钟（强制 `tabular-nums`） |
| **Title Large** | `28px` | `36px` | `600` | `-0.01em` | 登录页主标题、独立全屏引导标题 |
| **Title** | `20px` | `28px` | `600` | `0` | 抽屉/设置主标题、大弹窗主标题 |
| **Subtitle** | `16px` | `24px` | `600` | `0` | `FormModal` 标题栏、卡片分组主标题 |
| **Body Large** | `15px` | `22px` | `400` | `0` | 登录页副文案、空状态引导说明 |
| **Body Strong** | `14px` | `20px` | `600` | `0` | 窗口标题栏、弹窗分组小标题 |
| **Body** | `14px` | `20px` | `400` | `0` | 常规正文、标准对话框内容、设置项名称 |
| **Control / Compact** | `12px`–`13px` | `18px`–`20px` | `400` / `500` | `0` | 紧凑工具栏、筛选输入、Vxe 表格正文、按钮文字、表单 label（`500`） |
| **Caption** | `12px` | `16px` | `400` | `0` | 表单辅助说明、枚举标签（`EnumTag` 字重 `600`）、分页统计、副标题 |
| **Micro** | `10px`–`11px` | `14px` | `500` | `0.02em` | 未读角标、工作区徽章、品牌辅助字、桌面底部提示条 |

> **禁止**：正文字号小于 `12px`（仅角标与品牌微标允许 `10px`–`11px`）；同一模块页内混用三套以上标题字号。

#### 桌面窗口内排版上限约束（强制）

桌面应用窗口（如 `个人中心`、`AI 配置`、`用户管理` 等业务与设置窗口）属于高频紧凑工作台，须遵循 Windows 11 Settings 比例，**严禁在窗口内使用 `24px–32px` 展板式大标题**（`28px` Title Large 仅限登录页与独立全屏引导，桌面大时钟保持不变）：

| 窗口内元素 | 规范尺寸 / 字重 | 上限与约束 |
| --- | --- | --- |
| 应用头部栏（App Header） | 高度 `48px–52px` | 单行对齐，不堆砌多层高大留白 |
| 窗口内 `h1` 标题 | `16px–18px` / `font-weight: 600` | 与模块头部及工具栏保持紧凑比例 |
| 主分区 `h2` 标题（如 `基本资料`） | `18px` / `font-weight: 600` | **上限 `20px`**，严禁 `24px–32px` 大标题 |
| 正文 / 导航 / 字段行文本 | `13px–14px` | 统一 `var(--font-sans)` |
| 标准按钮 | 高度 `32px` / 字号 `13px` | `padding: 0 14px; line-height: 1;` |
| 侧栏导航项 | 高度 `36px–38px` | 单行垂直居中，图标与文字 `gap` 均匀 |
| 字段详情行 | 最小高度 `44px` | `padding: 10px 0`，避免过度稀疏撑高 |

> 响应式 `@media` 样式覆写同样必须遵守上述上限，禁止在小屏或宽屏断点中将标题重新放大至 `24px–32px`。

> **禁止重复双标题（No Redundant Double Header，强制）**：通过 `WindowFrame` 渲染的桌面应用已在窗口标题栏展示 `[icon] <Title>`。应用内部页面**严禁**再渲染重复窗口标题的顶部 `<h1>` 应用名称横幅（如再写一行 `个人中心` / `MistyBerry Info` / `备忘列表`）；应改为紧凑的 `40px–44px` 上下文工具栏，仅承载副标题、标签页、搜索、操作按钮、日期或刷新控件。

---

## 4. 明暗双模颜色规范（Color Tokens）

所有颜色必须通过 CSS 自定义属性消费（`theme.css` 定义，`:root[data-theme="light"]` / `:root[data-theme="dark"]` 切换）。

### 4.1 表面、文字、边框与控件 Token 对照表

> 暗色模式严格采用 **Windows 11 中性炭黑（Neutral Dark Mica）** 色系，**禁止使用纯黑 `#000000` 或高饱和冷蓝黑底板**（如旧版 `#0f1720` / `#17212b`）。

| CSS Token | 浅色模式（Light Mica） | 暗色模式（Dark Neutral Mica） | 用途说明 |
| --- | --- | --- | --- |
| `--canvas` | `#F3F3F3` | `#202020` | 窗口底层 Mica 画布、桌面/页面主底色 |
| `--surface` | `#FFFFFF` | `#272727` | 卡片、主内容区、Vxe 表格主体 |
| `--surface-elevated` | `#FFFFFF` | `#2C2C2C` | `FormModal`、下拉面板、Popover、悬浮菜单 |
| `--surface-muted` | `#F9F9F9` | `#1C1C1C` | 表格斑马纹/表头底、内凹容器、滚动条轨道 |
| `--surface-subtle` | `#F0F0F0` | `#323232` | 列表分组头、次级徽章底、中性选中底 |
| `--surface-glass` | `rgb(252 252 252 / 85%)` | `rgb(32 32 32 / 82%)` | Acrylic 任务栏、开始菜单、抽屉背景 |
| `--backdrop` | `rgb(0 0 0 / 30%)` | `rgb(0 0 0 / 56%)` | 模态框遮罩层 |
| `--text-strong` | `#1B1B1B` | `#FFFFFF` | 主标题、强强调正文、当前活动菜单项 |
| `--text` | `#323232` | `#E6E6E6` | 默认正文、表格单元格、控件文字 |
| `--text-muted` | `#606060` | `#C5C5C5` | 辅助说明、表头文字、次要图标 |
| `--text-subtle` | `#8A8A8A` | `#8D8D8D` | 占位符（placeholder）、禁用文字 |
| `--border` | `#E5E5E5` | `rgb(255 255 255 / 8%)`（实色回退 `#383838`） | 卡片描边、区域分割线、表格网格线 |
| `--border-strong` | `#CCCCCC` | `rgb(255 255 255 / 14%)`（实色回退 `#4A4A4A`） | 输入框边框、弹窗外框、聚焦前描边 |
| `--control` | `#FFFFFF` | `rgb(255 255 255 / 6%)` | 输入框、下拉、标准次按钮常态填充 |
| `--control-hover` | `#ECECEC`（确保在 `#FFFFFF`/`#F9F9F9` 标题栏上清晰可见） | `rgb(255 255 255 / 10%)` | 控件与窗口控制按钮悬停填充 |
| `--control-active` | `#E0E0E0` | `rgb(255 255 255 / 6%)` | 控件与窗口控制按钮按下填充 |
| `--scrollbar-track` | `var(--surface-muted)` | `var(--surface-muted)` | 滚动条轨道 |
| `--scrollbar-thumb` | `color-mix(in srgb, var(--text-muted) 68%, var(--surface))` | `color-mix(in srgb, var(--text-muted) 56%, var(--surface))` | 滚动条滑块 |
| `--scrollbar-thumb-hover` | `color-mix(in srgb, var(--accent) 52%, var(--text-muted))` | `color-mix(in srgb, var(--accent) 52%, var(--text-muted))` | 滚动条悬停 |
| `--scrollbar-thumb-active` | `var(--accent)` | `var(--accent)` | 滚动条拖拽 |

### 4.2 主题强调色（Accent Ramp）与预设色板

Windows 11 默认主色在浅色模式下为深海蓝（配白字），在暗色模式下须切换为**高明度 Fluent Light2 蓝**（配黑字），以确保主按钮和文字链接在 `#202020` / `#272727` 上仍具备充足对比度。

| 状态 Token | 浅色默认（Windows 蓝） | 暗色默认（Fluent Light2） | 派生规则 |
| --- | --- | --- | --- |
| `--accent` | `#0067C0` | `#60CDFF` | 强调色基值（支持用户自定义） |
| `--on-accent` | `#FFFFFF` | `#000000` | 由共享主题计算前景，按实际按钮背景校验文字对比度 |
| `--accent-shade` | `#000000` | `#FFFFFF` | 与 `--on-accent` 反向，确保 hover/active 始终提升对比度 |
| `--accent-hover` | `#005FB8`（约 `mix 88%`） | `#4CC2FF`（约 `mix 88%`） | `color-mix(in srgb, var(--accent) 88%, var(--accent-shade))` |
| `--accent-pressed` | `#00519E` | `#38B5F5` | `color-mix(in srgb, var(--accent) 78%, var(--accent-shade))` |
| `--accent-text` | `color-mix(in srgb, var(--accent) 30%, var(--text-strong))` | `color-mix(in srgb, var(--accent) 75%, var(--text-strong))` | 链接、行操作与高亮文本 |
| `--accent-soft` | `color-mix(in srgb, var(--accent) 12%, var(--surface))` | `color-mix(in srgb, var(--accent) 20%, var(--surface))` | 选中项背景、激活筛选按钮底 |
| `--accent-subtle` | `color-mix(in srgb, var(--accent) 7%, var(--surface))` | `color-mix(in srgb, var(--accent) 12%, var(--surface))` | 表格悬停行、轻提示底色 |
| `--accent-border` | `color-mix(in srgb, var(--accent) 32%, var(--border))` | `color-mix(in srgb, var(--accent) 52%, var(--border))` | 选中边框、激活工具栏描边 |
| `--focus-ring` | `color-mix(in srgb, var(--accent) 28%, transparent)` | `color-mix(in srgb, var(--accent) 42%, transparent)` | `:focus-visible` 柔和外发光 |

**内置 6 个预设主题色双模对照**（对应 `ThemeFields.vue`）：

| 预设名称 | 浅色模式主色（配白字） | 暗色模式适配主色 | 说明 |
| --- | --- | --- | --- |
| Windows 蓝（默认） | `#0067C0` | `#60CDFF`（配黑字） | 标准默认主题色 |
| 紫罗兰 | `#7C3AED` | `#B492FF`（配黑字） | 保持紫罗兰色相并提亮 |
| 松石绿 | `#0F766E` | `#4CD4C8`（配黑字） | 保持青绿色相并提亮 |
| 玫瑰红 | `#BE185D` | `#FF85B3`（配黑字） | 保持洋红色相并提亮 |
| 落日橙 | `#C2410C` | `#FFA36C`（配黑字） | 保持橙红色相并提亮 |
| 石墨灰 | `#475569` | `#A3B1C2`（配黑字） | 保持中性灰蓝并提亮 |

**强调色验收**。表格配色为设计基线。用户自选主题色与预设色均须检查实际合成后的前景和背景。按 [WCAG 相对亮度与对比度公式](https://www.w3.org/TR/WCAG22/#dfn-contrast-ratio)计算 `(L亮 + 0.05) / (L暗 + 0.05)`。按未舍入值判断，正常、悬停、按下和焦点状态分别验收。

| 背景 | 白字对比度（约） | 普通文字处理 |
| --- | ---: | --- |
| `#0067C0` | 5.67:1 | 白字符合要求 |
| `#0078D4` | 4.53:1 | 白字符合要求，须另测交互态 |
| `#1677FF` | 4.10:1 | 白字不达标，可改黑字（5.12:1）或调整底色 |

`0.36` 是实现中的经验阈值，不能证明符合 WCAG。默认配色达标时保留原视觉效果。未达标时通过共享主题修正前景或底色，不得在业务按钮硬编码补丁。用户自定义颜色仍统一经 `applyTheme()` 和 `accentForeground()` 处理。此处规定验收目标，已有实现须通过实测确认。

### 4.3 语义状态色（Semantic Colors）

| 语义 | 浅色文字/描边 | 浅色 Soft 背景 | 暗色文字/描边 | 暗色 Soft 背景 | 适用场景 |
| --- | --- | --- | --- | --- | --- |
| **Success（成功）** | `#0F7B0F` | `#DFF6DD` | `#6CCB5F` | `#1E3522` | 已启用、健康就绪、操作成功 Toast、在线状态 |
| **Warning（警告）** | `#9D5D00` | `#FFF4CE` | `#FCE100` | `#3B3117` | 降级警告、待确认、MFA 提醒、即将过期 |
| **Danger（危险）** | `#C42B1C` | `#FDE7E9` | `#FF99A4` | `#3E2024` | 停用、删除确认、校验错误、连接中断 |
| **Info（信息）** | `#0067C0` | `#EBF5FF` | `#60CDFF` | `#1B2F42` | 系统通知、引导提示、业务路由未配置提醒 |
| **Neutral（中性）** | `#606060` | `#F0F0F0` | `#A8A8A8` | `#323232` | 未知/未绑定、草稿、默认归档枚举标签 |

### 4.4 暗色模式专项铁律

1. **禁止硬编码色值**：组件与模块样式中禁止直接写 `#fff`、`#ffffff`、`#000`、浅灰背景或浅色阴影；必须引用 `var(--surface)`、`var(--control)`、`var(--text)`、`var(--border)` 等 Token。
2. **禁止低对比度主色直贴暗底**：浅色模式下的深蓝/深红/深绿（如 `#0067C0`、`#C42B1C`、`#0F7B0F`）不得直接作为暗色模式下的文字或边框色，必须使用对应的暗色高明度变体。
3. **层次依靠“亮边 + 暗底阶梯”建立**：暗色下纯阴影辨识度低，所有弹窗、下拉框、悬浮菜单与卡片必须具备 `1px solid var(--border)`（或 `--border-strong`）的半透明微亮描边（`rgba(255,255,255,0.08~0.14)`）。
4. **跨源 iframe 同步**：独立管理模块在 `ready()` 前必须调用 `bindModuleTheme()` 订阅宿主主题推送，防止暗色模式下打开模块闪白或滞留在浅色。
5. **第三方组件跟随**：Vxe Grid、Ant Form、原生 `<input>` / `<select>` / `<textarea>` 与滚动条必须全部绑定 CSS Token，避免出现“暗色壳里嵌入白底控件/白底表格”。

---

## 5. 按钮颜色与交互状态规范（Buttons）

### 5.1 六类标准按钮状态矩阵

| 按钮类型 | 状态 | 浅色模式（Light） | 暗色模式（Dark） | 尺寸/圆角约束 |
| --- | --- | --- | --- | --- |
| **Accent Primary**<br>（主操作按钮，每个操作区最多 1 个主 CTA） | Rest | 底 `#0067C0`，文 `#FFFFFF`，边 `#0067C0` | 底 `#60CDFF`，文 `#000000`，边 `#60CDFF` | 最小高 `32px`，水平内边距 `14px`–`16px`，圆角 `4px` |
| | Hover | 底 `#005FB8`，文 `#FFFFFF` | 底 `#4CC2FF`，文 `#000000` | 使用 `var(--accent-hover)` |
| | Pressed | 底 `#00519E`，文 `#FFFFFF` | 底 `#38B5F5`，文 `#000000` | 使用 `var(--accent-pressed)` |
| | Disabled | 底 `var(--accent)`，文 **`var(--on-accent)`**，`opacity: 0.45`，`not-allowed`（浅色呈干净浅蓝白字，禁止灰泥色） | 同左（保留 `--on-accent`） | 不可交互 |
| **Standard / Secondary**<br>（标准次按钮：取消、筛选、导入导出、刷新等） | Rest | 底 `#FFFFFF`，文 `#323232`，边 `#E5E5E5`（底边 `#CCCCCC` 拟微浮雕） | 底 `rgb(255 255 255 / 6%)`，文 `#E6E6E6`，边 `rgb(255 255 255 / 10%)` | 最小高 `32px`（工具栏按钮最小 `30px`），圆角 `4px`（工具栏可用 `6px`） |
| | Hover | 底 `#ECECEC`，边 `#CCCCCC` | 底 `rgb(255 255 255 / 10%)`，边 `rgb(255 255 255 / 14%)` | 使用 `var(--control-hover)` |
| | Pressed | 底 `#E0E0E0`，文 `#606060` | 底 `rgb(255 255 255 / 6%)`，文 `#C5C5C5` | 使用 `var(--control-active)` |
| | Active（如筛选展开） | 底 `var(--accent-soft)`，文 `var(--accent-text)`，边 `var(--accent-border)` | 同左 | 保持清晰选中态 |
| | Disabled | 底 `var(--control)`，文 `var(--text-subtle)`，`opacity: 0.55` | 同左 | 不可交互 |
| **Subtle / Ghost & Icon**<br>（透明图标按钮、工具栏轻操作） | Rest | 底 `transparent`，文 `var(--text)`，无边框 | 同左 | 图标按钮 `32×32px`，圆角 `4px` |
| | Hover | 底 `rgb(0 0 0 / 4%)` | 底 `rgb(255 255 255 / 6%)` | 轻微背板提示 |
| | Pressed | 底 `rgb(0 0 0 / 7%)` | 底 `rgb(255 255 255 / 4%)` | 无位移抖动 |
| **Danger / Destructive**<br>（危险操作与删除确认） | 柔和常态（表单/面板） | 底 `#FDE7E9`，文 `#C42B1C`，边 `color-mix(#C42B1C 28%, transparent)` | 底 `#3E2024`，文 `#FF99A4`，边 `color-mix(#FF99A4 32%, transparent)` | 与主按钮等高，圆角 `4px` |
| | 实心危险确认（确认删除弹窗） | 底 `#C42B1C`，文 `#FFFFFF`（Hover `#B02518`） | 底 `#C42B1C`，文 `#FFFFFF`（Hover `#D13426`） | 仅用于不可逆危险操作的二次确认按钮 |
| **Table Row Action**<br>（表格行操作，强制约束） | Rest / Hover / Danger | 原生文字按钮无图标、无底框、不折叠“更多”（用户列表特例见下文）；普通色 `var(--accent-text)`，危险色 `var(--danger)`；Hover 仅下划线 | 同左 | 复用 SDK `.table-row-actions` / `.table-row-action`，最小高 `28px`，项间距 `12px` |
| **Window Chrome Control**<br>（最小化 / 最大化 / 关闭） | Rest / Hover / Active | `40×32px` 透明底；普通 Hover `var(--control-hover)`（**`#ECECEC`**，严禁用 `#F9F9F9` 贴 `#F9F9F9` 标题栏导致不可见）、Active `var(--control-active)`（**`#E0E0E0`**）；**关闭按钮 Hover 底 `#C42B1C`、图标 `#FFFFFF`** | 同左（普通 Hover `rgb(255 255 255 / 10%)`，Active `rgb(255 255 255 / 6%)`） | 复用 `WindowControls.vue`，圆角 `4px`（外贴窗口圆角可一致）；显式过渡背景色与文字色 |

用户管理的概览头卡保留“编辑”和“停用”或“启用”直出，其余获准动作归入“更多”，无选项时隐藏。触发器使用标准 `.button` 和 14px 向下箭头。菜单挂载在 body，以视口为基准向上或向左避让，采用 `--surface-elevated`、`1px solid var(--border)`、`--shadow-soft` 和 8px 圆角。菜单项采用 6px 圆角，悬停使用 `--control-hover`，危险操作使用 `--danger`。方向键切换焦点，Esc 关闭并返回触发器。

### 5.2 按钮居中对齐、焦点环与交互反馈

- **按钮图文像素级居中（强制，覆盖 Shell、`@desktop/ui` 与全部独立应用）**：所有标准按钮（`button` / `.button`）统一使用以下 flex 几何基线，禁止依赖 `line-height` 继承或上下不等 `padding` 碰运气对齐：

```css
.button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  min-height: 32px;
  padding: 0 14px;
  line-height: 1;
  text-align: center;
  vertical-align: middle;
  white-space: nowrap;
}

button > svg,
.button > svg {
  display: block;
  flex: none;
}
```

- **偶数图标尺寸**：按钮内 Lucide 图标统一使用偶数像素尺寸（**`14px`** 或 **`16px`**），避免奇数字号（如 `15px`）在半像素网格上出现 1px 偏移。
- **主按钮禁用态**：`.button.primary:disabled` / `button.primary:disabled` 必须保留 **`color: var(--on-accent); opacity: 0.45; cursor: not-allowed;`**，确保浅色蓝底禁用按钮呈现清晰的浅蓝配白字效果，不得回落为浑浊深灰。
- **键盘聚焦（`:focus-visible`）**：统一使用 `outline: 2px solid var(--accent)`（配合 `outline-offset: 2px` 或 `box-shadow: 0 0 0 3px var(--focus-ring)`），**禁止直接设置 `outline: none` 而无视觉替代**。
- **状态覆写防丢**：`button.primary` 必须始终保持背景色与 `--on-accent` 成对覆写（参考 `theme.css` 末尾规则），防止通用 `.button:hover` 冲掉主按钮文字对比度。

---

## 6. 模块按钮与图标规范（Module Tiles & Iconography）

### 6.1 唯一图标源、专属应用图标与描边规范

- **常规界面图标源**：`lucide-vue-next`（规范键名 `lucide:<kebab-name>`，由 `AppIcon.vue` 与 `menuIcons.ts` 统一按需加载），用于按钮、输入框前缀、工具栏、窗口控制与常规菜单项。
- **桌面应用专属扁平几何矢量图标**：为 22 项系统 `.mbpkg` 软件包、8 款官方独立应用及桌面内置小工具提供独立设计的现代扁平风格矢量图标（规范键名 `mistyberry:<app-id>`，由 `web/packages/ui/src/appIcons.ts` 与 `web/packages/ui/src/icons/` 统一注册与渲染；采用 `64×64` 纯色圆角底板与 2–3 层纯平色面几何图形，零渐变、零高光、零描边与假阴影），在桌面大磁贴、开始菜单、文件夹预览/弹窗、任务栏、标题栏与软件中心全尺寸呈现。
- **包内自定义图标资源**：`.mbpkg` 应用包支持在 `manifest.json` 的 `icon` 字段声明 `mistyberry:<app-id>`、`lucide:<name>` 或包内相对路径 `.svg` / `.png` / `.webp` 资源，由 `sdk/MistyBerry.Packager` 与 `kernel/MistyBerry.Kernel` 校验路径安全与同包源绑定后，经 `:82` 静态沙箱下发并在桌面全场景渲染。
- **语义匹配原则**：按应用/菜单名称选择明确语义图标，禁止随意填充无关图标。

| 使用位置 | 图标尺寸 | 容器尺寸 | 圆角 | 描边粗细（`stroke-width`） | 视觉处理 |
| --- | --- | --- | --- | --- | --- |
| 按钮 / 输入框前缀 / 菜单列表内 | `14px` 或 `16px`（偶数） | — | — | `1.75` | 继承当前文字色，`display: block; flex: none;` |
| 窗口标题栏 / `WindowControls` | `16px`–`18px` | `40×32px` | `4px` | `1.5` | 单色线性，低干扰 |
| 开始菜单 / 任务栏模块按钮 | `18px`–`20px` | `36×36px` | `8px` | `1.75` | 领域渐变瓷贴 + 白色图标 + `1px` 内高光 |
| 桌面快捷方式大磁贴 | `24px`–`26px` | `48×48px`（紧凑）或 `54×54px`（标准） | `12px` | `1.75` | 领域渐变瓷贴 + `1px solid rgb(255 255 255 / 22%)` 顶高光 + 投影 |
| 空状态插图图标 | `32px`–`40px` | `56×56px` | `12px` | `1.5` | `--text-subtle` 低饱和呈现 |

### 6.2 业务领域模块图标色板

每个模块按钮底色采用 `linear-gradient(145deg, var(--app-start), var(--app-end))` 双色微渐变（内部图标固定 `#F5FAFF` 高对比浅色）。暗色模式下瓷贴外沿叠加 `inset 0 1px 0 rgb(255 255 255 / 26%)` 与 `0 6px 14px rgb(0 0 0 / 32%)`，保持层次清晰且不刺眼。

| 分类领域 | `--app-start` | `--app-end` | 典型应用 | 推荐 Lucide 语义图标 |
| --- | --- | --- | --- | --- |
| **1. 基础工具与软件中心** | `#60B7FF` | `#0067C0` | 计算器、日历、备忘列表、软件中心（`mistyberry-store`）、锁屏 | `calculator`、`calendar-days`、`list-todo`、`package`、`lock-keyhole` |
| **2. 用户与安全** | `#4CC9C0` | `#0F766E` | 用户管理、密钥管理、系统设置（安全策略） | `users`、`shield-check`、`key-round` |
| **3. 系统运维与网络** | `#8EA4B8` | `#475569` | MistyBerry Resources、MistyBerry Disks、MistyBerry Services、MistyBerry Apt、MistyBerry FW、MistyBerry Net、MistyBerry Gateway、MistyBerry Terminal、MistyBerry Backup、系统日志 | `activity`、`server-cog`、`package-check`、`shield-alert`、`terminal`、`hard-drive` |
| **4. 审计与任务** | `#FFBE6B` | `#C86D14` | 系统审计、任务管理 | `user-round-search`、`clipboard-check`、`clock` |
| **5. AI 服务** | `#C084FC` | `#7C3AED` | AI 配置、AI 测试、调用与用量、MistyBerry Agent | `flask-conical`、`chart-no-axes-combined`、`brain-circuit`、`bot` |
| **6. 文件与存储** | `#52D1B8` | `#118A7E` | MistyBerry File（本机文件）、对象存储 | `folder`、`hard-drive`、`database` |
| **7. 消息通知** | `#5CC6FF` | `#1978C8` | 通知中心、通知配置 | `bell`、`radio-tower`、`mail` |
| **8. 官方全栈套件** | `#F28EB0` | `#BE346E` | MistyBerry Code、MistyBerry Docker、MistyBerry DB、MistyBerry ApiMan、MistyBerry Ladder、MistyBerry DevKit | `code-xml`、`container`、`database`、`globe`、`network`、`box` |

### 6.3 任务栏与开始菜单模块按钮交互态（Windows 11 特征）

- **悬停**：模块按钮外层容器浮现柔和背景（浅色 `rgb(0 0 0 / 4%)` / 暗色 `rgb(255 255 255 / 6%)`），圆角 `6px`。
- **按下**：图标轻微缩放（`transform: scale(0.94)`，耗时 `80ms`），还原后无回弹抖动。
- **运行中（非活动窗口）**：任务栏按钮底部居中显示 `6px × 3px` 药丸指示条（`var(--text-muted)`）。
- **活动窗口（当前聚焦）**：任务栏按钮保持轻微亮底，底部药丸指示条平滑展开至 **`16px × 3px`** 并着色为 `var(--accent)`。
- **桌面快捷方式文字**：浅色壁纸/暗色壁纸均须配 `text-shadow: 0 1px 3px rgb(0 0 0 / 55%)`（单行超长截断，最多两行）。

---

## 7. 圆角、间距、标准应用布局与阴影海拔

### 7.1 圆角阶梯（Corner Radii）

| 圆角值 | 适用对象 |
| --- | --- |
| `4px` | 按钮、输入框、下拉框、复选框、**方形开关（对齐 `AGENT.md`）**、窗口控制按钮 |
| `6px` | 工具栏按钮、开始菜单/任务栏 hover 项、下拉菜单条目、桌面快捷方式选中框 |
| `8px` | 应用窗口、`FormModal` 弹窗、开始菜单面板、悬浮 Popover、抽屉外角 |
| `12px` | 桌面快捷方式大磁贴、品牌 Mark 容器、空状态徽章 |
| `999px` | **仅限** `EnumTag` 状态胶囊与未读数字角标（禁止用于普通按钮和开关） |

### 7.2 间距与表单布局基准

- 采用 **`4px` 基础网格**：`4 / 8 / 12 / 16 / 20 / 24px`。
- **弹窗表单（`FormModal`）**：
  - 上方 label、下方控件，字段网格间距 `14px 16px`；
  - 可见录入项 `> 6` 个且内容区宽度 `≥ 721px` 时使用两列布局（`≥ 1100px` 可三列）；`≤ 720px` 回落单列；
  - 标题栏（含最大化/还原与关闭）与底部操作栏（重置居左、取消与确认居右）固定，仅内容区纵向滚动。
  - **紧凑固定布局设置弹窗禁用最大化（强制）**：`桌面个性化`（`PreferencesDialog`）、`SetLockPassword` 等紧凑固定布局的设置弹窗必须向 `FormModal` 传入 **`:maximizable="false"`**，防止最大化后拉伸变形。
- **复选框与方形开关行规范（强制）**：
  - `input[type="checkbox"]` 与 `input[type="radio"]` **严禁**从通用 `.field input` 继承 `width: 100%`（基础样式必须兜底 `width: auto; flex: none;`）。
  - 方形开关（`18×18px`，`flex: none`）与状态文案（`已开启` / `已关闭`，`white-space: nowrap; flex: none;`）必须在同一水平行左对齐紧贴排列，禁止被拉宽或将中文状态词挤成竖排：

```css
input[type="checkbox"],
input[type="radio"] {
  width: auto;
  flex: none;
}

.field input[type="checkbox"],
.square-switch-input {
  width: 18px;
  height: 18px;
  min-width: 18px;
  min-height: 18px;
  flex: none;
  padding: 0;
  margin: 0;
}

.square-switch-row {
  display: inline-flex;
  align-items: center;
  justify-content: flex-start;
  gap: 8px;
  width: fit-content;
}

.square-switch-row strong {
  white-space: nowrap;
  flex: none;
  font-size: 13px;
  font-weight: 500;
}
```

- **只读状态卡片排版约束（强制）**：安全策略卡片（如 `.security-card`）等只读状态卡片必须防止短状态词（`已启用` / `未启用`）竖排换行（统一 `white-space: nowrap; flex: none;`），并严禁将标题与描述挤在同一窄列导致截断。推荐采用纵向 Flex 卡片结构（顶部一行 `标题 + nowrap 状态词` 两端对齐，描述 `<small>` 独占下方整行自然换行）。
- **主数据表（`useVbenVxeGrid`）**：full-height 容器、表格内部滚动；工具栏左为筛选/主操作、右为导出/刷新/表格设置。

### 7.3 标准应用布局体系（`@mistyberry/desktop-sdk/ui/layout`）

自 `@mistyberry/desktop-sdk 1.2.0` 起，SDK 在根入口、`@mistyberry/desktop-sdk/ui/layout` 与 `@mistyberry/desktop-sdk/ui/*.vue` 统一导出四类标准桌面应用布局组件与上下文工具栏，以及 `useAppLayout` 组合函数（架构决策见 [ADR 0036](adr/0036-sdk-layout-motion-and-ecosystem-v2.md)）。

> **布局选型原则**：**推荐优先复用 SDK 标准布局组件**，以开箱获得合规双模配色、无重复 `<h1>` 双标题、窄窗响应式折叠、键盘无障碍导航、统一页面切换动画与整体加载态；对于多面板代码 IDE、伪终端画布、节点流图或相册时间轴等**特殊专业工作台，开发者可结合 `useAppLayout` 按同一套 CSS Token、字阶上限与动效约束自行搭建**。

| 组件 | 适用场景 | 几何尺寸与核心结构 | 响应式折叠、无障碍与动效联动 |
| --- | --- | --- | --- |
| **`AppSidebarLayout`**<br>（主推左右垂直 Tab 布局，含可收缩仅图标侧栏） | 多分区设置、系统运维、分类中心、多模块管理应用 | 左侧导航栏默认展开宽 **`204px`**（`sidebarWidth`），**收缩仅图标模式宽 `52px`**（`collapsedWidth`）；导航项高 `36px–38px`，激活项左侧垂直居中渲染 **`3px × 16px` `--accent` 药丸指示条**；右侧为可选 `40px–44px` `#toolbar` 上下文栏（**严禁渲染重复窗口标题的 `<h1>`**）+ 全高自适应滚动 Tab Page | 支持 `v-model`、`v-model:collapsed`、`collapsible`（默认 `true`）、`persistenceKey` 状态记忆及 `autoCollapseWidth`（默认 `< 640px` 自动收缩）；内置折叠/展开双语切换按钮、键盘上下方向键与 `Home`/`End` 导航；默认联动 `AppPageTransition` 与 `:loading` 遮罩 |
| **`AppTopTabsLayout`**<br>（顶部水平标签页布局） | 顶层导航较少（2–5 项）且需最大化水平表格或图表宽度的应用 | 顶部单行 **`40px–44px` 紧凑水平 Tab 栏** + 右侧 `#actions` 操作区插槽 + 下方 `flex: 1; min-height: 0;` 内容区；激活项配 `--accent` 底部指示条与 `600` 字重 | 支持 `ArrowLeft` / `ArrowRight`、`Home` / `End` 键盘切页，联动 `AppPageTransition`（推荐 `direction="horizontal"`）与 `:loading` 整体加载遮罩 |
| **`AppSplitPaneLayout`**<br>（主从双栏列表-详情布局） | 目录-档案、会话-详情、连接-配置等主从式工作台 | 左侧实体列表栏 + `1px solid var(--border)` 分隔线 + 右侧详情/编辑主区 | 支持 `collapseBreakpoint`（默认 **`600px`**）：窄窗下自动折叠为单列列表/详情切换视图并提供返回入口，防止双栏挤压截断 |
| **`AppSinglePageLayout`** + **`AppContextBar`**<br>（单页紧凑工作台布局） | 单视图工具、监控看板、无需多级路由的独立窗口 | 顶部可选嵌入 **`40px–44px` `AppContextBar`**（提供 `#left` 副标题/筛选、`#center` 分段器、`#right` 搜索与主次操作按钮插槽）+ 下方自适应主内容区 | 彻底替代重复窗口标题的顶部 `<h1>` 横幅，内置 `:loading` / `:loading-text` 联动 `AppLoadingOverlay` |

#### `AppSidebarLayout` 细节强制约束

1. **可收缩仅图标模式（Collapsible Icon-Only Rail）**：
   - 展开态（`204px`）展示可选分组标题、图标、单行截断文案与数字/状态徽章（`badge`）；收缩态（`52px`）隐藏分组文字与项标签，仅水平垂直居中渲染 **`16px` 或 `18px` 偶数像素尺寸**图标（统一经 `AppIcon.vue` 渲染）。
   - 收缩态下每个导航按钮实际点击命中区必须 **`≥ 36×36px`**（满足 WCAG 2.2 `24×24px` 最小目标尺寸要求），并强制附带已接入 `t(...)` 的 `aria-label` 与悬停无障碍提示（`title` / Tooltip）；侧栏顶部或底部提供带双语可读名称的折叠/展开切换按钮。
2. **左侧激活指示条与零回流动效**：
   - 激活项背景采用 `var(--accent-soft)`（或 `var(--surface-subtle)`），文字采用 `var(--text-strong)`（字重 `600`），左侧垂直居中显示 **`3px × 16px`** 圆角药丸条（`background: var(--accent)`）。
   - 指示条状态过渡仅允许使用 `transform`（如 `scaleY`）与 `background-color`；侧栏展开/收缩切换禁止在高频动画帧中驱动复杂子布局回流，开启 `prefers-reduced-motion: reduce` 时立即完成切换。
3. **键盘无障碍与右侧无双标题**：
   - 侧栏容器及条目遵循 WAI-ARIA 标签导航语义，支持 `ArrowUp` / `ArrowDown` 循环或顺序移动、`Home` / `End` 跳至首尾项、`Enter` / `Space` 激活，并保持清晰的 `2px solid var(--accent)` `:focus-visible` 焦点环。
   - 右侧主内容区顶部仅通过 `#toolbar`（或 `AppContextBar`）放置当前子视图筛选器、搜索框（推荐复用 SDK `SearchBox.vue`）、方形开关（`SquareSwitch.vue`）与操作按钮，**严禁在右侧再放置与窗口标题栏重复的应用名 `<h1>`**。

### 7.4 核心系统界面布局约定

- **系统设置**（由开始菜单进入，不单设桌面图标）：左右分栏结构（对齐 `AppSidebarLayout`），左侧为垂直 Tab 导航，右侧依次承载子系统状态、桌面个性化、应用数据、多语言与时区、关于系统等面板。个性化设置区应限制最大宽度并居中展示以防壁纸拉伸；应用数据表格应占满容器剩余高度。
- **个人中心**：由开始菜单触发的独立弹出层，不再作为独立桌面应用窗口出现。
- **软件中心（`mistyberry-store`）**：左右分栏结构（`AppSidebarLayout`），左侧为分类 Tab 导航，右侧承载软件包列表、升级状态、能力授权审批与包源管理；下载进行中的实时进度条与暂停控制仅限活跃传输期展示，安装/更新完成或失败等终态必须走宿主统一 Toast 提示并自动收起已完成项，严禁在页面顶部驻留带 `[×]` 的完成提示横幅卡片。
- **用户管理**：主从双栏布局（对齐 `AppSplitPaneLayout`），左侧为用户目录列表（对接宿主机 Linux 账号），右侧为概览头卡与档案卡片（含软件访问授权 `user_app_grants` 与 Sudo 提权开关）；详情区可用宽度不足 `600px` 时切换为单列。
- **系统审计**：左侧可收起垂直标签栏（`AppSidebarLayout` 可收缩图标模式，默认选中“统计图表”，支持“人员审计”“系统操作审计”），右侧 `42px` 上下文栏展示视图切换与筛选；“审计配置”仅由窗口标题栏设置按钮切换，数值与状态词保持单行，执行时间与状态独立换行。

### 7.5 海拔阴影（Elevation）

| 层级 Token | 浅色模式 | 暗色模式（叠加 1px `--border` 亮边） | 适用组件 |
| --- | --- | --- | --- |
| `--shadow-soft` | `0 2px 8px rgb(0 0 0 / 6%), 0 0 1px rgb(0 0 0 / 8%)` | `0 4px 14px rgb(0 0 0 / 28%)` | 悬浮卡片、工具栏 Popover、Toast |
| `--shadow-elevated` | `0 16px 48px rgb(0 0 0 / 16%), 0 2px 8px rgb(0 0 0 / 8%)` | `0 20px 60px rgb(0 0 0 / 48%)` | 活动窗口、`FormModal`、开始菜单、命令面板 |

### 7.6 统一宿主级操作反馈与确认交互（强制，严禁页内手写提示条/弹窗）

1. **严禁页内手写提示横幅与自建提示框**：所有系统应用与独立 `.mbpkg` 应用**严禁**在页面（Page）内部手写成功/错误/警告提示条（如 `.banner`、`.alert`、顶部常驻结果 strip）、页内自行挂载 `FeedbackToast`、手写提示小弹窗或调用浏览器原生 `window.alert` / `window.confirm`。
2. **统一走 SDK 宿主桥接提示能力**：所有操作结果提示、异常反馈与二次确认对话框必须统一调用 `@mistyberry/desktop-sdk` 导出的 **`useAppFeedback(client?)`**（封装 `tip.info/success/warning/error/failed`、`message.info/success/warning/error/failed/question/confirm` 及自动提取 `MistyBerryBackendError` 本地化文案的 `notifyError(err, fallbackMessage)`）或底层 **`client.tip.*` / `client.message.*`**，由桌面外壳层统一弹出渲染。
3. **活跃传输进度与终态收起边界**：对于包含长耗时下载/安装队列的界面（如软件中心），页面内仅允许在**活跃传输进行中**展示实时进度条与暂停/取消按钮；一旦任务到达终态（如“安装成功”或报错），必须立即通过宿主统一 Toast 弹出提示并自动收起已完成项，**不得在页面顶部驻留带 `[×]` 的常驻完成提示卡片**。

## 8. 动画效果规范（Windows 11 Fluent Motion）

### 8.1 动效核心原则

1. **物理克制、效率优先**：面向高频桌面管理与后台操作，常规单次过渡时长严格控制在 **`≤ 260ms`**，避免拖拽操作节奏。
2. **方向一致、可逆可中断**：浮层与窗口自底缘或触发方向轻浮入场，退场沿原路径干脆收起；连续快速开关必须可立即中断并切换状态，不得排队阻塞。
3. **仅允许合成层属性**：动画属性限定为 `transform`、`opacity` 以及颜色类（`color`、`background-color`、`border-color`）。**严禁对 `width`、`height`、`top`、`left`、`margin`、`padding`、`box-shadow` 做连续帧动画**（任务栏指示条优先通过 `transform: scaleX()` 变形实现），避免触发布局回流。
4. **拒绝花哨动效**：禁止弹簧过冲（bounce / elastic）、夸张 3D 翻转与装饰性无限呼吸闪烁（仅加载 `spinner` 允许循环旋转）。

### 8.2 时长与缓动曲线 Token（CSS 与内置动效引擎双向对齐）

| 语义 | CSS Token | 标准值 | 对应引擎缓动/时长（`@desktop/ui/motionEngine`） | 适用场景 |
| --- | --- | --- | --- | --- |
| 瞬时反馈 | `--motion-instant` | `80ms` | `0.08s` | 图标按下缩放还原、极短状态反馈 |
| 快速过渡 | `--motion-fast` | `120ms` | `0.12s` | 工具栏按钮、输入框边框、行悬停颜色过渡 |
| 常规微交互 | `--motion-normal` | `160ms` | `0.16s` + `power2.out` | 按钮色态、图标 hover/press（`vInteractive`）、任务栏与侧栏激活指示条 |
| 浮层离场 | `--motion-leave` | `160ms` | `0.16s` + `power2.in` | 窗口、面板、弹窗、Toast 关闭/退出 |
| 页面/Tab 切换 | — | `≤ 220ms`（总预算） | 离场 `≤ 0.10s power2.in` + 入场 `≤ 0.18s power3.out` | 窗口内侧栏/顶部 Tab 页面切换（`AppPageTransition`） |
| 浮层入场 | `--motion-enter` | `240ms` | `0.24s` + `power3.out` | 窗口、面板、弹窗、抽屉、Toast 打开/进入 |
| 入场曲线 | `--motion-ease-enter` | `cubic-bezier(0.1, 0.9, 0.2, 1)` | `power3.out` | Win11 Fast Out, Slow In（轻盈落地） |
| 离场曲线 | `--motion-ease-exit` | `cubic-bezier(0.7, 0, 1, 0.5)` | `power2.in` | 加速干脆退场 |
| 标准曲线 | `--motion-ease-standard` | `cubic-bezier(0.2, 0, 0, 1)` | `power2.out` | 同屏状态切换、色彩与指示条过渡 |
| 加载循环 | — | `800ms linear infinite` | — | **仅限** `.spinner` 与异步刷新图标旋转 |

### 8.3 全场景动效参数矩阵

直接对齐 `web/packages/ui/src/motionEngine.ts`、`useMotion.ts`、`MotionTransition.vue`、`AppPageTransition.vue` 与 `interaction.ts` 现有原语：

| 场景 / 预设 | 入场动画（Enter） | 离场动画（Leave） | 特殊约束 |
| --- | --- | --- | --- |
| **`window`**（桌面应用窗口） | `opacity: 0 → 1`, `y: 18px → 0`, `scale: 0.97 → 1`（`240ms power3.out`） | `opacity: 1 → 0`, `y: 0 → 10.8px`（`0.6 × 18px`）, `scale: 1 → 0.97`（`160ms power2.in`） | 离场期间 `pointer-events: none` |
| **`panel`**（开始菜单、通知中心、命令面板） | `opacity: 0 → 1`, `y: 14px → 0`, `scale: 0.98 → 1`（`240ms power3.out`） | `opacity: 1 → 0`, `y: 0 → 8.4px`（`0.6 × 14px`）, `scale: 1 → 0.98`（`160ms power2.in`） | 浮层由底部/锚点轻浮展开 |
| **`dialog`**（`FormModal`、二次确认弹窗） | `opacity: 0 → 1`, `y: 12px → 0`, `scale: 0.97 → 1`（`240ms power3.out`） | `opacity: 1 → 0`, `y: 0 → 7.2px`（`0.6 × 12px`）, `scale: 1 → 0.97`（`160ms power2.in`） | 遮罩层仅同步淡入淡出 `180ms` |
| **`toast`**（`FeedbackToast`） | `opacity: 0 → 1`, `y: 10px → 0`, `scale: 0.98 → 1`（`240ms power3.out`） | `opacity: 1 → 0`, `y: 0 → 6px`（`0.6 × 10px`）, `scale: 1 → 0.98`（`160ms power2.in`） | 多条通知不剧烈跳动挤位 |
| **`page`**（统一页面 / Tab 切换动画 `AppPageTransition`） | 垂直（默认 `vertical`）：`opacity: 0 → 1`, `y: 8px → 0`；水平（`horizontal`）：`opacity: 0 → 1`, `x: 10px → 0`；纯淡入（`fade`）：`opacity: 0 → 1`（`power3.out`，单段 `≤ 180ms`） | `opacity: 1 → 0`（`power2.in`，单段 `≤ 100ms`，离场至入场总时长严格 **`≤ 220ms`**） | 仅动画合成层属性；离场置 `pointer-events: none`，结束执行 `clearProps: "transform,opacity,willChange"`；快速连续切页立即中断旧补间；`prefers-reduced-motion: reduce` 或 `:disabled="true"` 时跳过位移立即完成 |
| **整体与区块加载动画**（`useAppLoading` + `AppLoadingOverlay` / `AppLoadingState`） | 引用计数 `> 0` 且持续超过防闪烁阈值（默认 `delayMs: 100ms`）后遮罩 `opacity: 0 → 1`（`120ms`），环形 Spinner 保持 `800ms linear infinite` 旋转 | 并发引用计数归零后立即 `opacity: 1 → 0`（`120ms`）并恢复指针交互 | 短于 `delayMs` 的快速请求零遮罩闪屏；强制携带 `role="status"`、`aria-busy="true"`、`aria-live="polite"` 与双语文案；严格使用双模 CSS Token |
| **侧边抽屉**（只读详情 Drawer） | `opacity: 0 → 1`, `translateX(24px) → 0`（`240ms power3.out`） | `opacity: 1 → 0`, `translateX(0 → 24px)`（`180ms power2.in`） | 遮罩层同步淡入淡出 |
| **按钮与表单控件** | 仅过渡 `background-color`、`border-color`、`color`（`100ms–150ms`） | 同左 | **禁止按钮整体位移或弹跳** |
| **模块磁贴与图标微交互**（`vInteractive`） | Hover：`y: -3px`, `scale: 1.035`（`160ms power2.out`）；Pressed：`y: 0`, `scale: 0.95` | 失焦/离开：`y: 0`, `scale: 1`（`160ms power2.out`） | **仅作用于图标表面**（`.shortcut-icon` / `.small-app-icon` / `svg`），严禁改变外层按钮热区或拖拽坐标；`dragstart` 立即终止并 `clearProps: "transform"` |
| **任务栏运行指示条** | 非活动 `6px × 3px` ↔ 活动 `16px × 3px`（`160ms --motion-ease-standard`） | — | 优先以 `transform: scaleX()` + `background-color` 实现，避免动画 `width` |
| **数据表格与列表**（`useVbenVxeGrid`） | 行悬停仅过渡背景色（`100ms`）；刷新态使用 `spinner`（`800ms linear infinite`） | — | **严禁对表格行做逐行交错入场（stagger）**，避免大数据量翻页拖慢视觉响应 |

### 8.4 内置零依赖动效引擎工程标准、生命周期与无障碍铁律

1. **唯一内置 JS 动效引擎（`@desktop/ui/motionEngine`）**：桌面外壳与 `@mistyberry/desktop-sdk`（`1.2.1+`）统一内置零外部依赖的合成层 `requestAnimationFrame` 动效引擎（`web/packages/ui/src/motionEngine.ts`，详见 [ADR 0039](adr/0039-zero-dependency-motion-engine.md)），仅驱动 `transform`（`translate3d` / `scale`）与 `opacity`，并精确实现 `power2.in` / `power2.out` / `power3.out` 等多项式缓动。**禁止引入 `gsap` 或任何第三方 JS 动画库**（如 Framer/Motion One、Anime.js、Velocity 等），也禁止手写不可中断的 `setTimeout` 过渡队列。
2. **优先复用共享原语 & Vue 3 生命周期规范**：
   - 常规浮层、窗口、弹窗、Toast、页面切换与图标微交互统一复用 `MotionTransition.vue`、`AppPageTransition.vue`、`useMotion()` 与 `vInteractive`。
   - 组件内确需自定义编排（如窗口最大化/还原 FLIP 过渡或侧栏浮层滑入）时，通过 `@desktop/ui/motionEngine` 的 `animateElement` / `animateElementFromTo` 驱动，在 `onMounted()`（DOM 挂载后）或交互回调中启动，持有返回的 `MotionHandle` 并在 `onBeforeUnmount()` / `onScopeDispose()` 正确清理（非离场过渡调用 `handle.kill()` + `clearMotionStyles(...)`；离场过渡调用 `handle.finish()`）。
3. **样式清理与 Teleport 安全**：动效结束必须通过 `clearProps`（`["transform", "opacity", "willChange"]`）或 `clearMotionStyles()` 清理 `will-change` 与内联变换；离场动画开始立即设置 `pointer-events: none` 防止二次误点；组件作用域销毁时必须对活跃离场动画执行 `handle.finish()`（或 `finishElementMotion(el)`，而非直接 `kill()`），确保完成回调与 Vue `Teleport` 离场节点不会滞留在 DOM 中。
4. **强制支持 `prefers-reduced-motion: reduce`**：系统开启“减少动态效果”或用户在桌面设置启用“降低动画效果”时，自定义动效分支须显式检测 `prefersReducedMotion()`，`useMotion()` 与 `AppPageTransition` 立即跳过位移与缩放直接回调完成，`vInteractive` 停止一切悬停/按压位移并清除变换；仅保留颜色变化与加载旋转等状态语义。

### 8.5 页面切换（`AppPageTransition`）与统一加载态（`useAppLoading`）使用准则

1. **`AppPageTransition` 使用边界**：
   - 标准布局（`AppSidebarLayout`、`AppTopTabsLayout`）已默认集成 `:animated="true"` 页面切换过渡，使用标准布局的应用无需在子页外重复嵌套第二层 `AppPageTransition`。
   - 自行搭建专业工作台时，在主视图容器外包裹 `<AppPageTransition :page-key="activeView" direction="vertical">`：左侧垂直导航切页选用 `"vertical"`，顶部水平标签切页选用 `"horizontal"`，高密度代码/终端/画布工作区切页选用 `"fade"` 或显式 `:disabled="true"`。
   - **严禁**将 `AppPageTransition` 绑定在高频轮询时间戳、表格分页页码或实时日志行键上，避免数据刷新引发整页重挂载与闪烁。
2. **`useAppLoading` + `AppLoadingOverlay` / `AppLoadingState` 使用准则**：
   - **并发引用计数与防闪烁**：统一通过 `const loading = useAppLoading({ delayMs: 100 })` 管理异步状态，优先使用 `await loading.withLoading(() => fetchSnapshot(), t("common.loading"))`（或成对调用 `const stop = loading.start(label); try { ... } finally { stop(); }`）。当多个初始化请求并发执行时，仅在全部完成（计数归零）后才关闭加载态；耗时短于 `100ms` 的内存/本地响应不触发遮罩闪烁。
   - **粒度分层（禁止双层 Spinner 叠加）**：窗口首次载入、跨账号/跨工作区切换或整页级阻塞提交使用布局内置 `:loading="loading.visible.value"`（底层渲染 `AppLoadingOverlay`）；局部详情卡片、次级面板或抽屉异步加载使用内嵌 `AppLoadingState`；`useVbenVxeGrid` 表格分页/筛选刷新仅使用表格自身 `loading` 属性，禁止同时叠加整窗 `AppLoadingOverlay`。

---

## 9. 实现入口与复查范围

以下入口用于复查桌面 Shell、22 项系统 `.mbpkg` 软件包与 8 款官方独立应用的视觉规范落地情况。[相册](../apps/mistyberry-photos/manifest.json)使用专属图标 `mistyberry:mistyberry-photos`。复查时确认软件中心、桌面及任务栏均显示叠放的山景照片，其他应用的 `lucide:images` 仍为通用线框图标。

| 范围 | 实现 | 复查重点 |
| --- | --- | --- |
| 主题 | [theme.css](../web/packages/ui/src/theme.css)、[theme.ts](../web/packages/ui/src/theme.ts)、[EnumTag](../web/packages/ui/src/EnumTag.vue) | 明暗切换、前景对比度、硬编码色值 |
| 窗口与控件 | [shared.css](../web/shared.css)、[WindowControls](../web/packages/ui/src/WindowControls.vue)、[Shell 样式](../web/apps/shell/src/styles.css) | 标题、按钮悬停、焦点和任务栏层级 |
| Shell 浮层与动效 | [MicaOverlayHost](../web/apps/shell/src/components/MicaOverlayHost.vue)、[CompanionCapsule](../web/apps/shell/src/components/CompanionCapsule.vue)、[motionEngine](../web/packages/ui/src/motionEngine.ts)、[useMotion](../web/packages/ui/src/useMotion.ts)、[MotionTransition](../web/packages/ui/src/MotionTransition.vue)、[interaction](../web/packages/ui/src/interaction.ts) | 减少动效、组件卸载清理、合成属性与零按键内容采集 |
| 标准布局与加载原语 | [共享 UI 包](../web/packages/ui/src/)（`layout/*`、`AppPageTransition.vue`、`useAppLoading.ts`、`AppLoadingOverlay.vue`、`AppLoadingState.vue`）、[桌面 SDK](../web/packages/module-sdk/package.json)（`1.2.1`） | 展开 `204px` / 收缩仅图标 `52px`、命中区 `≥ 36×36px`、`3px × 16px` 激活条、`≤ 220ms` 页面过渡与 `100ms` 防闪烁加载 |
| 软件包范围 | [apps/system/](../apps/system/)（22 项系统包）、`apps/mistyberry-*`（8 款官方独立应用） | 逐包检查无双标题、标准布局接入、主题订阅、最小尺寸、多语言词条与纯 HTTP 兼容性 |

---

## 10. 每次修改 UI 必检清单

每次修改或新增界面时，提交前必须逐项确认：

- [ ] **字体、窗口字号上限与无双标题**：使用 `var(--font-sans)`，ID/哈希/代码使用 `var(--font-mono)`，数字列与时钟启用 `tabular-nums`；桌面窗口内 `h1` 为 `16–18px`、`h2` 为 `18px`（上限 `20px`，禁止 `24–32px` 展板标题）；严禁重复 `WindowFrame` 标题栏的顶部应用名 `<h1>`（改为 `40–44px` 紧凑上下文工具栏）。
- [ ] **双模配色、主按钮与悬停对比度**：零硬编码背景/文字/边框色，浅色（Mica `#F3F3F3`）与暗色（Neutral Dark `#202020` / `#272727`）均满足正文 ≥ 4.5:1 对比度；浅色 `--control-hover` 为 `#ECECEC` / `--control-active` 为 `#E0E0E0`（暗色 `rgb(255 255 255 / 10%)` / `6%`），确保窗口控制按钮悬停清晰可见；预设和自选主题色逐项核对实际前景、背景与交互态，按第 4.2 节记录对比度。
- [ ] **按钮居中与状态**：单一操作区仅 1 个 Primary CTA；使用 flex 居中、`line-height: 1`、`padding: 0 14px` 与 `svg { display: block; flex: none; }` 偶数图标（`14px`/`16px`）；`.button.primary:disabled` 保留 `color: var(--on-accent); opacity: 0.45;`；Hover/Pressed/Focus-Visible/Disabled 状态齐全；表格行操作严格使用原生文字按钮 `.table-row-actions` / `.table-row-action`。
- [ ] **开关、状态卡片与紧凑弹窗**：`checkbox`/`radio` 不继承 `width: 100%`，方形开关（`18×18px`）与 `已开启`/`已关闭` 同行左对齐不竖排；只读状态卡片短状态词 `white-space: nowrap; flex: none;` 且标题与描述不截断；紧凑固定布局设置弹窗传 `:maximizable="false"`。
- [ ] **复合搜索框与双行树节点**：复合搜索框（`form[role="search"]`、`.file-toolbar-search`、`.search-box`）由外层容器统一承担唯一边框与 `:focus-within` 聚焦环，内部 `<input>` 必须零边框、透明背景、无 `max-width` 截断且 `focus-visible` 不得产生嵌套双环；工具栏通用 `input` 样式须以 `:where(...)` 包裹避免覆写；紧凑双行树节点采用 `gap: 0`、`white-space: normal` 与 `15px / 13px` 紧致行高（行高 `38–40px`），避免上下两行疏离。
- [ ] **模块与图标**：全部使用 `lucide-vue-next` 语义图标并遵循尺寸/描边规范；应用磁贴颜色匹配第 6.2 节领域色板。
- [ ] **圆角与层次**：控件 `4px`、工具栏/菜单 `6px`、窗口/弹窗 `8px`、桌面磁贴 `12px`、开关保持方形；暗色浮层具有 `1px` 微亮边。
- [ ] **标准布局与可收缩图标侧栏**：优先复用 `@mistyberry/desktop-sdk/ui/layout`（`AppSidebarLayout`、`AppTopTabsLayout`、`AppSplitPaneLayout`、`AppSinglePageLayout` + `AppContextBar`），特殊专业工作台按同一 Token 搭建；`AppSidebarLayout` 满足展开 `204px` / 收缩仅图标 `52px`、偶数图标（`16px`/`18px`）、命中区 `≥ 36×36px`、双语 `aria-label`/`title`、键盘上下方向键与 `Home`/`End` 导航及左侧 `3px × 16px` `var(--accent)` 激活指示条。
- [ ] **统一宿主级反馈（严禁页内手写提示条/弹窗）**：严禁在应用页面内手写成功/错误提示横幅（`.banner`、`.alert`、安装完成常驻 strip）、页内自建 `FeedbackToast` 或调用 `window.alert` / `confirm`；所有操作反馈、错误提示与确认交互统一使用 `@mistyberry/desktop-sdk` 的 `useAppFeedback()` / `client.tip.*` / `client.message.*` 交由桌面宿主层弹出。
- [ ] **动效、页面切换与防闪烁加载**：复用 `MotionTransition` / `AppPageTransition` / `useMotion` / `vInteractive` / `useAppLoading`，仅动画合成层属性（禁止表格 stagger、禁止按钮整体位移、禁止动画 `width`/`height`）；页面/Tab 切换 `AppPageTransition` 总时长 `≤ 220ms`，整体加载 `useAppLoading` 启用默认 `100ms` 防闪烁延迟并配齐 `AppLoadingOverlay` / `AppLoadingState` 无障碍属性；支持 `prefers-reduced-motion: reduce` 并正确清理 `will-change` 与 `Teleport` 离场节点。
- [ ] **纯 HTTP 与全栈 i18n 兼容**：严禁在非安全上下文（`http://<IP>`，`!window.isSecureContext`）裸调 `crypto.randomUUID()`、`crypto.subtle`、`navigator.clipboard.writeText` 与未降级 OPFS；用户可见文案全部接入 `t(...)`（覆盖 `zh-CN` / `en-US`），日期/时间/数值按当前 `locale` 与 `timeZoneId` 使用 `Intl` 格式化。
- [ ] **键盘与辅助技术**：核对键盘全流程、焦点进入及恢复、图标按钮名称、表单错误提示、200% 文本放大和触控目标。
- [ ] **实机双模校验**：独立应用已通过 `useMistyBerryDesktop()` 或 `bindModuleTheme()` 订阅主题变更，在浅色与暗色模式下均无白底闪烁、文字看不清或边框丢失问题。
