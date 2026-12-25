# Harbor Code（`@harbor/code-studio`）

`code-studio` 是 `Harbor.DevAgent` 服务下的独立桌面应用（`menuId: "dev.editor"`，版本 `1.17.8`，共享编辑器 `1.17.8`），基于 **Monaco Editor 本地离线 Worker 内核** 提供多文件标签页代码编辑、工作区资源管理器、多核全文搜索与批量替换、单文件 Git HEAD 并排差异对比以及跨应用意图（Intent）协同工作区。

[共享编辑器使用说明](../../../../../web/dev-editor/README.md)涵盖 Open VSX 与本地 VSIX 安装、文件图标主题、格式化和 Markdown 分屏预览。

## 工作区布局

中间为 Monaco 编辑器。默认左栏放资源管理器、全局搜索与替换，右栏放源代码管理和打开的编辑器，底部放工作区终端、Git 日志和问题。旧布局保留已有停靠位置。点击图标独立开关面板，拖动图标可换边或排序，聚焦图标后按 Alt + ↑ / ↓ 也可排序（底部用 Alt + ← / →）。也可拖动侧栏面板标题换边，标题栏的 × 用于收起面板。分隔线支持拖动和方向键。窗口标题栏右上角的「工作区设置」控制各视图的启用、位置及资源管理器选项。独立窗口与 Harbor Agent 的内嵌编辑器分别使用桌面 SDK 存储视图开关、顺序、尺寸、停靠位置、当前 Git 标签和窄窗口优先侧栏。

点击「打开目录」选择已登记的工作区或宿主机目录，单击子目录进入，向上箭头返回父目录，也可以粘贴绝对路径。点击「打开当前目录」后由宿主校验路径。Ctrl+P 支持按文件名、路径及行列跳转。保存与全部保存位于编辑器标签栏右端，快捷键分别为 Ctrl+S 和 Ctrl+Shift+S。

[源代码管理](../../../../../web/dev-editor/src/components/GitReviewPane.vue)和分支、远程、SSH、暂存栈及提交组件与 Agent 共用。已登记工作区直接读取 Git 状态，包含已删除路径。单击选中，双击在主区看差异，铅笔图标进入编辑。修改项目凭据仍在 Agent 的项目设置中完成。临时目录通过文件树分批扫描可见变更，不能执行项目级 Git 写操作。

点击底部「工作区终端」使用与 Agent 相同的[终端组件](../../../../../web/dev-editor/src/components/WorkspaceTerminal.vue)。需要 `host.terminal/read` 和 `host.terminal/connect`。收起后保留连接，关闭、禁用或切换目录时断开。未登记目录可从面板启动独立宿主终端。重开应用不会自动连接终端。

### AI 提交消息

窗口标题栏的「工作区设置」可选择 Codex、Antigravity 或自定义 AI，修改默认提交消息提示词。暂存文件后点提交框下方的星光图标，也可以先勾选「提交全部」。在弹窗中核对模型和实际发送内容，再生成可编辑草稿。本机 `agy` / `codex` 模型目录按本地自然日缓存以减少初始化耗时，弹窗内显示探测时间并支持点击「刷新」手动强制重探（自定义 AI 始终实时查询）。确认生成会创建单轮 plan 会话，可能产生费用。需要 `dev.session/read`、`dev.session/execute`，自定义 AI 还需 `dev.session/custom`。生成不会自动暂存、提交或推送。只提交暂存区时不发送工作树差异。提交全部时额外包含未暂存差异，未跟踪文件只列路径。大范围改动会截断，请自行检查草稿和敏感内容。

### 分支与日志

在当前分支、HEAD、分支树、提交记录、文件或文件夹上右键，或聚焦后按 Shift+F10 打开操作菜单。用方向键选择、Enter 执行、Esc 退出。当前分支支持抓取、拉取和推送，确认框会显示实际目标。检出已有分支使用系统 SDK 的 `client.message.confirm`，新建分支和同步选项使用 `FormModal`，分支输入使用 `TextInput`。拉取默认跟踪上游，推送指向远程同名分支。其他本地分支可直接检出，远程分支、标签和提交可作为新分支起点。目录暂存仅覆盖筛选后列出的文件。 在已登记的工作区，具有 Git 写权限时可从菜单暂存和取消暂存。拉取和切换分支前请保存编辑，成功后会关闭已保存的标签。

