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
dotnet restore HarborOS.slnx --locked-mode
dotnet build HarborOS.slnx -c Release --no-restore
dotnet test HarborOS.slnx -c Release --no-build
dotnet publish kernel/Harbor.Kernel/Harbor.Kernel.csproj -c Release -r linux-x64 --no-restore
dotnet publish kernel/Harbor.HostAgent/Harbor.HostAgent.csproj -c Release -r linux-x64 --no-restore
dotnet publish sdk/Harbor.Packager/Harbor.Packager.csproj -c Release -r linux-x64 --no-restore
```

根解决方案不包含独立应用测试。先准备匹配锁文件的 SDK 制品，在 Bash 中运行以下补查。无匹配工程、测试数为零、构建警告及测试失败均不得计作通过。检查每个测试程序集的摘要与跳过原因。

```bash
(
  set -euo pipefail
  shopt -s nullglob
  projects=(apps/system/*/tests/*.csproj apps/harbor-*/tests/*.csproj)
  (( ${#projects[@]} > 0 )) || exit 1
  for project in "${projects[@]}"; do
    dotnet restore "$project" --locked-mode
    dotnet test "$project" -c Release --no-restore
  done
)
```

## 前端与系统包

在 `web/` 运行[工程手册](engineering.md)列出的工作区命令。`pnpm test` 仅覆盖 [Vitest 配置](../web/vitest.config.ts)中的路径，浏览器测试使用 `pnpm test:browser` 并按 [Playwright 配置](../web/playwright.config.ts)准备环境。独立应用在各自 `web/` 下执行冻结安装和该包定义的 lint、typecheck、test、build。无测试文件时单列缺口。

`modules:check` 仍用于历史目录。完成 SDK 导出后，在根目录运行 `node web/scripts/check-packages.mjs`。它将正式系统包与内核白名单逐一核对，检查独立应用集合、源码边界和全部应用的桌面 SDK 归档字节。新增应用同步更新清单和[能力基线](../scripts/verify/system-package-policy.json)，变更必须经过独立评审。

`bash scripts/verify/verify-harbor-os.sh` 串联根门禁、独立工程、候选构建与无网检查。默认串行，资源充足时设置 `HARBOR_VERIFY_JOBS` 为正整数。默认只收集浏览器用例，设置 `HARBOR_VERIFY_BROWSER=1` 后在隔离的 Shell 夹具下实跑字典、动画、按钮对比度及临时密码键盘回退。该组使用本地模拟接口，不能代替真实三源和完整的端到端测试。默认清除临时候选目录，设置 `HARBOR_CANDIDATE_DIR` 为尚不存在的绝对路径可保留本批候选，供签名前核对。

发布时再核对每个已验签归档的 ID、版本、目标平台与同次构建清单，拒绝缺失、重复、多余或旧版本混入。检查完整发布集合，增量发版须记录未替换包沿用的版本。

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
- 在隔离构建环境执行 `bash scripts/verify/verify-harbor-os.sh`。该脚本会替换构建输出、导出 SDK 并调用应用构建脚本。它没有涵盖上述全部检查，按独立包名和进程退出码核验结果。
- 依据[打包规范](packaging.md)分别核验无网静态报告、签名、生命周期与实际运行，按[部署手册](deployment.md)记录回退点。涉及外部系统或硬件的步骤若无法执行，明确标为未验证并说明上线前置条件。

## 相册原生双进程验收

在隔离的 Linux 测试账号下运行。先按上文完成 SDK 导出，测试账号需要可写主目录。测试只在随机新建的目录中操作文件。下列命令直接使用已审核的本地候选二进制，勿传入不受信任的目录。

```bash
export HARBOR_STAGE_PARENT="$(mktemp -d)"
bash scripts/verify/verify-app.sh apps/system/local-files/manifest.json
bash scripts/verify/verify-app.sh apps/harbor-photos/manifest.json
HARBOR_PHOTO_TEST_STAGE="$HARBOR_STAGE_PARENT" HARBOR_PHOTO_TEST_IDLE=1 \
  dotnet test tests/Harbor.Kernel.Tests -c Release --no-restore \
  --filter FullyQualifiedName~NativePhotoDirectoryRoundTrip
```

[集成用例](../scripts/verify/PhotosIntegration.cs) 将文件服务登记到隔离内核，生成临时发布者、签名安装相册、申请目录委托，并在首次访问相册接口前检查后台回执。长测额外等待 305 秒后终止测试相册进程，再改名、删除、移出根、增加重复内容和隐藏目录，检查新进程在首次请求前的处理回执。交付测试在文件包已响应但内核尚未转发时撤权，要求响应 403 且正文为空。最后核验中文与全文查询、隐私标记、授权事件、撤权清理、重授权后旧代次拒绝、禁用停机和卸载后原件留存。相册库测试还会添加两个目录，检查同名文件、同名子目录、统一分页、隐私标记、移除单个来源和停用后普通文件访问。省略 `HARBOR_PHOTO_TEST_IDLE` 可跑快速链路。根解决方案的默认测试不包含该原生候选联调。

### 相册浏览、归类和共享

上述原生用例还会用签名相册建立手动相册、提交分类，用三个独立在途身份验证发布、读取、隐私标记和撤回。接收人能凭共享标识读取原件，无法直接使用发送人的目录授权。第三人即使持有共享标识也必须收到 403。测试不需要真实用户数据。

- 运行 `dotnet test apps/harbor-photos/tests -c Release`，验证同一原件加入两本相册、移除成员、人物向量分组、命名传播、跨账号拒绝、重复分析和清理。文件服务测试验证视频尾片、越界、隐私标记与版本变化。
- 在 `apps/harbor-photos/web` 运行 `pnpm run test` 验证色调分类、GPS 读入与分组、空相册和多相册引用。
- 用含子目录 PNG 的目录只授权索引。时间线须显示锁标记，点开应说明原件权限，不能请求预览或原件。点击重新授权须定位原目录，取消后仍受限。显式勾选原件读取后，检查新授权对应的缩略图和查看器。另测小图授权、超过 128 MiB 的文件和失效共享，不能借重新授权入口扩大权限。
- 浏览器验收用获准的合照、含位置的照片和短视频。检查中英文和明暗主题、560 × 420 窗口、播放、创建相册、多选、智能分类取消与命名、两侧共享和撤回。核对本地 CPU 推理无外部网络请求，关闭位置选项后不生成新地点，清除分类后手动相册仍在。单独记录使用模拟桥或真实应用包的范围。

#### 0.4.1 左侧导航

- 在 560 × 420 暗色和 1120 × 710 浅色窗口检查中英文界面。左上按照片、相册、共享排列，左下按后台索引与缓存、刷新、相册目录排列。六个图标都有可访问名称和悬停提示，Tab 顺序与视觉一致，Enter 可激活，选中入口提供当前页状态。
- 在双目录万条时间线切换日、月、年，滚动到底部。只有内容区滚动，导航位置不变，无横向溢出。依次打开设置、刷新、目录管理，关闭弹窗后可继续操作。共享页在右侧切换收发，复测动态发布与撤回。
- 记录模拟桌面桥和实际安装包的验证范围。以 0.4.0 清单为基线核对权限差异为零。真机性能和人物专项另见[相册计划](harbor-photos.md)。

#### 0.4.0 媒体与持续整理

- 构建机准备 FFmpeg 和 Node.js 18 以上版本。上述原生用例在临时目录等待无人浏览时的缩略图和场景计算，使用同一播放引用读取 150 MiB 稀疏 MP4 的首尾字节，再用三个在途身份检查动态成员增删和撤权。此处的模拟包管理器只负责依赖登记，解码和分类运行真实进程。
- 额外设置 `HARBOR_PHOTO_TEST_VOLUME=1`，在两个测试目录各写入 5,000 个 JPEG 文件，暂停媒体派生后通过真实授权逐页核对可见引用。相册单测另外覆盖同时间戳、收藏与标签、重开数据库后恢复、人物拆分与合并、超大偏移和非法 Range。
- 桌面回归使用可播放的大视频。拖到末尾应能继续解码，定位请求返回 206。日、月、年首屏只读取时间线页和可见范围的小图，滚动至最后一项时挂载量仍由窗口大小决定。核对按账号时区跨日、原图按钮、关闭分类和隐私标记对已缓存预览的影响。
- 先给接收人发布空手动相册，加入和移出一张照片，再按接收人撤权。检查直接访问旧引用被拒绝，静态发布独立。条件相册用路径、标签和 `★` 组合筛选，改变收藏后应同步进出。

### 应用文件库联调

沿用上文包含文件管理与相册的临时目录，加入两个已审查的开发应用候选。测试以临时登记方式接入开发应用，签名安装相册。检查空库、真实主目录、共享工作区去重、单个应用停用及收回库访问能力。Agent 冒烟测试使用临时 Git 仓库和模拟 SDK 验证工作树和账号隔离。

```bash
bash scripts/verify/verify-app.sh apps/harbor-code/manifest.json
bash scripts/verify/verify-app.sh apps/harbor-agent/manifest.json
HARBOR_PHOTO_TEST_STAGE="$HARBOR_STAGE_PARENT" HARBOR_LIBRARY_TEST=1 \
  dotnet test tests/Harbor.Kernel.Tests -c Release --no-restore \
  --filter FullyQualifiedName~NativePhotoDirectoryRoundTrip
node apps/harbor-agent/tests/smoke.mjs "$HARBOR_STAGE_PARENT/harbor-agent/server/linux-x64/harbor-agent-server"
```

## 断网安装、故障恢复与压力门禁

在 Linux 仓库根目录先完成锁定还原与 SDK 导出。使用没有生产密钥的隔离测试账号，需要 `bwrap`、`strace`、`ip`、`curl`、`sqlite3`、`jq`、`procps` 和可用的用户命名空间。候选目录只接受已审查的本机产物。

```bash
export HARBOR_CANDIDATE_DIR="$(mktemp -d)/candidates"
HARBOR_VERIFY_BROWSER=1 HARBOR_VERIFY_JOBS=4 bash scripts/verify/verify-harbor-os.sh
probe="$(mktemp -d)"
export HARBOR_SDK_DIR="$PWD/.artifacts/sdk"
cli="$PWD/sdk/Harbor.Packager/bin/Release/net11.0/linux-x64/publish/harbor-packager"
"$cli" new photo-probe --dir "$probe/photo-probe" --headless --daemon
dotnet restore "$probe/photo-probe/server" -r linux-x64 --use-lock-file
mkdir "$probe/stage"
HARBOR_STAGE_PARENT="$probe/stage" bash scripts/verify/verify-app.sh "$probe/photo-probe/manifest.json"
HARBOR_OFFLINE_PROBE="$probe/stage/photo-probe" HARBOR_OFFLINE_STAGE="$HARBOR_CANDIDATE_DIR" \
  bash scripts/verify/offline-install.sh
bash scripts/verify/photo-crashes.sh
HARBOR_TIDAL_BENCHMARK=1 dotnet test tests/Harbor.Kernel.Tests -c Release --no-restore \
  --filter FullyQualifiedName~TidalBenchmarks --logger 'console;verbosity=detailed'
```

- [离线安装](../scripts/verify/offline-install.sh) 在独立网络和数据目录用临时密钥签名 22 个系统包。[原生引导](../scripts/verify/offline-native-boot.sh) 启动两次发布内核，通过回环 HTTP 校验就绪状态和桌面首页，再由测试宿主复核幂等播种与备份恢复。设置 `HARBOR_OFFLINE_PROBE` 后还会经 HTTP 安装无窗口包、检查桌面隐藏、重启自动拉起、改变清单版本升级及回退、禁用并卸载。保留清单、依赖、摘要和 `connect/execve` 记录。宿主的只读依赖已预装。该测试不启动真实 HostAgent，不执行宿主 APT 变更，未覆盖整机断电。
- [故障矩阵](../scripts/verify/photo-crashes.sh) 在独立 4 MiB 临时盘内分别中断私库升级、入队前后、领取后、提交后、模型切换前后，并以真实 `SQLITE_FULL` 检查回滚。每个阶段都必须由新进程恢复并通过完整性检查。
- [压力测试](../scripts/verify/TidalBenchmarks.cs) 各注入 30 次高负载、高温、传感器故障与前台抢占。使用默认 250 ms 采样，测试冷却期缩短为 50 ms，前台优先窗口为 750 ms。停发 P95 不超过 1 秒，在途退出 P95 不超过 2 秒，前台耗时 P95 相对空闲增幅不超过 10%。默认 5 秒冷却的迟滞行为另用可控时钟覆盖。请在编译、浏览器和向量基准结束后单独运行。

## 相册本地向量基准

在 Linux 仓库根目录运行，先导出 SDK。使用临时私库，单个测试按 400、10,000、100,000 个候选分别运行。大样本仅用于隔离验证计算和存储层，未扩大目录授权或文件扫描上限。

```bash
dotnet restore apps/harbor-photos/tests --locked-mode
HARBOR_PHOTO_BENCHMARK=1 dotnet test apps/harbor-photos/tests -c Release --no-restore \
  --filter FullyQualifiedName~VectorBenchmarks --logger 'console;verbosity=detailed'
```

[基准程序](../apps/harbor-photos/benchmarks/VectorBenchmarks.cs) 用种子 42 构造 768 维向量，输出原始向量编码摘要。逐次核对授权候选集、标量 Top-20 排名和分数。分别禁用缓存、使用 60 MiB 上限、使用每次查询前清空的 2 MiB 小缓存。每组先运行 3 次，再采样 30 次。首查只保证应用块池为空，不清操作系统页缓存。延迟以毫秒计，含可见清单映射、SQLite 查询和排序，不含文件扫描、IPC 和推理。分配量是测试进程的托管分配增量，RSS 为进程累计峰值，物理读取量取自 `/proc/self/io`。测试通过仅证明正确性与块池上限，耗时和分配量须另行对照预算。

10 万候选、60 MiB 缓存组断言热查 P95 不超过 300 ms、托管分配 P95 不超过 16 MiB。基准不计入模型、桌面和跨包目录扫描时间。物理读数来自 Linux `/proc/self/io`，临时目录位于内存盘时不可据此推断冷盘延迟。
