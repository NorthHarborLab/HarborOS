# 测试与验收

审阅证据须包含提交或工作区差异、工具链、执行目录、命令、实际扫描范围、测试数、失败与跳过原因。以下为仓库验收要求。自动化尚未覆盖的步骤需独立验证，不能据此宣称 CI 已配置。

## 按变更选择检查

各行叠加。只改文档时执行首行，修改生成模板、打包输入或可执行示例还要确认其消费方式。

| 变更 | 合并前至少验证 |
| --- | --- |
| 文档 | 文件和锚点可达、命令参数和执行目录、示例与实现一致，中英文入口同步。检查 `git diff --check` 和新文件 |
| 手写 C# | 下列三项门禁与适用补查，受影响工程锁定还原、构建和非空测试。原生入口或依赖变更验证 Native AOT |
| 数据库 | 空库、升级、中断、重复启动、备份恢复，按[数据规范](database.md)复核 |
| SDK、清单、消息协议 | [兼容组合](sdk.md)、契约序列化与独立消费方构建，检查锁文件、版本和授权差异 |
| Shell、共享 UI | Web 工作区检查，涉及交互时做浏览器验证。共享能力至少加一个独立应用 |
| 独立应用 | 在对应目录执行其前后端检查，核验 SDK 归档、包结构、声明能力、启动与回退 |
| 权限与宿主机 | 正常与拒绝路径、过期与撤销、最小权限、日志脱敏、隔离不可用时的行为。使用隔离测试环境 |
| 里程碑与发布 | 一键脚本、补充检查、实际应用清单与产物比对、候选包验证、恢复演练和部署冒烟 |

## C# 与原生发布

从根目录逐条执行。保留前三条强制命令。第四条展示扩大检查范围，基线如有命中应单列问题和修复责任，不得通过修改扫描根或过滤输出掩盖失败。

```bash
bash scripts/verify/csharp-xml-comments.sh --roots kernel sdk tests apps
bash scripts/verify/csharp-style.sh --roots kernel sdk tests apps
bash scripts/verify/aot-boundary.sh
bash scripts/verify/aot-boundary.sh --roots kernel sdk tests apps
```