底部「Git 日志」可移到两侧，也可在设置中关闭。左侧选择 HEAD、本地分支、远程分支或已加载提交上的标签，中间按作者、日期、哈希或文本筛选，右侧查看提交说明和文件树。单击文件选中，双击或按 Enter 在主工作区打开差异预览。面板和图标始终停靠在同一侧。源代码管理停靠在左侧时，预览显示在它右边。停靠在右侧时，预览显示在它左边。日志先读取 HEAD 最近 300 条，其他分支按需读取，向下箭头可继续加载父提交。切换日志不会检出分支。加号从所选引用创建并检出新分支，回车形图标检出未被占用的本地分支。

分支操作需具备项目管理或会话执行权限。请先保存编辑器修改。切换成功后关闭当前工作区已保存的标签，并刷新文件树。未登记的目录只提供文件树变更和 HEAD 对比。

## 核心职责与架构边界

- **100% 离线本地 Worker 打包**：通过 Vite 原生 `?worker` 静态打包 `editor.worker`、`json.worker`、`css.worker`、`html.worker` 与 `ts.worker`，配合 `rollupOptions.output.manualChunks` 分包策略，零外部 CDN 依赖，可在 `:8081` 跨源沙箱内完整运行，单文件体积严格 `< 8 MiB`、应用压缩包严格 `< 20 MiB`。
- **宿主主题与视觉规范**：遵循 [UI 视觉设计规范](../../../../../docs/ui-design-system.md)，采用 42px 紧凑顶部上下文工具栏与 26px 底部状态栏（不重复渲染窗口标题 `<h1>`），`.vue` 与 `.css` 零硬编码色值，通过 `bindModuleTheme()` 订阅宿主明暗双模与强调色并实时同步构造 Monaco 主题。
- **权限与安全边界**：
  - 必选权限：`dev.project/read`（工作区分支与提交日志）、`dev.editor/read`（工作区列表、目录探测、文件树、文件读取、Git HEAD 差异对比、全局搜索）
  - 可选权限：`dev.project/manage` 或 `dev.session/execute`（创建或切换分支）、`dev.editor/write`（原子保存文件、新建/重命名/删除文件与目录、全局或单文件替换；缺失权限或遇到只读文件时自动切换只读保护模式并展示徽标）
- **乐观并发 `409` 冲突保护**：保存携带 `expectedEtag`，捕获 `409` / `editor_file_conflict` 时在编辑区顶部弹出冲突提示条，支持“开启与磁盘最新内容对比”、“重新加载磁盘版本”与“强制覆盖保存（`expectedEtag: null`）”。
- **跨应用 Intent 协同**：
  - 接收 `open-workspace`（`{ rootPath, filePath?, line?, column? }`）：启动期（`context.params`）与运行期（`client.onWindowOpened`）自动切换至目标工作区，归一化工作区内相对或绝对路径并精确定位行/列。
  - 发起联动：一键唤起 `host-terminal`（`open-local-cwd`）、`dev-workbench`（`open-project-path`）与 `host-ports`（`focus-port`）。

