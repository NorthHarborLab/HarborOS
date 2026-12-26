# Harbor Desktop UI 视觉设计规范（Windows 11 Fluent Design）

本规范以 **Windows 11 Fluent Design System（WinUI 3）** 为视觉基线，定义 `HarborWorkbench` / `Harbor Desktop` 的字体排版、明暗双模颜色 Token（含暗色中性炭黑规范）、按钮交互状态、模块磁贴与图标体系、圆角与海拔层次以及动画效果规范（Fluent Motion）。

> **强制适用声明**：本规范由 [AGENT.md](../AGENT.md) 强制引用。后续每次新增或修改桌面 Shell、共享 UI 包、`@harbor/desktop-sdk` 或任意独立管理模块界面时，必须遵循本规范；涉及布局、表单、表格与行操作的工程约束仍以 [AGENT.md](../AGENT.md#前端与独立模块) 为准。

---

## 1. 定位与适用范围

| 适用层 | 仓库路径 | 视觉承接机制 |
| --- | --- | --- |
| 桌面外壳（Shell） | `web/desktop/apps/shell/` | 引用 `@desktop/ui/theme.css`、`shared.css`、`appAppearance.ts` 与 `useDesktopTheme.ts` |
| 共享 UI 与主题包 | `web/desktop/packages/ui/src/` | 唯一 CSS Token、组件样式、Lucide 图标与动效原语源（`theme.css`、`theme.ts`、`AppIcon.vue`、`menuIcons.ts`、`FormModal.vue`、`WindowControls.vue`、`EnumTag.vue`、`grid/vxe-grid.css`、`useMotion.ts`、`MotionTransition.vue`、`interaction.ts`） |
| 模块 SDK | `web/desktop/packages/sdk/`、`web/desktop/packages/module-sdk/` | 通过 `bindModuleTheme()` 接收宿主 `mode` 与 `accentColor`，注入 `data-theme` 与 `--accent` 变量 |
| 独立管理模块（30 个）与框架应用（2 个） | `src/services/Harbor.*/management/*`、`web/desktop/applications/*` | 通过锁定版本 `@harbor/desktop-sdk` 制品复用同一套 Token 与共享组件 |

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
- 大字标题（≥ 18px 粗体或 ≥ 24px 常规）、图标与关键边界对比度 **≥ 3:1**。
- 必须保留 `@media (forced-colors: active)` 高对比度模式适配（如滚动条与焦点框）。
- 必须尊重 `@media (prefers-reduced-motion: reduce)`，减弱非必要位移动效。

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

### 3.2 字阶表（WinUI 3 Type Ramp 与 Harbor 场景映射）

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

> **禁止重复双标题（No Redundant Double Header，强制）**：通过 `WindowFrame` 渲染的桌面应用已在窗口标题栏展示 `[icon] <Title>`。应用内部页面**严禁**再渲染重复窗口标题的顶部 `<h1>` 应用名称横幅（如再写一行 `个人中心` / `Harbor Info` / `备忘列表`）；应改为紧凑的 `40px–44px` 上下文工具栏，仅承载副标题、标签页、搜索、操作按钮、日期或刷新控件。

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
| `--on-accent` | `#FFFFFF` | `#000000` | 由 `accentForeground()` 按 WCAG 相对亮度阈值 **`0.36`** 自动计算（`luminance > 0.36 ? "#000000" : "#ffffff"`） |
| `--accent-shade` | `#000000` | `#FFFFFF` | 与 `--on-accent` 反向，确保 hover/active 始终提升对比度 |
| `--accent-hover` | `#005FB8`（约 `mix 88%`） | `#4CC2FF`（约 `mix 88%`） | `color-mix(in srgb, var(--accent) 88%, var(--accent-shade))` |
| `--accent-pressed`（建议新增） | `#00519E` | `#38B5F5` | `color-mix(in srgb, var(--accent) 78%, var(--accent-shade))` |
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

> **浅色主按钮白字强制约束 & `0.36` 亮度阈值说明**：
> - 所有浅色模式饱和/蓝色主按钮（包括默认 `#0067C0`（`L=0.1351`）、`#1677ff`（`L=0.2058`）、`#0078d4`（`L=0.1819`）以及全部 6 个浅色预设 `#7C3AED` / `#0F766E` / `#BE185D` / `#C2410C` / `#475569`）**必须使用 `#FFFFFF` 白色前景文字**。
> - `accentForeground()` 判定规则强制采用 **`luminance > 0.36 ? "#000000" : "#ffffff"`**（由旧阈值 `0.179` 提升至 `0.36`）。旧阈值 `0.179` 会导致 `#0078d4`（`L=0.1819`）、`#1677ff`（`L=0.2058`）等饱和蓝误判为 `#000000` 黑字，造成严重可读性与视觉违和。
> - 全部 6 个暗色模式 Fluent Light2 预设均高于 `0.36` 阈值并保持 `#000000` 黑字：`#60CDFF`（`L=0.5337`）、`#B492FF`（`L=0.3748`）、`#4CD4C8`（`L=0.5279`）、`#FF85B3`（`L=0.4129`）、`#FFA36C`（`L=0.4854`）、`#A3B1C2`（`L=0.4313`）。
> - 用户通过 `<input type="color">` 任意自选颜色时，仍统一经 `applyTheme()` + `accentForeground()` 实时计算 `--on-accent` 与 `--accent-shade`，不得在业务按钮上硬编码前景色。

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

用户管理的概览头卡保留“编辑”和“停用”或“启用”直出。其余获准动作归入“更多”，无选项时隐藏。触发器使用标准 `.button` 和 14px 向下箭头。菜单挂载在 body，以视口为基准向上或向左避让，采用 `--surface-elevated`、`1px solid var(--border)`、`--shadow-soft` 和 8px 圆角。菜单项采用 6px 圆角，悬停使用 `--control-hover`，归档使用 `--danger`。方向键切换焦点，Esc 关闭并返回触发器。会话与设备表格仍直接展示详情和获准的撤销操作。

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
- **桌面应用专属扁平几何矢量图标**：针对 33 款核心应用与内置基础工具（28 款工作台应用 + 5 款内置基础工具），提供独立设计的现代扁平风格矢量图标（规范键名 `harbor:<app-id>`，由 `web/desktop/packages/ui/src/appIcons.ts` 统一注册与渲染；采用 `64×64` 纯色圆角底板与 2–3 层纯平色面几何图形，零渐变、零高光、零描边与假阴影），彻底替代同质化单色线框，在桌面大磁贴、开始菜单、文件夹预览/弹窗、任务栏、标题栏、模块管理与菜单配置图标选择器中全尺寸呈现；管理员在菜单配置中显式指定的其他自定义图标或纯色 `iconBackground` 仍会完整生效。
- **包内自定义图标资源**：独立应用包支持在 `desktop-package.jsonc` 的 `icon` 字段声明相对路径 `.svg` / `.png` / `.webp` 资源（如 `"assets/icon.svg"`），由打包器、`Harbor.Packages` 与 `Harbor.Identity` 严格校验路径安全与同包源绑定后，经 `iconUrl` 跨源下发并在桌面全场景以高清图形渲染。
- **语义匹配原则**：按模块/菜单名称选择明确语义图标，禁止随意填充无关图标。

| 使用位置 | 图标尺寸 | 容器尺寸 | 圆角 | 描边粗细（`stroke-width`） | 视觉处理 |
| --- | --- | --- | --- | --- | --- |
| 按钮 / 输入框前缀 / 菜单列表内 | `14px` 或 `16px`（偶数） | — | — | `1.75` | 继承当前文字色，`display: block; flex: none;` |
| 窗口标题栏 / `WindowControls` | `16px`–`18px` | `40×32px` | `4px` | `1.5` | 单色线性，低干扰 |
| 开始菜单 / 任务栏模块按钮 | `18px`–`20px` | `36×36px` | `8px` | `1.75` | 领域渐变瓷贴 + 白色图标 + `1px` 内高光 |
| 桌面快捷方式大磁贴 | `24px`–`26px` | `48×48px`（紧凑）或 `54×54px`（标准） | `12px` | `1.75` | 领域渐变瓷贴 + `1px solid rgb(255 255 255 / 22%)` 顶高光 + 投影 |
| 空状态插图图标 | `32px`–`40px` | `56×56px` | `12px` | `1.5` | `--text-subtle` 低饱和呈现 |

### 6.2 九大业务领域模块图标色板（对齐开始菜单 9 分类）

每个模块按钮底色采用 `linear-gradient(145deg, var(--app-start), var(--app-end))` 双色微渐变（内部图标固定 `#F5FAFF` 高对比浅色）。暗色模式下瓷贴外沿叠加 `inset 0 1px 0 rgb(255 255 255 / 26%)` 与 `0 6px 14px rgb(0 0 0 / 32%)`，保持层次清晰且不刺眼。

| 分类领域 | `--app-start` | `--app-end` | 典型模块 | 推荐 Lucide 语义图标 |
| --- | --- | --- | --- | --- |
| **1. 基础工具** | `#60B7FF` | `#0067C0` | 计算器、日历、备忘列表、模块管理、锁屏 | `calculator`、`calendar-days`、`list-todo`、`package`、`lock-keyhole` |
| **2. 用户与权限** | `#4CC9C0` | `#0F766E` | 用户管理、角色权限（角色管理与权限配置） | `users`、`shield-check`、`key-round` |
| **3. 账号安全** | `#9B9EFF` | `#5B4CE0` | 用户管理内的会话与信任设备 | `activity`、`laptop-minimal-check`、`shield-ban` |
| **4. 基础配置** | `#8EA4B8` | `#475569` | 系统参数、密钥管理 | `sliders-horizontal`、`key-round` |
| **5. 消息中心** | `#5CC6FF` | `#1978C8` | 通知中心、通知配置（通知渠道与业务模板） | `bell`、`radio-tower`、`megaphone`、`mail` |
| **6. 审计与运行** | `#FFBE6B` | `#C86D14` | 系统审计（统计图表、人员审计、系统操作审计，标题栏提供审计配置）、任务管理、Harbor Info、Harbor Resources、Harbor Net、Harbor Ladder、服务、软件包、防火墙、终端、Docker、网关、日志与快照 | `user-round-search`、`clipboard-check`、`activity`、`server-cog`、`package-check`、`shield-alert`、`terminal`、`container` |
| **7. AI 服务** | `#C084FC` | `#7C3AED` | 模型调试、调用与用量、AI 配置、Harbor Agent | `flask-conical`、`chart-no-axes-combined`、`brain-circuit`、`code-xml` |
| **8. 文件存储** | `#52D1B8` | `#118A7E` | 本机文件、远程文件、对象存储文件、逻辑桶管理、存储供应商 | `hard-drive`、`database`、`server-cog` |
| **9. 系统监控 / 实验室** | `#F28EB0` | `#BE346E` | 桌面实验室 | `monitor-cog`、`box`、`network` |

### 6.3 任务栏与开始菜单模块按钮交互态（Windows 11 特征）

- **悬停**：模块按钮外层容器浮现柔和背景（浅色 `rgb(0 0 0 / 4%)` / 暗色 `rgb(255 255 255 / 6%)`），圆角 `6px`。
- **按下**：图标轻微缩放（`transform: scale(0.94)`，耗时 `80ms`），还原后无回弹抖动。
- **运行中（非活动窗口）**：任务栏按钮底部居中显示 `6px × 3px` 药丸指示条（`var(--text-muted)`）。
- **活动窗口（当前聚焦）**：任务栏按钮保持轻微亮底，底部药丸指示条平滑展开至 **`16px × 3px`** 并着色为 `var(--accent)`。
- **桌面快捷方式文字**：浅色壁纸/暗色壁纸均须配 `text-shadow: 0 1px 3px rgb(0 0 0 / 55%)`（单行超长截断，最多两行）。

---

## 7. 圆角、间距与阴影海拔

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

[用户管理](../src/services/Harbor.Identity/management/user-management/README.md) 采用双栏布局，左侧为用户目录列表，右侧为概览头卡与四分区响应式档案卡片，详情区可用宽度不足 600px 时卡片切换为单列。

[Harbor Info](../web/desktop/applications/harbor-info/README.md) 左侧为“服务状态”和“安全策略”垂直标签栏，右侧为当前页的工具栏和卡片。就绪计数、策略数值和开关状态保持单行，说明文字在下方自然换行。

[角色权限](../src/services/Harbor.Identity/management/permission-management/README.md) 在两个分区均可读时显示 188px 导航栏，可收起为 52px。单分区全宽显示，42px 上下文栏展示标题、说明和统计。权限配置使用六列树表，主表与右侧操作列均为单行，长文本悬停查看。自动退役与分区维护从标题栏设置打开。

[系统审计](../src/services/Harbor.Audit/management/system-audit/README.md) 的左侧垂直标签栏可收起，按权限依次显示“统计图表”“人员审计”“系统操作审计”，默认选中“统计图表”。右侧 42px 上下文栏显示当前页标题和说明，事件页提供记录与导出视图切换。

“审计配置”仅由 SDK 窗口标题栏设置按钮切换。打开时按钮处于按下状态，左侧无栏目高亮，首项保留键盘焦点入口。再次点击按钮返回上次选中的可见栏目，也可直接选择左侧栏目退出配置。仅有配置权限时隐藏左栏，全宽展示配置。审计配置页将保留期限、导出上限和两项调度计划分成五张只读卡片，数值与状态词保持单行，执行时间和状态独立换行。

### 7.3 海拔阴影（Elevation）

| 层级 Token | 浅色模式 | 暗色模式（叠加 1px `--border` 亮边） | 适用组件 |
| --- | --- | --- | --- |
| `--shadow-soft` | `0 2px 8px rgb(0 0 0 / 6%), 0 0 1px rgb(0 0 0 / 8%)` | `0 4px 14px rgb(0 0 0 / 28%)` | 悬浮卡片、工具栏 Popover、Toast |
| `--shadow-elevated` | `0 16px 48px rgb(0 0 0 / 16%), 0 2px 8px rgb(0 0 0 / 8%)` | `0 20px 60px rgb(0 0 0 / 48%)` | 活动窗口、`FormModal`、开始菜单、命令面板 |

## 8. 动画效果规范（Windows 11 Fluent Motion）

### 8.1 动效核心原则

1. **物理克制、效率优先**：面向高频桌面管理与后台操作，常规单次过渡时长严格控制在 **`≤ 260ms`**，避免拖拽操作节奏。
2. **方向一致、可逆可中断**：浮层与窗口自底缘或触发方向轻浮入场，退场沿原路径干脆收起；连续快速开关必须可立即中断并切换状态，不得排队阻塞。
3. **仅允许合成层属性**：动画属性限定为 `transform`、`opacity` 以及颜色类（`color`、`background-color`、`border-color`）。**严禁对 `width`、`height`、`top`、`left`、`margin`、`padding`、`box-shadow` 做连续帧动画**（任务栏指示条优先通过 `transform: scaleX()` 变形实现），避免触发布局回流。
4. **拒绝花哨动效**：禁止弹簧过冲（bounce / elastic）、夸张 3D 翻转与装饰性无限呼吸闪烁（仅加载 `spinner` 允许循环旋转）。

### 8.2 时长与缓动曲线 Token（CSS 与 GSAP 双向对齐）

| 语义 | CSS Token | 标准值 | 对应 GSAP 缓动/时长 | 适用场景 |
| --- | --- | --- | --- | --- |
| 瞬时反馈 | `--motion-instant` | `80ms` | `0.08s` | 图标按下缩放还原、极短状态反馈 |
| 快速过渡 | `--motion-fast` | `120ms` | `0.12s` | 工具栏按钮、输入框边框、行悬停颜色过渡 |
| 常规微交互 | `--motion-normal` | `160ms` | `0.16s` + `power2.out` | 按钮色态、图标 hover/press（`vInteractive`）、任务栏指示条 |
| 浮层离场 | `--motion-leave` | `160ms` | `0.16s` + `power2.in` | 窗口、面板、弹窗、Toast 关闭/退出 |
| 浮层入场 | `--motion-enter` | `240ms` | `0.24s` + `power3.out` | 窗口、面板、弹窗、抽屉、Toast 打开/进入 |
| 入场曲线 | `--motion-ease-enter` | `cubic-bezier(0.1, 0.9, 0.2, 1)` | `power3.out` | Win11 Fast Out, Slow In（轻盈落地） |
| 离场曲线 | `--motion-ease-exit` | `cubic-bezier(0.7, 0, 1, 0.5)` | `power2.in` | 加速干脆退场 |
| 标准曲线 | `--motion-ease-standard` | `cubic-bezier(0.2, 0, 0, 1)` | `power2.out` | 同屏状态切换、色彩与指示条过渡 |
| 加载循环 | — | `800ms linear infinite` | — | **仅限** `.spinner` 与异步刷新图标旋转 |

### 8.3 全场景动效参数矩阵

直接对齐 `web/desktop/packages/ui/src/useMotion.ts`、`MotionTransition.vue` 与 `interaction.ts` 现有原语：

| 场景 / 预设 | 入场动画（Enter） | 离场动画（Leave） | 特殊约束 |
| --- | --- | --- | --- |
| **`window`**（桌面应用窗口） | `opacity: 0 → 1`, `y: 18px → 0`, `scale: 0.97 → 1`（`240ms power3.out`） | `opacity: 1 → 0`, `y: 0 → 10.8px`（`0.6 × 18px`）, `scale: 1 → 0.97`（`160ms power2.in`） | 离场期间 `pointer-events: none` |
| **`panel`**（开始菜单、通知中心、命令面板） | `opacity: 0 → 1`, `y: 14px → 0`, `scale: 0.98 → 1`（`240ms power3.out`） | `opacity: 1 → 0`, `y: 0 → 8.4px`（`0.6 × 14px`）, `scale: 1 → 0.98`（`160ms power2.in`） | 浮层由底部/锚点轻浮展开 |
| **`dialog`**（`FormModal`、二次确认弹窗） | `opacity: 0 → 1`, `y: 12px → 0`, `scale: 0.97 → 1`（`240ms power3.out`） | `opacity: 1 → 0`, `y: 0 → 7.2px`（`0.6 × 12px`）, `scale: 1 → 0.97`（`160ms power2.in`） | 遮罩层仅同步淡入淡出 `180ms` |
| **`toast`**（`FeedbackToast`） | `opacity: 0 → 1`, `y: 10px → 0`, `scale: 0.98 → 1`（`240ms power3.out`） | `opacity: 1 → 0`, `y: 0 → 6px`（`0.6 × 10px`）, `scale: 1 → 0.98`（`160ms power2.in`） | 多条通知不剧烈跳动挤位 |
| **侧边抽屉**（只读详情 Drawer） | `opacity: 0 → 1`, `translateX(24px) → 0`（`240ms power3.out`） | `opacity: 1 → 0`, `translateX(0 → 24px)`（`180ms power2.in`） | 遮罩层同步淡入淡出 |
| **按钮与表单控件** | 仅过渡 `background-color`、`border-color`、`color`（`100ms–150ms`） | 同左 | **禁止按钮整体位移或弹跳** |
| **模块磁贴与图标微交互**（`vInteractive`） | Hover：`y: -3px`, `scale: 1.035`（`160ms power2.out`）；Pressed：`y: 0`, `scale: 0.95` | 失焦/离开：`y: 0`, `scale: 1`（`160ms power2.out`） | **仅作用于图标表面**（`.shortcut-icon` / `.small-app-icon` / `svg`），严禁改变外层按钮热区或拖拽坐标；`dragstart` 立即终止并 `clearProps: "transform"` |
| **任务栏运行指示条** | 非活动 `6px × 3px` ↔ 活动 `16px × 3px`（`160ms --motion-ease-standard`） | — | 优先以 `transform: scaleX()` + `background-color` 实现，避免动画 `width` |
| **数据表格与列表**（`useVbenVxeGrid`） | 行悬停仅过渡背景色（`100ms`）；刷新态使用 `spinner`（`800ms linear infinite`） | — | **严禁对表格行做逐行交错入场（stagger）**，避免大数据量翻页拖慢视觉响应 |

### 8.4 GSAP 工程标准、生命周期与无障碍铁律

1. **唯一 JS 动画引擎（GSAP）**：桌面外壳（`web/desktop/package.json`）与独立模块 SDK（`web/desktop/packages/module-sdk/package.json`）均已内置 **`gsap`（`^3.15.0`）** 作为唯一 JavaScript 动画引擎。**禁止引入第二套 JS 动画库**（如 Framer/Motion One、Anime.js、Velocity 等），也禁止手写不可中断的 `setTimeout` 过渡队列。
2. **官方 GSAP Agent Skills 已内置**：工作区 `.agents/skills/` 已安装官方 `greensock/gsap-skills`（MIT，`gsap-core`、`gsap-frameworks`、`gsap-performance`、`gsap-timeline`、`gsap-plugins`、`gsap-scrolltrigger`、`gsap-utils`，来源 commit `aed9cfd`）；编写或评审 GSAP 动效时按需启用对应 Skill。
3. **优先复用共享原语 & Vue 3 生命周期规范**：
   - 常规浮层、窗口、弹窗、Toast 与图标微交互统一复用 `MotionTransition.vue`、`useMotion()` 与 `vInteractive`。
   - 组件内确需自定义 GSAP 编排/时间线（Timeline）或插件动画时，必须在 `onMounted()`（DOM 挂载后）初始化，使用 `gsap.context(() => { ... }, rootRef.value)` 限定选择器作用域，并在 `onUnmounted()` / `onScopeDispose()` 调用 `ctx.revert()` 完整清理。
4. **样式清理与 Teleport 安全**：动效结束必须清理 `will-change` 与内联变换（`clearProps: "transform,opacity,willChange"`）；离场动画开始立即设置 `pointer-events: none` 防止二次误点；组件作用域销毁时必须对活跃离场 tween 执行 `progress(1)`（而非直接 `kill()`），确保 Vue `Teleport` 离场节点不会滞留在 DOM 中。
5. **强制支持 `prefers-reduced-motion: reduce`**：系统开启“减少动态效果”时，自定义响应式/减动效分支使用 `gsap.matchMedia()`，`useMotion()` 立即跳过位移与缩放直接回调 `done()`，`vInteractive` 停止一切悬停/按压位移并清除变换；仅保留颜色变化与加载旋转等状态语义。

---

## 9. 实现入口与复查范围

以下入口用于复查全部 32 个仓内独立应用（30 个服务管理模块 + 2 个框架应用）的视觉规范落地情况。

| 范围 | 实现 | 复查重点 |
| --- | --- | --- |
| 主题 | [theme.css](../web/desktop/packages/ui/src/theme.css)、[theme.ts](../web/desktop/packages/ui/src/theme.ts)、[EnumTag](../web/desktop/packages/ui/src/EnumTag.vue) | 明暗切换、前景对比度、硬编码色值 |
| 窗口与控件 | [shared.css](../web/desktop/shared.css)、[WindowControls](../web/desktop/packages/ui/src/WindowControls.vue)、[Shell 样式](../web/desktop/apps/shell/src/styles.css) | 标题、按钮悬停、焦点和任务栏层级 |
| 动效 | [useMotion](../web/desktop/packages/ui/src/useMotion.ts)、[MotionTransition](../web/desktop/packages/ui/src/MotionTransition.vue)、[interaction](../web/desktop/packages/ui/src/interaction.ts) | 减少动效、组件卸载清理与合成属性 |
| 独立应用 | [应用清单与锁定版本](desktop-module-permissions.md#应用清单) | 逐包检查主题订阅、四象限最小尺寸与多标签页窗口隔离 |

---

## 10. 每次修改 UI 必检清单

每次修改或新增界面时，提交前必须逐项确认：

- [ ] **字体、窗口字号上限与无双标题**：使用 `var(--font-sans)`，ID/哈希/代码使用 `var(--font-mono)`，数字列与时钟启用 `tabular-nums`；桌面窗口内 `h1` 为 `16–18px`、`h2` 为 `18px`（上限 `20px`，禁止 `24–32px` 展板标题）；严禁重复 `WindowFrame` 标题栏的顶部应用名 `<h1>`（改为 `40–44px` 紧凑上下文工具栏）。
- [ ] **双模配色、主按钮与悬停对比度**：零硬编码背景/文字/边框色，浅色（Mica `#F3F3F3`）与暗色（Neutral Dark `#202020` / `#272727`）均满足正文 ≥ 4.5:1 对比度；浅色 `--control-hover` 为 `#ECECEC` / `--control-active` 为 `#E0E0E0`（暗色 `rgb(255 255 255 / 10%)` / `6%`），确保窗口控制按钮悬停清晰可见；`accentForeground()` 阈值为 `0.36`，浅色饱和/蓝色主按钮（含 `#0067C0`、`#1677ff`、`#0078d4` 及全部 6 个浅色预设）均输出 `#FFFFFF` 白字，暗色 Fluent Light2 预设输出 `#000000` 黑字。
- [ ] **按钮居中与状态**：单一操作区仅 1 个 Primary CTA；使用 flex 居中、`line-height: 1`、`padding: 0 14px` 与 `svg { display: block; flex: none; }` 偶数图标（`14px`/`16px`）；`.button.primary:disabled` 保留 `color: var(--on-accent); opacity: 0.45;`；Hover/Pressed/Focus-Visible/Disabled 状态齐全；表格行操作严格使用原生文字按钮 `.table-row-actions` / `.table-row-action`。
- [ ] **开关、状态卡片与紧凑弹窗**：`checkbox`/`radio` 不继承 `width: 100%`，方形开关（`18×18px`）与 `已开启`/`已关闭` 同行左对齐不竖排；只读状态卡片短状态词 `white-space: nowrap; flex: none;` 且标题与描述不截断；紧凑固定布局设置弹窗传 `:maximizable="false"`。
- [ ] **复合搜索框与双行树节点**：复合搜索框（`form[role="search"]`、`.file-toolbar-search`、`.search-box`）由外层容器统一承担唯一边框与 `:focus-within` 聚焦环，内部 `<input>` 必须零边框、透明背景、无 `max-width` 截断且 `focus-visible` 不得产生嵌套双环；工具栏通用 `input` 样式须以 `:where(...)` 包裹避免覆写；紧凑双行树节点采用 `gap: 0`、`white-space: normal` 与 `15px / 13px` 紧致行高（行高 `38–40px`），避免上下两行疏离。
- [ ] **模块与图标**：全部使用 `lucide-vue-next` 语义图标并遵循尺寸/描边规范；应用磁贴颜色匹配第 6.2 节领域色板。
- [ ] **圆角与层次**：控件 `4px`、工具栏/菜单 `6px`、窗口/弹窗 `8px`、桌面磁贴 `12px`、开关保持方形；暗色浮层具有 `1px` 微亮边。
- [ ] **动效与无障碍**：复用 `MotionTransition` / `useMotion` / `vInteractive`，仅动画合成层属性（禁止表格 stagger、禁止按钮整体位移、禁止动画布局属性）；常规过渡 `≤ 260ms`，支持 `prefers-reduced-motion: reduce` 并正确清理 `will-change` 与 `Teleport` 离场节点。
- [ ] **实机双模校验**：独立模块已通过 `bindModuleTheme()` 订阅主题变更，在浅色与暗色模式下均无白底闪烁、文字看不清或边框丢失问题。