[默认 AOT 检查](../scripts/verify/csharp-guard/Program.cs)只包含 `kernel`、`sdk`，前两项指定的根也不包含 `scripts`。改动工具代码时另用 `--roots scripts` 对相应目录执行三项检查。对照 [C# 规范](csharp.md)人工复核注释语义与实际依赖。扩展检查出现应用特有的规则命中时按根规范逐项审阅。

```bash
dotnet restore MistyBerry.slnx --locked-mode
dotnet build MistyBerry.slnx -c Release --no-restore
dotnet test MistyBerry.slnx -c Release --no-build
dotnet publish kernel/MistyBerry.Kernel/MistyBerry.Kernel.csproj -c Release -r linux-x64 --no-restore
dotnet publish kernel/MistyBerry.HostAgent/MistyBerry.HostAgent.csproj -c Release -r linux-x64 --no-restore
dotnet publish sdk/MistyBerry.Packager/MistyBerry.Packager.csproj -c Release -r linux-x64 --no-restore
```

内核测试会在 `TMPDIR` 下创建临时数据库和用户主目录。磁盘延迟较高时可在当前账号的 `XDG_RUNTIME_DIR` 下创建短路径私有目录，确认可用空间并记录复测环境。请避开 `/dev/shm`，其路径位于[本地文件服务禁止访问的目录](../kernel/MistyBerry.HostBridge/HostLocalFileExecutor.cs)内，会导致文件对话框和文件授权用例返回 403。

根解决方案不包含独立应用测试。先准备匹配锁文件的 SDK 制品，在 Bash 中运行以下补查。无匹配工程、测试数为零、构建警告及测试失败均不得计作通过。检查每个测试程序集的摘要与跳过原因。

```bash
(
  set -euo pipefail
  shopt -s nullglob
  projects=(apps/system/*/tests/*.csproj apps/mistyberry-*/tests/*.csproj)
  (( ${#projects[@]} > 0 )) || exit 1
  for project in "${projects[@]}"; do
    dotnet restore "$project" --locked-mode
    dotnet test "$project" -c Release --no-restore
  done
)
```

## AI 运行时独立升级

根测试用例会按需发布独立的 Native AOT 后端，也可通过 `MISTYBERRY_AI_RUNTIME_STAGE` 指向已验证的单包目录。先完成根构建与原生发布，再按[运行时验证步骤](../apps/system/ai-runtime/README.md)执行。验证旧 SDK 的普通及流式对话、远程向量、语音协议、CLI 工作区隔离、审批、取消、断连和额度核对。检查 24 个系统包播种后只有 23 个桌面入口。

[原生进程测试](../scripts/verify/ai-runtime-native.sh)在封闭网络内通过回环模型检查更新前、更新后和出厂回退后的响应及 PID。[离线安装演练](../scripts/verify/offline-install.sh)也对同一批候选包执行该测试，将结果写入演练目录的 `ai-runtime.log`。另以在途交互覆盖升级拒绝。线上服务和真实账号仍须在相应发布环境单独验收。

[双引擎无网测试](../scripts/verify/ai-runtime-engines.sh)检查原生 Codex 与 agy 对同一份配置的读取。安装验收另用 `MISTYBERRY_AI_RUNTIME_BASELINE_STAGE` 指定先前的受审查候选，在 `manual` 模式检查重启时不自动激活、手动安装、跨版本更新和回退。命令和依赖见[应用说明](../apps/system/ai-runtime/README.md)。

## 前端与系统包

在 `web/` 运行[工程手册](engineering.md)列出的工作区命令。`pnpm test` 仅覆盖 [Vitest 配置](../web/vitest.config.ts)中的路径，浏览器测试使用 `pnpm test:browser` 并按 [Playwright 配置](../web/playwright.config.ts)准备环境。独立应用在各自 `web/` 下执行冻结安装和该包定义的 lint、typecheck、test、build。无测试文件时单列缺口。

AI 限额变更需在仓库根目录运行 `dotnet test tests/MistyBerry.Kernel.Tests -c Release --filter FullyQualifiedName~Budget`，在 `apps/system/ai-invocations/web/` 和 `apps/system/ai-settings/web/` 分别运行 `pnpm run build`，然后在 `web/` 运行 `MISTYBERRY_TEST_WEB_SERVER_COMMAND="corepack pnpm run dev" corepack pnpm run test:browser ai-budgets.spec.ts --workers=1`。浏览器加载两个应用的构建产物，使用模拟会话和预算接口，覆盖展开与收起的侧栏入口、提权、保存、回读、版本冲突、确认删除和普通用户隔离。内核用例验证实际路由、数据库和预算执行。

`modules:check` 仍用于历史目录。完成 SDK 导出后，在根目录运行 `node web/scripts/check-packages.mjs`。它将正式系统包与内核白名单逐一核对，检查独立应用集合、源码边界和全部应用的桌面 SDK 归档字节。对照[发布记录](../web/desktop-sdk.lock.json)检查当前导出、各应用指定版本与 SHA-512。遗漏或多余的前端记录、错版及同名异包都会阻止验收。新增应用同步更新清单和[能力基线](../scripts/verify/system-package-policy.json)，变更必须经过独立评审。

`bash scripts/verify/verify-mistyberry.sh` 串联根门禁、独立工程、候选构建与无网检查。默认串行，资源充足时设置 `MISTYBERRY_VERIFY_JOBS` 为正整数。默认只收集浏览器用例，设置 `MISTYBERRY_VERIFY_BROWSER=1` 后在隔离的 Shell 夹具下实跑字典、动画、按钮对比度及临时密码键盘回退。该组使用本地模拟接口，不能代替真实三源和完整的端到端测试。默认清除临时候选目录，设置 `MISTYBERRY_CANDIDATE_DIR` 为尚不存在的绝对路径可保留本批候选，供签名前核对。

发布时再核对每个已验签归档的 ID、版本、目标平台与同次构建清单，拒绝缺失、重复、多余或旧版本混入。检查完整发布集合，增量发版须记录未替换包沿用的版本。

### 桌面首屏验收

先准备当前账号有权读取的测试记录。打开新桌面，从开始菜单依次启动下列应用，期间不点击刷新。等待接口返回后检查可见数据行，并比对分页总数或状态。若没有可用记录，核对接口成功返回空列表，区分空结果、请求失败和权限不足。无需执行安装、连接远程主机、变更防火墙或创建备份等写操作。

| 场景 | 验收方法 |
| --- | --- |
| 软件中心 | 对照授权目录、窗口标题和“已安装”列表中的 `mistyberry-store` 版本。核对仍由内置组件打开。候选版本、开发预览或未授权条目不能修改标题 |
| 软件包管理、系统服务、MistyBerry FW | 核对包名、服务状态或入站规则实际出现。检查延迟挂载、重新打开及切换分页。软件源搜索在提交关键词后加载 |
| 资源监控 | 模拟订阅建立后无首帧及实时帧先于快照到达两种时序。检查进程和用户表格，防止旧快照覆盖新帧。撤销权限后停止显示受限数据 |
| 对象存储、系统备份 | 依次打开逻辑桶、供应商、备份包、备份方案，确认每个首次挂载的表格都能查询。固定列可能重复渲染同一行，计数以业务记录为准 |
| 终端 | 分别让主机目录早于和晚于表格返回，核对已有主机直接显示，避免因挂载重复请求 |
| 纯 HTTP 桌面 | 在无原生 `crypto.randomUUID` 的上下文中完成启动，检查控制台无递归异常。验证应用能通过 SDK 生成标识 |

在各应用的 `web/` 目录执行 `pnpm test`，覆盖上述表格与首帧时序。Shell 用例需按 [Playwright 配置](../web/playwright.config.ts)准备隔离测试环境，在仓库的 `web/` 目录执行以下命令。

```bash
pnpm test:browser tests/store-index.spec.ts --workers=1
pnpm test:browser tests/desktop.spec.ts --grep 'HTTP desktop starts' --workers=1
```

### 2026-12-31 主脑配套升级复核

Linux x64 主机先切换内核，再切换桌面 Shell。三个应用均从本地软件源经 Chrome 软件中心升级。旧页面保存工作后需重载桌面。部署步骤见[部署手册](deployment.md#切换与冒烟)，界面复测见[主脑验收](../apps/mistyberry-mind/design-qa.md#0111-实机复测)。

| 应用 | 升级路径 | 复核结果 |
| --- | --- | --- |
| MistyBerry Agent | 1.6.4 → 1.6.5 | 原有 15 项授权不变。CLI 桥接就绪，界面显示只读规划。未实际派发付费任务 |
| MistyBerry Browser | 0.1.9 → 0.1.10 | 原有 8 项授权不变。匿名仓能新建与切换空白标签，缩放后画布尺寸改变。关闭后无活动会话。未验证外网内容 |
| MistyBerry Mind | 0.1.7 → 0.1.11 | 仅增加应用任务写入能力 `tasks.write`。宿主机已具备 Bubblewrap 和 Python 3。九个页面、五个成长子页可切换。未启用后台委托 |

- 三个目录和三个签名归档均通过禁网检查。升级后核对仓库摘要、安装文件与活动套接字对应进程，软件中心无待升级项。33 个应用的启用状态与发布者保持不变，AI 预算、路由策略未变。两套离线模型自检通过。
- 首次停机超过 15 秒，脚本恢复旧服务。复核恢复点后仅在重试期间将等待上限延长到 90 秒，切换完成后恢复 15 秒。按版本、父进程和实际服务套接字核对后，正常退出 4 个本次残留实例和 8 个历史主脑及浏览器实例。停机超时的根因仍待排查。
- 升级前对 21 个 SQLite 库验证备份恢复，升级后再次检查全部库的完整性。未在生产数据上演练应用降级。回退时需同时恢复匹配版本的程序、私库、授权和校验文件，详见[主脑迁移说明](../apps/mistyberry-mind/README.md#0111-成长与资料)。
- 配套部署前通过 25 项内核相关测试和 1017 项桌面工作区单测。本次实机检查未覆盖真实模型流式回复、麦克风、跨日任务、外部供应商计费或异机恢复。Ark 仍是独立工具。

#### 提交前复测环境

在独立源码目录使用 .NET 11.0.100、Node 22.22.1 和 pnpm 10.26.0。运行 `bash scripts/verify/verify-mistyberry.sh`。扩展扫描覆盖 kernel、sdk、tests、apps、scripts 下的 665 个 C# 文件，注释、样式、AOT 和 SQLite 边界检查通过。锁定还原与 Release 构建通过。

内核首轮通过 268/269，本地嵌入用例触发进程树内存上限，单独复测通过。使用 `/dev/shm` 时两项文件授权返回拒绝。嵌套 Bubblewrap 环境另有一项隔离用例失败。磁盘目录重跑遇到认证超时和取消，停止了该轮。并行排查时观察到多个测试线程等待 hwmon 读取，尚未确认因果关系。

最终在同一份构建产物上按以下方式整批复测，269 项通过，0 跳过。命令从仓库根目录执行，需要当前用户拥有的可执行运行时目录，不改变内核内存限制、测试断言或授权规则。

```bash
TMPDIR="/run/user/$(id -u)" DOTNET_PROCESSOR_COUNT=3 DOTNET_GCConserveMemory=7 \
  dotnet test MistyBerry.slnx -c Release --no-build
```

后续阶段分开运行，未取得一键脚本单次全绿。内核、Host Agent、打包器和 Ark 的 Linux x64 Native AOT 发布及 SDK 导出通过。以已安装的同版 Agent 二进制运行隔离冒烟，验证 Git 工作区、派工、流式回执和重启。测试使用临时仓库和模拟 SDK。

桌面类型检查、Lint、1017 项单测、39 项工程测试、4 项 SDK 测试、20 项打包测试、模块边界和 Shell 构建通过。系统包白名单与 23 个实际目录一致。浏览器矩阵列出 319 项，该命令只做发现。上文的 Chrome 记录只覆盖列出的实机操作。

#### 推送后复核与打包修正

- 同机 Chrome 159 使用独立测试配置，运行 `ai-budgets.spec.ts`、`governance-and-companion.spec.ts`、`mobile-share.spec.ts` 和 `window-settings.spec.ts` 共 18 项通过。移动测试指定了实际 Browser 暂存目录。授权和会话使用夹具。主脑四组浏览器脚本及 16 项原生联调与 CLI 测试通过。
- 0.1.10 的签名归档和源码检查要分开记录。归档不含 C# 源文件，不能覆盖打包器对源码里的 MVC 引用检查。`mistyberry-packager check apps/mistyberry-browser` 复现失败。0.1.11 候选在两个入口改用 HTTP 请求大小元数据。[边界用例](../apps/mistyberry-browser/tests/BrowserEndpointTests.Scout.cs)分别发送 786432 和 786433 字节的合法 JSON，检查前者写入、后者被拒绝，收件箱最终只有一条。
- 修正后，Browser 通过源码检查、100 项后端测试、29 项前端测试、探索舱 Chrome 测试及相对 0.1.10 的沙箱基线校验。34 个应用分批通过单应用验收，其中 Browser 使用 0.1.11 候选，其余应用沿用本轮通过的结果。整套脚本未在一次运行中全部通过。
- 首轮在缺少 AppSdk 0.3.0 的干净目录里还原失败。导出脚本现支持按[工程手册](engineering.md)校验缓存或从固定历史源码重建。Browser 的 Go 构建及依赖清单均明确指定 `-buildvcs=false`。此前截图入箱、探索舱授权及代码编辑器用例曾在并行构建时超时，均在保留原断言和时限的复测中通过。

#### 本机性能与停机回归

- 从仓库根目录执行锁定还原和 Release 构建后，按本节的受限并发配置运行 `dotnet test MistyBerry.slnx -c Release --no-build`。首轮 273 项中动态订阅测试超时，同一时段可见多个线程等待硬件驱动。合并并发温度读数并增加可取消等待后，274 项同批通过。测试包含命名管道模拟慢设备、两条 SSE 路径的停机信号及真实子进程与套接字回收。
- [CLI 联调](../tests/MistyBerry.Kernel.Tests/AiCliStreamTurnTests.cs)使用本机看到的地区拒绝提示作为模拟 CLI 输出。地区拒绝只执行一次，五分钟内复用结果，不沿用旧余额。手动刷新立即重新采样，瞬时超时仍重试一次。没有验证外部服务恢复。
- [本地源测试](../tests/MistyBerry.Kernel.Tests/StoreRepositoryTests.cs)覆盖并发、文件变动、同一标识下更换公钥、归档内容损坏、强制刷新和取消。已启用的内置本地源若存在索引文件，正式监听模式启动时会在后台重新校验归档一次。索引文件只用于判断是否预热，安装始终重新验签。
- 在 `web/` 运行 `pnpm test:browser tests/store-index.spec.ts tests/ai-budgets.spec.ts --workers=1 --timeout=45000`，本机 Chrome 159 使用测试会话和模拟接口，21 项通过。Browser 独立验收通过 100 项后端及 29 项前端测试，探索舱使用隔离的 Native AOT 后端，重新加载应用后检查截图和三条分享仍可见。白板独立还原使用重建的历史包，32 项测试通过。

#### 本机服务切换与浏览器入库

2026-12-31，Linux x64，.NET 11.0.100。更新内核与 Host Agent 的 Native AOT 程序，保留原有 Shell、服务单元、数据库结构和应用安装版本。部署前已将 21 个 SQLite 库的备份逐一恢复到隔离环境并检查完整性。旧内核停机等待上限临时延长到 90 秒，切换后恢复 15 秒。两项服务的运行程序摘要与发布产物一致，就绪检查、本机及局域网三源地址、未登录访问拒绝、套接字归属和令牌权限检查通过。33 个应用的版本、发布者、启用状态、能力授权及 AI 预算和路由策略均与部署前一致。

[MistyBerry Browser 0.1.11](../apps/mistyberry-browser/README.md#0111-探索舱分享修正) 已通过工程检查、暂存目录及签名归档沙箱检查和独立公钥验签。对比 0.1.10 的签名归档，清单仅版本变化，4 项宿主依赖满足要求。使用 Chrome 159 打开已部署桌面，软件中心显示 1 项待升级，当前版本为 0.1.10，可选版本为 0.1.11。此次仅入库，未执行用户环境中的升级或升级后验收。

### 2026-12-29 桌面与应用验收记录

- 交付前在 Linux x64 使用 .NET 11.0.100、Node 24.22.1、pnpm 10.26.0 构建。七个应用共通过 158 项前端测试，其中 25 项覆盖首屏与挂载时序。桌面工作区通过 993 项单测。上方两组 Chromium 用例分别通过 11 项和 1 项。
- 受控 HTTP 环境下，Chrome 实测软件中心标题和列表同为 1.1.0，七个应用均在打开后显示业务记录。另核对备份方案与供应商标签。验证范围限于读取和导航。
- [MistyBerry Browser](../apps/mistyberry-browser/README.md) 0.1.1 已验证匿名会话、画面流、标签切换和退出。测试环境曾将部分域名解析到受限保留网段，相关站点访问失败。个人仓长时间运行和文件传输未做完整实机验收。
- 旧 `tests/packages.spec.ts` 仍查找“模块管理”入口，首项超时，第二项中断，其余七项未运行。上述定向结果不代表完整浏览器矩阵通过。

本次提交前重新执行里程碑检查，C# 门禁、内核 209 项测试、桌面 993 项单测、类型检查、ESLint、SDK 导出及原生编译通过。浏览器组首轮 25 项通过，一项在关闭上下文时缺失 trace 文件；该用例单独重跑通过。软件中心版本与 HTTP 启动两项回归另跑通过。整轮脚本在 trace 错误处停止，后续 31 个应用候选构建未执行。首屏修复的候选包与签名验证沿用上述交付记录。

### 2026-12-28 主脑前置能力验收记录

- **C# 门禁与边界**：`csharp-xml-comments.sh`（469 文件 / 6468 声明）、`csharp-style.sh`（469 文件 / 6468 注释 / 8449 方法体）、`aot-boundary.sh`（201 文件及 469 文件扩展检查 0 违规）全部通过。
- **构建、测试与 Native AOT**：`dotnet build MistyBerry.slnx -c Release --no-restore`（0 警告 0 错误）；`dotnet test MistyBerry.slnx -c Release --no-build`（195/195 通过，含新增 `MindPrerequisitesTests.cs`）；`MistyBerry.Kernel`、`MistyBerry.HostAgent`、`MistyBerry.Packager`、`MistyBerry.McpBridge` 四个 Linux x64 Native AOT 发布均通过。
- **潮汐抢占基准**：`MISTYBERRY_TIDAL_BENCHMARK=1 dotnet test tests/MistyBerry.Kernel.Tests -c Release -p:MISTYBERRY_TIDAL_BENCHMARK=1 --filter FullyQualifiedName~TidalBenchmarks` 七组全部通过（`cpu_high` 1.038、`low_power` 1.028、`thermal_high` 1.081、`memory_high` 0.967、`foreground` 1.001、`sensor_fault` 0.990、`io_high` 0.995，停发 P95 均 ≤ 1.26 ms、退出 P95 均 ≤ 2.36 ms）。
- **前端与系统包**：Shell `typecheck`、`lint`（0 警告）、`test`（169 个测试文件全通过，含 `GovernanceCenterModal.spec.ts`）、`test:engineering`（39/39）、`test:sdk`（4/4，使用 `COREPACK_HOME=/home/hope/.cache/node/corepack/v1`）、`check:ui-messages`（12 文件 0 待处理中文）、`build:shell` 与 `check-packages.mjs`（22/22）全部通过。
- **全栈应用与断网沙盒**：`verify-app.sh apps/mistyberry-photos/manifest.json`（143/143 后端测试）、`verify-app.sh apps/mistyberry-agent/manifest.json`（367/367 前端测试）、`node apps/mistyberry-agent/tests/smoke.mjs`（含 `1.4.0` 与 `/dispatch/tasks` 幂等创建/查询/取消）以及 `forge-sandbox-verify.sh --build-source apps/mistyberry-devkit --sdk-dir .artifacts/sdk`（`networkDenied: true`、`signingKeysIsolated: true`、`offlineBuild.passed: true`）均通过。
- **仍保留的正式验收**：真实多磁盘万项混合原件与低功耗机实测、≥500 张获许可家庭标注集评测、生产环境工具与 `mistyberry-agent 1.4.0` 授权签收、以及物理掉电/写满实机故障矩阵仍待对应环境与数据集就绪后独立验收。

### 2026-12-28 配套升级复核

- 在[常驻包用例](../tests/MistyBerry.Kernel.Tests/M3PackageRuntimeTests.cs)中，停用后观察旧实例注销，立即通过进程管理器尝试唤醒。修复前能拉起新实例，修复后唤醒被拒绝，停用响应和软件中心均为 `stopped`。相册直升联调保留同样的停用检查，同时核对目录授权已清除。
- 运行本地模型分片导入前同时核对临时盘空间和当前用户的磁盘配额。两版包展开和完整模型至少需要约 376 MiB，另给数据、缓存和并发构建留出余量。若分片中途失败，检查临时盘和已写字节后重新运行完整流程，保留模型摘要及双代切换验证。
- 本轮以 Linux x64、.NET 11.0.100、Node 24.22.2 和 pnpm 10.26.0 在独立目录执行里程碑脚本。为测试指定短路径临时目录，避免 Linux UDS 路径过长。内核 190 项、30 个应用候选、22 个默认包断网两次引导及无窗口探针的升级和恢复均通过。包源工具另跑 16 项，模拟断网安装、升级和显式回退通过。
- Chromium 专项覆盖软件中心 10 项、应用数据缓存和账号切换、工作区恢复、浮层与窗口等。按现有「设置 → 应用数据」路径复测缓存重建和清空。旧版 [通知用例](../web/tests/notifications.spec.ts)仍模拟 `/api/notification/desktop/*` 与旧权限端点，5 项未通过。按[当前客户端](../web/apps/shell/src/features/notifications/api.ts)在隔离会话补测账户收件箱与已读、普通应用范围及服务端拒绝，3 项通过。旧用例的翻页、撤权和最小化恢复仍需迁移并独立复核。
- 上述结果只覆盖开发与隔离验证。[本机运行记录](mistyberry-photos.md#2026-12-28-本机运行记录)另列应用实际版本及后台进度。按[配套升级说明](deployment.md#相册与受控调用的配套升级)核对软件中心的已安装版本、授权与私库版本。仅在三项一致且新版后台已运行后，才将新采样计入升级验收。资源退让与模型质量另见[调度实测](adr/0022-resource-scheduling.md)和[相册评测](mistyberry-photos.md#080-功能与验证范围)。

### 中文文案复查

在 `web/` 运行 `pnpm check:ui-messages`。默认比较工作树与 HEAD，提交后用 `pnpm check:ui-messages --base=origin/main` 指定可信基线。新增中文模板文本、静态提示属性或常见通知函数的直接中文参数将导致失败。`pnpm check:ui-messages --all` 列出全部存量命中并返回非零。检查覆盖正式应用、桌面与共享包，不包含历史应用副本。还须人工检查绑定表达式、目录数据、英文及技术名称、字典覆盖和后端消息。增量通过不能代替存量整改。

## 持续集成与审阅证据

下表规定自动化任务的输入和通过条件。未接入托管 CI 的步骤由提交者在受控环境执行并将脱敏结果附在 PR 中。合并后应能根据记录重现同一次验证。

| 阶段 | 输入 | 通过条件 |
| --- | --- | --- |
| PR | 固定提交、工具链版本、锁文件、对应 SDK 摘要 | 受影响的强制检查通过，测试真实执行，依赖和产物变化符合预期 |
| 集成 | 干净检出、完整应用集合和目标平台 | 里程碑脚本与补查通过，记录缺失、失败、跳过项和实际覆盖范围 |
| 发布 | 上一阶段的受审内容、批准的能力差异、可信签名环境 | 验签通过，已核对归档摘要、版本及恢复方案，部署使用同一组制品 |

不受信任的 PR 任务不得持有发布凭据、访问生产资源或更新共享制品。缓存按平台、工具链与锁文件区分。失败后记录原始原因再重试，不得用跳过测试、关闭锁定模式或仅保留最后一次成功日志替代排查。

## 场景验收与发布

- 覆盖管理员与普通用户、访问开关与能力开关分别撤销、Sudo 失效、无用户后台任务、SSE 订阅后降权、保留主题拒绝、MCP 票据过期和预算耗尽。
- 覆盖 HTTPS、受控 HTTP、Kiosk、动态 Host、三源凭据隔离、预览票据重复兑换、双语言、时区、键盘、深浅主题及降级存储。UI 附操作和预期，可用脱敏截图佐证。
- 从干净检出开始时，确认浏览器媒体组件可通过 `PATH` 或仓库的 `.artifacts/toolchains/go/bin` 找到符合 [go.mod](../apps/mistyberry-browser/media/go.mod) 的 Go。白板、浏览器和主脑在临时目录构建前端，后续类型检查从各自的源码目录运行。先分别在 `apps/mistyberry-board/web`、`apps/mistyberry-browser/web` 和 `apps/mistyberry-mind/web` 运行 `pnpm install --frozen-lockfile --prefer-offline --ignore-scripts`。
- 在隔离构建环境执行 `bash scripts/verify/verify-mistyberry.sh`。该脚本会替换构建输出、导出 SDK 并调用应用构建脚本。它没有涵盖上述全部检查，按独立包名和进程退出码核验结果。
- 依据[打包规范](packaging.md)分别核验无网静态报告、签名、生命周期与实际运行，按[部署手册](deployment.md)记录回退点。涉及外部系统或硬件的步骤若无法执行，明确标为未验证并说明上线前置条件。

## 候选路由验收

先按本页准备锁定依赖、桌面工作区、Chromium 和应用 SDK。在仓库根目录构建三个独立应用，再运行隔离内核和浏览器。示例使用空闲本地端口。

```bash
for app in ai-settings ai-playground ai-invocations; do
  (cd "apps/system/$app/web" && pnpm install --frozen-lockfile --ignore-scripts && pnpm run build)
done
dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore --filter 'FullyQualifiedName~CandidateRouting|FullyQualifiedName~AiBudget|FullyQualifiedName~AiSpeechSdkTests'
export MISTYBERRY_DESKTOP_PORT=25785 MISTYBERRY_TEST_BASE_URL=http://127.0.0.1:25785
export MISTYBERRY_TEST_WEB_SERVER_COMMAND="corepack pnpm run dev"
(cd web && pnpm run test:browser ai-budgets.spec.ts --workers=1)
MISTYBERRY_ROUTING_BROWSER=1 dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore --filter FullyQualifiedName~CandidateRoutingBrowser
unset MISTYBERRY_DESKTOP_PORT MISTYBERRY_TEST_BASE_URL MISTYBERRY_TEST_WEB_SERVER_COMMAND
```

- [浏览器用例](../web/tests/ai-budgets.spec.ts)分别验证普通用户、键盘入口、长账号和版本冲突。开启[内核联调](../scripts/verify/AiRoutingBrowser.cs)后，认证和目录使用测试夹具，三款应用加载实际构建产物，路由请求经临时套接字到真实测试内核。保存策略后预览不记账，运行「这次用英文」得到拒判，记录页的调用 ID 与试验场一致。停用后再次运行返回无渠道，仍只有一笔零费记录。
- [内核样例](../tests/MistyBerry.Kernel.Tests/AiRoutingTests.cs)覆盖规则、模拟 CPU、模拟线上与混合渠道。同一请求并发重放、派发前取消、断连、在途撤权、重启恢复分别核对调用次数和账目。分环境采样用 `--filter 'DisplayName~CandidateRoutingSamples&DisplayName~mixed' --logger 'console;verbosity=detailed'`，另替换为 `rules`、`cpu`、`online` 独立启动。峰值内存包含测试宿主，模拟时延不能用来推断实际模型表现。
- [主脑原生跨应用验收](#主脑原生跨应用验收)包含 `NativeMindRoundTripCandidatePolicy`，核对签名主脑经真实 SDK 调用、停用后恢复原顺序及历史费用保留。

### 本地零费用复测

使用管理员测试账号。先核对已有策略，保留其设置。若已有同作用域策略，请使用独立测试账号，避免覆盖正在使用的配置。

1. 在「AI 配置 → 能力路由」选择 `ai-playground`、当前账号、`decision`、用途 `playground`，首选 `decision/local/local.exact/1`。保持单次上限为 0、关闭线上渠道和委托任务，启用后保存。若已有预算明确禁止调用，应先核对限额。
2. 在「AI 测试 → 路由试验」选择「这次用英文」。预览应显示本地规则和费用上限，不新增账目。运行该样例时没有完全匹配的标签，结果为拒判。再选「仅本轮」运行，结果应为 `once`。
3. 在「调用与用量 → 路由记录」筛选 Decision。按调用 ID 确认两次运行各有一笔零费记录。拒判对应 `ai_abstained`，不计作已采纳的选择。
4. 停用刚才新增的测试策略，重跑应返回 `no_route`，历史记录仍可查到。主脑排序使用独立的[本地策略](../apps/mistyberry-mind/README.md#018-运行记录)，不会继承试验场授权。

### 2026-12-30 配套升级复核

- 提交前在隔离副本分段运行里程碑检查。C# 三项门禁、内核、宿主代理及打包器的 Native AOT 发布、桌面工作区 1,016 项测试、工程脚本 39 项、SDK 4 项、打包工具 20 项及 Shell 构建通过。32 个应用首次通过，补齐 Go 和前端依赖后浏览器及白板复测通过，34 个候选包均通过禁网校验。完整浏览器矩阵仅枚举 316 项。
- 内核 `dotnet test MistyBerry.slnx -c Release --no-build` 分批覆盖 255 项，未取得单次全绿。首轮 254 项通过，事件推送超过 150 毫秒，单独复跑通过。与应用并发编译时出现一次路由 `expired`，该轮进程中止。最终默认目录复跑通过 251 项，含 8 项候选路由测试。事件推送延迟、实例令牌失效、测试后端退出及 SQLite 并发写入超时这 4 项使用用户内存临时目录单独复测，全部通过。
- 临时目录会影响复现。内存临时目录下整批通过 250 项，其余 5 项因 Unix 套接字路径过长失败，均在默认目录通过。用短路径软链接复测时，套接字用例通过，但文件授权与应用升级相关的 10 项失败。未调整超时或断言。
- 本轮开发验收通过 7 项 Chromium 交互回归、1 项真实内核浏览器联调和 4 项签名主脑禁网联调。分环境验证采用本地规则与可计数的模拟适配器，未请求真实线上模型或加载 CPU 权重。
- 本机内核和 Shell 切换前，21 个 SQLite 库完成备份恢复校验，AI 库副本验证迁移前后原账目一致。切换后 AI 库为 0006，内核与 HostAgent 均运行正常，三源配置与未登录拒绝路径通过。内核切换没有更改应用版本或授权。
- 四个归档分别通过签名和无网校验。本地源从 154 个包增至 158 个，保留历史版本。软件中心升级后复核四个[目标版本](deployment.md#候选路由配套升级)均已激活，入口页面与已验证候选一致，应用能力授权集合未变。未在生产账号上创建试验策略。

## 离线分类验收

[导入与复测步骤](offline-decision.md#复测)覆盖可重建的 FP32 和 INT8 归档、真实 ONNX Runtime 禁网执行及两个浏览器场景。离线导入完成前，默认内核测试不会载入这些可选制品。检查测试总数和输出中的两个版本、独立样本及前台耗时记录，不能把只跑无权重用例计为真实推理通过。

- [内核集成](../scripts/verify/CpuDecisionIntegration.cs)验证当前账号和真实 SDK 套接字上的实例令牌、缺失在途身份、重复调用、在途撤销 `ai.invoke`、过期、停用、零费结算和空候选。测试端使用独立临时数据库和应用桩，CPU 执行实际权重。损坏测试只写临时副本。前台探针用模拟门控信号触发真实进程退出。
- [Chromium 联调](../web/tests/ai-budgets.spec.ts)在原有三个应用中分别走本地规则和 INT8 分支。查询「这次用英文」应分别得到拒判和 `once`，预览不入账，执行一次只产生一笔零费记录，停用后再次执行没有匹配渠道。主脑的卡片排序不能选用偏好分类模型。
- 校准集、36 条回归样本和 24 条独立复核样本分开。每种权重均要求两组错误采纳为零，正确数分别至少为 24 和 16，组内原版与量化版的结果差异不超过 1 条。冷请求 20 次，每次卸载工作器，热请求 36 次。交错测量 20 次前台读策略接口。另沿用[固定计算探针](../scripts/verify/TidalBenchmarks.cs)，30 组对照的前台 P95 增幅须不超过 10%，停发信号和在途退出 P95 分别不超过 1 秒和 2 秒。工作器组采样 RSS 不超过 160 MiB。常规与单核受限结果分别记录。低功耗设备的实测另列，模拟门控和单核受限测试不能替代实机测量。

## 线上决策验收

按[渠道协议](online-decision.md)核对费用上限和外发边界。先完成[候选路由验收](#候选路由验收)中的依赖和三个应用构建。使用权限为 0700 的短临时目录，Linux 下过长的套接字路径会导致无关测试启动失败。以下测试只使用隔离库、合成凭据和绑定回环随机端口的临时 HTTPS 服务，测试客户端仅信任本轮证书。无需生产密钥或真实账单。

```bash
dotnet restore MistyBerry.slnx --locked-mode
dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore --filter 'FullyQualifiedName~OnlineDecision|FullyQualifiedName~CandidateRouting'
MISTYBERRY_DESKTOP_PORT=25785 MISTYBERRY_TEST_BASE_URL=http://127.0.0.1:25785 \
MISTYBERRY_TEST_WEB_SERVER_COMMAND="corepack pnpm run dev" MISTYBERRY_ROUTING_BROWSER=1 MISTYBERRY_ONLINE_DECISION=1 \
  dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore --filter FullyQualifiedName~CandidateRoutingBrowser
```

- [内核与真实 SDK](../tests/MistyBerry.Kernel.Tests/OnlineDecisionTests.cs)验证未授权不发送、逐项撤销外发与收费、临时编号、凭据保管、两种计费、拒判与无效编号、重复属性、工具动作、重定向、响应上限、超时、重放和应用在途撤权。无效上游回执保留预占，准备失败释放预占，已知费用在撤权后保留。
- [浏览器](../web/tests/ai-budgets.spec.ts)通过[测试桥](../scripts/verify/AiRoutingBrowser.cs)串联 AI 配置、AI 测试和调用与用量。未确认结构化协议时不能保存。预览不派发，运行得到 `once` 和 0.000116 USD 合成费用。按相同调用 ID 核对，停用后无渠道，全程上游收到一次请求。
- 按[离线导入](offline-decision.md#离线导入)准备模型，设置 `MISTYBERRY_DECISION_STAGE` 为该目录的绝对路径。执行 `dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore --filter FullyQualifiedName~OnlineDecisionMixedChannels --logger 'console;verbosity=detailed'`。测试在副本中切换本地规则、真实 INT8 和两个 HTTPS 接口。每种配置 20 次，输出 P50、P95、进程峰值及模拟单价。移除权重后不得自动转付费。模拟响应固定选第一个编号，只验证传输和结算，不能推断供应商分类准确率。

## 桌面主脑工作条验收

在 `web/` 目录执行以下命令。浏览器用例使用模拟账号、应用目录和主脑窗口，不连接真实麦克风或模型。

```bash
pnpm exec vitest run apps/shell/src/features/companion apps/shell/src/components/CompanionCapsule.test.ts
MISTYBERRY_TEST_WEB_SERVER_COMMAND="corepack pnpm run dev" pnpm run test:browser governance-and-companion.spec.ts --workers=1
```

1. 在底部工作条输入草稿，从工作条打开主脑。确认整条工作条隐藏，最小化主脑后草稿仍在。
2. 折叠工作条，从任务栏恢复主脑。关闭主脑后应先看到折叠状态，展开后检查原草稿。再从开始菜单打开主脑，确认同样隐藏。
3. 手动复查切换焦点和多个窗口的情况。只要还有主脑窗口未最小化，工作条就保持隐藏。
4. 语音单测分别模拟收音中断和授权迟到，检查中止识别时不发送临时文本、迟到的音轨被释放。实机另查工作条与伴生侧栏共用麦克风的行为。

## 主脑只读计划与重排验收

- 运行 `dotnet test tests/MistyBerry.Kernel.Tests -c Release --filter 'FullyQualifiedName~Rerank|FullyQualifiedName~McpSubdelegation'`。覆盖试验场和应用 UDS、空命中、重复、未知编号、超时、撤权、运行任务与预算范围，以及派工工具禁止再委托。真实应用的后台策略按下文另验。
- 运行下文主脑测试，核对续接时账号、会话、问题正文和授权代次，检查分步审批、工作区不一致、变更计数非零、返工上限、回执丢失再核对。Agent 回执由 SDK 测试桩提供。事件矩阵使用可控时钟检查优先顺序、反馈、累计和脉冲半衰期。
- 在 `web` 执行 `pnpm run test` 和 `pnpm run test:browser ai-budgets.spec.ts window-settings.spec.ts --workers=1`。检查严格布局遇到缺失应用、权限变化、视口不足时的恢复，以及允许堆叠时的降级。浏览器使用测试目录和窗口，生产三源场景单独验收。

## 主脑记忆与流程验收

- 在仓库根目录运行 `dotnet test apps/mistyberry-mind/tests -c Release`。覆盖一次要求、待确认建议、锁定纠错、版本删除、跨项目续接隔离、双向一跳关系、预算、排序超时和在途撤权。旧数据库的恢复测试保留较新的独立核对文件。整个数据目录同时恢复的情况需外部对账。
- 在 `apps/mistyberry-mind/web` 依次运行 `pnpm run typecheck`、`pnpm run lint`、`pnpm run test`、`pnpm run build` 和 `node ../tests/chat-viewport.mjs`。新用例在中文深色和英文浅色中验证记忆项目、冲突、改版、启停、按版本对照与重新规划。预览使用模拟接口。
- [原生联调](#主脑原生跨应用验收)使用临时发布者、真实主脑和 Agent 子进程、内核签票和流式 SDK。隔离 CLI 响应和 Git 状态由测试夹具提供。先独立批准两次，只对照第三次，手动启用后核对第四次的最新结果及独立任务号。第五次在派工与取回之间模拟 Git 变化，预期拒绝交付、暂停、成功数不变。另用 [Agent 原生 smoke](../apps/mistyberry-agent/tests/smoke.mjs) 检查真实临时 Git 仓库与模拟网关拒绝。
- `NativeMindRoundTripMemory` 对比关闭和启用本地重排的顺序。若还要验证真实离线 CPU 决策，先按[导入方法](offline-decision.md#离线导入)将制品放到 `$MISTYBERRY_STAGE_PARENT/decision-models`，仅在下方 `bwrap` 中增加 `--setenv MISTYBERRY_DECISION_STAGE "$MISTYBERRY_STAGE_PARENT/decision-models"`。本轮偏好只产生待确认项，计费记录应为零。此路径要求宿主允许嵌套创建命名空间。若已单独验证外层禁止嵌套，可再加 `--setenv MISTYBERRY_MIND_EXPECT_CPU_DENIED 1`，专门断言启动失败、调用取消、费用为零且规则仍能保留待确认项。该反例不能代替成功分类验收。

## 主脑对话工作台验收

分别在 `web/` 和 `apps/mistyberry-mind/web/` 安装锁定依赖。回到仓库根目录，执行以下检查。浏览器测试启动独立的本地 Vite 预览，默认使用 `/opt/google/chrome/chrome`，其他路径可设置 `MISTYBERRY_TEST_CHROME`。

```bash
dotnet test apps/mistyberry-mind/tests -c Release
(cd apps/mistyberry-mind/web && pnpm run lint && pnpm run typecheck && pnpm run test && pnpm run build)
node apps/mistyberry-mind/tests/chat-viewport.mjs
```

浏览器用例在深色和浅色窗口分别注入 32 行模拟回复，检查生成中、生成结束和缩小窗口后的滚动位置，再检查翻阅历史时背景固定、发送下一轮时重新跟随。详见[设计验收](../apps/mistyberry-mind/design-qa.md)。此用例不访问真实模型或私人数据，跨应用交付按下节单独验收。

## 工作台与离线交接验收

从仓库根目录按[工程手册](engineering.md)准备 .NET 11、静态 SDK、前端依赖、Chrome 和 bubblewrap。下列命令只使用测试生成的合成数据。需要本机允许回环、用户命名空间和禁网挂载。执行期间保持测试目录私有。

```bash
dotnet test tests/MistyBerry.Kernel.Tests -c Release --filter FullyQualifiedName~ArkTests
dotnet publish sdk/MistyBerry.Ark -c Release -r linux-x64 --no-restore
export MISTYBERRY_MIND_FIXTURES="$(mktemp -d)"
dotnet test apps/mistyberry-mind/tests -c Release
bash scripts/verify/mind-ark-offline.sh
node apps/mistyberry-mind/tests/companion.mjs
node apps/mistyberry-mind/tests/workshop.mjs
```

- 主脑服务覆盖独立审议、别名重复拒绝、额度停止、单渠道回退、拒绝跨账号或失效版本、提交与事故重演、纠错、预测密钥缺失和退出。恢复演练要验证未闲置时不运行、摘要损坏、查询不一致、取消、过期、撤权和完成后不再有备份正文。
- [离线演练脚本](../scripts/verify/mind-ark-offline.sh) 在 15 分钟内处理三种 HTTP 明文清单。使用两个禁网环境，恢复端只挂载系统运行库、工具和两张分片及加密归档。核对中文搜索、只读恢复、密钥轮换和身份错配。脚本要求采用合并 `/usr` 目录布局的 Linux x64。更换真实设备、分持人以及审查旧介质另按 [Ark 手册](../sdk/MistyBerry.Ark/README.md) 操作。

### 五个应用的本地源验收

2027-01-01 在 Linux x64 上以 `7ead35e` 和本次浏览器改动为基线，按[分批升级顺序](deployment.md#内核桌面和五个应用的分批升级)核对本地源。以下是签名归档的字节数和摘要，用于比对同一批文件。签名仍须单独核验。

| 归档 | 字节 | SHA-256 |
| --- | ---: | --- |
| `ai-runtime-1.4.0.hpkg` | 6577305 | `71c4ea51d0453d10a05ae8d4d4acee4018ffdc7b7a8e1d502705ae21202a3278` |
| `ai-settings-1.4.0.hpkg` | 8803494 | `88139cd29d46794d5d6edf36b9d283ed1f3ad81426909d917e3d11434043eb03` |
| `mistyberry-agent-1.13.0.hpkg` | 34744970 | `773b412962a34ecd1bcf60a62153c4096bca45025d791522907c2e36ef40f71b` |
| `mistyberry-browser-0.2.14.hpkg` | 21623220 | `614e79e44261ca1ec465b838be46c585b9db5be4f82eb630c523dab6049092d2` |
| `mistyberry-mind-0.1.13.hpkg` | 10897696 | `d61e3b0506c85f5c7ac14dd9c9d1dcd218675727792ce492a9b092d404b129d8` |

- 5 个归档均通过独立验签和 Forge 无网验证，签名标识与各自的已安装版本相符，系统能力清单无增减。Agent 的宿主依赖另行核验。24 个预置系统包通过验签并保留原文件，应用升级由管理员执行。
- 使用 .NET 11.0.100、Node.js 22.22.1 和 pnpm 10.26.0。根目录执行 `bash scripts/verify/verify-mistyberry.sh`，分阶段复验。默认和扩展 C# 门禁通过。首次内核运行有 4 项路由超时，直接在 `/dev/shm` 设置长临时目录又触发套接字路径过长和文件目录拒绝。按[临时盘方法](#新引擎离线联测)使用 Bubblewrap 挂载短路径 `/tmp`，273 项通过。宿主单独复测含真实洁净室、浏览器 MCP 与文件访问的 5 项，合并去重后 274 项均通过。未修改断言或放宽目录策略。
- 内核、Host Agent、打包器与 Ark 完成原生发布。桌面类型、lint、1023 项工作区单测和 40 项工程测试通过。独立打包示例最初命中了失效的默认 pnpm 路径，在独立 Corepack 缓存激活锁定版本后，SDK 4 项和打包 20 项通过。界面测试使用独立回环服务提供 Browser 包文件，验证 Chromium 下载的扩展与归档一致。浏览器双引擎、窗口和 AI 配置合计 11 项通过。另跑枚举字典、动效、主按钮与临时密码共 26 项，全部通过。325 项为完整测试目录的发现数量。
- 在独立检出目录运行 `scripts/verify/verify-app.sh`，分批通过 24 个系统包和 11 个独立应用的验收。并发初测时 Board、Browser、Mind 各有一项 HTTP 请求超出 10 秒。保留原限时和断言，改用 `TMPDIR=/dev/shm` 和独立暂存目录复测。Browser 音频测试曾超出 5 秒，Mind 原生发布曾中断。单包重跑通过，Browser 和 Mind 的前端测试分别通过 46 项和 24 项，前端构建文件与本地源归档逐字节一致。Browser 常规测试跳过的 `DesktopFrame` 已在 Chrome、Xvfb 与 Selkies 2.3.2 下补测，152 项全通过，另测个人模式 1 项通过。
- 使用交付的原生内核、桌面与本地源里的两个 AI 系统包程序，在隔离环境运行 `bash scripts/verify/offline-install.sh`。通过 `MISTYBERRY_OFFLINE_STAGE` 指向含 24 个候选包的父目录，通过 `MISTYBERRY_AI_RUNTIME_BASELINE_STAGE` 指向 1.3.0 的解包目录。使用临时签名，核对 AI Runtime 1.3.0 → 1.4.0 → 1.3.0 的进程与版本。两次启动均确认 24 个包就绪，离线安装与 5 项备份恢复测试通过。
- [Agent 升级演练](#编程助手与团队验收)使用真实 Native AOT 服务与回环模型，分别从 1.11.0、1.12.0 升至 1.13.0，再恢复旧版本和数据。另在断网环境用本地源签名包中的原生程序演练 Browser 0.2.12 → 0.2.14 和 Mind 0.1.12 → 0.1.13，检查重启后读取和恢复升级前的私库。旧登录仓保留，新个人仓按账号隔离。两个应用的测试库在各阶段均通过 SQLite 完整性检查。
- 系统切换脚本已预检，在模拟服务环境验证正常切换、应用版本漂移后回退、停机遇数据库锁时中止。线上切换、实际应用激活、外部厂商调用及扩展商店联网安装需独立核对。

### MistyBerry Browser 与主脑协作验收

- Browser 0.2.14 与 Mind 0.1.13 按[多浏览器协作决策](adr/0071-browser-connect.md)和[界面对照](../apps/mistyberry-browser/design-qa.md)验收。按[扩展构建](../apps/mistyberry-browser/connect/README.md)比对两个包内的权限、扩展文件、安装策略和完整 Dockerfile。检查包与上一版的声明，除版本外应相同。
- 本机用真实 Chrome 加载扩展，在相同资料下配对。过期或用过的码不能再次连接。对本地受控网页分别选择「只读共享此页」和「允许读取和滚动」，核对隐藏内容、表单和密码框的过滤，检查切换标签、导航、停止共享和断开管理窗口。多设备同名时核对编号，目标离线必须拒绝动作。无权账号、个人会话、已接管窗口均不得供主脑选择。
- Docker 在隔离测试机启动个人和协作容器，复核沙箱、受管扩展、原生消息及额外扩展的只读策略挂载。协作目标应支持截图、滚动和人工接管，接管后操作返回 423。个人目标按编号访问返回 404。关闭后检查容器回收。联网环境另验在线构建、从应用商店安装两个测试扩展、重开持久仓及禁用后重建容器。离线导入测试不覆盖这些联网步骤。
- 本次离线复核使用真实 Chrome、打包后的 Browser 和模拟桌面转发，验证了配对、正文过滤、滚动和接管。独立虚拟机内使用真实 Docker 与离线准备的镜像，模拟宿主 SDK 转发，验证了两种会话、扩展安装、控制隔离和回收。另在 Chrome 策略页核对 `ExtensionInstallBlocklist`，关闭时为 `["*"]`，开启时为 `[]`，两者状态均为 OK。两种设置都能打开扩展管理页，不能用页面能否打开来判断安装权限。

- Browser 0.2.13 按[桌面环境和会话诊断](adr/0070-browser-desktop-diagnostics.md)验收。对空库和旧库验证个人仓延迟创建、并发唯一、同名旧仓隔离、匿名入口和删除重建。用受控站点写入持久 Cookie，结束会话后重开验证。确认协作会话读不到个人 Cookie。
- 切换语言、时区、CPU、内存和共享内存，核对授权前后、新旧容器及主脑冷启动的规格。跨账号和主脑不得调用诊断。检查镜像自检无用户目录或设备挂载，退出后被回收。在[性能面板](../apps/mistyberry-browser/README.md#实时性能)手动刷新，核对出站建连、DNS 补查、策略拒绝、超时和内存用量。不得把宿主机分流解释为直连。

- Browser 0.2.11 按[模式隔离决策](adr/0066-browser-session-mode.md)检查两种引擎。手动启动和桌面传入网址默认进入个人浏览。主脑无编号观察时只能新建或复用同仓的协作会话。手工指定个人会话编号请求观察、交互或接管均返回 404。协作接管期间继续返回 423。验证同一登录仓两种模式可以同时运行，旧归档只供个人浏览，协作归档独立恢复，删除时两份都清理。Docker 个人会话不启用 Chrome 远程调试，协作沿用原私有管道。按[容器检查脚本](../apps/mistyberry-browser/tests/selkies-docker.sh)逐个复核进程和挂载。
- Browser 0.2.12 按[会话授权与桌面文件选择](adr/0067-browser-desktop-portal.md)验收。在 `apps/mistyberry-browser/media` 运行 `go test ./...` 和 `go vet ./...`。核对文件选择仅回传本次暂存的文件，首次读取旧书签不触发导入。同仓个人和协作会话分别测试内网访问，一方授权不影响另一方，撤销和关闭后再访问应被拒绝。永久禁区仍须阻断。
- Browser 0.2.12 的管理窗口与无标题栏验收在 `web/` 下先运行 `pnpm build:shell`，再运行 `MISTYBERRY_BROWSER_STAGE=/绝对路径/mistyberry-browser MISTYBERRY_TEST_WEB_SERVER_COMMAND="pnpm preview:shell" pnpm test:browser tests/window-settings.spec.ts tests/browser-launcher.spec.ts --workers=1`。候选目录应包含 `manifest.json` 和 `web/`。使用实际 Shell 和候选前端，模拟账号、内核会话与媒体流。核对深浅色、启动时不建会话、可选起始网址、继续会话、按网址打开、自动折叠、还原、任务栏恢复系统标题栏、菜单跨窗口水平和垂直移动、固定、复位与确认销毁。检查左侧菜单展开为 204px、收起为 52px，上下方向键与 Home、End 能切换页面。展开管理窗口时浏览画面保留且不接受输入。点返回或按 Esc 收起，确认未增加连接数，探索舱地址草稿仍在。检查只有 Selkies 的活动工具栏显示一个关闭浏览器按钮，原生最小化、最大化和还原事件只影响发起操作的窗口。核对内网授权图标在声音之前，确认框显示当前仓名且没有输入框，取消不创建授权。左侧只有四个入口，会话仓与代理可在浏览器页展开。Ctrl+D 应只发一次原生快捷键，收到书签版本变更后刷新收藏。鼠标侧键仅向活动会话发送前进和后退。无本地拖动手势的位移消息应被忽略。
- 在有本机 Chrome、Xvfb、xrandr 和已发布 netbridge 的环境运行 `bash apps/mistyberry-browser/tests/selkies-desktop.sh /绝对路径/selkies`，使用 Selkies 2.3.2。验证原生按钮、两种尺寸下的页面视口、标签切换和最后窗口退出。另在真实 Docker 内复测授权、无网隔离、音频、关闭回收和普通观看连接断开后的重连。
- 真实 Selkies 测试时，使用隔离的测试桌面和测试文本。拖动 Chrome 标题栏空白处，外窗跟随且原生画面仍贴合。验证松开后能继续点击原生按钮。Ctrl+V 在地址栏中只粘贴一次，选中后 Ctrl+C 回传同样的中英文。未请求、其他观看者、超限、敏感标记和非文本数据不得写入本地。通过网页选择上传，分别用 MistyBerry 文件和此设备选择文件，验证多选、同名文件、取消、超限、分块错序及跨账号隔离。点击星标或按 Ctrl+D 保存，再改名、删除，核对本地同步。
- Browser 0.2.12 用 `node apps/mistyberry-browser/tests/scout-browser.mjs <候选应用目录>` 检查悬浮菜单、探索舱及配置入口。使用候选包页面、回环服务及模拟会话，核对顶边唤出、自动收起、固定且重新加载、拖动、性能面板、引擎切换和 320、480、760 像素宽窗口。窄窗临时展开侧栏并选择探索舱后应自动收起，放宽窗口应恢复文字导航。容器画面与系统沙箱画面的边界应始终等于应用内容区。可将 `MISTYBERRY_BROWSER_QA_DIR` 指向已有临时目录保存界面截图。
- Browser 0.2.4 按[镜像构建决策](adr/0062-browser-image-build.md)检查选择引擎时的取消、短时提权、已有镜像复用、并发构建和授权范围。未提权、主脑和委托请求不得构建。用隔离 Docker 主机验证缺少镜像时的在线构建，检查自检容器无网、无挂载宿主目录、退出后回收。模拟下载或自检失败，确认原设置保留。另测有预置依赖的构建，分别记录两条路径的结果。复测期间从另一窗口切回系统沙箱，确认构建结束不会恢复授权。
- Browser 0.2.2 在隔离的 Chrome 桌面使用 550 Hz 合成测试音，在纯 HTTP 下分别验证 H.264 WebRTC 和阻断协商后的 JPEG。点击扬声器前无音频数据，开启后检查解码采样率、声道和过零频率，关闭后播放停止。断线重连与切换会话后保持静音。用真实 Docker 时另按[验证和回退](../apps/mistyberry-browser/README.md#验证和回退)检查容器进程及挂载。复测多标签时对照 cgroup 的任务数峰值、创建拒绝次数和内存事件。
- Browser 0.2.1 的[实时性能](../apps/mistyberry-browser/README.md#实时性能)复核使用非安全 HTTP 双源页面、临时模拟 Shell、回环测试后端和真实 Chrome、Xvfb、Selkies 2.3.2。接入候选包的前端和媒体进程，播放相同的 960×600 彩色方格滚动页。每隔约 1.1 秒读取面板，排除前两次，余下 10 次的中位数为 WebRTC 2.88 Mbps、26 FPS，模拟协商失败后 JPEG 16.23 Mbps、31 次画布更新每秒。分条绘制不等同于完整帧。另在视频播放中切断连接，确认 JPEG 恢复。该记录不涵盖真实 Docker 配额、生产网关或目标网站。部署后分别检查局域网 UDP 可达和受限时的表现。
- [MistyBerry Browser 双引擎验收](../apps/mistyberry-browser/README.md#selkies) 分开记录本机真实桌面联测和实际 Docker 部署验收。检查配置时一次提权、取消授权、提权到期后的桌面和主脑新建、跨账号隔离、复用、旧库升级、换镜像拒绝与重新授权、隐私幕布、个人仓封存、容器清理与回退。

#### 0.2.13 隔离联测

- 签名包验签通过，43 个载荷文件与联测目录逐个比对一致。前端单元测试 46 项、桌面 Shell 窗口与分享测试 11 项通过。真实 Selkies 桌面与其他测试并发时，剪贴板有一次读到旧地址。单独连续复测两轮，每轮 150 项后端测试和单独的个人桌面测试均通过。
- 在断外网的 Ubuntu 虚拟机用 Docker 29.10.2 导入按 0.2.3 配置准备的离线文件系统。运行候选服务、Host Agent、Chrome 和 Selkies，模拟内核 SDK、密钥库和主脑调用。以 2.5 核、2 GiB 内存、512 MiB 共享内存启动两种模式。测试页确认语言和时区生效，个人仓关闭重开保留持久 Cookie，协作仓看不到该 Cookie。MCP 可新建协作会话、导航、截图和滚动，访问个人会话返回 404，人工接管期间观察返回 423。
- 临时容器自检通过，Chrome 报告支持 H.264，未创建 WebGL 上下文，未报告低功耗解码。此结果只适用于本次虚拟机环境，不代表实际同屏编码或宿主机硬件能力。未在生产宿主机执行在线镜像构建、主脑整机联测或第三方站点验证。

#### 0.2.12 合并前复核

从暂存区导出独立源码目录复测。使用 .NET 11.0.100、Node 22.22.1、pnpm 10.26.0、Go 1.27.5 和系统 Chrome。在仓库根目录执行 `MISTYBERRY_VERIFY_BROWSER=1 MISTYBERRY_VERIFY_JOBS=4 bash scripts/verify/verify-mistyberry.sh`，另按本节运行 Browser 专项。

- 首轮内核本地唤醒测试超时。复用同一版 AI 运行时的原生发布目录后，嵌套临时目录造成 5 项 Unix 套接字路径过长。按[提交前复测环境](#提交前复测环境)缩短临时路径后，273 项内核测试全部通过。SDK 的独立打包测试在工作区外遇到系统 Corepack 默认版本缺少入口文件。在隔离的 `COREPACK_HOME` 内用 `corepack prepare pnpm@10.26.0 --activate` 固定版本后重跑。
- 扩展扫描覆盖 731 个 C# 文件。注释、样式、Native AOT 与 SQLite 边界检查通过。内核、Host Agent、打包器和 Ark 的 Linux x64 发布通过。重新导出的桌面 SDK 1.5.0 与 34 个前端应用锁定的归档逐字节一致。
- 桌面工作区通过 1,019 项单测、39 项工程测试、4 项 SDK 测试和 20 项打包测试。Playwright 发现 325 项，脚本选定的 26 项 Chrome 测试全部通过。其余用例按改动范围另测。
- 在 `apps/mistyberry-browser/media` 执行 `go mod verify`、`go vet ./...` 和 `go test -mod=readonly -race ./...`，两个包均通过。使用 SQLite 3.46.1 和两个模拟账号，分别验证空库、从迁移 0004 升级至 0006、事务回滚和备份恢复。升级保留个人归档字段及收藏，协作归档字段为空，旧内网授权清零。
- 24 个系统包和 11 个独立应用的候选清单与源码一致。四路并行时，MistyBerry Code 的 Vue 模板用例超过 5 秒，整批脚本返回 123，其他 34 个应用通过。将 `MISTYBERRY_STAGE_PARENT` 指向新建的空目录，执行 `VITEST_MAX_WORKERS=2 bash scripts/verify/verify-app.sh apps/mistyberry-code/manifest.json`。9 项后端和 382 项前端测试、候选包检查及无网验收全部通过，复测目录内容与首轮构建一致。35 个应用均已分项通过。
- Browser 前端 46 项单测通过。常规后端检查通过 141 项，跳过需要真实桌面的 1 项。按上文使用 Selkies 和 Xvfb 补测，142 项全过，个人窗口专项也通过。使用候选前端运行窗口、浏览器和手机投递三个 Playwright 文件，共 11 项通过。
- 并行构建期间，探索舱先遇到回环服务启动超时，重试时文字分享请求用了 33 秒。用 `TMPDIR=/dev/shm` 运行 `scout-browser.mjs`，三种分享请求均在 6 毫秒内返回，浮动条和探索舱检查通过。用用户可执行运行时目录复测 `development-page.mjs` 通过。未放宽断言和超时。
- 已验签的 0.2.12 包与原签名前目录的 43 个载荷文件逐字节一致。隔离重建的清单、前端、媒体与文件选择程序相符，Native AOT 服务和窗口桥的字节有差异，窗口桥的沙箱副本和镜像构建归档也随之变化。补齐相同的源码版本号仍未复现完全相同的二进制。保留原签名包，复测未替换制品或更新生产服务。

#### 容器联测与部署记录

- Browser 0.2.12 使用候选包中的服务、窗口桥和文件选择服务，在断外网的 Ubuntu 虚拟机用 Docker 29.10.2 与本地 0.2.2 镜像文件系统联测。测试程序模拟内核 SDK、提权与 MCP 分派。一次授权后，同一匿名仓并行启动个人和协作容器，分别在前台允许内网访问后，两个 Chrome 均打开了隔离测试页。个人会话通过原生文件选择器接收分块上传的文件，网页读出了预期的名称与内容。通过 Ctrl+D 保存的书签出现在当前账号，前进与后退返回预期页面。检查脚本核对了调试参数、挂载和进程。个人会话的观察、交互和接管返回 404。协作会话可复用、截图和向下滚动 360 像素，接管后观察返回 423。结束后容器数归零。该测试未使用生产账号或经主脑对话入口转发。
- MistyBerry Mind 0.1.12 与 Browser 0.2.0 已在隔离 Ubuntu 虚拟机上通过真实 Docker 29.10.2、Chrome 159 和 Selkies 2.3.2 联测。临时账号配置引擎并单独放行测试页的内网地址和端口。随后通过主脑 `/turns` 发送[前台文字指令](../apps/mistyberry-mind/README.md#0112-浏览器指令)，使用无提权身份新建匿名会话，测试页记录向下滚动 360 像素。人工接管后观察返回 423。用[容器检查脚本](../apps/mistyberry-browser/tests/selkies-docker.sh)核对进程和隔离配置，关闭后确认容器与桥接目录已回收。生产安装、桌面提权交互与真实账号需另验。
- 2027-01-01 按[升级说明](deployment.md#浏览器双引擎与主脑升级)复核本机部署。Browser 0.2.0 与 Mind 0.1.12 均已验签，索引大小和摘要与归档一致，升级后两款应用均已启用。内核存活与就绪检查通过，HostAgent 与 Docker 运行中，镜像已预置。用已安装的前端资源、临时私库和模拟 Shell 核对了引擎下拉框、取消和重新授权。真实账号在这台主机上的主脑建会话与操作仍需单独验收。
- [探索舱验收](../apps/mistyberry-browser/README.md#本地检查) 分别覆盖来源授权、限频、撤权、接管、交还与手机投递。回环模拟环境不代替真实站点或登录验证。

### 微应用交付

先在主脑服务测试生成的两个合成样本上分别运行审阅。再按[交付说明](../apps/mistyberry-mind/README.md#交付微应用)对比两版并批准完整摘要。改动内容、文件名或摘要必须被拒绝。导出的目录不接触发布密钥。

```bash
python3 scripts/verify/mind-candidate.py "$MISTYBERRY_MIND_FIXTURES/candidate-0.json"
python3 scripts/verify/mind-candidate.py "$MISTYBERRY_MIND_FIXTURES/candidate-1.json" \
  --baseline "$MISTYBERRY_MIND_FIXTURES/candidate-0.json"
```

若要在下节联调中核对 Forge 的产物，先创建 `MISTYBERRY_STAGE_PARENT`，在其下将两个已复核目录分别命名为 `candidate-0`、`candidate-1`，导出 `MISTYBERRY_MIND_VERIFIED_CANDIDATES="$MISTYBERRY_STAGE_PARENT"`。此时重新运行 `node apps/mistyberry-mind/tests/workshop.mjs` 还会用离线 Chrome 加载核对清单、处理纯文本输入并验证重开时重置。原生测试会逐文件比对两个版本，核对同发布者安装、升级、未经确认回退被拒及明确确认后的回退。完成后取消这两个测试变量及 `MISTYBERRY_MIND_FIXTURES`，按测试环境规则清理合成数据。

## 主脑成长与资料验收

- 运行 `dotnet test apps/mistyberry-mind/tests -c Release`，检查前台身份、账号与项目边界、过期和重复决定、归档恢复、锁定保护、按日预算、七日趋势、撤权清理和实际提议队列。三分钟等待及跨日由可控测试时钟推进。
- 本机已装 Bubblewrap、Python 3、Tesseract 和中英文语言包时，执行 `MIND_REQUIRE_GYM=1 MIND_REQUIRE_OCR=1 dotnet test apps/mistyberry-mind/tests -c Release --filter FullyQualifiedName~Growth`。强制要求三个回滚场景和合成文字识别成功，不接受隔离不可用。另检查未复现、无效像素和不自动保存。
- 在 `apps/mistyberry-mind/web` 运行 `pnpm typecheck && pnpm test && pnpm lint && pnpm build`。回仓库根目录运行 `node apps/mistyberry-mind/tests/growth.mjs`。使用预览数据核对中英文、深浅色、窄窗与宽窗，以及摘录选择、反馈、调整限额和驳回。
- 下方原生用例中，模拟 API 续接后提交一次评价，重复提交应拒绝。核对日志、终端和端口预览的意图参数。相册首次兑换时由内核复核原票据，第二次失败。派工逐次回收票据。将测试过滤条件改为 `'--TestCaseFilter:FullyQualifiedName~NativeMindRoundTrip|FullyQualifiedName~AiCliTests'` 可同时核对 CLI 配额缓存的账号隔离。实际订阅、实机三源窗口、跨日真实活动和家庭资料质量另验。

## 主脑逐轮回执与验收台

运行主脑、Runtime 和内核的 Release 测试。检查流式费用、无报告和零金额、断流不重试、续接不重复签票、错工作区拒绝和半小时归因窗口。主脑前端测试覆盖分步草稿、候选版本、成本缺失和投递参数。运行 `node apps/mistyberry-mind/tests/chat-viewport.mjs` 检查草稿和窗口布局。在 `web` 运行 `pnpm exec vitest run apps/shell/src/features/desktop/choreographer.test.ts packages/contracts/src/intents.test.ts packages/sdk/src/intents.test.ts` 核对拒绝及布局回滚。

下节的流程用例使用独立 Runtime、合成 CLI 与受控 Git 状态，核对费用从终帧传递到已批准回执以及交付前后的变化。正式环境另需用获准的订阅与付费渠道核对账单，并在三源桌面用实际工作区验证预览票据、关闭、撤权和失败恢复。

## 主脑原生跨应用验收

从仓库根目录执行，先完成 SDK 导出与根解决方案锁定还原。仅使用自己构建并审核的候选目录。[集成用例](../scripts/verify/MindIntegration.cs)只在设置 `MISTYBERRY_MIND_TEST_STAGE` 时编译。每个用例启动独立测试内核，用临时密钥签名安装主脑和工具提供方。文件管理、相册和主脑使用临时账号及单个合成图片目录。不访问真实图库。仅在下述只读根目录、隔离网络和临时文件系统中运行。

```bash
export MISTYBERRY_STAGE_PARENT="${MISTYBERRY_STAGE_PARENT:-$(mktemp -d)}"
for app in system/ai-runtime mistyberry-board mistyberry-photos mistyberry-mind mistyberry-agent system/local-files; do
  bash "apps/$app/build-mbpkg.sh" || exit 1
done
printf 'root:x:0:0:root:/root:/bin/false\nmindfixture:x:54999:54999:Fixture:/tmp:/bin/false\n' > "$MISTYBERRY_STAGE_PARENT/passwd"
printf 'mindrunner:x:%s:%s:Runner:/tmp:/bin/false\n' "$(id -u)" "$(id -g)" >> "$MISTYBERRY_STAGE_PARENT/passwd"
export MISTYBERRY_MIND_TEST_STAGE="$MISTYBERRY_STAGE_PARENT"
export MISTYBERRY_AI_RUNTIME_STAGE="$MISTYBERRY_STAGE_PARENT/ai-runtime"
dotnet build tests/MistyBerry.Kernel.Tests -c Release --no-restore -o "$MISTYBERRY_STAGE_PARENT/integration"
bwrap --unshare-net --die-with-parent --ro-bind / / --dev /dev --proc /proc \
  --tmpfs /run/user --setenv XDG_RUNTIME_DIR /tmp --setenv HOME /tmp \
  --tmpfs /tmp --ro-bind "$MISTYBERRY_STAGE_PARENT" "$MISTYBERRY_STAGE_PARENT" \
  --ro-bind "$MISTYBERRY_STAGE_PARENT/passwd" /etc/passwd \
  --setenv TMPDIR /tmp --setenv DOTNET_CLI_HOME /tmp --setenv DOTNET_CLI_TELEMETRY_OPTOUT 1 \
  -- dotnet vstest "$MISTYBERRY_STAGE_PARENT/integration/MistyBerry.Kernel.Tests.dll" \
  --TestCaseFilter:FullyQualifiedName~NativeMindRoundTrip
unset MISTYBERRY_MIND_TEST_STAGE MISTYBERRY_STAGE_PARENT MISTYBERRY_AI_RUNTIME_STAGE
```

验收共九条路径，包括接受与拒绝、单选与重排、受托 CPU 提醒判断、切换到模拟 API、非空相册、项目记忆、只读流程和决策工作台。工作台使用两个模拟上游、前台资料选择、真实委托巡检和临时签名安装。跨源读票据只打开通道，同一通道的第二次提交必须失败。核对进程终止前后同一张待办的编号、拒绝后相同信号不再提议、接受事件过期后快照恢复、撤权清理和手动记忆保留。相册引用仅可兑换一次，结果仅有一张合成图片的授权键，不包含原始路径。测试固定背景压力采样，仍由内核实际发布存储告警。另运行 `dotnet test apps/mistyberry-mind/tests -c Release` 和 `cd apps/mistyberry-mind/web && pnpm run test` 检查迁移回滚、丢失回执、动效状态和桌面投递。语音设备、真实图库和正式签名部署另验。

## 相册原生双进程验收

在隔离的 Linux 测试账号下运行。先按上文完成 SDK 导出，测试账号需要可写主目录。测试只在随机新建的目录中操作文件。下列命令直接使用已审核的本地候选二进制，勿传入不受信任的目录。

```bash
export MISTYBERRY_STAGE_PARENT="$(mktemp -d)"
bash scripts/verify/verify-app.sh apps/system/local-files/manifest.json
bash scripts/verify/verify-app.sh apps/mistyberry-photos/manifest.json
MISTYBERRY_PHOTO_TEST_STAGE="$MISTYBERRY_STAGE_PARENT" MISTYBERRY_PHOTO_TEST_IDLE=1 \
  dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore \
  --filter FullyQualifiedName~NativePhotoDirectoryRoundTrip
```

[集成用例](../scripts/verify/PhotosIntegration.cs) 将文件服务登记到隔离内核，生成临时发布者、签名安装相册、申请目录委托，并在首次访问相册接口前检查后台回执。长测额外等待 305 秒后终止测试相册进程，再改名、删除、移出根、增加重复内容和隐藏目录，检查新进程在首次请求前的处理回执。交付测试在文件包已响应但内核尚未转发时撤权，要求响应 403 且正文为空。最后核验中文与全文查询、隐私标记、授权事件、撤权清理、重授权后旧代次拒绝、禁用停机和卸载后原件留存。相册库测试还会添加两个目录，检查同名文件、同名子目录、统一分页、隐私标记、移除单个来源和停用后普通文件访问。省略 `MISTYBERRY_PHOTO_TEST_IDLE` 可跑快速链路。根解决方案的默认测试不包含该原生候选联调。

### 软件中心 JSON 包源

从仓库根目录执行以下命令。发布格式、资源地址和安装校验规则见[包源指南](software-repositories.md)。

```bash
python3 -B -m unittest discover -s scripts/packaging
dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore --filter 'FullyQualifiedName~DesktopOverhaulApiTests'
(
  cd web
  MISTYBERRY_TEST_BASE_URL=http://127.0.0.1:45932 MISTYBERRY_DESKTOP_PORT=45932 \
    MISTYBERRY_API_URL=http://127.0.0.1:1 MISTYBERRY_TEST_WEB_SERVER_COMMAND='pnpm --filter @desktop/shell dev' \
    pnpm exec playwright test tests/store-index.spec.ts --workers=1
)
```

1. 以临时签名包生成静态仓库。在隔离内核中分别订阅本地文件、含索引的目录和测试 HTTP 站点。同步和浏览期间不得下载远端归档，读取图标后才出现对应的图标请求。安装时核对实际归档、发布者、摘要、权限及依赖。
2. 远程地址跨站、目录越界、符号链接、重复版本或无效 JSON 均应拒绝同步。旧快照保留并允许重试。图标不可读应退回清单图标，已停用或删除源的受控图标入口不可用。
3. 同版本替换归档、伪造索引验签标记、变更请求中的发布者或摘要，确认无法绕过签名和当前源校验。显式同步内置源可强制重扫。无变更连续读索引，核对更新时间不变。
4. 浏览器用例模拟桌面接口，覆盖中英文、安装参数、错误重试、图标回退与停用源。原生联调应另用独立数据目录、临时发布者及回环端口，验收真实下载和安装。

5. 按[签名和离线步骤](software-repositories.md#签名更新和离线镜像)验证签名完整性、签名源切换、过期、撤信和索引回放。使用可分段服务器故意中断、恢复、替换归档并核对重新下载。停掉回环源后从镜像升级，再拒绝一次未确认的降级，明确确认后回退。
6. 用两个账号上报同一任务号，验证互不可见、不能互改或撤销票据。测试无在途用户的应用级任务、失效凭据、重复终态和已删除工作区。运行 `node apps/mistyberry-agent/tests/smoke.mjs`，使用自定义暂存目录时将 Agent 服务可执行文件的绝对路径作为首个参数。

### 软件中心多版本与相册图标

- 在同一包源提供同一发布者的多个版本，核对侧栏计数、按 ID 搜索、已安装列表及详情。版本 0.7.10 应高于 0.7.9，正式版应高于同版本的预发布版。不同包源或发布者各自呈现，未信任的包不得触发更新。
- 已装 0.7.5 且包源最高为 0.7.3 时，仓库中仅一张相册卡片，不显示降级箭头和更新按钮。加入已验签的 0.7.6 后可从仓库或已安装详情更新。确认相册图标在浅色和深色背景下可辨，其他使用通用图片图标的应用保持原样。

### 相册 0.7.7 隔离升级和故障恢复

在上面的候选目录准备文件管理 1.10.1、相册 0.7.7 和 Agent 1.2.0。另将 `BASELINE` 指向已审核且包含 `manifest.json` 的相册 0.7.6 暂存目录，`MODEL_DIR` 指向含固定中文模型的本地目录。测试主目录与 `TMPDIR` 需要足够的容量、写入配额和可执行权限。建议将模型联调和 305 秒关窗重启分开运行，避免压测共享临时盘。

```bash
bash scripts/verify/verify-app.sh apps/mistyberry-agent/manifest.json
bash scripts/verify/photo-crashes.sh
MISTYBERRY_PHOTO_TEST_STAGE="$MISTYBERRY_STAGE_PARENT" MISTYBERRY_PHOTO_TEST_BASELINE="$BASELINE" \
MISTYBERRY_PHOTO_TEST_AGENT="$MISTYBERRY_STAGE_PARENT/mistyberry-agent" MISTYBERRY_PHOTO_TEST_RESTART=1 \
MISTYBERRY_PHOTO_TEST_CLIP="$MODEL_DIR/chinese-clip.hmodel" MISTYBERRY_PHOTO_TEST_PRIVACY=1 \
MISTYBERRY_PHOTO_TEST_VOLUME=1 MISTYBERRY_PHOTO_TEST_IMPORT=1 \
  dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore -m:1 \
  --filter FullyQualifiedName~NativePhotoDirectoryRoundTrip
```

- 故障演练用隔离进程在相册私库从迁移 17 升至 18、认领、提交和模型切换等边界中断，并在限容文件系统中触发 SQLite 写满。重启后检查迁移记录、游标、旧模型可用性、撤权清理和完整性。
- 原生联调在小样本上启用真实模型，验证搜索、双代重建、切换、回退以及 Agent 请求重查。两个目录各写入 5,000 个测试文件时暂停媒体分析，按来源和相对路径逐项核对分页结果，必须全部返回且不重复。
- [调度性能测量](adr/0017-photo-pipeline.md)和[双代迁移](adr/0018-semantic-generation.md)分别记录。真实混合媒体六阶段吞吐、家庭场景召回率和物理设备压力需另测。

### 相册 0.7.6 索引速度与抢占

1. 在隔离环境运行内核测试，覆盖并发申请、短窗口计数、持续高负载、传感器故障、前台优先与冷却恢复。检查压力事件只在暂停时公开原因类别，不包含温度、账号或媒体路径。
2. 运行相册后端测试，检查写入中断回滚、规则变化、关闭普通 OCR、隐私命中、取消推理、协议异常、空闲回收和账号切换。按[原生双进程验收](#相册原生双进程验收)从 0.7.5 升级，开启进程重启、双目录万项分页及隐私样本测试。
3. 将 `OLD_WORKER` 和 `NEW_WORKER` 指向已验签或隔离构建的两个版本的 `server/linux-x64` 目录，在仓库根运行 `node apps/mistyberry-photos/benchmarks/model-workers.mjs "$OLD_WORKER" "$NEW_WORKER"`。对相同合成帧逐一比对结果，再比较总耗时。
4. 用同一授权图库和未变的分析、缓存及并发设置，关闭相册窗口，分别观察五分钟。每十秒记录一次六项完成数、未完成、待复核、重试与失败数。按事件时间计算暂停总时长，观察目录最近完成时间、进程版本与资源峰值。不要清空缓存或回退检查点。对比连续队列时说明两次媒体内容不同，整体完成量需排除转入复核和失败的媒体。

### 相册 0.7.5 后台任务分派与进度

- 运行[后端并发测试](../apps/mistyberry-photos/tests/MediaConcurrencyTests.cs)和[前端进度测试](../apps/mistyberry-photos/web/src/index-settings.test.ts)。准备超过 32 项的缩略图积压，在其后放置待检媒体，另有已出缩略图或只差文字识别的照片。四路首批应同时覆盖三组任务，账号限一路时三轮均有进展。核对同版本不重入、隐私未放行的媒体不能进入后续分析。
- 逐项切换分析用途，检查未启用的组隐藏，组内全部所选用途完成才计数。视频、待复核和无预览权限的照片不能增加中文搜图进度。只有缩略图完成、其他分析尚未完成时，未完成媒体数可以不变。
- 在隔离账号打开进度面板，对照连续两次成功读取的时间和各阶段计数。暂停时刷新不能丢失设置草稿。切换深色英文窄窗后可滚动读完全部阶段，页脚应保持可见。

### 相册 0.7.5 时间轴圆弧刻度

沿用[相册并发验收命令](#相册-073-后台并发)，以已核验的 0.7.4 为基线，在独立目录构建 0.7.5。使用样例图库复查下列交互。

- 在 766 × 642 中文浅色与 560 × 420 英文深色窗口切换日、月、年。网格右侧只保留时间轴，检查原生滚动条、竖向滑块和把手均不可见。滚轮、触控、日历、非时间排序和弹窗的滚动行为保持不变。
- 悬停时观察刻度沿半圆向左伸展，中心刻度高亮，日期提示随指针移动。网格位置应保持不变。移出后刻度收回，日期提示消失。检查上下边界、强制颜色与减动效模式，减动效时静态显示圆弧。
- 点击年份跳到该年首组，从短刻度开始拖动并横向经过年份，确认预览保持连续。松开后才跳转，取消或丢失指针捕获时不应跳转。用键盘操作时日期提示显示焦点框，方向键、翻页键、Home 和 End 均可定位。同日一万项应能到达末项。

### 相册 0.7.4 时间轴滚动条

沿用 0.7.3 的相册验收命令，以核验过的 0.7.3 为升级基线，在独立目录构建 0.7.4。用隔离账号和样例图库检验以下场景。

- 在 766 × 642 中文浅色与 560 × 420 英文深色窗口切换日、月、年。日期排序只显示一条时间轴。非时间排序、弹窗和设置页仍能使用普通滚动条。检查年份标签无重叠，滑块可见且不挡选框，滚到底部仍能使用日历。
- 用滚轮、触摸、键盘和刻度定位。检查单屏内容无滑块，同日一万项可到达首尾。按住滑块边缘拖动应保持抓取位置，途中只预览日期，松开后再读取目标缩略图。取消指针操作时不跳转。
- 用日历定位当前页之外的年份。让该年的首行落在新页末屏，再追加下一页。标题应靠齐视口顶部，时间轴读数一致。若追加前已手动滚走，应保留用户的位置。

### 相册 0.7.3 后台并发

在全新暂存目录准备相册 0.7.3 和文件管理 1.10.0。设置 `MISTYBERRY_STAGE_PARENT` 指向包含这两个应用的父目录，`MISTYBERRY_PHOTO_TEST_BASELINE` 指向已核验的相册 0.7.2 暂存目录。先完成根解决方案及相册测试工程的锁定还原。

```bash
dotnet test apps/mistyberry-photos/tests -c Release --no-restore
MISTYBERRY_PHOTO_TEST_STAGE="$MISTYBERRY_STAGE_PARENT" MISTYBERRY_PHOTO_TEST_VOLUME=1 \
  MISTYBERRY_PHOTO_TEST_BASELINE="$MISTYBERRY_PHOTO_TEST_BASELINE" \
  MISTYBERRY_PHOTO_TEST_RESTART=1 MISTYBERRY_PHOTO_TEST_PRIVACY=1 \
  dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore -m:1 \
  --filter FullyQualifiedName~NativePhotoDirectoryRoundTrip
```

- [设置和目录测试](../apps/mistyberry-photos/tests/ProcessingLimitTests.cs)覆盖旧库、非法输入、账号隔离、离线来源和多目录限流。[媒体测试](../apps/mistyberry-photos/tests/MediaConcurrencyTests.cs)覆盖多个账号竞争、乱序完成、撤权、暂停及隐私规则变更时拒绝晚到结果。
- 用 766 × 642 中文浅色、560 × 420 英文深色窗口验证「后台索引与缓存 → 并发设置」。确认默认均为 2，可用键盘独立更改。暂停后保存并重开，取消不应覆盖已有上限，轮询不能清除未保存的修改。
- 单独做吞吐对照时使用隔离测试账号、相同的 16 张含文字的 1920 × 1080 合成 JPEG 和相同授权。依次设置 1、2、4，每轮暂停、重建测试缩略图、重新保存隐私规则，再恢复。启用视觉和文字隐私检查，关闭额外分类。从恢复到全部通过检查并生成缩略图计时，核对失败数、峰值和重复处理。运行中再测 4 → 暂停 → 1 → 恢复 → 4。不得在用户图库执行重建或重检。

### 相册 0.7.2 时间轴与后台设置

沿用相册 0.7.0 的构建准备，用独立暂存目录放置相册 0.7.2 和文件管理 1.10.0，另构建桌面 Shell。将 `MISTYBERRY_PHOTO_TEST_BASELINE` 指向验证过的相册 0.7.1 暂存目录，检查升级保留设置。仅使用隔离账号和样例图库。

```bash
MISTYBERRY_PHOTO_TEST_STAGE="$MISTYBERRY_STAGE_PARENT" MISTYBERRY_PHOTO_TEST_VOLUME=1 \
  MISTYBERRY_PHOTO_TEST_BASELINE="$MISTYBERRY_PHOTO_TEST_BASELINE" \
  dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore -m:1 \
  --filter FullyQualifiedName~NativePhotoDirectoryRoundTrip
```

- 在 766 × 642 中文浅色、560 × 420 英文深色窗口检查照片网格。时间轴不挡选择框，日、月、年对应正确。点击刻度、拖动松开、方向键及 Home/End 可定位。日历检查跨页、无结果、取消及失效游标。确认切换非时间排序后隐藏滑轨。
- 暂停后重新打开应用，照片页与隐私中心均提示已暂停。改变配额后点恢复再取消，应保留原配额和六项分析选项，保持恢复状态。暂停中保存配额不能自动恢复。空值、小数、越界不可保存。复核待检查项、已放行媒体、视频和失败项的分阶段计数。
- 隐私中心检查复核、私密相册和检测设置。默认不取图，查看后切换项目、关闭、翻页或按 Esc 应遮挡并释放资源。勾选后才出现批量操作。检查小窗口中操作栏、遮罩与预览按钮互不重叠。
- 在 770 × 786、375 × 667 和 560 × 420 检查系统文件夹选择器。上一级、方向键导航、当前路径、隐藏文件和授权区均可访问。撤销读取权限后再打开，后台、大视频和对外权限均保持关闭。确认与取消要覆盖目录授权、普通选文件和另存为。

### 相册 0.7.1 模型下载

沿用 0.7.0 的构建方式，在全新暂存目录准备相册 0.7.1 和文件管理 1.10.0。安装与使用不新增能力。测试账号和图库均须隔离。默认测试只用内存响应覆盖异常。真实下载测试须在可直接访问 Hugging Face 的主机显式启用，将下载约 191 MB。可将 `MISTYBERRY_PHOTO_TEST_BASELINE` 指向已验证的 0.7.0 暂存目录。

```bash
MISTYBERRY_PHOTO_TEST_STAGE="$MISTYBERRY_STAGE_PARENT" MISTYBERRY_PHOTO_TEST_CLIP_DOWNLOAD=1 \
  dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore -m:1 \
  --filter FullyQualifiedName~NativePhotoDirectoryRoundTrip
```

- [原生包联调](../scripts/verify/PhotoSemanticIntegration.cs)核对下载进度、状态回读、旧断点冲突、完整校验、显式启用、索引、查询与移除。另跑下节的离线文件导入回归，运行时不要设置下载开关。
- 在中文浅色和英文深色最小窗口操作。首次展开面板只读取状态，按键启动下载、暂停、恢复、模拟断网、重试、移除断点，确认安装成功不会默认分析照片。检查禁用重定向、错误范围、断连、截断、跨账号和完整性校验的[后端测试](../apps/mistyberry-photos/tests/ClipDownloadTests.cs)。

### 相册 0.7.0 候选

若在干净副本运行全仓脚本，先按各应用的锁文件准备对应历史 SDK 制品。仅从当前源码导出最新版不能满足引用旧版本的独立包。

使用前文的全新暂存目录构建文件管理 1.10.0、相册 0.7.0。使用当前内核代码和已锁定的 SDK。模型构建机需能访问固定版本的权重，运行机可离线。先按[隐私检查说明](#相册-060-隐私保护中心)准备构建依赖。如需覆盖 0.6.0 升级和 Agent 入口，另设 `MISTYBERRY_PHOTO_TEST_BASELINE` 和 `MISTYBERRY_PHOTO_TEST_AGENT` 为各自已审核的候选包目录，目录内均须有 `manifest.json`。浏览器联调依赖 Shell 的 Playwright 和本机 Chrome，可指定 `CHROME_EXECUTABLE_PATH`。

```bash
python3 -B -m unittest discover -s apps/mistyberry-photos/mobile/tests -v
node apps/mistyberry-photos/benchmarks/semantic.test.mjs
MODEL_DIR="$(mktemp -d)"
bash apps/mistyberry-photos/worker/prepare-clip.sh "$MODEL_DIR/chinese-clip.hmodel"
MISTYBERRY_PHOTO_TEST_STAGE="$MISTYBERRY_STAGE_PARENT" \
MISTYBERRY_PHOTO_TEST_CLIP="$MODEL_DIR/chinese-clip.hmodel" \
MISTYBERRY_PHOTO_TEST_WRITEBACK=1 MISTYBERRY_PHOTO_TEST_TLS=1 \
MISTYBERRY_PHOTO_TEST_VAULT_BROWSER=1 MISTYBERRY_PHOTO_TEST_PRIVACY=1 \
MISTYBERRY_PHOTO_TEST_VOLUME=1 MISTYBERRY_PHOTO_TEST_IMPORT=1 \
  dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore -m:1 \
  --filter FullyQualifiedName~NativePhotoDirectoryRoundTrip
```

- [真实模型与写回](../scripts/verify/PhotoSemanticIntegration.cs)使用独立测试原件。核对导入、后台索引、检索、移除清除，另查新指纹、嵌入说明、逐字节备份和其他文件未变。不要对个人文件执行写入验收。独立评测参考[中文检索评测](../apps/mistyberry-photos/benchmarks/中文检索评测.md)。
- [外链与万张浏览](../apps/mistyberry-photos/benchmarks/浏览器验收.md)区分回环 TLS、模拟桌面桥及原生目录用例。开启 `MISTYBERRY_PHOTO_TEST_TLS` 时也会启动[手机客户端互操作测试](../apps/mistyberry-photos/mobile/tests/interop_tls.py)，需要 Python 3 和回环套接字。手机端另按[安装手册](../apps/mistyberry-photos/mobile/README.md)复测。只写收集与手机原件凭证不可混用。独立检查错码、乱序、丢失回执、同一片重传、过期、撤回、配额和审核原件另存。真机还需测试断网、重启和省电。
- [浏览器私密相册](../scripts/verify/PhotoVaultBrowser.cs)只转发受限接口到已安装的原生包。核对锁定、解锁、归档恢复、原条目和副本解密摘要，以及旧共享、原件与其他账号访问状态。测试结束自动清理测试账号和目录，不代替生产桌面和密钥审计。

### 相册 0.6.0 隐私保护中心

复测历史 0.6.0 基线使用文件管理 1.9.0。当前候选请使用配套版本和上述隔离目录。构建脚本需要 curl、unzip、tar 和 sha256sum。首次允许构建机下载固定依赖，运行时离线。可提前在 `MISTYBERRY_PHOTO_MODELS` 放入 [脚本](../apps/mistyberry-photos/worker/stage-privacy.sh) 中名为 `nudenet`、`onnxruntime-node` 和 `onnxruntime-common` 的原始归档，摘要不符会尝试重新下载。切勿指向用户图库。

```bash
MISTYBERRY_PHOTO_TEST_STAGE="$MISTYBERRY_STAGE_PARENT" MISTYBERRY_PHOTO_TEST_PRIVACY=1 \
  dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore \
  --filter FullyQualifiedName~NativePhotoDirectoryRoundTrip
```

- 新装和升级分别执行。升级时另设置 `MISTYBERRY_PHOTO_TEST_BASELINE` 指向上一次验收的 0.5.0 暂存包。检查私库迁移、缓存配额、合成影片与图片的真实离线推理、三个账号的共享读取、隔离后拒绝、放行、加密提交后旧地址失效及 Files 原件保留。集成测试使用随机分片验证服务端传输和提交，密码与密文认证由前端测试独立覆盖。
- 在有中英文 Tesseract 的环境设置 `MISTYBERRY_PHOTO_OCR_TEST` 指向合成的含大写 MISTYBERRY 的 JPEG。运行相册后端测试，检查敏感文字规则和自定义关键词。前端在 `apps/mistyberry-photos/web` 执行 `pnpm run test`，覆盖错误口令、恢复码、错序、读回损坏、截断、锁定中止、归档重加密与原始字节往返。
- 用隔离账号在暗色 560×420 和浅色桌面复核。提醒列表不应提前读取敏感预览。选择、加密、锁定、恢复码重设后可独立打开。切换页面或闲置 5 分钟应锁定，明文副本必须显式导出。原件清理须经 Files 再次确认。
- 开发验收不包含真实裸露样本命中率、生产密钥审计、介质残留清除或正式发布。限制见[相册说明](mistyberry-photos.md#隐私保护中心)。

### 相册 0.5.0 配套升级

在上面的临时父目录验证相册与文件管理后，另构建 Agent。可将 `MISTYBERRY_PHOTO_TEST_BASELINE` 指向已审核的 0.4.1 暂存包目录。设置后在同一测试账号先安装旧包，调整缓存配额，再签名安装新版，验证旧设置和空授权不变。留空时走直接新装。

```bash
bash scripts/verify/verify-app.sh apps/mistyberry-agent/manifest.json
MISTYBERRY_PHOTO_TEST_STAGE="$MISTYBERRY_STAGE_PARENT" MISTYBERRY_PHOTO_TEST_AGENT="$MISTYBERRY_STAGE_PARENT/mistyberry-agent" \
  MISTYBERRY_PHOTO_TEST_IMPORT=1 MISTYBERRY_PHOTO_TEST_VOLUME=1 \
  dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore \
  --filter FullyQualifiedName~NativePhotoDirectoryRoundTrip
node apps/mistyberry-photos/benchmarks/faces.test.mjs
node apps/mistyberry-photos/benchmarks/details.test.mjs
```

- `MISTYBERRY_PHOTO_TEST_AGENT` 启动第三个原生进程。经 Agent 在途访问 MCP 检索照片，兑换结果并拒绝重放、撤销能力后再兑换。不能用直接请求相册服务替代此用例。
- `MISTYBERRY_PHOTO_TEST_IMPORT=1` 验证系统单文件授权、摘要、回读和重复跳过。`MISTYBERRY_PHOTO_TEST_VOLUME=1` 在两个目录各写 5,000 个测试文件，核验对账与时间线全分页不漏不重。样本内容重复，不能代替真实混合图库性能测试。
- `MISTYBERRY_PHOTO_TEST_RESTART=1` 在不等待空闲时长时演练重启，验证改名、移出、隐私排除和恢复扫描。完整空闲测试仍用 `MISTYBERRY_PHOTO_TEST_IDLE=1`。集成夹具固定 CPU 和温度，仍走实际前台抢占与冷却。另由 `IsolationCgroupAndCleanroomTests` 覆盖高温、节电和恢复。
- 选装真实 Tesseract 后可将 `MISTYBERRY_PHOTO_OCR_TEST` 指向含大写 MISTYBERRY 的本地 JPEG 再运行相册测试。检查 `chi_sim` 与 `eng` 均可用。人物的[独立评测](../apps/mistyberry-photos/benchmarks/人物评测.md)要求获准的标注样本。未提供样本时只记录推理冒烟和统计逻辑。
- 外链在测试请求上下文模拟 HTTPS，验证令牌重放、过期、收集、审核和撤回，不自动开放监听端口。真实证书和反代须使用独立域名另验。普通恢复必须拒绝错账号、缺来源、文件版本不同和现有数据冲突。
- 换盘恢复分别运行 [原件分片摘要测试](../apps/mistyberry-photos/tests/BackupHashTests.cs) 和 [重关联用例](../apps/mistyberry-photos/web/src/portable.test.ts)。核对同根优先、唯一新目录、相对路径歧义、同名替换、断片和撤权。原生联调比较已授权的原件摘要，禁止共享接收人调用原件摘要接口。真机演练先另存原件，在空整理库中启用新目录，预检后逐项核对目标，确认旧共享和旧权限均未恢复。

### 相册浏览、归类和共享

上述原生用例还会用签名相册建立手动相册、提交分类，用三个独立在途身份验证发布、读取、隐私标记和撤回。接收人能凭共享标识读取原件，无法直接使用发送人的目录授权。第三人即使持有共享标识也必须收到 403。测试不需要真实用户数据。

- 运行 `dotnet test apps/mistyberry-photos/tests -c Release`，验证同一原件加入两本相册、移除成员、人物向量分组、命名传播、跨账号拒绝、重复分析和清理。文件服务测试验证视频尾片、越界、隐私标记与版本变化。
- 在 `apps/mistyberry-photos/web` 运行 `pnpm run test` 验证色调分类、GPS 读入与分组、空相册和多相册引用。
- 用含子目录 PNG 的目录只授权索引。时间线须显示锁标记，点开应说明原件权限，不能请求预览或原件。点击重新授权须定位原目录，取消后仍受限。显式勾选原件读取后，检查新授权对应的缩略图和查看器。另测小图授权、超过 128 MiB 的文件和失效共享，不能借重新授权入口扩大权限。
- 浏览器验收用获准的合照、含位置的照片和短视频。检查中英文和明暗主题、560 × 420 窗口、播放、创建相册、多选、智能分类取消与命名、两侧共享和撤回。核对本地 CPU 推理无外部网络请求，关闭位置选项后不生成新地点，清除分类后手动相册仍在。单独记录使用模拟桥或真实应用包的范围。

#### 0.4.1 左侧导航

- 在 560 × 420 暗色和 1120 × 710 浅色窗口检查中英文界面。左上按照片、相册、共享排列，左下按后台索引与缓存、刷新、相册目录排列。六个图标都有可访问名称和悬停提示，Tab 顺序与视觉一致，Enter 可激活，选中入口提供当前页状态。
- 在双目录万条时间线切换日、月、年，滚动到底部。只有内容区滚动，导航位置不变，无横向溢出。依次打开设置、刷新、目录管理，关闭弹窗后可继续操作。共享页在右侧切换收发，复测动态发布与撤回。
- 记录模拟桌面桥和实际安装包的验证范围。以 0.4.0 清单为基线核对权限差异为零。真机性能和人物专项另见[相册计划](mistyberry-photos.md)。

#### 0.4.0 媒体与持续整理

- 构建机准备 FFmpeg 和 Node.js 18 以上版本。上述原生用例在临时目录等待无人浏览时的缩略图和场景计算，使用同一播放引用读取 150 MiB 稀疏 MP4 的首尾字节，再用三个在途身份检查动态成员增删和撤权。此处的模拟包管理器只负责依赖登记，解码和分类运行真实进程。
- 额外设置 `MISTYBERRY_PHOTO_TEST_VOLUME=1`，在两个测试目录各写入 5,000 个 JPEG 文件，暂停媒体派生后通过真实授权逐页核对可见引用。相册单测另外覆盖同时间戳、收藏与标签、重开数据库后恢复、人物拆分与合并、超大偏移和非法 Range。
- 桌面回归使用可播放的大视频。拖到末尾应能继续解码，定位请求返回 206。日、月、年首屏只读取时间线页和可见范围的小图，滚动至最后一项时挂载量仍由窗口大小决定。核对按账号时区跨日、原图按钮、关闭分类和隐私标记对已缓存预览的影响。
- 先给接收人发布空手动相册，加入和移出一张照片，再按接收人撤权。检查直接访问旧引用被拒绝，静态发布独立。条件相册用路径、标签和 `★` 组合筛选，改变收藏后应同步进出。

### 应用文件库联调

沿用上文包含文件管理与相册的临时目录，加入两个已审查的开发应用候选。测试以临时登记方式接入开发应用，签名安装相册。检查空库、真实主目录、共享工作区去重、单个应用停用及收回库访问能力。Agent 冒烟测试使用临时 Git 仓库和模拟 SDK 验证工作树和账号隔离。

```bash
bash scripts/verify/verify-app.sh apps/mistyberry-code/manifest.json
bash scripts/verify/verify-app.sh apps/mistyberry-agent/manifest.json
MISTYBERRY_PHOTO_TEST_STAGE="$MISTYBERRY_STAGE_PARENT" MISTYBERRY_LIBRARY_TEST=1 \
  dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore \
  --filter FullyQualifiedName~NativePhotoDirectoryRoundTrip
node apps/mistyberry-agent/tests/smoke.mjs "$MISTYBERRY_STAGE_PARENT/mistyberry-agent/server/linux-x64/mistyberry-agent-server"
```

## 断网安装、故障恢复与压力门禁

在 Linux 仓库根目录先完成锁定还原与 SDK 导出。使用没有生产密钥的隔离测试账号，需要 `bwrap`、`strace`、`ip`、`curl`、`sqlite3`、`jq`、`procps` 和可用的用户命名空间。候选目录只接受已审查的本机产物。

```bash
export MISTYBERRY_CANDIDATE_DIR="$(mktemp -d)/candidates"
MISTYBERRY_VERIFY_BROWSER=1 MISTYBERRY_VERIFY_JOBS=4 bash scripts/verify/verify-mistyberry.sh
probe="$(mktemp -d)"
export MISTYBERRY_SDK_DIR="$PWD/.artifacts/sdk"
cli="$PWD/sdk/MistyBerry.Packager/bin/Release/net11.0/linux-x64/publish/mistyberry-packager"
"$cli" new photo-probe --dir "$probe/photo-probe" --headless --daemon
dotnet restore "$probe/photo-probe/server" -r linux-x64 --use-lock-file
mkdir "$probe/stage"
MISTYBERRY_STAGE_PARENT="$probe/stage" bash scripts/verify/verify-app.sh "$probe/photo-probe/manifest.json"
MISTYBERRY_OFFLINE_PROBE="$probe/stage/photo-probe" MISTYBERRY_OFFLINE_STAGE="$MISTYBERRY_CANDIDATE_DIR" \
  bash scripts/verify/offline-install.sh
bash scripts/verify/photo-crashes.sh
MISTYBERRY_TIDAL_BENCHMARK=1 dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore \
  --filter FullyQualifiedName~TidalBenchmarks --logger 'console;verbosity=detailed'
```

- [离线安装](../scripts/verify/offline-install.sh) 在独立网络和数据目录用临时密钥签名 24 个系统包。[原生引导](../scripts/verify/offline-native-boot.sh) 启动两次发布内核，通过回环 HTTP 校验就绪状态和桌面首页，再由测试宿主复核幂等播种与备份恢复。设置 `MISTYBERRY_OFFLINE_PROBE` 后还会经 HTTP 安装无窗口包、检查桌面隐藏、重启自动拉起、改变清单版本升级及回退、禁用并卸载。保留清单、依赖、摘要和 `connect/execve` 记录。宿主的只读依赖已预装。该测试不启动真实 HostAgent，不执行宿主 APT 变更，未覆盖整机断电。
- [故障矩阵](../scripts/verify/photo-crashes.sh) 在独立 4 MiB 临时盘内分别中断私库升级、入队前后、领取后、提交后、模型切换前后，并以真实 `SQLITE_FULL` 检查回滚。每个阶段都必须由新进程恢复并通过完整性检查。
- [压力测试](../scripts/verify/TidalBenchmarks.cs) 各注入 30 次高负载、高温、传感器故障、内存压力、I/O 压力、节电与前台抢占。使用默认 250 ms 采样，测试冷却期缩短为 50 ms，前台优先窗口为 750 ms。停发 P95 不超过 1 秒，在途退出 P95 不超过 2 秒，前台耗时 P95 相对空闲增幅不超过 10%。默认 5 秒冷却的迟滞行为另用可控时钟覆盖。请在编译、浏览器和向量基准结束后单独运行。

## 相册本地向量基准

在 Linux 仓库根目录运行，先导出 SDK。使用临时私库，单个测试按 400、10,000、100,000 个候选分别运行。大样本仅用于隔离验证计算和存储层，未扩大目录授权或文件扫描上限。

```bash
dotnet restore apps/mistyberry-photos/tests --locked-mode
MISTYBERRY_PHOTO_BENCHMARK=1 dotnet test apps/mistyberry-photos/tests -c Release --no-restore \
  --filter FullyQualifiedName~VectorBenchmarks --logger 'console;verbosity=detailed'
```

[基准程序](../apps/mistyberry-photos/benchmarks/VectorBenchmarks.cs) 用种子 42 构造 768 维向量，输出原始向量编码摘要。逐次核对授权候选集、标量 Top-20 排名和分数。分别禁用缓存、使用 60 MiB 上限、使用每次查询前清空的 2 MiB 小缓存。每组先运行 3 次，再采样 30 次。首查只保证应用块池为空，不清操作系统页缓存。延迟以毫秒计，含可见清单映射、SQLite 查询和排序，不含文件扫描、IPC 和推理。分配量是测试进程的托管分配增量，RSS 为进程累计峰值，物理读取量取自 `/proc/self/io`。测试通过仅证明正确性与块池上限，耗时和分配量须另行对照预算。

10 万候选、60 MiB 缓存组断言热查 P95 不超过 300 ms、托管分配 P95 不超过 16 MiB。基准不计入模型、桌面和跨包目录扫描时间。物理读数来自 Linux `/proc/self/io`，临时目录位于内存盘时不可据此推断冷盘延迟。

## Wave 2 补充验收（Playwright 与真实中文 ONNX 向量）

```bash
# 端侧中文 ONNX 文本向量与 Wave 2 治理单测
dotnet test tests/MistyBerry.Kernel.Tests/MistyBerry.Kernel.Tests.csproj -c Release \
  --filter "FullyQualifiedName~LocalTextEmbeddingTests|FullyQualifiedName~Wave2GovernanceAndPulseTests"

# 桌面通知中心与治理中心/伴生浮层 E2E
cd web && MISTYBERRY_TEST_CHROME=/usr/bin/google-chrome \
  pnpm exec playwright test tests/notifications.spec.ts tests/governance-and-companion.spec.ts --workers=1

# Forge 无网构建与未签名产物导出校验
bash scripts/verify/forge-sandbox-verify.sh --build-source apps/mistyberry-devkit --stage-out /tmp/forge-stage-check
```

- `LocalTextEmbeddingTests` 在 `/var/lib/mistyberry-os/models/bge-small-zh-v1.5/manifest.json` 存在时执行真实 `bge-small-zh-v1.5` 推理并断言 512 维单位向量与中文语义区分度；若 CI 环境未部署模型目录，则安全跳过真实权重用例并保留错误码断言。
- 以下项目仍需在真实目标硬件与授权数据环境下单独执行人工验收，**不得以合成数据或隔离单测替代**：真实多盘 SMART/拔盘与物理断电故障矩阵、经授权的 >=500 张家庭照片真实图库检索召回与隐私误杀率评估。

## MistyBerry Agent 工作区交互验收

按[七阶段计划](ai-roadmap.md)核对以下场景。生产账号、外部 OAuth 和真实模型费用单独验收。

| 范围 | 操作与预期 |
| --- | --- |
| 模型网关 | 逻辑模型缺少图片理解时拒绝图片。启用后，上游收到结构化内容。核对结束用量、流断开、失败及唯一终态。 |
| 原生 CLI | 使用测试进程经真实内核和 Runtime 交换 ACP 与 App Server 帧。核对目录过滤、历史重放、分叉、单次审批、重复响应、断线清理和升级互斥。 |
| 跨平台同步 | 运行 Runtime 和 AI 配置的测试，核对写入、撤回、过期、账号不符、外部修改阻断和复核后无差异。 |
| 上下文 | 运行 Agent 套接字测试，覆盖多片续传、哈希、图片、文档、代码、摘录、工作区隔离、重新打开、撤销和队首版本失效。主区和侧聊分别核对草稿、删除和发送。 |
| 页面验证 | 检查无授权、重放、篡改、跨账号及跨会话拒绝。验证建议不能自动执行，修改需重审。检查步骤结果、截图、取消、清除摘要和切换工作区时的隔离。 |
| 项目和会话 | 两个窗口用相同版本提交，仅第一次成功。归档前处理队列，恢复后可继续发送。模拟进程重启，仅补一个中断终态。 |

在根目录完成锁定还原与 SDK 导出后，运行以下命令。测试使用隔离目录，避免改动真实 Codex 历史及账号配置。打包器也会检查源码目录。如果本地 `.local/` 含证书或私钥，请在不含这些文件的干净源码副本中验收，保留原文件和打包检查。

```bash
dotnet test tests/MistyBerry.Kernel.Tests -c Release --filter 'FullyQualifiedName~AiCliStreamTurnTests|FullyQualifiedName~AiRuntimeChatTests'
dotnet test apps/system/ai-runtime/tests -c Release
dotnet test apps/system/ai-settings/tests -c Release
export MISTYBERRY_STAGE_PARENT="$(mktemp -d)"
bash scripts/verify/verify-app.sh apps/mistyberry-agent/manifest.json
node apps/mistyberry-agent/tests/smoke.mjs "$MISTYBERRY_STAGE_PARENT/mistyberry-agent/server/linux-x64/mistyberry-agent-server"
```

- 在安装 Chromium 或 Chrome、Xvfb 和 Node.js 24 的隔离 Linux 环境中，运行下方的[浏览器测试](../apps/mistyberry-browser/tests/development-page.mjs)。该测试使用临时目录、模拟 SDK 和宿主调度、真实 Chrome 管道及本地页面。检查填写、点击、文本断言、拦截外站与 POST、密码框拒绝、悬停后元素替换及截图差异。生产现场另查真实隔离单元网络、资源上限和取消后目录回收。

```bash
pnpm --dir apps/mistyberry-browser/web install --frozen-lockfile --ignore-scripts
bash scripts/verify/verify-app.sh apps/mistyberry-browser/manifest.json
node apps/mistyberry-browser/tests/development-page.mjs "$MISTYBERRY_STAGE_PARENT/mistyberry-browser/server/linux-x64/mistyberry-browser-server"
```

- [内核联调](../tests/MistyBerry.Kernel.Tests/AiCliStreamTurnTests.cs)运行模拟 CLI 和真实 SDK 套接字，检查工作区边界、过期轮次、重复回答、原生中断、只读拒绝、可写审批、历史分叉和目录过滤。
- [原生应用冒烟](../apps/mistyberry-agent/tests/smoke.mjs)使用模拟网关及临时 Git 仓库，检查项目置顶版本、导入排重、确认与回答、跨账号拒绝、搜索和终态。浏览器另验断线补读、审批按钮、历史预览、MCP 选择器及项目过滤。
- 生产账号登录、真实服务副作用、外网权限、真实三源桌面以及升级回退需在获授权的独立环境验收。

### 第四阶段附件交互验收

1. 在主区与侧聊分别点击附件按钮，确认只打开系统文件选择器。取消后保留原草稿。再分别拖放文件、粘贴截图和粘贴普通文本，确认只有文件会触发上传。
2. 混选 PNG 和 UTF-8 文本，确认输入框直接出现缩略图和文件名，无需手动上传、预览或确认。上传期间可继续编辑草稿。核对模型在发送前没有收到请求，发送后同时收到图片和文本。
3. 模拟分片失败、重试、移除和切换会话。确认失败时不会悄悄丢弃附件发送，已移除文件不会被迟到的回调加回。检查长文档及归档内多条目的行内选择。
4. 核对模型图片能力、附件数量和文本总量。API 直连中粘贴普通文字不变，拖放文件不能触发上传或浏览器跳转。覆盖窄侧栏、明暗主题、键盘和纯 HTTP。

### 模型会话与跨应用入口

- 检查冒烟中直连首轮、队列派发、异常工具调用和重启后的策略。验证缺少前台身份、跨账号、重复领取和取消后领取都不会启动新的计费调用。编程助手应展示与实际发送一致的指令，跳过已中断的回复，超限时仅保留完整轮次。
- 用隔离账号启用 Runtime、AI 配置与 Agent，设置有效调用预算，在回环地址配置记录请求的测试供应商。绑定临时 Git 项目并选 API 直连。输入两段首尾带空白的不同文本，确认供应商每次只收到本轮一条用户消息且没有工具定义。切换编程助手后应新建会话，关闭工具也要有编程指令。不要用真实密钥录制请求。
- 在输入区逐项打开 Skill、MCP、同步及认证，检查打开的页面。仅打开管理页不应触发配置写入。模型直连需要前台执行请求，不能仅依据模拟网关放行判断真实账号与预算可用。

### 新引擎离线联测

使用 Linux x64、Bubblewrap、Python 3 和可执行的 Node。将 `MISTYBERRY_AI_RUNTIME_STAGE` 指向已通过 `verify-app.sh` 的 Runtime 单包目录。另备受信版本的 OpenCode 原生程序、Cursor 官方 CLI 完整发行目录和独立 npm 项目安装的 `@deepseek-ai/dsh`。以下路径均为示例，替换成对应的绝对路径。不要把含用户配置的目录当作程序目录挂载。

```bash
export MISTYBERRY_AI_RUNTIME_STAGE=/path/to/stage/ai-runtime
export MISTYBERRY_OPENCODE_CLI=/path/to/opencode
export MISTYBERRY_CURSOR_CLI=/path/to/dist-package/cursor-agent
export MISTYBERRY_DSH_NODE=/path/to/node
export MISTYBERRY_DSH_NODE_MODULES=/path/to/isolated-dsh/node_modules
bash scripts/verify/ai-acp-engines.sh
dotnet test tests/MistyBerry.Kernel.Tests -c Release --filter 'FullyQualifiedName~AiCli|FullyQualifiedName~AiRuntimeChatTests'
```

[脚本](../scripts/verify/ai-acp-engines.sh)创建临时主目录，清空环境并隔离网络。[测试程序](../scripts/verify/ai-acp-engines.mjs)使用一次性实例令牌连接原生 Runtime，转发 ACP 帧。核对三个目标的 Skill、MCP 写入与撤回、OpenCode 命令发现、DeepSeek Harness 的 MCP 参数、两轮请求和重启 CLI 后的上下文。再核对 OpenCode 历史回放和分叉、DeepSeek Harness 仅关联历史。Cursor 验证握手和无凭据时的拒绝。内核用例另用可控 CLI 测试审批归属、中断终态、历史工作区过滤、用量归属与配置回读。

在 `apps/system/ai-settings/web` 执行 `pnpm run build` 后，到 `web` 执行 `MISTYBERRY_TEST_WEB_SERVER_COMMAND="pnpm run dev" pnpm run test:browser ai-settings-runtime.spec.ts --workers=1`。确认五个同步目标均需手动勾选、平台变体与登录指引正确，预览过期不会写入。

2027-01-01 第六阶段候选在 Linux x64 通过 Runtime 30 项、AI 配置后端 9 项和前端 41 项、Agent 前端 413 项、桌面工作区 1023 项、SDK 构建 4 项和 AI 配置浏览器 3 项测试。三个应用的 Native AOT 构建、包结构和无网沙箱校验通过。Agent 套接字冒烟在隔离临时盘通过。版本及账号验证范围见[路线图](ai-roadmap.md#第六阶段的引擎接入)。

内核全量测试在共享磁盘运行时出现事件总线时延超限和候选路由取消。复验保持原断言，使用 Bubblewrap 临时挂载 `/tmp` 运行 273 项，另在宿主运行需单独创建 Bubblewrap 命名空间的 `CleanroomBubblewrapIsolatesRealHomeAndEnforcesReadOnlyWorkspace`，合计 274 项通过。事件总线与候选路由的 5 项用例在宿主单独复测也通过。真实厂商推理、OAuth、付费与整机发布验收另计。

### 编程助手与团队验收

[Agent 1.13.0](../apps/mistyberry-agent/README.md#编程助手的补丁与测试) 在第六阶段基础上单独升级。先发布本机内核与打包器，按上方流程用 `verify-app.sh` 构建 Agent 和 Runtime。设置两个互相独立的目录。

- `PREVIOUS_STAGE` 指向保存的第六阶段候选父目录。套接字冒烟校验的旧版固定为 Agent 1.12.0。
- `MISTYBERRY_STAGE_PARENT` 指向包含 Agent 1.13.0 和 Runtime 1.4.0 的新候选父目录。若仅构建了 Agent，可改用第六阶段已核验的 Runtime 1.4.0 目录。

```bash
export MISTYBERRY_AGENT_STAGE="$MISTYBERRY_STAGE_PARENT/mistyberry-agent"
export MISTYBERRY_AGENT_BASELINE_STAGE="$PREVIOUS_STAGE/mistyberry-agent"
export MISTYBERRY_AI_RUNTIME_STAGE="$MISTYBERRY_STAGE_PARENT/ai-runtime"
export MISTYBERRY_AGENT_BASELINE="$MISTYBERRY_AGENT_BASELINE_STAGE/server/linux-x64/mistyberry-agent-server"
node apps/mistyberry-agent/tests/smoke.mjs "$MISTYBERRY_AGENT_STAGE/server/linux-x64/mistyberry-agent-server"
bash scripts/verify/agent-harness-native.sh
```

- [原生套接字用例](../apps/mistyberry-agent/tests/smoke.mjs)在临时目录内启动新旧 Agent 后端，使用模拟 SDK。[编程与团队用例](../apps/mistyberry-agent/tests/harness.mjs)执行本机 Git、Python、Node 与 Bubblewrap。核对仅本轮排除历史、审批后历史保留、越权与重放、写入前文件变化、测试副本变更、输出拒绝和仅退出码、模型次数上限。核对同请求并发受理、目标到期前拒绝派发、团队前置依赖及暂停、同路径冲突、快进预览过期、分支合并和旧票拒绝。使用允许创建用户命名空间的非特权账号直接运行，隔离测试自身再创建沙箱。
- [原生安装演练](../scripts/verify/agent-harness-native.sh)在独立网络和空白主目录内生成一次性发布者、账号和模型路由。真实内核验签安装，读取旧会话。通过登录态应用代理和真实 Runtime 访问回环模型，核对用量、轮次限额、读取、差异确认与租约写入。停用后恢复备份、检查数据库完整性、重新安装旧包并核对会话游标。临时账户和密钥随沙箱释放。
- 另用提交 `a30920d` 的 Agent 1.11.0 验证跨阶段升级。将 `MISTYBERRY_AGENT_BASELINE_STAGE` 指向该版本的单包目录，只运行 `bash scripts/verify/agent-harness-native.sh`。1.11.0 和 1.12.0 分别升级到 1.13.0、恢复备份并回退均通过。该演练使用已更新的内核和 Runtime，只覆盖 Agent 安装与数据恢复。
- 2027-01-01 Linux x64 验收通过。Agent 前端 44 个文件共 413 项测试，锁定还原、类型检查、lint、Native AOT、源码及候选结构检查、无网校验、原生套接字和安装回退演练通过。内核 CLI、Runtime 断连和系统包更新回退 3 项、受控安装 8 项、Runtime 30 项回归通过。四项 C# 门禁通过。
- 合并前从干净工作树复核。桌面工作区 1023 项、工程 40 项、SDK 4 项、打包 20 项、AI 配置浏览器 3 项通过。34 个前端的桌面 SDK 版本和归档校验通过。内核首次测试出现本地向量进程内存超限，复测时另有共享磁盘上的时延和请求过期问题。独立复测真实 ONNX 用例通过。沿用第六阶段的临时盘方法运行 273 项，需单独创建隔离环境的用例在宿主运行，合计 274 项通过。宿主另跑 AI CLI 与 Runtime 对话 7 项通过。
- 生产验收另按[部署手册](deployment.md#第七阶段-agent-升级)执行。逐个记录真实供应商、登录及同账号撤权、调用费用、项目所属用户、隔离依赖、备份校验值和回退版本。仅在授权环境使用实际模型。本次未对生产主机和外部账号执行这些操作。

## AI 配置的本机管理

使用非 root Linux 身份，在完成根项目构建、原生发布和桌面 SDK 准备后，从仓库根目录执行。先将 `MISTYBERRY_AI_SETTINGS_BASELINE_STAGE` 设为已复核的旧版 AI 配置单包目录。浏览器测试依赖已构建的 AI 试验场与调用记录应用。

```bash
bash scripts/sdk/export-sdk-artifacts.sh --nuget-only
export MISTYBERRY_STAGE_PARENT="$(mktemp -d)"
for app in ai-runtime ai-settings; do
  bash scripts/verify/verify-app.sh "apps/system/$app/manifest.json"
done
export MISTYBERRY_AI_SETTINGS_STAGE="$MISTYBERRY_STAGE_PARENT/ai-settings"
bash scripts/verify/ai-settings-native.sh
export MISTYBERRY_DESKTOP_PORT=25785 MISTYBERRY_TEST_BASE_URL=http://127.0.0.1:25785
export MISTYBERRY_TEST_WEB_SERVER_COMMAND="pnpm run dev"
(cd web && pnpm run test:browser ai-settings-runtime.spec.ts ai-budgets.spec.ts --workers=1)
```

[原生脚本](../scripts/verify/ai-settings-native.sh)使用临时发布者和无网账号目录，验证从纯前端版升级、清单版本、一次确认、双端落盘、能力撤销及出厂回退。[浏览器测试](../web/tests/ai-settings-runtime.spec.ts)使用实际应用构建产物和模拟服务，覆盖平台变体、地址校验、移除提示、重复审核、英文暗色界面及只读状态。真实外部认证和服务调用另行验收。

可将 `MISTYBERRY_KERNEL_DIR` 指向待验收的原生内核发布目录。在临时环境中对照以下结果，再按[部署手册](deployment.md#ai-配置-120-升级与回退)决定是否开放升级。

| 检查项 | 预期结果 |
| --- | --- |
| 桌面目录 | 1.1.4 的纯前端入口升级后保留 `ai.settings/read` 及可选的 `ai.settings/edit`、`ai.model/read`，并出现 `mbpkgBackend=true`。权限数组为空时停止上架。 |
| 技能和 MCP | 保存通用正文、agy 专用正文和测试服务，预览前后平台文件不变。确认同步后两端正文各自正确，服务地址相同，再次预览无变更。 |
| 授权与冲突 | 撤销编辑授权后保存被拒绝。过期版本、重复提交或预览后修改文件均不得覆盖原内容。 |
| 回退 | 恢复纯前端包后入口仍能打开，已同步的主目录文件保持不变。 |

以下为当前 AI 配置 1.4.1 的模拟账号界面。引擎详情可通过「引擎管理 → 配置引擎」访问，跨平台同步可在确认前同时查看两个平台的文件变化。旧版本截图保留在 Git 历史中。

| 本机 CLI 引擎 | 跨平台同步 |
| --- | --- |
| ![引擎列表和账号级扩展](screenshots/ai-settings-engines.png) | ![跨平台同步预览](screenshots/ai-settings-sync.png) |