[编辑器断点](../dev-workbench/README.md#编辑器断点)仅在工作台 IDE 有对应终端权限时启用。Code 的工作区终端只启动交互式 Shell，调试和运行配置仍在 Agent。

## 离线类型检查

共享组件 1.17.4 为就地编辑选区、磁盘冲突和 Git HEAD 对比中的脚本创建[独立内存地址](../../../../../web/dev-editor/src/helpers/diffUri.ts)。TypeScript 与 JavaScript 按脚本类型保留扩展名，TSX 和 JSX 沿用相应后缀。重新加载磁盘时先解绑差异视图，再更新原编辑缓冲，避免重复启动和取消同词高亮。两个入口保留原有语法检查、冲突确认及只读限制。

独立编辑器 1.17.4 和工作台 1.84.3 固定使用共享组件 1.17.4。打开普通 TS、JS 或 Vue 文本文件后，点击状态栏「类型检查关」即可在当前窗口开启，再点一次关闭。默认保留已有语法检查。出现错误或警告时点击问题数跳到当前文件下一处，也可用 F8。可在只读文件上检查，写入仍走原有权限与版本校验。关闭窗口后不保留开关。

- [本地语言配置](../../../../../web/dev-editor/src/helpers/monacoSetup.ts)使用打包的 TypeScript Worker，对已打开的 TS、JS 缓冲启用语义诊断。未开启项目分析时不读取项目 tsconfig、磁盘依赖或别名，屏蔽缺失模块或声明的部分提示。结果可能与项目构建不同。
- [Vue 解析](../../../../../web/dev-editor/src/helpers/vueScript.ts)使用随包的 Vue 编译器分析单文件组件结构。[脚本服务](../../../../../web/dev-editor/src/helpers/scriptService.ts)为当前 Vue 文件顶层内联 js、ts、jsx、tsx 脚本和支持的模板表达式建立独立内存模型。可用点号或 Ctrl+Space 请求补全，诊断映射回原文件。切换标签、停用检查或卸载后释放脚本模型。外链脚本不读取，普通脚本和 setup 的类型不会跨块合并，模板优先使用 setup。详见 [Vue 模板](#vue-模板)。
- 本地检查不执行项目脚本，不上传代码，不调用 AI 或自动保存。选区另行发送给 AI 时按[就地编辑](../dev-workbench/README.md#就地编辑)流程确认。C# 和 Python 另有独立开关，见下节。

## 项目分析

在独立编辑器或工作台的 IDE 中打开 TS、JS 或 Vue 文件，点击状态栏「项目分析关」。这会同时开启类型检查。数字表示已加载的依赖数，悬停可看配置和加载量。出现「部分」时，未解析的依赖或读取限制可能影响结果。磁盘上的依赖变化后可手动刷新。按 F12 在可解析的符号上跳到定义，用 Ctrl+Space 请求补全。再次点击项目分析可释放依赖，继续基本类型检查。关闭类型检查会同时停止项目分析。

- [配置读取](../../../../../web/dev-editor/src/helpers/projectConfig.ts)从当前文件向工作区根查找 tsconfig.json 或 jsconfig.json，支持 JSONC、工作区内相对路径继承、部分严格检查选项、baseUrl 和 paths。[导入分析](../../../../../web/dev-editor/src/helpers/projectImports.ts)识别静态导入、转出以及字面量动态导入和 require。Vue 从内联脚本查找依赖，供模板和脚本共用。
- [依赖读取](../../../../../web/dev-editor/src/helpers/projectSources.ts)只沿当前文件的引用查找，优先使用同工作区已打开的缓冲，包括未保存的内容。软件包读取已安装的类型声明及解析入口所需的 package.json。不会下载依赖或执行构建。单次最多 48 个目录、合计 20000 个目录项、64 个文本文件（含入口和配置）、192 条依赖关系，单文件最多 256 KiB，文本合计最多 2 MiB。全仓构建及完整模板检查仍应使用项目自身的工具。
- [分析与导航](../../../../../web/dev-editor/src/helpers/useProjectChecking.ts)沿用编辑器读取权限。切换工作区、关闭分析或失去读取权限时，过期结果不能再次打开文件。分析无需 AI。工作台另行引用选区时先预览，再加入草稿并手动发送。回归用例见 [projectSources.test.ts](../../../../../web/dev-editor/tests/projectSources.test.ts)。
- 相比工作台 1.65.0 和独立编辑器 1.9.1，本次只需更新两个应用包，无新增迁移、SDK 接口或权限。回退前先保存正在编辑的内容，再换回上述两个应用包。

## Vue 模板

开启类型检查后，在单文件组件的内联 HTML 模板中用 Ctrl+Space 请求补全，按 F8 查看下一处问题，按 F12 跳到定义。开启[项目分析](#项目分析)还可沿已加载的依赖跳转到其他文件。例如从脚本导入 rows，在 `v-for="item in rows"` 内输入 `{{ item. }}` 可补全成员。写错属性时会在模板原行标记问题，修正后自动更新。关闭检查会释放模型。多个标签超出窗口宽度时，[编辑区](../../../../../web/dev-editor/src/components/MonacoWorkspacePane.vue)会在切换文件、跳转和调整窗口大小后将活动标签移入可视区域，保留代码编辑焦点。返回已打开的普通文件时按新光标重算同词高亮，继续恢复光标位置、选区、滚动和折叠状态。

- [模板分析](../../../../../web/dev-editor/src/helpers/vueTemplate.ts)把插值、绑定、条件、循环变量与事件放入临时 TypeScript 代码，交给本地 Worker。生成代码不执行、不落盘、不加入聊天。[位置映射](../../../../../web/dev-editor/src/helpers/vueProjection.ts)区分模板、原脚本和辅助代码，支持 UTF-16、CRLF 及常用 HTML 实体。
- [setup 绑定](../../../../../web/dev-editor/src/helpers/vueBindings.ts)支持顶层变量与导入、常见 defineProps、defineModel 及从 vue 导入的 ref、shallowRef 和 computed 的直接赋值。没有可用的 Vue 声明时可按初值或类型参数推断部分结果。[Options API](../../../../../web/dev-editor/src/helpers/vueOptions.ts)识别直接导出的对象或 defineComponent 中显式声明的 props、data、setup 返回对象、methods 及 computed。
- 支持范围受源码结构影响。没有可解析的内联脚本、外链模板、非 HTML 预处理、带参数的插槽子树均跳过模板分析。嵌套超过 100 层或处理约 2048 个表达式后停止继续遍历。未完整推断跨组件参数、插槽、混入、自动导入及全局插件。复杂宏、外部类型直接展开和 JS 动态写法可能遗漏或误报。见 [Vue 模板用例](../../../../../web/dev-editor/tests/vueTemplate.test.ts)。

## C# 和 Python

打开 .cs、.csx、.py 或 .pyi 文本文件，在底部点击「语法检查关」启用。这个开关在当前编辑器窗口的 C#、Python 文件之间共用，与 TS、JS、Vue 的类型检查分开。没有写权限也能定位问题。浏览器需要支持 Worker 及 WebAssembly，无须在服务器上启动桌面、Python 或编译项目。以下是单文件行为，跨文件检查可另外开启 [C# 项目分析](#c-项目分析)或 [Python 项目分析](#python-项目分析)。

- [编辑器绑定](../../../../../web/dev-editor/src/helpers/nativeSyntax.ts)在当前文件启用时加载[离线 Worker](../../../../../web/dev-editor/src/helpers/nativeSyntax.worker.ts)。仅使用包内运行时和对应语言的语法文件。点击问题数或按 F8 定位。按 Ctrl+Space 补全，输入简单对象名和点号时可建议本文件声明的成员。Tab 接受高亮候选，F12 跳转至声明。
- [语法树和符号](../../../../../web/dev-editor/src/helpers/nativeSymbols.ts)使用 Tree-sitter，支持常见类、方法、属性、函数、参数、局部变量、显式类型和部分构造表达式。最多显示 80 条语法诊断，分析前 6000 个符号。未读取其他文件、项目依赖或解释器，不进行跨文件推断、重载匹配和编译级别的类型检查。语法树允许错误恢复，部分语法错误可能漏报。
- 只向本地 Worker 传递当前缓冲、语言与版本。连续输入间隔 240 毫秒后解析，补全或跳转可提前触发。切换文件、关闭或撤销读取权限时清理。初始化失败或单次请求超过 15 秒时停止语法检查并提示，可重新开启。检查不发出保存请求。
- 两个应用都采用 ES 模块 Worker。安装时按清单锁定预编译 WebAssembly，pnpm 禁止两个语法包的原生构建脚本。打包时随附主包依赖信息和[语法包授权文本](../../../../../web/dev-editor/src/grammarNotices.mjs)。部署时需要原样提供 JS 和 application/wasm 文件。

[下一处编辑建议](../dev-workbench/README.md#下一处编辑建议)与 Ctrl+I 共用版本校验和撤销机制。仅工作台内嵌入口可调用模型。独立窗口保留普通补全和 Tab 键行为，不申请会话权限。

## C# 项目分析

打开 .cs 文件后，在底部点击「项目分析关」。首次运行从当前应用包加载 .NET 11 和 Roslyn 5.9.0，状态栏显示依赖数，悬停可查看范围。点击问题数或按 F8 定位，悬停看签名，Ctrl+Space 补全，F12 打开工作区内的定义。刷新按钮重读配置和依赖。关闭项目分析后恢复单文件检查。.csx 仅支持单文件模式。当前窗口同时只启用 C# 和 Python 中的一种项目分析，脚本的项目分析另行开启。

- [项目读取](../../../../../web/dev-editor/src/helpers/csharpProject.ts)使用当前账号的编辑器读取权限。从最近只有一个 .csproj 的目录加载源码，跟踪工作区内的字面 ProjectReference，优先使用同一根目录的未保存缓冲。最近一层有多个候选或没有项目时，仅加载入口所在目录的 .cs 文件。跳过嵌套项目、隐藏和被忽略的目录以及常见构建产物。含入口最多 16 个项目，共用[读取限制](../../../../../web/dev-editor/src/helpers/projectFiles.ts)，含配置最多 64 个文本文件、单文件 256 KiB、合计 2 MiB、48 个目录及 20000 条目录记录。
- [语义服务](../../../../../web/dev-editor/roslyn/SemanticProject.cs)仅在浏览器 Worker 中分析内存语法树。支持基础 ImplicitUsings、Nullable、字面 DefineConstants 和简单 Compile Remove。仅包含[常用 .NET 11 参考程序集](../../../../../web/dev-editor/roslyn/Harbor.Editor.Roslyn.csproj)。不求值 MSBuild 属性、导入或条件，不处理 Directory.Build.props、源生成器、NuGet、项目 DLL 或 SDK 特有扩展。引用缺失、配置差异或超过限制可能导致误报和漏报。请以实际项目构建结果为准。
- [编辑器绑定](../../../../../web/dev-editor/src/helpers/csharpChecking.ts)在输入间隔 300 毫秒后更新入口，工具请求可提前触发。最多显示 80 条问题和 512 个候选。切换文件、停用或撤权时释放 Worker 和预览。语言请求失败或超过 25 秒停止项目分析。分析本身不向模型发送文本，不执行项目、不写文件。
- 维护共享组件时在 web/dev-editor 运行 `corepack pnpm build`。[打包脚本](../../../../../web/dev-editor/scripts/build-csharp.mjs)从仓库根锁定还原并 Release 发布，随包附带框架文件和 notices.txt，执行[离线语义测试](../../../../../web/dev-editor/scripts/test-csharp.mjs)。应用消费固定版本的 tgz，不需要 .NET SDK。部署需原样提供 assets/csharp 的 JS 和 WebAssembly。项目读取测试见 [csharpProject.test.ts](../../../../../web/dev-editor/tests/csharpProject.test.ts)。

## Python 项目分析

在独立编辑器或工作台 IDE 中打开工作区内的 .py 或 .pyi 文件，点击状态栏「项目分析关」。这会开启语法检查，Python 改由浏览器内的 Pyright 诊断。点击问题数或按 F8 查看错误，悬停查看类型，按 Ctrl+Space 补全，F12 跳到当前工作区内已解析的定义。依赖数旁的刷新按钮可重读配置和文件。再次点击项目分析回到单文件模式，关闭语法检查也会停止 Python 项目分析。此开关与 TS 和 Vue 的项目分析分开。

- [Python 导入解析](../../../../../web/dev-editor/src/helpers/pythonImports.ts)使用 Tree-sitter 提取静态 import 和 from，包括包、相对导入和别名。[依赖加载](../../../../../web/dev-editor/src/helpers/pythonSources.ts)从最近的 pyrightconfig.json 读取 basic 或 strict 模式及最多 8 个工作区内 extraPaths，查找配置目录、src、工作区根等路径，无配置时也查找脚本同目录。优先读取同工作区打开的缓冲和 .pyi 存根。导入或配置不完整、超过资源限制时可在状态栏查看提示。
- [读取限制](../../../../../web/dev-editor/src/helpers/projectFiles.ts)与脚本分析共用，包含入口和配置最多 64 个文本文件、单文件 256 KiB、合计 2 MiB，最多 48 个目录及 20000 个目录项。单文件收集最多 96 个导入候选，累计处理最多 192 条依赖。不会启动解释器、安装包或运行项目代码。隐藏目录、venv、site-packages、动态导入、项目构建插件、pyproject.toml 和复杂配置继承不在解析范围。未提供声明的第三方库可能报缺失。
- [语言服务](../../../../../web/dev-editor/src/helpers/pyrightClient.ts)使用随包提供的 @typefox/pyright-browser 1.1.299 和 pyright 1.1.299 中配套的标准库类型存根。只在开启后加载，浏览器需支持嵌套 Worker。较新的 Python 语法和类型特性可能不被该版本识别。服务只接收虚拟项目路径与获准的内容，不处理工作区写请求。[诊断与导航](../../../../../web/dev-editor/src/helpers/projectLanguage.ts)最多显示 80 条问题和 512 项补全。不能从定义跳转直接打开标准库或未知 URI。
- [检查生命周期](../../../../../web/dev-editor/src/helpers/pythonChecking.ts)在输入间隔 300 毫秒后更新，补全或跳转可提前触发。切换工作区、切换文件、关闭或撤权时释放语言服务。初始化失败或等待检查超过 25 秒时回退到单文件语法检查。测试见 [Python 项目用例](../../../../../web/dev-editor/tests/pythonProject.test.ts)。打包时由 [Vite 插件](../../../../../web/dev-editor/src/grammarNotices.mjs)生成标准库模块与 assets/python-notices.txt。

## 源码目录结构

- 清单与配置：[desktop-package.jsonc](desktop-package.jsonc)、[package.json](package.json)、[vite.config.ts](vite.config.ts)
- 应用入口：[src/main.ts](src/main.ts)、[src/App.vue](src/App.vue)、[共享组件/CodeStudioApp.vue](../../../../../web/dev-editor/src/CodeStudioApp.vue)
- 状态与业务编排：[共享组件/useCodeStudio.ts](../../../../../web/dev-editor/src/useCodeStudio.ts)
- Monaco Worker 与主题同步：[共享组件/helpers/monacoSetup.ts](../../../../../web/dev-editor/src/helpers/monacoSetup.ts)、[共享组件/helpers/monacoTheme.ts](../../../../../web/dev-editor/src/helpers/monacoTheme.ts)
- 纯函数辅助与状态机：[共享组件/helpers/pathAndIntent.ts](../../../../../web/dev-editor/src/helpers/pathAndIntent.ts)、[共享组件/helpers/tabState.ts](../../../../../web/dev-editor/src/helpers/tabState.ts)、[共享组件/helpers/searchAndShortcuts.ts](../../../../../web/dev-editor/src/helpers/searchAndShortcuts.ts)
- 界面组件：[共享组件/components/TopToolbar.vue](../../../../../web/dev-editor/src/components/TopToolbar.vue)、[共享组件/components/ExplorerSidebar.vue](../../../../../web/dev-editor/src/components/ExplorerSidebar.vue)、[共享组件/components/SearchSidebar.vue](../../../../../web/dev-editor/src/components/SearchSidebar.vue)、[共享组件/components/MonacoWorkspacePane.vue](../../../../../web/dev-editor/src/components/MonacoWorkspacePane.vue)、[共享组件/components/StatusBar.vue](../../../../../web/dev-editor/src/components/StatusBar.vue)
- [就地编辑选区](../../../../../web/dev-editor/src/helpers/inlineEdit.ts)与[只读差异预览](../../../../../web/dev-editor/src/components/SelectionDiff.vue)仅由[工作台内嵌入口](../dev-workbench/README.md#就地编辑)启用，独立入口不请求会话权限。
- 单元测试：[独立应用回归](src/code-studio/__tests__)、[选区测试](../../../../../web/dev-editor/tests)

## 开发与验证命令

[共享组件](../../../../../web/dev-editor/package.json)直接打包 Vue 和 TypeScript 源文件。两个应用都从本地归档编译，只由各自的 Vite 生成 Worker。独立窗口创建自己的 SDK 客户端，内嵌时复用[工作台](../dev-workbench/README.md#编辑器布局)实例，只打开与当前工作区编号和路径均匹配的目录。不同窗口不共享内存或撤销栈，同时保存仍需核对文件版本。

更新共享组件时，在 web/dev-editor 执行 `corepack pnpm install --frozen-lockfile`、`corepack pnpm lint`、`corepack pnpm format:check`、`corepack pnpm test` 和 `corepack pnpm build`（含类型检查与打包）。将 .artifacts 下带新版本号的 tgz 复制到两个应用的 vendor，分别更新依赖和锁文件，核对安装内容后独立构建。旧版制品对应的锁文件仍使用原归档。

本工程锁定 `vendor/harbor-desktop-sdk-1.0.199.tgz` 和 `vendor/harbor-dev-editor-1.17.4.tgz`，支持复制到仓库外任意目录独立冻结安装、测试、构建与打包：

```bash
corepack pnpm install --frozen-lockfile
corepack pnpm format
corepack pnpm format:check
corepack pnpm lint
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```

### 文件状态和提交框

Harbor Code 和 Harbor Agent 共用[变更树](../../../../../web/dev-editor/src/components/GitChangeTree.vue)。「按目录分组」时，子目录和文件都在父目录下方逐级向右缩进，同一层的复选框和图标对齐。点击目录名或箭头可折叠该目录。要区分不同目录下的同名文件，可切换到「平铺文件路径」查看完整相对路径。

资源管理器标题下的调节图标打开本面板设置，可切换「显示忽略项」和「按 Git 状态着色」。文件名和状态字母以蓝色表示修改、绿色表示新增或未跟踪、红色表示删除。已登记工作区会从 Git 状态补入已删除的路径，缺失文件仅供查看。变更目录显示蓝色 M。

在源代码管理中，上下拖动提交说明框上沿可改变高度，聚焦分隔线后按 ↑ / ↓ 微调，双击恢复默认。可用空间变小时会临时限制高度。提交框高度和资源管理器选项随当前用户的应用布局保存。
