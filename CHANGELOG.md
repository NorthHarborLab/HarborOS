# 变更日志

## MistyBerry 独立身份（未发布）

- 全面切换服务与进程、软件标识、SDK、协议、加密域和数据库基线。仅支持[全新安装](docs/adr/0074-mistyberry-identities.md)。
- 补充[旧实例数据迁移与验收清单](docs/deployment.md#旧实例数据迁移与验收)，说明相册重新授权、私密照片转存、备份验证和 Ladder 定时任务登记。
- 品牌图标、字标和网站图标改为深蓝莓与雾蓝双色，新增暗色背景资源。
- 桌面 SDK 3.0.0、AppSdk 1.1.1、Inference 0.3.0 和 AI Runtime 管理库 2.0.0 配套使用。系统包和独立应用均需重签。

按[维护变更日志](https://keepachangelog.com/zh-CN/1.1.0/)的方式记录用户和维护者关心的变更。发版时将已交付内容移到对应版本和日期下，注明影响组件、兼容性及迁移要求。历史提交不在此追溯推定为正式版本。

## 未发布

### 主脑只读派工与验收

- [Mind 0.1.17](apps/mistyberry-mind/README.md#0117-只读派工与验收) 支持断线后手动续接。洁净室中单独发送 `/pulse` 或 `/pressure` 可授权一次只读查询，续接时不会重新签票。
- 可将目标拆成最多四步，从五种工作区引擎中选择，逐步确认派发和复核。验收台联动 Code、Agent 和可选的本机预览。Agent 需确认后才会填入分析草稿，发送和写入仍需用户操作。
- 流式 API、CLI 和派工回执可记录本轮美元费用。推荐参考采纳、耗时和可比较的费用，缺失金额保持未知。交付后 30 分钟内可主动核对 Git 状态并确认变化原因。
- [AppSdk 1.1.1](docs/sdk.md#111-逐轮回执) 新增可选回执字段。主脑私库迁移 0010 保留旧记录。详见[升级与回退](docs/deployment.md#主脑只读派工与验收台)和[验收范围](docs/testing.md#主脑逐轮回执与验收台)。

### MistyBerry AI 第七阶段

- MistyBerry Agent 1.13.0 可按轮排除历史。编程助手限制推理与工具用量，写入须审阅差异。断网测试支持 Python 和 Node，用户可选择是否分享隔离执行结果。
- 会话目标和团队支持依赖、轮次与时间额度、前台续发和冲突检查。合并本地分支前需核对路径与提交。已配套更新内核、桌面、Runtime 和 AI 配置的主机可从 Agent 1.11.0 或 1.12.0 直接升级。详见[验收](docs/testing.md#编程助手与团队验收)与[升级](docs/deployment.md#第七阶段-agent-升级)。

### MistyBerry AI 第六阶段

- MistyBerry Agent 1.12.0 可在项目和新会话选用 OpenCode、DeepSeek Harness、Cursor。Runtime 1.4.0 通过 ACP 处理模型、输入、审批、取消和会话恢复。DeepSeek Harness 的历史可关联，当前版本不回放正文。
- AI 配置和管理库 1.4.0 提供五个平台的 Skill、MCP 授权预览、同步、撤回和认证引导。新增平台需逐个勾选。
- 内核增加三项受控启动程序，桌面 SDK 1.6.1 扩充引擎标识和目录校验。请先核对[升级顺序](docs/deployment.md#第六阶段引擎升级)与[验收边界](docs/ai-roadmap.md#第六阶段的引擎接入)。

### MistyBerry Ladder 1.6.0 与内核停机回收

- 「应用分流」新增[虚拟网卡快捷配置](apps/mistyberry-ladder/web/README.md#虚拟网卡快捷配置)。可查看路由和 WireGuard 对端，预览网段排除、对端分流和 Tailscale 进程绑定。保存草稿后仍需手动发布并确认。沿用现有的 `host.network` 权限。
- 配额后端按内核启动实例分组。内核异常退出时，systemd 只回收本次启动创建的后端作用域。升级时需同步更新内核程序和[服务单元](docs/deployment.md#应用后端停机回收)。

### MistyBerry Browser 0.2.12

- 「浏览器」页合并会话仓与代理。悬浮条保留复制网址图标，取消「更多工具」。Chrome 星标与 Ctrl+D 同步到当前账号收藏，鼠标侧键控制网页前进和后退。
- 在网页点上传后选择 MistyBerry 文件管理器或当前设备，支持多选。系统沙箱新增依赖 `dbus-daemon`，Docker 继续使用 0.2.2 镜像，升级后需重新确认一次启动规格。
- [内网授权](docs/adr/0067-browser-desktop-portal.md)仅从悬浮条发起，覆盖当前会话内的所有网页，撤销或关闭会话后失效。升级前先关闭会话并备份私库和归档，迁移会清除旧授权。主脑的 MCP 接口保持不变。

### MistyBerry Browser 0.2.11

- 手动打开默认使用[个人浏览](apps/mistyberry-browser/README.md#浏览模式)。主脑只能新建、复用和操作协作会话，MCP 的参数和返回值不变。旧登录资料保留在个人模式，协作模式首次使用需要单独登录。
- Docker + Selkies 的个人会话不再启动 Chrome 远程调试。窗口控制由只读挂载的程序处理。升级前关闭会话并备份私库和归档，升级后[确认一次容器授权](docs/deployment.md#浏览器双引擎与主脑升级)。继续使用 0.2.2 镜像。

### 桌面 SDK 1.5.0 与 MistyBerry Browser 0.2.10

- [浏览器浮动条](apps/mistyberry-browser/README.md#悬浮菜单栏)在声音前加入内网授权。容器中拖动 Chrome 顶栏可移动桌面窗口，支持显式纯文本复制、剪切和粘贴，Ctrl+D 可收藏活动标签。授权文件可从原生文件选择器打开。
- [桌面 SDK](docs/sdk.md#应用接管标题栏) 提供可选的跨窗口拖动支持。先更新并刷新 Shell 再升级 Browser。沿用 0.2.2 镜像，容器启动规格变化，需在前台重新授权一次。主脑接口不变。

### MistyBerry Browser 0.2.9

- [管理窗口](apps/mistyberry-browser/README.md#管理窗口)的六个入口移到左侧。可手动收起侧栏，窄窗自动切换为图标。新建或继续浏览时整个管理窗口仍折叠为浮动条。镜像、授权和主脑接口不变。

### MistyBerry Browser 0.2.8

- 从[管理窗口](apps/mistyberry-browser/README.md#管理窗口)新建或继续会话。浏览时管理窗口自动折叠为浮动条，点「管理」可随时展开。顶部标签直达各项功能，探索舱集中显示来源参数和读取限制。
- 从 0.2.7 升级可复用已有桌面工具栏、镜像和有效授权。主脑接口不变。

### 桌面 SDK 1.3.0 与 MistyBerry Browser 0.2.6

- 普通窗口可通过 [SDK](docs/sdk.md#应用接管标题栏) 自绘标题栏和申请临时小尺寸。任务栏提供恢复入口，既有应用默认布局不变。
- Browser 从启动悬浮窗打开或继续浏览。最小化、最大化、还原与关闭由应用提供。关闭窗口保留会话，确认销毁最后一个会话后回到悬浮窗。两种引擎沿用已有镜像、权限与主脑接口。

### MistyBerry Browser 0.2.5

- 用[顶部悬浮菜单栏](apps/mistyberry-browser/README.md#悬浮菜单栏)替代左侧导航。鼠标移到顶边显示，移开自动收起。支持固定，容器会话支持左右拖动。两种引擎均使用完整内容区，沿用现有镜像、权限和主脑接口。

### MistyBerry Browser 0.2.4

- 在[会话仓与代理](apps/mistyberry-browser/README.md#切换浏览器引擎)检查本机镜像。选择 Docker + Selkies 时若缺少镜像，可点击「构建并授权」，自检通过后启用。安装和升级不触发构建，复用已有的 0.2.2 镜像和有效授权。

### MistyBerry Browser 0.2.3

- 桌面新建会话时若 Docker + Selkies 授权失效，可选择「一键授权并重试」。缺少镜像、Docker 访问被拒绝和 Chrome 连接失败分别提示处理方式。继续使用 0.2.2 镜像，主脑与 MCP 授权边界不变。

### MistyBerry Browser 0.2.2

- 容器桌面可在工具栏手动开启 [会话声音](apps/mistyberry-browser/README.md#会话声音与升级)，支持受控 HTTP 和 JPEG 回退。仅传输容器内的声音。
- 为多标签和媒体页面提高容器任务数、内存与共享内存上限，减少线程创建受限引发的 Chrome 崩溃。先预置 0.2.2 镜像，升级 Browser 后重新授权一次。主脑和 MCP 无需调整。

### MistyBerry Browser 0.2.1

- 受控 HTTP 下支持 Selkies H.264 单向 WebRTC，按连接质量调整发送目标。JPEG 回退支持并行解码和同一行更新合并。新增[实时性能面板](apps/mistyberry-browser/README.md#实时性能)。
- 沿用 0.2.0 镜像和授权规格。无需升级 Mind 或内核，无新增权限和私库迁移。

### MistyBerry Browser 0.2.0 和 MistyBerry Mind 0.1.12

- [浏览器](apps/mistyberry-browser/README.md#selkies) 保留默认系统沙箱，新增 Docker + Selkies。按账号确认固定镜像和隔离配置，桌面与主脑共用引擎偏好。安装时核对新增的 `host.docker` 能力，切换到容器模式前预置镜像。
- [主脑文字指令](apps/mistyberry-mind/README.md#0112-浏览器指令) 支持打开网页、滚动和人工接管。升级时核对新增的 `service.mistyberry-browser.browser-mcp` 能力。浏览器 MCP 契约不变。
- [升级与回退](docs/deployment.md#浏览器双引擎与主脑升级)涵盖镜像预置、软件中心授权和首次切换。Browser 0.2.0 保留 0.1.12 的 Agent 页面验证服务。

### MistyBerry Agent 1.11.0 和 MistyBerry Browser 0.1.12

- 在工作区[验证开发页面](apps/mistyberry-agent/README.md#验证开发页面)。手工编排步骤，或让编程助手建议步骤。用户核对并确认后，临时浏览器执行检查，展示操作前后的截图、分步结果和错误计数。
- 按账号与工作区保留最近 24 条摘要。手动添加的截图沿用输入区附件流程。API 直连保持纯文本。
- Browser 新增 `workspaces.read` 和 `preview.ticket`，Agent 新增 `service.mistyberry-browser.dev-verify`。先更新带该服务的 Browser，再更新 Agent。已有第四阶段基础环境无需升级内核或迁移数据库。
- 2027-01-01 已在本机核对四个应用的激活状态和新增权限，详见[部署记录](docs/ai-roadmap.md#第五阶段的本机部署记录)。使用其他浏览器版本线时按[升级说明](docs/deployment.md#agent-开发页面验证升级)确认验证服务。

### MistyBerry Agent 1.10.0

- 主区和侧聊支持[输入区自动上传](apps/mistyberry-agent/README.md#发送附件)。选取文件、拖放、粘贴截图后可继续输入。缩略图、传输进度、重试和移除均在草稿内完成。
- 可完整读取的文档自动准备，需要选择的页码、行号、工作表或压缩包条目在卡片内处理。输入范围时暂停发送，避免误发先前的全文。
- 直连保持文本输入。已部署上一批内核和 Runtime 1.3.0 的环境只需升级 Agent，无新增权限及数据库迁移。

### MistyBerry AI Runtime 1.3.0、AI 配置 1.3.0 和 MistyBerry Agent 1.9.0

- [七阶段进度](docs/ai-roadmap.md)记录前三阶段 P0 的代码和验证范围。SDK 0.6.0 提供原生会话能力、图片输入、结束原因和用量。模型和 CLI 使用统一轮次事件。
- agy 工作区接入双向 ACP，支持当前目录的历史、续接、整段分叉、单次授权和取消。AI 配置逐资源核对授权与落地状态，冲突时整批停止。
- Agent 主区和侧聊接收显式图片、附件选区、代码和对话摘录。队列派发前重新核对版本。API 直连保持单条原文。
- 本次改变内核的 CLI 启动方式和模型转发契约。先升级内核，再依次更新 Runtime、AI 配置和 Agent。升级期间暂停 AI 调用，回退时恢复同一组应用、内核和数据快照。见 [ADR 0059](docs/adr/0059-ai-input-and-turns.md)。

### MistyBerry Agent 1.8.0

- [七阶段计划与实际进度](docs/ai-roadmap.md)统一开发顺序，区分已验证的能力和待补缺口。
- [主会话、侧聊和项目默认值](apps/mistyberry-agent/README.md#选择会话引擎)区分 Codex、Antigravity、API 直连与 MistyBerry 编程助手。直连只发本轮文本。助手提供可查看的编程指令和有限历史，逐轮授权工作区工具。
- Agent 接入 Runtime 1.2.0 的能力目录和 AI 配置 1.2.0 的管理入口。模型执行使用独立的前台请求供内核核验归属和预算，重复领取不会重复执行。没有新增安装授权。旧的自定义模型会话未声明策略，需新建会话。

### AI 配置与 MistyBerry AI Runtime 1.2.0

- [AI 配置](apps/system/ai-settings/web/README.md) 新增引擎管理、Skill 中心、MCP 中心、跨平台同步和认证管理。可为 Codex 和 agy 共用一份技能，也可单独覆盖某个平台的正文。登录、退出和 OAuth 仍由用户在终端完成。
- [MistyBerry AI Runtime](apps/system/ai-runtime/README.md) 将引擎定义和同步规则提取为版本化管理库，供本机命令和 AI 配置共用。原有模型调用、CLI 清单和会话接口保持兼容。
- 首次升级先按[部署与回退步骤](docs/deployment.md#ai-配置-120-升级与回退)核对内核目录，再安装带后端的 AI 配置并批准新增的 `audit.write`。保存清单不会写入平台。首次应用前核对所有撤回项，补齐要保留的 CLI 托管资源。

## 2027-01-01 五个应用进入本地软件源

- 已放入 AI Runtime 1.4.0、AI 配置 1.4.0、MistyBerry Agent 1.13.0、MistyBerry Browser 0.2.14 与 MistyBerry Mind 0.1.13。5 个应用沿用原发布者和系统能力清单。请先完成[系统切换并核对升级顺序](docs/deployment.md#内核桌面和五个应用的分批升级)，再从软件中心手动升级。[验收记录](docs/testing.md#五个应用的本地源验收)列出版本、归档摘要和回退演练。

### MistyBerry Browser 0.2.14 和 Mind 0.1.13

- [Connect 扩展](apps/mistyberry-browser/README.md#连接扩展)可在本机 Chrome 按页分享。主脑能选择多个独立设备和协作窗口，支持前台预览、滚动和接管。Docker 镜像 0.2.4 内置 Connect，用户可另行授权应用商店扩展。保留个人隔离与原 MCP 接口。参阅[升级和回退](docs/deployment.md#升级到-browser-0214-与-mind-0113)。

### MistyBerry Browser 0.2.13

- 手动打开默认使用按账号封存的个人仓，可显式选择匿名会话。主脑仍只操作独立协作会话，MCP 接口不变。
- Docker + Selkies 镜像升级为 0.2.3，补充字体和语言环境。设置页支持调整地区、时区和资源，增加无网镜像自检。性能面板新增当前会话出站与资源快照。
- 升级前请先关闭会话并备份。Docker 用户需[构建新镜像并重新授权](docs/deployment.md#升级到-browser-0213)。

## 2026-12-31 内核与 Host Agent 本机更新

- 软件中心按需合并本地源扫描，限制并行解压数量，逐块校验文件。已有索引且启用本地源时，服务启动后后台重新验签。安装时仍独立校验归档。
- 内核停机时结束桌面事件流。硬件监控合并并发传感器读数，允许取消等待，避免慢设备拖延服务退出。
- Antigravity 明确拒绝当前地区时停止重复请求，五分钟内保留失败提示。手动刷新可以重新采样。临时网络故障仍会重试。
- SDK 导出支持恢复锁定的 AppSdk 0.3.0 并校验发布摘要。详见[构建说明](docs/engineering.md#31-构建锁定与更新)与[本机部署记录](docs/testing.md#本机服务切换与浏览器入库)。

## 2026-12-31 探索舱修正与本地入库

- [MistyBerry Browser 0.1.11](apps/mistyberry-browser/README.md#0111-探索舱分享修正)移除探索舱接口对 MVC 元数据的依赖，补充桌面和移动分享的请求体边界测试。截图分享缩短数据库写事务，增加重新打开后核对内容的测试。签名包已加入本地源，可从软件中心自行升级。入库时仍运行 0.1.10，原归档保留。

## 2026-12-31 主脑与配套应用本机升级

已完成[本机配套升级复核](docs/testing.md#2026-12-31-主脑配套升级复核)。本地源提供主脑 0.1.11、Agent 1.6.5 和 Browser 0.1.10。下列中间版本记录迁移顺序，正式发布另行标记。

- [MistyBerry Mind 0.1.11](apps/mistyberry-mind/README.md) 增加成长与资料、七日趋势、个人档案、归档恢复、反馈与闲时演练，以及可撤回的普通提醒暂停。新增私库迁移 0009、Bubblewrap 和 Python 3 依赖。内核按账号及 Linux 身份隔离 CLI 额度缓存。

- [MistyBerry Mind 0.1.10](apps/mistyberry-mind/README.md) 新增独立审议、受限微应用候选、历史重演、可退出的选择预测和闲时恢复。升级前备份私库及账号校验文件。迁移 0007–0008 后需保管本地预测密钥。
- [MistyBerry Browser 0.1.10](apps/mistyberry-browser/README.md) 新增探索舱、指定来源与频次、人工交还和主动分享。增加应用私库迁移 0002。登录后的小屏分享入口需要同步更新桌面 Shell。
- [MistyBerry Ark](sdk/MistyBerry.Ark/README.md) 以独立命令行工具封存指定资料、年度结语和传承清单，支持离线检索、只读重建和密钥轮换。

- [MistyBerry Mind 0.1.9](apps/mistyberry-mind/README.md) 增加项目记忆、待确认建议、冲突纠错、带来源的本地召回和只读流程对照。迁移 0004–0006 后需保留每个账号的快照核对文件。旧库与核对文件不一致时停止使用记忆和流程。
- [MistyBerry Agent 1.6.5](apps/mistyberry-agent/README.md) 在前台打开只读 CLI 流，任务状态查询复核工作区和 Git 状态。沿用原有能力声明。

- [MistyBerry Mind 0.1.8](apps/mistyberry-mind/README.md) 新增「运行记录」、手动续接、分步只读派工和回执复核。新增私库迁移 0003。可选本地提醒判断需要新增的 `tasks.write` 授权。默认关闭。
- 内核加入[本地词项重排](docs/adr/0049-local-rerank.md)和低优先级提醒判断，统一委托任务计费范围和 MCP 批次，禁止转交创建派工的票据。Shell 对明确要求整组回退的布局预检全部应用并在打开窗口后复查权限。

- 内核与桌面 Shell 新增[线上决策渠道](docs/online-decision.md)，支持专用接口和显式启用的严格结构化输出。沿用 SDK 0.4.0 和 AI 库 0006。旧策略不自动外发或付费，配置变化后需重新确认。
- 新增[可选离线中文偏好分类](docs/offline-decision.md)。管理员可分别启用原始和量化权重，在「AI 测试」比较本地规则与 CPU 决策。模型只在固定标签中选择或拒判，不自动写入记忆。
- 需要配套内核、Shell 和离线制品。未导入时保留原有渠道，已有主脑和系统应用无需更新。真实设备的复测方法见[验收说明](docs/testing.md#离线分类验收)。

## 2026-12-30 候选路由与调用记录

- 内核与 Shell 新增[候选路由](docs/sdk.md#候选路由)。管理员可在「AI 配置」1.1.4 配置策略，在「AI 测试」1.1.3 预览或运行合成样例，在「调用与用量」1.1.7 核对调用编号、费用和未确认状态。
- MistyBerry Mind 0.1.7 通过 MistyBerry.AppSdk 0.4.0 尝试调整已有只读卡片的顺序。默认关闭，不会启用聊天模型、下载权重或外发内容。本次内置渠道仅提供本地精确匹配。
- 配套升级先备份 AI 库，更新内核与 Shell，再更新四个应用。迁移 0006 保留原账目，新增策略表、可空计量列及去重索引。需要退回原行为时先停用策略并核对未确认调用。详见[升级及回退步骤](docs/deployment.md#候选路由配套升级)和[验收记录](docs/testing.md#候选路由验收)。

## 2026-12-30 桌面 Shell 与主脑工作条

- 打开 MistyBerry Mind 后，桌面自动隐藏底部工作条。切到其他应用时，只要主脑窗口尚未最小化，工作条就保持隐藏。最小化或关闭全部主脑窗口后，恢复原来的草稿和折叠状态。
- 工作条和伴生侧栏都隐藏时，桌面停止收音，不提交未完成的语音。若麦克风授权在此后才返回，桌面立即释放音轨。
- 本次更新仅涉及桌面 Shell。重载桌面即可生效，无需升级主脑应用。验证方法见[工作条验收](docs/testing.md#桌面主脑工作条验收)。

## 2026-12-30 MistyBerry Mind 0.1.6

- [主脑工作台](apps/mistyberry-mind/README.md)将相册、个人白板等 MCP 工具及调用状态放到左侧。右侧对话支持深浅主题、文字增量和语音波形。波形固定在对话背景，不随历史记录滚动。
- 流式回复持续跟随到最新一行，操作栏出现和窗口缩放后仍保持在底部。回复结束后可以向上翻阅，再次发送时恢复跟随。复测步骤见[设计验收](apps/mistyberry-mind/design-qa.md)。
- 主脑使用模型默认采样温度，避免部分模型拒绝固定的 `temperature` 值。普通和流式请求继续遵守输出 Token 上限。
- 修复桌面伴生提议编号解析和已打开窗口的结果交付。后台提议支持重启恢复、拒绝抑制和撤权清理。自 0.1.2 升级会迁移主脑私库，升级前备份，回退时恢复匹配的应用与私库，详见 [ADR 0045](docs/adr/0045-mind-reliable-delivery.md)。

## 2026-12-30 AI 调用诊断

- 内核对 API 和 CLI 分别记录失败分类及耗时。调用记录可返回 `errorCode`，对话日志仅提取预先定义的上游错误类别。旧记录缺失的上游状态码无法补录。排查方法见[工程手册](docs/engineering.md)。

## 2026-12-30 AI 限额管理

- 最高管理员可从「调用与用量」1.1.6 和「AI 配置」1.1.3 的左侧菜单打开「设置限额」，或在桌面按 `Ctrl+K` 搜索「限额」。旧版 Shell 不提供这个菜单入口。
- 支持全局、应用、账号和任务四种范围。可设置每日美元预算、单次输出 Token 上限和最大并发数。日预算按 UTC 零点重置，设为 0 会阻止匹配的调用。
- 保存与删除需要提权。若策略已被其他管理员修改，重新加载后再操作。删除策略保留历史用量。升级时先更新内核和 Shell，再升级两个系统应用。

## 2026-12-30 桌面 SDK 1.2.3 与系统包预检

- 修复打包器误拒绝磁盘、防火墙、日志、资源监控、软件包、端口与系统服务工具的问题。外部暂存目录须由发行流程指定预期系统包 ID，详见[打包规范](docs/packaging.md)。
- 其余 33 个应用升级至桌面 SDK 1.2.3，现有 23 个系统应用和 11 个独立应用均使用同一份 SDK 归档。升级的应用递增补丁版本，权限及后端依赖保持不变。
- 桌面目录测试按系统包能力基线核对应用 ID，覆盖网卡管理。MistyBerry ApiMan 和 MistyBerry Net 的测试直接比对应用清单与前端版本。

## 2026-12-29 MistyBerry DB 2.1.1

- **[MistyBerry DB 2.1.1](apps/mistyberry-db/README.md) 顶部上下文工具栏视觉重构与连接快速切换器**：
  - **纯净 Win11 Fluent 中性顶栏**：移除 `.db-toolbar[data-env=...]` 的整栏紫红/褐黄环境染色与顶部 `inset 0 2px 0` 亮色横线，统一保持 40px `var(--surface-muted)` 中性底色与 100% 双模 CSS Token 体系。
  - **MistyBerry Code 风格连接快速切换器与克制微标签**：左侧重构为 28px 连接快速切换下拉器（含 `6px` 语义环境圆点、连接名与静音引擎短标 `PG` / `MySQL` / `SQLite` / `Redis`，支持一键秒切已保存连接与临时 SQLite 文件及 `Esc` / 点击外部关闭），紧随 `/ database / schema` 等宽路径面包屑与低饱和细框 `只读` / `生产` / `预发` 微标签，消除高饱和三色糖果胶囊堆砌。
  - **轻量 IDE 工具组**：已有连接或临时文件时取消顶栏右侧常驻 `.primary` 实心高亮按钮（仅初始零连接空状态保留主色引导），统一收敛为 28px 次级 `新建查询`、细分隔线、轻量幽灵 `新建连接` / `打开 SQLite` 以及 `28×28` 纯图标 `刷新` 按钮。
- **向后兼容与本地软件源上架**：权限清单与私有库零变更；签名归档 `mistyberry-db-2.1.1.hpkg`（`publisherKeyId: 3338d56a435b36c3`）上架 `/var/lib/mistyberry-os/package-repo/` 并刷新 `index.json`（保留 `2.1.0` 及既有版本与图标，未自动安装）。

## 2026-12-29 MistyBerry DB 2.1.0

- **[MistyBerry DB 2.1.0](apps/mistyberry-db/README.md) 体验、连接池性能与个人密钥借用升级**：
  - **MistyBerry Code 分区工作台与文件夹树形资源管理器**：精简顶部上下文工具栏，新增左侧 44px 垂直图标活动栏（`资源管理器`、`查询与历史`、`同步与工具箱`、`已打开标签`，点击展开、再点平滑折叠）；资源管理器分组、模式、分类目录与表子特性统一采用 `Folder` / `FolderOpen` 文件夹层级与树引导线，展开树节点或打开表/设计器/执行 SQL 时分别在折叠箭头、工作区标签页图标及主内容区呈现旋转加载遮罩与显式错误重试反馈。
  - **后端连接池与大表秒开优化**：新增 `RelationalConnectionPool` 连接池管理器（PostgreSQL `NpgsqlDataSource` 按连接指纹池化复用、MySQL 连接池化、瞬断自动清池重试及连接变更/进程退出自动释放），消除远程数据库重复 TCP/TLS/SCRAM 握手与点击连接时的冗余全库查询；打开表默认跳过阻塞式全表计数（`includeTotalCount: false` 秒开，支持按需 `精确计数` 与 `AbortController` 取消在途旧请求），新增单语句轻量补全列元数据接口 `POST /v2/catalog/autocomplete-columns`。
  - **词条式筛选、三处直接排序、单元格直编 SQL 提交与 PG 大小写保护**：筛选栏升级为 Navicat 紧凑词条式（Token Pill）交互并附带实时 `WHERE` 预览；三行表头新增直接排序按钮（支持 `Shift` 多列叠加），与右侧 `列与排序` 抽屉及筛选栏双向实时同步；双击单元格（或 `Enter` / `F2`）原地顺滑聚焦直编，点击 `保存修改 (N)` 直接生成方言转义参数化 `INSERT / UPDATE / DELETE` SQL 提交；`sqlIntelliSense` 对含大写字母的 PostgreSQL / SQLite 标识符自动补全双引号，SQL 生成器与结果集列头 100% 保留原始大小写。
  - **个人密钥借用打通与连接密码双模式录入**：修复内核 SDK `SecretVaultService`、`KernelSdkSocketHost.SecretAsync` 与 `SdkPlatformServices.ListSecretsAsync` 在显式在途用户上下文（Zero Ambient Authority）下对已授权 `personal:<key>` 个人密钥的枚举与读取支持；桌面 Shell `SecretPickerModal` / `secretDialogs.ts` 支持 `?scope=all` 筛选与新建个人密钥；MistyBerry DB 连接弹窗新增直接输入密码自动加密托管与 `GET /v2/secrets` / 系统密钥选择器双模式录入。
- **向后兼容、零权限扩大与本地软件源上架**：`manifest.json` 能力集合保持原有 5 项权限与 `sqlite3` 依赖零扩大，私有库 `db-studio.db` 原位兼容既有档案；已签名并通过洁净室复核的 `mistyberry-db-2.1.0.hpkg`（`publisherKeyId: 3338d56a435b36c3`）已上架本机 `/var/lib/mistyberry-os/package-repo/` 并刷新 `index.json`（未自动安装，保留既有已安装版本与授权不变）。

## 2026-12-29 MistyBerry DB 2.0.0

- **[MistyBerry DB 2.0.0](apps/mistyberry-db/README.md) 全栈数据库工作台升级**：
  - **分层对象树与可视化设计器**：新增连接目录分组与环境语义警示色（开发/预发/生产）；提供 PostgreSQL `Database -> Schema -> 分类目录` 与 MySQL `Database -> 分类目录` 分层对象树及表子特性下钻；内置 SQLite / PostgreSQL / MySQL 三引擎可视化表设计器（含 SQLite 事务性智能表重建迁移与 MySQL 物理列顺序调整）、视图/物化视图设计器、函数/存储过程/定时事件设计器（含参数化运行器）及多级用户与权限矩阵设计器。
  - **交互式数据与智能 SQL 工作台**：数据网格支持三行可配置表头与双轨列拖拽排序、单页最高 50,000 行虚拟滚动与大表按需 `COUNT(*)`、22 类参数化 `AND`/`OR` 组合筛选树与表配置文件（Table Profiles）、四合一停靠式单元格编辑器（文本/JSON、十六进制、图像预览、零权限沙箱网页预览与 8 MiB 原始大字段读取）、行内 CRUD 与单行表单视图切换，以及跨请求有状态交互式事务（5 分钟空闲自动回滚）；SQL 工作台新增命名保存查询、200 条执行历史、融合字段类型与列注释的上下文智能补全及可视化 `EXPLAIN` 执行计划。
  - **同步、流式导入导出与运维视图**：支持同引擎跨连接/跨库/跨模式结构同步（Monaco DiffEditor 并排 DDL 差异）与外键拓扑数据同步（主键游标流式分块比对）、7 种格式流式导出（含零反射 OpenXML `.xlsx`）、五步数据导入向导、大型 `.sql` 脚本流式执行、交互式 SVG 逆向 ER 图与活跃会话监控。
- **向后兼容与零权限扩大**：私有库 `$MISTYBERRY_APP_DATA_DIR/db-studio.db` 原位向后兼容 1.x 连接档案（幂等扩展 `table_configs`、`saved_queries`、`query_history` 表，严格按账号隔离）；`manifest.json` 权限清单零扩大（保持原有 `secrets.read`、`secrets.write`、`file-grants.realpath`、`audit.write`、`notifications.send` 五项能力与 `sqlite3` 依赖不变），前端升级至 `@mistyberry/desktop-sdk 1.2.2`，全部写操作保留只读锁、`HTTP 428` 二次确认与先审计后执行防线。
- **本地软件源上架**：已签名并完成洁净室复核的 `mistyberry-db-2.0.0.hpkg`（`publisherKeyId: 3338d56a435b36c3`）已上架本机 `/var/lib/mistyberry-os/package-repo/` 并刷新 `index.json`，保留既有已安装版本与授权不变，用户可在软件中心自行安装或升级。

## 2026-12-29 桌面、SDK 与应用升级

### 桌面与首屏数据

- 软件中心窗口标题跟随已激活的 `mistyberry-store` 版本。本轮升级后，标题与“已安装”列表均显示 **1.1.0**。先前打开的桌面需保存工作并重载网页一次。详见[版本来源](docs/packaging.md#软件中心显示的版本)。
- 下列应用打开后会自动读取数据。资源监控主动请求首个快照，切换视图后丢弃失效响应。各包保持原有权限。详见[首屏验收](docs/testing.md#桌面首屏验收)。

| 应用 | 修复版本 | 打开后自动显示 |
| --- | --- | --- |
| 软件包管理 | 1.2.2 | 已安装列表和可更新列表，输入搜索词后加载仓库结果 |
| MistyBerry FW | 1.2.2 | 当前规则列表 |
| 系统服务 | 1.3.2 | 服务状态及分页数据 |
| 资源监控 | 1.3.1 | 首次采样、进程及用户列表 |
| 对象存储 | 1.2.1 | 逻辑桶和供应商 |
| 系统备份 | 2.4.1 | 备份归档和定时方案 |
| 终端 | 1.4.1 | SSH 主机目录 |

- 修复受控 HTTP 环境下桌面启动时 `randomUUID` 兼容代码递归调用的问题。

### 应用与内核

- 新增 [MistyBerry Browser](apps/mistyberry-browser/README.md)。0.1.1 修复首次打开后遮罩不消失、沙箱目录无法访问和重复启动画面流造成的断流。已安装 0.1.0 的账号可沿用原有授权。首次安装前请核对[运行条件与升级步骤](docs/deployment.md#桌面与独立浏览器升级)。
- 内核和 Host Agent 增加隔离单元及受控浏览器工具。人工接管期间阻止自动化观察和操作。敏感提交需要单独审批。见 [ADR 0038](docs/adr/0038-mistyberry-browser-sandbox-and-mind-governance.md)。
- MistyBerry Ladder 升至 1.5.0。跨窗口保留最近一小时的速率历史依赖[独立采集器](deploy/systemd/mistyberry-ladder.md#独立规则数据和流量)，升级应用时请核对采集器版本。

### 开发与迁移

- 22 个系统包与 9 款独立应用统一使用 `@mistyberry/desktop-sdk 1.2.0`。前端增加标准布局、加载状态和宿主反馈组件。后端采用 `MistyBerry.AppSdk 0.3.0`，支持显式传递任务身份、可替换的测试客户端和 Native AOT 宿主。版本与锁文件要求见 [SDK 契约](docs/sdk.md)。
- 打包工具增加纯前端及 SQLite 模板、[清单 Schema](docs/schemas/manifest.schema.json)和项目检查。历史签名包保持不变，修改应用后使用新版本发布。

## 2026-12-29 MistyBerry Ladder 1.4.5

- [宿主机流量采集器](deploy/systemd/mistyberry-ladder.md#独立规则数据和流量)每秒采集上传、下载速率，保留最近 60 分钟。关闭窗口后仍持续采集，重新打开或长时间断线恢复后按所选区间显示历史。采样中断处留白。
- 先更新独立采集器，再更新应用。原有累计值和清单权限保持不变。旧采集器只支持窗口内实时曲线。无需重启代理内核。

## 2026-12-29 MistyBerry Ladder 1.4.4

- 概览网络速率默认显示最近 5 分钟，可切换 1 分钟、5 分钟或自定义 1–60 分钟。时间区间保存到应用偏好，历史样本在当前窗口内积累。折线滑出绘图区后再移除，峰值离场后纵轴逐步缩小。长区间按时间保留上下行极值。
- 顶部和网络设置中的 TUN 模式统一改为开关，保留草稿保存和发布确认流程。此次仅更新前端，无需重启代理内核。

## 2026-12-29 MistyBerry Ladder 1.4.1

- 概览改为速率、出口连接、应用带宽和节点健康四图。应用分流集中展示配置和实时流量，点击行展开详情，流向图支持缩放。分流测试通过可搜索的弹窗选择系统应用，折叠导航保留纵向滚动。
- 节点可设置别名，同一订阅内唯一原名的地址轮换保留节点 ID 及分流引用。节点和订阅支持表头全选，节点串行测速。代理组和日志显示节点归属。策略工具栏合并默认出口，次要操作归入更多菜单。操作反馈使用 SDK 提示。
- 地理库版本管理移入设置。管理员可[安装独立每日更新器](deploy/systemd/mistyberry-ladder.md#每日地理库更新)，验证新版后重启 Mihomo，保留未发布的其他策略修改。DNS 管理新增本地查询缓存和内核命中观察，清空内核缓存需要提权。
- 安装包沿用原有应用权限。应用降级或卸载前请停用独立地理库定时器，并保留原配置和数据库备份。

## 2026-12-28 主脑前置基础设施与桌面治理中心

- 本轮完成主脑前九项基础设施能力的开发与隔离验收（详见 [ADR 0032](docs/adr/0032-background-yielding-and-tree-limits.md)、[ADR 0033](docs/adr/0033-desktop-governance-and-companion-bridge.md) 与 [ADR 0034](docs/adr/0034-cleanroom-mcp-bridge-subdelegation-and-local-embeddings.md)）。
- **系统组件**：激活 `mistyberry-kernel`（Core 0021、Ops 0013–0014）、`mistyberry-host-agent`、独立洁净室桥接器 `mistyberry-mcp-bridge` 与新版桌面 Shell（统一治理与恢复中心、伴生提议卡片与脱敏活跃度心跳）。
- **本地软件源**：上架 `mistyberry-photos 0.8.1` 与 `mistyberry-agent 1.4.0`，保留既有已安装版本与授权，由管理员在软件中心按需升级与逐项审批。
- **SDK 制品**：`MistyBerry.AppSdk 0.2.0-dev.5`、`MistyBerry.Inference 0.1.0-dev.3`，`@mistyberry/desktop-sdk` 保持 `1.1.0-dev.3` 字节不变。

### Wave 2 收口（主脑开发前全量前置闭环）

- **System Pulse AI 预算与配额只读汇总**：`MistyBerry.AppSdk` 升级为 `0.2.0-dev.6`（`@mistyberry/desktop-sdk` 保持 `1.1.0-dev.3` 字节不变），新增 `GET /sdk/v1/ai/budget-summary` 与只读 MCP 工具 `ai.quota`（`AllowBackgroundRead: true`，静态工具目录增至 34 项），非阻塞返回当日预算使用量、未核对调用计数及本机 CLI 配额缓存快照。
- **治理中心三项闭环与 Forge 页签**：新增 `GET /api/governance/audit/dissent`、`GovernanceService.EvaluateUlyssesBreakGlass`（强制管理员、有效 Sudo、>=40 字且 >=10 不同字符的理由及 `BREAK-GLASS:<id>` 确认码）及 `Core/0022_forge_builds.sql`（`/api/governance/forge/{verify,builds,builds/{id}/sign-and-install,builds/{id}/rollback}`）。`GovernanceCenterModal.vue` 补齐 AI 待核对直结、异议记录浏览/提交、180s 冷静期应急旁路仪式与微应用工厂沙箱外签名安装/回滚页签。
- **MistyBerry Agent 1.5.0 受控派工工作树与返工对比**：升级 `apps/mistyberry-agent/server/Dispatch.cs`，支持后台真实执行 `read-only-analysis`（`plan` 模式）与 `isolated-worktree`（`git worktree add -b mistyberry-dispatch/{taskId}`，绝不修改主工作分支）、Diff 遥测采集与 `GET /dispatch/tasks/{id}/rework` 对比接口；`SdkMcpAgentDispatch.cs` 同步扩充白名单投影字段。
- **端侧 CPU 中文 ONNX 向量运行时**：新增零 Python `scripts/inference/text-embedding-worker.mjs` 与 `scripts/inference/prepare-bge-small-zh.sh`，支持将 MIT 许可的 `BAAI/bge-small-zh-v1.5`（512 维，固定提交与 SHA-256 校验）外置装配至 `/var/lib/mistyberry-os/models/bge-small-zh-v1.5/` 并经 `LocalTextEmbeddingEngine` 通过真实中文语义相似度校验（权重不入库）。
- **伴生浮层富卡片与拖拽引用**：`MicaOverlayHost.vue` 支持安全解析 `actionPayloadJson` 渲染相对路径照片预览网格与代码 Diff/沙箱校验回执富卡片，并新增拖拽引用目标区与可移除芯片。
- **Playwright E2E 与沙箱导出**：迁移 `web/tests/notifications.spec.ts` 至当前 `/api/desktop/inbox*` 契约并新增 `web/tests/governance-and-companion.spec.ts`；`scripts/verify/forge-sandbox-verify.sh` 新增 `--stage-out` 导出未签名产物供沙箱外签名。
- **本地软件源**：上架 `mistyberry-agent 1.5.0` 并刷新 `/var/lib/mistyberry-os/package-repo/index.json`，保留既有已安装应用版本与授权不变。

### 修复与本机服务激活

- **修复非 root `systemd-run --user --scope` 总线缺失导致的常驻守护启动失败**：`AppProcessSupervisor` 在 `HostEnvironmentSanitizer.Sanitize` 之后为用户态 `systemd-run --user --scope` 传入 `XDG_RUNTIME_DIR` 与 `DBUS_SESSION_BUS_ADDRESS`，并在进入子进程前通过 `/usr/bin/env -u XDG_RUNTIME_DIR -u DBUS_SESSION_BUS_ADDRESS --` 立即剥离，避免向应用泄露桌面总线变量；若无活跃用户 systemd 实例则自动降级为 `nice -n 10` 重试一次，恢复 `mistyberry-photos 0.8.1` 常驻运行。
- **内置本地源自动同步与受控维护升级 CLI**：`GET /api/system/apps/overview` 自动同步变化的 `local-default` 目录索引缓存；`mistyberry-kernel` 新增 `--upgrade-installed-package <hpkg>` 停机维护入口（仅允许同权限或权限收敛的已安装应用升级，存在新增能力时以退出码 `3` 拒绝并要求在软件中心人工审批），用于完成本机 `mistyberry-agent 1.4.0 → 1.5.0` 升级。
- **修复无状态 AI CLI 单轮文本生成被预占表空值误拦截（403）的问题**：将内核 `POST /sdk/v1/ai/cli/complete`（`CompleteAiCliTextAsync` 与 `AiCliService.CompleteTextAsync`）与 [ADR 0004](docs/adr/0004-unified-ai-cli-runtime.md) 分级预算门控对齐——受托后台调用仍强制要求 `ai_cli_reservations` 正数上限，而在途前台用户调用（如 `mistyberry-code` 与 `mistyberry-agent` 的本机订阅 CLI 提交消息草稿生成）在未配置 `ai_cli_reservations` 价格上限时允许按并发/日限策略放行并自动将真实输入/输出令牌（含 Codex `tokenUsage.total` 嵌套统计）与耗时落库至 `ai_invocations`。

### 新增

- **资源调度与进程树硬限制**：`TidalExecutionGate` 增加分段抢占计时与活跃监控间隔自适应（移除跨 `await` 线程优先级改动），七组 `TidalBenchmarks` 全部达标（前台退化比 `0.967–1.081 ≤ 1.10`）。`AppProcessSupervisor` 支持 `MaxTasks` / `LowPriorityCpuWeight` 与 `MemorySwapMax=0`（无 cgroup 退化为 `/usr/bin/nice -n 10`）；`MistyBerry.Inference 0.1.0-dev.3` 新增 `ProcessTreeResourceMonitor`、高水位空闲驱逐与 `ExecuteTransientCommandAsync`；`mistyberry-photos 0.8.1` 声明 `maxMemoryMb=1536` / `cpuQuotaPercent=200` / `maxTasks=96` / `lowPriorityCpuWeight=25`。
- **统一桌面治理与恢复中心**：内核新增 `GET /api/governance/overview` 与 `POST /api/governance/consents/{id}/manual-takeover`；Shell 新增 `GovernanceCenterModal.vue`（双语 Fluent Token、Sudo 提权联动、待批操作、未知/补偿失败/人工接管核对、未核销 AI 账单、后台只读委托与时间锁审计校验）。
- **1C 只读主脑前置桥**：新增伴生胶囊状态持久化、防重打扰提议卡片（`rejected`/`grounded` 同键去重）、脱敏活跃度心跳上报/读取、账号级持久后台只读委托（`AllowBackgroundRead` 放行与撤权即时吊销），以及带滞回边界的 `SystemHealthEventMonitor`（`os.resources.pressure`、`os.health.storage`、`os.health.governance`）。
- **洁净室 MCP 桥接与子委托派工**：新增零引用 Native AOT `sdk/MistyBerry.McpBridge` 与 `AiCliCleanroomMcpSession`（单轮 Unix 套接字、方法白名单与 250 ms 撤票断路器）；支持受控 `AGENTS.md` 注入；实现单层非递归 MCP 子委托与父票据/批次级联吊销；静态工具目录增至 33 项并接入 `mistyberry-agent 1.4.0` `/dispatch/tasks*` 幂等派工服务。
- **通用端侧 CPU 文本 Embedding 与 Forge 离线源构建**：新增 `LocalTextEmbeddingEngine`（SHA-256 校验、冷启动 L2 归一化探针、`protocol == "local-cpu"` 零费用记账）；`scripts/verify/forge-sandbox-verify.sh` 支持 `--build-source` 在 `bwrap --unshare-net` 下执行 `--locked-mode` 离线构建与测试。

## 2026-12-28 本地软件源

- 内核、宿主代理、Shell、文件管理 1.11.0 和软件中心 1.0.1 已激活。[相册 0.8.0](docs/mistyberry-photos.md#080-本地源发布)已上架，从 0.7.6 直接升级的隔离验证通过。[本机复核](docs/mistyberry-photos.md#2026-12-28-本机运行记录)时相册仍为 0.7.6。Agent 1.3.0 同步上架，已安装的 1.1.0 与原授权保持不变。

### 配套升级

- [升级顺序及恢复条件](docs/deployment.md#相册与受控调用的配套升级)涵盖内核、Shell、文件管理 1.11.0、相册 0.8.0 和可选的 Agent 1.3.0。相册 0.7.7、文件管理 1.10.1 和 Agent 1.2.0 为中间验证版本，无需逐个安装。管理员须单独审批 Agent 新增的四项能力。

### 新增

- [相册 0.8.0](docs/mistyberry-photos.md#080-功能与验证范围)引入按账号隔离的本机推理池、压力诊断、人物复核、场景多标签与原件恢复。从 0.7.6 直接升级时，私库依次执行 0018 至 0021 迁移，升级前保留配套备份。未确认新模型许可和精度前不替换默认权重。
- 文件管理 1.11.0 与 Agent 1.3.0 新增[受限文件与任务查询](docs/adr/0027-file-task-tools.md)。[工具票据](docs/adr/0026-mcp-tools.md)加强授权范围，敏感工具要求新签单次票。更新内核和调用方后由用户重新发起，写权限单独批准。Ops 0011、0012。
- 新增[操作审批与回执](docs/adr/0028-operation-receipts.md)、[文件库批量撤销](docs/adr/0029-library-compensation.md)和[软件包恢复](docs/adr/0031-package-recovery.md)。Core 0019、0020 及 Ai 0005 分别记录操作、包恢复和费用派发。隔离验证期间未启用生产入口。

- [软件中心](docs/software-repositories.md)新增索引签名、有效期、条件刷新、断点续传、批量更新审批和离线镜像。内核迁移 Core 0018，安装时核验现有发布者、版本与批准记录，降级需明确确认。
- [相册 0.7.7 与文件管理 1.10.1](docs/mistyberry-photos.md#077-候选验证)改进万项图库调度、分页核权、媒体解码和双代图文索引。升级前备份相册私库，迁移至 0018。照片和模型始终在本机处理。
- [Agent 1.2.0](docs/sdk.md#agent-只读请求和回执)增加只读任务回执。系统任务按账号隔离，Ops 0010 将账号加入任务主键。工具票据使用、撤销和桌面通知操作复核调用范围。1.2.0 为中间候选，本次上架版本为 1.3.0，已安装的 Agent 不自动升级。

- 软件中心支持[本地与远程 JSON 包源](docs/software-repositories.md)。仓库卡片显示图标、描述和可展开的安装包地址，区分发布者受信和归档已验签。新增[静态仓库生成工具](scripts/packaging/build-index.py)。更新内核和 Shell 后使用，旧源需要提供准确的包大小、摘要、权限与依赖，远程资源必须与索引同源。

### 修订

- 修正常驻应用停用时被后台调度重新唤醒的问题。内核先提交停用和撤权，再等待进程退出。即使客户端在提交后断开，也会继续清理旧实例。
- 修复宿主代理重启时错误设置旧套接字归属的问题。[启动前检查](docs/deployment.md#服务身份预检)只清理遗留套接字，保留认证令牌，拒绝覆盖普通文件和符号链接。

## 未发布

### 新增

- [相册 0.7.6](docs/mistyberry-photos.md#076-后台索引优化)复用本机推理进程，将分析结果和完成标记一次提交。配套内核修正短间隔 CPU 采样误判，记录后台暂停原因。[本机已从 0.7.5 升级并复测](docs/mistyberry-photos.md#076-本机部署与索引实测)。无需新增权限或迁移数据库。

- 桌面软件中心合并同一包源、发布者和应用的历史版本，仓库卡片和已安装列表按同一规则判断更新。相册在桌面、软件仓库和应用详情使用新的叠照图标。

- [相册 0.7.5](docs/mistyberry-photos.md#浏览与后台设置)移除照片时间轴的竖向滑块。悬停时短刻度向左伸展成半圆，移开后收回。后台按账号轮换隐私检查、缩略图和后续分析，避免大量缩略图让其他阶段长时间等候。处理进度页补全分析步骤，显示未完成媒体数和上次读取进度的时间。[本机已从 0.7.4 升级](docs/mistyberry-photos.md#075-本机部署)，无新增权限或数据库迁移。

- [相册 0.7.4](docs/mistyberry-photos.md#浏览与后台设置)在照片网格中用右侧时间轴替代原生滚动条。短横刻度、年份和可拖动滑块用于定位，悬停显示日期。修正跨页追加后日期标题偏移的问题。沿用 0.7.3 的权限和数据库。[本机已从 0.7.2 直接升级](docs/mistyberry-photos.md#074-本机部署)，同时启用并发设置。

- [相册 0.7.3](docs/mistyberry-photos.md#并发设置)支持分别设置媒体分析和目录扫描并发数，范围 1 至 4，默认各 2。新增相册私库迁移 17，保留原有授权、缓存和进度。从 0.7.2 升级只需更新相册。

- [相册 0.7.2](docs/mistyberry-photos.md#浏览与后台设置)增加右侧时间轴和跨页日期定位。隐私中心将复核列表与预览分开。后台独立暂停和恢复，分阶段展示进度，缓存设置单独保存。系统文件夹选择器按目录和权限分区，随桌面 Shell 更新。无新增权限或数据库迁移。

- [相册 0.7.1](docs/mistyberry-photos.md#中文搜图与物体分类)可按需下载并校验 Chinese CLIP，支持暂停、继续下载和离线导入。需单独启用照片分析。沿用 0.7.0 的权限、依赖和数据库，无需更新内核。

- [相册 0.7.0 候选](docs/mistyberry-photos.md#中文搜图与物体分类)支持离线导入中文图文模型、画面和文字联合检索、自动分类建议、个人像素与大小筛选、[Android 单向备份](apps/mistyberry-photos/mobile/README.md)和单张 JPEG 写回。原件写回须独立确认并保留同目录明文备份。内核迁移 17、相册迁移 14–16 与文件管理 1.10.0 配套升级，先备份内核、相册私库和原件。中文模型及外网入口默认关闭。

- [相册 0.6.0 候选](docs/mistyberry-photos.md#隐私保护中心)加入离线裸露提醒、视频抽帧、敏感文字与自定义关键词复核。用户可隔离、纠错、口令加密保存、通过恢复码重置和导入导出加密副本。同步升级内核共享复核接口与相册私库迁移 13。升级前保存私库快照，原件清理由文件管理另行确认。

- [相册 0.5.0 候选](docs/mistyberry-photos.md)新增逐脸复核与模型切换、相机和拍摄时间更正、文字识别、示例搜图、连拍折叠、离线地点、动态照片、分片导入和换盘后整理恢复。视频支持续期和尾索引封面。增加 Tesseract 及中英文语言包依赖。
- 文件管理 1.9.0 支持大目录续页与原件复核。内核、Shell 和相册配套更新，新增限期共享、评论、条件相册、去位置预览与可选外链收件。外链默认关闭。升级前备份内核及相册私库，数据库版本分别推进到 16、12。
- MistyBerry Agent 1.2.0 可由用户手动执行[受控相册查询](docs/sdk.md#受控相册查询)。需明确批准三项新增能力。调用方只拿到短期引用，结果在相册打开。

- MistyBerry Agent 1.1.0 锁定 `MistyBerry.AppSdk 0.2.0-dev.4`，解决旧缓存与当前导出件摘要不一致导致的独立构建失败。
- 内核 AI 模块新增统一流式 CLI 会话端点 `POST /sdk/v1/ai/cli/turns/stream`（`MistyBerry.AppSdk 0.2.0-dev.3`，见 [ADR 0004](docs/adr/0004-unified-ai-cli-runtime.md)），收口 `agy` / `codex` 多轮流式执行、工作区权限校验、洁净室模式、分级预算门控、取消强杀与统一账本落库。
- 相册 `0.4.1` 将照片、相册、共享移至左上，后台设置、刷新、相册目录移至左下。右侧独立滚动，共享页可切换收发。沿用 `0.4.0` 授权和数据库。见[相册使用与研发计划](docs/mistyberry-photos.md)。
- 相册 `0.4.0` 新增分级预览、日月年虚拟时间线、视频分段播放、后台增量分类、人物纠错、收藏、标签、条件相册和动态只读共享。升级需配套 Shell、内核及文件管理 `1.8.0`，并准备 FFmpeg 和 Node.js 18 或以上。后台读取和大视频需单独授权。见 [ADR 0007](docs/adr/0007-photo-library.md)。
- 相册 `0.3.0` 新增照片与视频时间线、手动相册、可选本机人物命名与场景和地点分组、指定账号只读共享及撤回。同步更新 Shell、内核、文件管理 `1.7.0`，核准 `service.local-files.share` 并在目录选择器勾选原件预览。旧小图许可保持原范围。见 [ADR 0006](docs/adr/0006-photo-media.md)。
- 文件管理 `1.6.0` 用应用注册的“库”替换预设的桌面、文档、下载和图片入口。相册 `0.2.0` 支持多目录来源。MistyBerry Code `1.2.0` 与 MistyBerry Agent `1.1.0` 共同提供“开发”，Agent 另提供工作树库“Work”。需同步升级内核和文件管理的 `service.files.libraries` 授权，详见 [ADR 0005](docs/adr/0005-file-libraries.md)。
- 独立相册 `mistyberry-photos` 可申请为期 30 天的后台元数据索引。支持按文件名和路径离线检索、单独授权小图预览、撤销目录及清理私库。新增 `MistyBerry.Vector 0.1.0-dev.2` 本地浮点计算制品。
- 新增无窗口应用模板、后台包验签和候选入口检查。管理员可以设置 SDK 模型预算并核对未知费用，审批后可在隔离目录创建一次文本导出，内容未变时可按原审批单撤回。

- 增加 C# 审阅示例、依赖方向、数据迁移、前端开发、SDK 版本、软件包交付、安全评审、验收矩阵及部署恢复指南。
- 增加贡献与安全报告渠道、行为准则、审阅模板和架构决策记录。

### 修订

- 后台索引需要同版内核、Shell 和至少 `local-files 1.4.0`。升级后须重新确认后台授权。MistyBerry.AppSdk 与 MistyBerry.Sqlite 升级到 `0.2.0-dev.2`。真实 SDK 聊天、CLI 文本和嵌入请求须有已核验的账号与预算，模拟嵌入不再生成占位向量。

- 保留七项核心架构铁律与全量 C# 注释要求，明确独立应用的状态管理和路由适用范围。
- 更正签名算法、SDK 包名、公开来源配置键与系统包验收范围，按实际对比度核验主题色。
- 内核按请求链路或显式委托核验调用方。HostAgent 强制校验共享令牌和对端 UID，状态变更与预览 WebSocket 要求有效 Origin。
- 升级 MistyBerry.AppSdk、MistyBerry.Sqlite 至 `0.2.0-dev.1`，桌面 SDK 至 `1.1.0-dev.3`。旧客户端须按 [SDK 迁移说明](docs/sdk.md) 同步升级。应用构建和签名分离，锁定依赖并检查同版本制品内容。
- Ladder 改用事务写入私库，本地文件统一排除隐私标记目录，系统备份仅支持本地 SQLite 和文件，外部数据库目标会明确报错。
- 改进桌面主题对比度、受限剪贴板回退和双语操作提示，扩展 C# 中文注释、应用边界、浏览器和离线包验证。
