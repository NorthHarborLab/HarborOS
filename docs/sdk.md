# SDK 契约与版本管理

[独立身份基线](adr/0074-mistyberry-identities.md) 要求全新安装。下文的版本兼容矩阵仅适用于本基线之后的版本。

## 区分制品

| 契约 | 定义位置 | 消费方 | 发布依据 |
| --- | --- | --- | --- |
| `@mistyberry/desktop-sdk` | [公开导出](../web/packages/module-sdk/package.json) | 独立前端 | 当前基线 `3.0.0`（`.artifacts/sdk/npm/mistyberry-desktop-sdk-3.0.0.tgz`），复制到应用 `web/vendor/` 后由 `pnpm-lock.yaml` 锁定 |
| `MistyBerry.AppSdk` | [SDK 工程](../sdk/MistyBerry.AppSdk/) | 独立后端 | 当前基线 `1.1.1`（`.artifacts/sdk/nuget/MistyBerry.AppSdk.1.1.1.nupkg`）及 `packages.lock.json` |
| `MistyBerry.Sqlite` | [SQLite 访问层](../kernel/MistyBerry.Sqlite/) | 内核与带私库的独立后端 | 当前基线 `0.3.0`，唯一允许实例化 `SqliteConnection` / `SqliteCommand` 的写门控制品 |
| `MistyBerry.Vector` | [向量计算](../sdk/MistyBerry.Vector/) | 相册等本机计算后端 | 当前基线 `0.2.0`，只提供定长小端 Float32 计算，持久化归应用 |
| `MistyBerry.Inference` | [推理进程池](../sdk/MistyBerry.Inference/) | 相册与本机 CPU 推理后端 | 当前基线 `0.3.0`，按账号与用途隔离进程树并强制物理内存硬上限 |
| `MistyBerry.AiRuntime.Management` | [引擎与本机同步](../apps/system/ai-runtime/management/) | AI 配置与 Agent 后端 | 当前基线 `2.0.0`，以 NuGet 锁定，适用范围见 [AI 服务兼容性](#ai-服务兼容性) |
| 应用清单 | [MistyBerryPackageManifest](../sdk/MistyBerry.AppSdk/MistyBerryPackageManifest.cs) | Packager、内核、应用 | `manifest.json`（`schemaVersion: 1`，Schema 见 `docs/schemas/manifest.schema.json`）与应用 `version` |
| UDS、HTTP、事件与工具 | [后端客户端](../sdk/MistyBerry.AppSdk/MistyBerryKernelSdkClient.cs)、[桌面协议](../web/packages/contracts/) | 内核、Shell、应用 | 对外路径、字段、权限、错误码和行为的兼容性测试 |

应用版本、清单格式、SDK 版本与内核版本独立演进。禁止把 `@desktop/*`、工作区链接或 SDK 源代码路径泄露到交付包中。

## 1.1.1 逐轮回执

自 1.1 起，`MistyBerrySdkAiStreamChunk` 和 `MistyBerrySdkAiCliTurnEvent` 的成功终帧可以包含可选的 `CostDecimal`。值为非负十进制美元字符串，显式的 `"0"` 表示零，缺失、空值和无效值均按未知处理。API 采用本轮结算额。CLI 只接受本轮用量中的 `costUsd` 或 `cost_usd`，不得用订阅总价、预占或会话累计值补齐。调用方仍须处理旧帧。1.1.1 修正了模拟客户端的单行 SSE 编码，并允许配置测试模型目录。

`agent.tasks.create` 与 `agent.tasks.status` 的结果可带 `engine`、`promptTokens`、`completionTokens` 和 `costDecimal`。交付后 30 分钟内重新查询已授权的只读任务可返回 `comparison`，取值为 `changed` 或 `unchanged`。缺失时不推断工作区未变化。见 [ADR 0075](adr/0075-mind-dispatch-receipts.md)。

## 版本规则

- SDK 遵循 [SemVer 2.0.0](https://semver.org/lang/zh-CN/)。稳定版的不兼容变更升主版本，兼容新增升次版本，兼容修复升补丁版本。`0.x` 阶段也必须记录破坏性变更，建议升次版本并同步迁移。开发制品用唯一预发布版本，例如 `0.2.0-dev.7`。
- 已发布的同名同版本内容不可变。校验摘要不符时停止，核查来源、构建输入与版本。禁止通过删除锁文件、覆盖已发布包或清空共享缓存来接受未知内容。
- 新字段优先可选，并定义省略、空值和默认值。删除或重命名、缩小取值范围、更改权限或错误语义、改变事件顺序保证前，应先提供迁移文档和弃用期。安全修复需提前中止旧行为时记录影响与替代方案，禁止兼容性降权。
- 错误响应使用稳定 `code` 和本地化 `message`，客户端仅依赖机器码。对写接口注明重复提交行为、超时、取消和并发版本冲突。新增能力由清单显式声明并经审批，升级不得自动扩大授权。

## 开发制品 0.2.0-dev.4

MistyBerry Agent 1.1.0 使用 `MistyBerry.AppSdk 0.2.0-dev.4`。旧 `dev.3` 的 Agent 本地缓存与仓库源码导出件摘要不同，旧缓存缺少 `ResponseDrainTimeout = TimeSpan.Zero`。新版本从当前源码重新导出并锁定，保留旧归档，公开 API 和线协议保持不变。其他独立应用沿用各自锁定版本。

## 升级与验证

1. 对比公开 API、序列化上下文和线上协议。列出受影响应用、最低兼容内核与 SDK，并在[变更日志](../CHANGELOG.md)记录行为和迁移步骤。
2. 按[工程手册](engineering.md)构建制品，核对包内版本、来源提交与摘要。使用确切版本更新消费方，重新生成并审阅锁文件差异。
3. 至少验证下表适用的组合。每次发布填写实际版本号、验证命令和结果。未验证的组合不得宣称兼容。

| 内核 / Shell | 消费方 | 验收条件 |
| --- | --- | --- |
| 新版 | 仍受支持的上一版应用 | 缺少新增字段可用，既有授权、数据与错误语义保持一致 |
| 新版 | 新版应用 | 能力获批与拒绝路径、序列化、运行时调用及关闭清理通过 |
| 最低支持版本 | 新版应用 | 新能力明确降级或安装前报告不兼容，不得静默绕过检查 |
| 回退版本 | 升级后的数据与旧包 | 验证可读性，若不可逆则执行[恢复方案](deployment.md) |

前端在 `web/` 运行 `pnpm test:sdk`、`pnpm test:engineering`，另用实际锁定的归档独立类型检查和构建。后端执行锁定还原、受影响测试及 Native AOT 发布。静态类型检查不能替代真实 SDK 通信。

## 候选路由

[本地重排](adr/0049-local-rerank.md)使用 `rerank/local/local.lexical/1`。按标签进行 BM25 排序，返回命中编号的稳定子集。无交集时返回空集。调用方应保留未命中候选的相对顺序，交付前重新核权。主脑的 `card-order` 与试验场的 `playground` 需要分别授权。

[主脑只读派工](adr/0050-mind-readonly.md)限前台单次工具调用。不可子委托 `agent.tasks.create`。后台令牌绑定的标准批次与预算范围均为 `task:{appId}:{taskId}`，前缀只加一次。可选 `decision/local/local.wake/1` 仅接受 `soma-wake` 用途和有序候选 `notify`、`defer`，输入依次为普通提醒等级 1–3、最近五分钟有无提醒、燃值是否低于 25%。后两项取 0 或 1。须配置运行中任务、任务预算及允许委托的策略。不会提高权限或解除静音。

可选的[中文偏好范围分类器](offline-decision.md)使用同一 SDK 0.4.0。版本 1 为 FP32，版本 2 为 INT8。管理端渠道描述可返回 `purposes` 数组，缺省表示通用渠道。业务用途 `preference-scope` 只接收「仅本轮」「项目偏好」「待确认」的无重复子集。试验场使用 `playground`，不会继承其他应用策略。下方 `card-order` 样例仍由规则处理。

[ADR 0046](adr/0046-ai-capability-routing.md) 与 [MistyBerry.AppSdk 0.4.0 契约](../sdk/MistyBerry.AppSdk/AiCandidates.cs)适用于应用后端。使用 `WithCallerTrace` 或有效委托绑定身份，再调用 `RouteCandidatesAsync`。UDS 端点为 `POST /sdk/v1/ai/candidates`，要求已批准的 `ai.invoke`。旧版 SDK 仍走原接口。新版客户端遇到旧内核的 404 返回 `unsupported`。主脑单独更新锁文件，其他应用保留原归档与哈希，构建前应保留对应的历史 NuGet 包。

请求示例使用临时编号。同一业务请求保留同一 UUID。每次独立试验生成新 UUID。

`timeoutMs` 允许 50 至 30,000 毫秒，默认 2,000 毫秒。示例将时限缩短为 500 毫秒。策略查询、预算预占、派发和结果交付共用这一时限。若已结算但交付前发现请求过期，调用方收到 `expired`，账本保留已确认的费用并标记 `ai_expired`。此时应沿用原顺序，不能根据超时推断没有扣费。

```json
{
  "requestId": "58908213-b572-4c95-8152-b3e52f5f36e2",
  "capability": "decision",
  "purpose": "card-order",
  "query": "diff",
  "candidates": [{"id":"a","label":"board"},{"id":"b","label":"diff"}],
  "limit": 1,
  "localOnly": true,
  "maximumUsd": 0,
  "timeoutMs": 500
}
```

| 场景 | 调用方处理 |
| --- | --- |
| 匹配 `decision/local/local.exact/1` | `success` 返回 `["b"]`，仅可调整已核权候选的顺序。采用前复查来源，不能将选择当作操作许可 |
| 无候选、无策略、非唯一匹配 | 分别为 `empty`、`no_route`、`abstained`。不借用默认对话模型 |
| `rerank` | `success` 可返回空数组。返回 ID 必须属于原集合且不重复。最多 32 个候选，Decision 的上限为 1 |
| `invalid_response`、`revoked`、`expired` | 丢弃结果。授权变化或过期不抹去已产生的费用 |
| `duplicate`、`unconfirmed`、断连 | 不更换请求号重发。按账号、应用和请求号核对原账。已派发且费用未知的预占继续计入限额 |

策略按应用、账号、能力和用途匹配，固定最多三个渠道版本。显式委托还需要任务授权和任务预算。按顺序、成本、速度或质量选择，缺少可比较测量时保留配置顺序。仅本地、费用上限、预算与权限一起生效。不会在首选失效时自动切到收费备用渠道。派发前可跳过不可用项，一次请求至多实际派发一次。内置规则无渠道费，按次计量。可按需导入离线权重或[明确授权线上决策](online-decision.md)。线上渠道要求策略中的版本确认、外发许可和单次预占均有效。仅本地请求始终禁止外发。

新版 Shell 通过 `ai.routing.open` 让受支持的管理应用打开各自的侧栏操作。旧 Shell 不提供该入口。管理员可读取 `/api/system/ai/routing` 和 `/usage` 子路径。保存策略需提权，首次修订号为 0，冲突返回 409。试验场的 `POST /api/system/ai/routing/test?preview=1` 只解释策略和预计上限，不占额度或保证实际派发成功。实际运行去掉预览参数，仅能用当前管理员的 `ai-playground` 和 `playground` 用途。线上或非零费用上限另需提权。

## 显式身份与版本迁移

参见 [ADR 0002](adr/0002-request-and-release.md)。本轮候选版本为 MistyBerry.AppSdk 与 MistyBerry.Sqlite `0.2.0-dev.2`、桌面 SDK `1.1.0-dev.3`。旧版应用缺少在途标识时将无法调用用户级接口。先升级 SDK 和消费方，再切换代理。后台回调使用内核注册的任务凭据，不保留用户提权。非浏览器写请求也须显式提供目标管理源的 Origin。

独立前端通过 `@mistyberry/desktop-sdk` 使用 `createTranslator`、`desktopLocale`、`resolveDesktopTimeZone`、`createFallbackUuid` 和 `copyTextToClipboard`。使用 `bindModuleTheme` 订阅并在销毁时释放监听。剪贴板失败提供手动复制提示。UUID 回退仅用于请求关联，不可作令牌。归档哈希变更时更新版本、消费者的 vendor 文件与锁，并保留仍被使用的旧制品。

## 后台目录授权

桌面 SDK `1.1.0-dev.3` 起可调用 `client.dialogs.selectDirectory({ backgroundIndex: true })`。需要新版 Shell、内核、文件服务及应用能力 `service.local-files.sources`。系统选择器单独确认账号主目录内的目录及 30 天有效期。取消不签发。普通选择器返回的临时授权不能用于后台索引。后台目录对账只交付授权范围内的文件名、相对路径、版本与节点标识等元数据。选择器中的原件预览默认关闭，勾选后为本次授权设置 `preview` 和 `media`。此时仅允许在途用户读取受限照片和视频。另勾选后台媒体授权才会签发 `derive=true`，允许应用后台按版本读取媒体用于派生图与另行启用的本地分析。可单独选择大视频 `largeVideo=true`。两者均要求原件授权。重新选择会轮换代次，原代次的访问凭据和共享失效。相册仅在核实当前授权和文件一致后承接人工整理。智能分析和指定用户共享需在应用中单独操作。

浏览器用 `appBackend.createStreamTicket` 取得直连 URL。普通流票据只能使用一次。专用 `/_playback/` 路径的 GET 视频引用允许同会话在 30 分钟内多次请求同一路径并按 Range 定位。不可携带额外查询参数，重新登录或重启内核后须重新获取。详见 [ADR 0007](adr/0007-photo-library.md)。

通过 `MistyBerryKernelSdkClient.InvokeAppServiceAsync` 访问目标 `local-files` 的 `sources` 服务。应用实例凭据、在途身份和授权由内核核实，应用不能提供替代根路径。重复授权同一根会轮换代次。

| 方法与子路径 | 语义 |
| --- | --- |
| `GET grants` | 在途请求仅返回本人范围，应用后台对账返回该应用的有效委托。以当前清单为准 |
| `GET state` | 后台同步一次取得 `first`、`last` 和 `grants`。按事件水位提交完整清单和队列，较旧的回包不能恢复已撤销的委托 |
| `GET preview/{id}/{fingerprint}` | 仅限本人在途、已勾选预览的委托。文件包按指纹复核当前可见性、版本和文件头，最多 4 MiB 的 JPEG、PNG 或 WebP，禁止任意路径 |
| `GET media/{id}/{fingerprint}-info` 和 `GET media/{id}/{fingerprint}-{index}` | 额外要求 `media=true`。返回文件名、大小、类型或从 0 开始的 1 MiB 原件分片，默认最大 128 MiB。仅在 `largeVideo=true` 且格式验证为视频时允许更大的文件。每次检查来源、当前版本与隐私规则 |
| `POST check/{id}` | 提交 `{"keys":["文件指纹"]}`，每次最多 256 项，返回当前仍可见的版本供分页核权 |
| `POST collections`、`GET collections`、`DELETE collections/{id}` | 需共享能力。按 `collection`、`name`、`items`（来源与指纹）和本机用户名 `recipient` 发布。省略用户名同步该集合的全部接收人，空名称撤销整个集合。查询或按策略 ID 撤销仅限发布人 |
| `POST shares` 和 `GET shares` | 另需 `service.local-files.share`。提交 `{"source":"授权代次","key":"文件指纹","recipient":"用户名"}` 只读发布。通过 `GET shares/{sent或received}/{从零开始的页号}` 分页，步长 48，多取一项判断是否还有下一页。本人列表按收发角色返回凭据，不返回来源目录。接收人须启用本应用 |
| `GET shares/{id}` | 仅供持有共享能力的应用在当前账号会话中复核。单项返回版本引用 `guard` 及适用的条件相册凭据 `proof`。相册按当前普通可见范围复核后移除两者，禁止透传给接收端 |
| `POST shares/restrict` | 需要当前登录账号和共享能力，提交 `{"source":"授权代次","key":"版本指纹"}`。仅撤销当前应用和本人该版本的单项、集合成员和外链记录，幂等返回 204。保留原件和其他目录许可 |
| `GET shared/{id}/{part}` 和 `DELETE shares/{id}` | 同样要求共享能力。仅收发双方通过凭据读取 `info` 或分片，仅发送人可撤回。授权轮换、失效或撤回阻止后续交付 |
| `GET snapshot/{id}` | 读取第一批可见清单。文件服务按条目数和体积分页。版本标识与目录代次及权限分开处理 |
| `GET changes/{id}/{cursor}` | 初次用 `start`。若返回 `nextPage`，把它作为同一来源的临时续页游标，读到结束再提交最终 `cursor`。合并 `files` 和 `removed`，其中 `removed=null` 表示全量对账。失效时重新对账，不能把断页或离线当作删除 |
| `POST media-result/{id}` | 当前检索提供方在交付结果前核销一次引用。内核复核票据、双方软件和当前账号。成功无正文 |
| `DELETE grants/{id}` | 仅在途授权人可撤销。已不存在时重复调用无副作用 |

负载抢占时暂停并延后重试。文件遍历仍需检查整个授权根，游标用于减少传输及写入量。事件日志最多保留 65,536 条。轮询和 SSE 首次响应头 `X-MistyBerry-First-Event` 表示最早保留序号。游标过期返回 HTTP 410，重新读取权威快照后从保留窗口起点回放，按业务键去重。不要用事件代替授权核验。

`RunLowPriorityBatchAsync` 只在许可有效时调用工作器。内核按采样结果签发 800 毫秒许可，撤销、过期或失联应停止派发。工作器必须传递取消令牌，在短事务内提交结果并持久化游标。长时文件扫描由内核单独监视，最长 15 秒。

`SqliteDatabase.VisitAsync` 的行与 `VisitBlob` 的字节视图只在同步回调期间有效，跨回调保留数据须自行复制。相册用 `MistyBerry.Vector` 处理定长小端 Float32，按授权根代次、账号、用途和模型隔离检索。缓存和向量表均由应用管理。

### 在文件管理中注册库

在应用清单的 `services` 中为每个库声明独立服务。标识以 `library-` 开头，后跟 1 到 56 个 ASCII 字母、数字或连字符。使用 `service.files.libraries` 作为 `requiredCapability`。该能力由文件管理持有，提供方不需要申请它。按[应用注册文件库决策](adr/0005-file-libraries.md)，同一标识表示共享库，同名且标识不同的库独立显示。

```json
{
  "id": "library-development",
  "name": "开发",
  "pathPrefix": "/libraries/development",
  "requiredCapability": "service.files.libraries",
  "locales": {
    "zh-CN": { "name": "开发", "description": "本人的开发目录" },
    "en-US": { "name": "Development", "description": "Personal development folders" }
  }
}
```

提供者实现 `GET <pathPrefix>/roots`，对在途账号核权，返回 JSON 数组，如 `[{"id":"workspace-1","root":"/home/demo/project"}]`。目录必须归当前账号且在主目录内。有限期的授权另返回 `expires` 毫秒时间戳，续期或重新授权须轮换 `id`。禁止返回其他账号路径、令牌和业务数据。实际示例见 [Code](../apps/mistyberry-code/server/Program.cs)、[Agent](../apps/mistyberry-agent/server/Workspaces.cs) 和[相册](../apps/mistyberry-photos/server/Program.cs)。

文件管理通过 `GET /libraries` 获取按键分组的名称，通过 `GET /libraries/{key}` 合并第一层内容，支持 `page`、`pageSize` 和 `search`。根路径由提供者给出，经过文件权限与隐私检查，用户输入不能替换。库无可用提供者时返回 404，全部提供者故障时返回 503，交付前来源变化时返回 409。

### 协作与写入边界

桌面选择器对外发布单独确认。普通目录读取许可不包含分享或写入原件。对方只能访问已发布的版本，角色、原件访问和有效期逐次生效。相册的新共享默认只提供去元数据的派生预览。动态相册同步以发布时目录代次为上限。见[共享说明](mistyberry-photos.md#共享与收件)。

用户通过 `dialogs.saveFile` 授予单个目标。签发时不存在的文件首次写入遇到重名会失败，避免在选择与提交之间覆盖其他写入。相册导入仅接受匹配格式的媒体，提交后回读核对，既有相同内容可确认成功。移动和回收使用文件管理的 `review-files` 意图，文件管理重查当前普通用户权限并二次确认。

文件管理 1.11.0 在本人窗口接收最多 100 个来源和文件版本引用。来源应用不能指定宿主目标、确认结果或操作号。选择移动目录后重新生成五分钟内有效的清单。确认只允许同一文件系统内的不覆盖重命名，删除进入本人回收站。提交后可在窗口中查看结果和撤销。断线后先查原操作状态，文件管理重启会提示最近一份待恢复清单。撤销按逆序恢复，遇到版本变化、原位置已占用或授权失效即停止。回收站自动清理后可能无法恢复。详情见[文件库批量操作决策](adr/0029-library-compensation.md)。

文件管理 1.10.0 的 `sources` 服务新增 `POST replace/{source}/{key}`。相册通过 `InvokeAppServiceAsync` 交付 `grantToken` 和有限的 `patch`。只支持当前前台账号在系统选择器中确认的同一既有 JPEG。内核核对目录授权、文件版本和单项写许可，向文件管理转发核准的目标与期限。成功后旧指纹失效，原件的明文备份留在同目录。异常时先检查文件和备份，禁止无条件重试。详见[单文件写回](adr/0011-photo-writeback.md)。

手机备份复用外部传输隔离域。仅单独签发的 `backup` 凭证和对应访问码可以投递原件。手机不能获取来源清单、桌面会话、审核预览或写文件令牌。交付、撤回和保留范围见[手机备份决策](adr/0012-photo-mobile-backup.md)。相册 0.7.0 的 `/semantic` 仅供相册前台使用，模型、查询和结果不通过 MCP 开放。

## 受控相册查询

相册 0.6.0 在查找与结果兑换时复查隐私可见性。已隔离、检查中和私密相册条目均不交付。客户端口令、密钥、检测类别和私密相册接口不进入 MCP 服务。应用另有权限读取的 Files 原件仍由文件服务自己的授权约束。见[隐私决策](adr/0009-photo-privacy.md)。

从 MistyBerry Agent 的「搜索相册」手动发起。调用方清单和管理员授权均需 `mcp.tickets`、`mcp.invoke`、`service.mistyberry-photos.media-search`。不向对话或模型发送查询及结果。提供方相册声明 `media-search` 服务和 `open-results` 意图。调用入口需有实际前台账号，不允许开发会话代替已安装应用。

1. 在途后端申请只含目标工具的一次票据，最长使用窗口由本次请求的 120 秒及结果表期限共同限制。`scopeJson` 必须包含工具名 `purpose` 和规范参数的 SHA-256 小写十六进制摘要 `argumentDigest`，见[工具契约](adr/0026-mcp-tools.md)。通配票据和混合票据均被拒绝。
2. 通过 `CallMcpToolAsync` 传入 `{"provider":"mistyberry-photos","query":"海港 落日"}`。非空查询最多 120 字符，按空格取交集。此 MCP 入口至多取 100 条文本候选，交付和兑换分别核权。相册内的画面与融合检索另外支持分批补足失效候选。只返回 `{"reference":"一次性引用"}`，不附命中数量、路径、特征或凭据。
3. 用 `client.intents.send({ appId: "mistyberry-photos", intent: "open-results", payload: { reference } })` 打开相册。相册复核当前版本与目录，内核再检查发起方权限、账号、票据撤销和期限。引用一次性使用，进程重启、过期或容量淘汰后需要重查。未安装、禁用或失权时拒绝交付。
4. [MistyBerry Agent 请求实现](../apps/mistyberry-agent/server/Photos.cs)、[内核代理](../kernel/MistyBerry.Kernel/Packages/SdkMediaSearch.cs)和[相册兑换](../apps/mistyberry-photos/server/Discovery.cs)构成同一调用链。不能以普通应用服务调用替代票据。

所有工具的 `provider` 都是 `mistyberry-photos`，下表列出除此以外的必填参数。不接受其他参数。`media.*` 结果一律通过上述相册前台意图兑换，`models.*` 只返回当前账号的 `models` 数组，不提供安装、分析启用或写入操作。

| 工具 | 其他参数 | 结果 |
| --- | --- | --- |
| `media.search` | `query` 为 1 至 120 字符文本 | 本人可见的照片与视频引用 |
| `media.timeline` | `from` 和 `to` 为非负 UTC 毫秒整数，含起点不含终点，跨度不超过 366 天 | 最近至多 100 项，兑换时复查日期范围和可见性 |
| `media.albums` | 无 | 在相册窗口定位本人的相册列表 |
| `media.locate` | `album` 为本人的手工相册编号，32 位小写十六进制 | 在相册窗口定位指定相册，删除后引用失效 |
| `models.list` | 无 | 支持的模型编号 |
| `models.status` | `model` 为 `tiny`、`ssd`、`landmark`、`recognition`、`privacy` 或 `clip` | 指定模型的校验、安装、启用与可用状态 |
| `models.capabilities` | 无 | 模型编号、预定义用途及可用状态 |

### Agent 只读请求和回执

Agent 1.3.0 的浏览器和后端一起更新。以下均为 Agent 应用自己的相对路径。调用需可核验的前台账号和跟踪标识，带委托令牌的请求被拒绝。请求体不超过 4 KiB。客户端为每个逻辑请求生成 32 位十六进制随机 `requestId`，相同账号、编号和参数只执行一次。变参返回冲突，取消与完成先提交的一方决定终态。

| 接口 | 输入和权限 | 结果及重新核权 |
| --- | --- | --- |
| `POST /photos/search` | requestId、query，需上文三项能力 | 成功只返回相册引用，批次号为 `photos-` 加请求号。引用最长 120 秒，兑换时重新核权 |
| `POST /receipts/locate` | requestId、workspaceId、relativePath，需可读的本人共享工作区 | 只核对父目录清单，返回 file 或 directory，不读取文件正文 |
| `POST /receipts/status` | requestId、workspaceId、sessionId，需本人工作区和会话 | 只返回会话状态，不传对话、项目或文件内容 |
| `GET /receipts/{id}` | 本账号请求号 | 查询 running、succeeded、failed 或 cancelled 与可用的限时结果，禁止缓存 |
| `POST /receipts/{id}/cancel` | 本账号请求号 | 取消在途工作，重复请求不会改写已提交的终态 |

请求限时 30 秒。应用重启将未结束请求结算为失败，不重新取票。网络响应丢失先按编号查回执，引用已失效时由用户发起新请求。Agent 私库只保存请求摘要和回执。相册始终独立消费引用并核验当前权限。[决策和边界](adr/0020-agent-receipts.md)适用于这些只读任务。

### 文件检索和任务控制

Agent 1.3.0 的前台 `POST /checks/files.search`、`/checks/files.stat`、`/checks/files.locate` 和 `/checks/tasks.get` 各只申请同名工具的一张单次票。请求体就是工具参数，不接受通用工具名或额外路径。文件管理 1.11.0 的 `service.local-files.discovery` 只供内核代理，不能作为普通应用服务直连。

- `files.search` 接受选择器给同账号、同应用签发的只读目录 `grantToken`、1 至 120 字符的 `query` 和可选的 `limit`，默认 10，最多 20。按文件名匹配并遵循隐藏、忽略、隐私规则。结果为文件名和不超过两分钟的 `reference`。
- `files.stat` 用该引用查询 `name`、`size`、`modifiedAtMs`。`files.locate` 用该引用换取文件管理的 `reveal-path` 意图及一次性 `payload.reference`。文件管理在本人窗口核验版本后定位。调用应用收不到绝对路径、内部指纹或文件正文。
- `tasks.get` 用任务中心的完整 `taskId` 查询本应用与账号的状态、进度、可取消标记、取消请求及 `updatedAtMs`。`tasks.cancel` 和 `tasks.retry` 另需独立的 `mcp.write` 授权、32 位小写十六进制 `operationId` 和 `expectedUpdatedAtMs`。超时后可用相同参数申请新票查询同一结果。参数变化、过期版本和其他账号的任务均被拒绝。取消申请以 `cancelRequested` 表示，只有 `status=cancelled` 才表示执行已停止。
- Agent 前台 `POST /tasks/workspace-check` 提交空对象，检查本账号的工作区服务可用性，返回任务号和状态。仅该类检查的失败任务有安全重试处理器。重试产生独立任务号，不能重放模型、命令或文件变更。Agent 常规只读入口没有任务变更权限。

见[文件与任务工具决策](adr/0027-file-task-tools.md)。

### 工具与身份范围

[内核目录](../kernel/MistyBerry.Kernel/Packages/McpToolCatalog.cs)静态注册 44 个工具。具体可见范围取决于当前调用方的授权。调用方需同时声明并获得 `mcp.tickets` 和 `mcp.invoke`。可通过 `ListMcpToolsAsync` 读取本次授权的参数契约，调用时禁止额外字段。SDK 请求体最多 96 KiB，工具参数最多 64 KiB，结果最多 256 KiB，每次调用限时 30 秒。

只有 `host.pulse`、`events.poll`、`tasks.list`、`workspace.list`、`workspace.read`、`ai.quota` 可复用同一任务的票据。其余工具需要点名的单次票，期限 5 至 120 秒。`scopeJson` 必填 `purpose`（工具名）和 `argumentDigest`（按键递归排序后对紧凑 JSON 取 SHA-256 小写十六进制摘要），见[静态工具契约](adr/0026-mcp-tools.md)。升级时旧票作废。票据绑定实际账号、应用版本和请求身份。调用中撤权会阻止结果交付。取消或超时后不退还已扣次数。

| MCP 工具 | 附加能力及返回范围 |
| --- | --- |
| `host.pulse`、`host.pressure` | `host.pulse`，资源摘要或当前调度压力 |
| `host.storage`、`host.services` | 对应同名能力和磁盘或服务管理应用的使用权。存储无参数，服务按 `unit` 返回状态 |
| `events.publish`、`events.poll` | `events.bus`，按 `allowedTopics` 和账号限制。发布另需 `mcp.write` 以及 `operationId` |
| `tasks.list`、`tasks.get`、`tasks.cancel`、`tasks.retry` | `tasks.write`，限本人及本应用，列表最多 100 条。变更另需 `mcp.write`，详见上文 |
| `workspace.list`、`workspace.read` | `workspace.read` 或 `workspace.rw`，按 `allowedPaths` 限制目录或文本 |
| `packages.list`、`packages.inspect`、`packages.checkUpdates` | `packages.read`，只读已授权应用。列表可按 `after` 续页，另两项必填 `appId`。检查更新还需软件中心访问权，只查已验证的有效缓存 |
| `files.*`、`media.*`、`models.*` | 各自的应用服务权限和提供方授权，字段与结果见上文 |
| `secrets.proxy` | 同名能力，限一个 `allowedHosts` 目标和一个 `allowedMethods` 方法，显式列出 `allowedSecrets`。直接 SDK 代理限 GET 和 HEAD。外发写还需 `mcp.write`、操作号和人工批准 |
| `approvals.request`、`approvals.status`、`audit.query`、`operations.receipt` | 只限当前账号和应用的 `operationId`。申请另传 `operationKind`、`targetVersion`、`inputDigest`、`costMicros`、`ttlSeconds`。工具不能替人批准 |
| `agent.tasks.create`、`agent.tasks.status`、`agent.tasks.cancel` | `service.mistyberry-agent.tasks`，由 MistyBerry Agent 执行受控派工、状态查询和取消 |
| `ai.quota` | `ai.invoke`，只读当前账号与应用的预算及本机 CLI 配额摘要 |
| `browser.observe`、`browser.interact`、`browser.takeover` | `service.mistyberry-browser.browser-mcp`，均使用单次票。后台委托仅允许在有效授权下观察匿名仓。人工接管期间拒绝观察与交互，敏感提交另需审批。见 [ADR 0038](adr/0038-mistyberry-browser-sandbox-and-mind-governance.md) |
| `board.workspaces.match`、`board.workspaces.inspect`、`board.tasks.search`、`board.workspaces.create`、`board.tasks.create`、`board.tasks.update`、`board.tasks.link` | `service.mistyberry-board.board-mcp`，均使用单次票且不开放硬删除工具。前三项只读工具支持有效后台只读委托；后四项写工具仅限前台按 `operationId`（更新另校验 `expectedRevision`）幂等执行。见 [ADR 0042](adr/0042-mistyberry-board-whiteboard-and-mcp.md) |

`operationId` 用 32 位小写十六进制数表示。外发写申请使用 `proxy.write`，费用为零，目标为大写方法、空格与不含查询串的 HTTPS 地址，输入摘要按去掉 `operationId` 后的完整工具参数计算。实际取票仍须绑定含操作号的参数。丢失回执先查状态，禁止自动重发外部写。

后台无身份任务单独归属账号 0。普通用户不能读取该范围。SDK 任务标识在应用和账号内唯一，用户任务重跑需分配新编号，重复完成不再发送完成事件。详见[账号隔离](adr/0021-task-owner.md)。

## 预算和审批

管理员在有效 Sudo 内使用 `PUT /api/system/ai/budgets` 配置 `scopeKey`、`dailyLimitUsd`、`maxOutputTokens` 和 `maxConcurrency`。范围为 `global`、`app:<id>`、`account:<id>` 或 `task:<appId>:<taskId>`。受托付费任务需要匹配正在运行且未取消的任务及其独立策略。金额用十进制字符串，按 UTC 日计算。SDK 非模拟聊天与嵌入调用在外发前写入预占记录，按输入字节估计和输出上限计价。该估算不能替代提供方的实际用量回执。未取得回执或重启遗留的预占标为 `unconfirmed`，管理员核对后通过 `PUT /api/system/ai/budgets/{id}/settlement` 提交 `{"cost":"0.012"}`，重复核销返回 409。派发前已知取消时按零费用释放。派发后的超时和无法确认的账单不会自动退款或改走其他渠道。

CLI 的单轮文本调用要求有效在途身份。管理员通过 `PUT /api/system/ai/cli-reservations` 提交 `engine`、`model` 和十进制字符串 `ceilingUsd`。未配置正数上限时拒绝执行。有配置时使用同一预算账本预占并记录用量，CLI 返回的令牌数无法证明实际价格，仍须按原调用号核销。

`MistyBerry.AppSdk 0.2.0-dev.3` 新增统一流式 CLI 端点 `POST /sdk/v1/ai/cli/turns/stream`（`OpenAiCliTurnStreamAsync` / `StreamAiCliTurnAsync`，参见 [ADR 0004](adr/0004-unified-ai-cli-runtime.md)），支持 `workspace` 与 `cleanroom` 两种运行形态，由内核统一校验调用身份、工作区归属与读写能力、协议归一化、取消强杀及账本落库。后台委托任务必须配置正数 `ceilingUsd` 与预算策略；在途用户的交互式会话在配置了预占上限时走严格原子预占，未配置预占上限时仍受并发策略约束并自动记账。既有的 `/sdk/v1/ai/cli/invocations` 仅保留作 `0.2.0-dev.2` 兼容过渡。

受控导出只开放新建文本文件。登录用户向 `POST /api/governance/exports` 提交 `appId`、`version`、`taskId`、`name` 和 `content`。名称只能使用 ASCII 字母、数字、连字符和下划线。管理员按现有审批接口决定后，申请人使用有效 Sudo 将相同参数提交到 `POST /api/governance/consents/{id}/export`。仅授权了 `workspace.rw` 的启用版本可写入内核隔离目录 `approved-exports/<account>/<app>/<name>.txt`。执行前申请人可调用 `POST /api/governance/consents/{id}/cancel`。执行中断时重试只核对目标，不覆盖已有文件。无法核对时停止并人工检查。

使用同一申请账号、新鲜 Sudo 和相同参数调用 `POST /api/governance/consents/{id}/export/rollback`。只撤回内容仍与批准摘要一致的普通文件，移入同目录下的 `.<id>.reverted`。同一账号和应用不能复用已认领的任务号。回滚不会撤销已发生的上游费用。

### 受控操作与派发回执

[工具目录](adr/0026-mcp-tools.md)限定单次前台调用。申请使用 `approvals.request`，参数包含 32 位小写十六进制 `operationId`、`operationKind`、`targetVersion`、64 位小写十六进制 `inputDigest`、`costMicros` 和 30 到 3600 秒的 `ttlSeconds`。同一应用和账号重用操作号只能查回相同申请，不能替换内容。随后用新票调用 `approvals.status`、`audit.query` 或 `operations.receipt`，只传操作号。票据签发、持久化审批和实际执行各自核权。审批仍由管理员在现有治理入口决定，工具没有代批权限。

代理写入使用 `proxy.write`，目标为大写方法、一个空格和 HTTPS 地址的源与路径。参数摘要覆盖从完整调用参数移除 `operationId` 后的规范 JSON，包含标头、密钥引用和请求体。费用填零。执行与申请必须使用同一任务批次。若状态为 `unknown`，先核对外部服务回执，不得重新派发。后续核对以[状态机](adr/0028-operation-receipts.md)为准。

系统服务仅对具备有效提权的管理员开放 `POST /api/governance/services/{operation}/{step}`。操作号为 32 位小写十六进制，正文如 `{"unit":"sample.service","action":"enable"}`。先用 `request` 生成审批单，人工批准后用 `apply`，可用 `revert` 撤销或用 `check` 在断连后核对。仅支持启用或禁用自启，目标单元、配置、应用版本或运行健康状态变化时拒绝恢复，不启动或停止服务。

AI 库迁移 0005 持久记录向外部派发的边界。启动后仅释放确认尚未派发的预占，旧数据库无法证明派发状态的预占与已派发未结算的调用仍需对账。CLI 流式完成事件在记账和额度释放后交付。模型输出、用户提示词、外部请求正文不写入操作审计。

### 本机进程复用

`MistyBerry.Inference 0.1.0-dev.2` 通过[制品导出](engineering.md)供应用引用。一个应用实例共享进程池，按账号和模型用途隔离，进程独占处理一帧，取消或协议异常丢弃会话。停用先阻止新请求再调用 `Unload`，空闲立即释放，在途归还即关闭。池预算以标称驻留量计，不能代替进程组实际内存限制。详见[推理进程决策](adr/0023-cpu-inference.md)。

### 异常核对和受限恢复

- 代理写操作收到 HTTP 202 或不能确认最终成功的响应后进入 `unknown`，不会再次派发。管理员在有效提权会话中核对独立证据后，向 `POST /api/governance/consents/{id}/proxy-resolution` 提交 `executed` 布尔值及小写 SHA-256 `proofDigest`。只接收结果未知或已过期且已派发的原操作，重复结论拒绝，不会触发新的请求。
- 受信本地包可使用 `POST /api/governance/packages/{operation}/{step}`。使用条件、备份上限、回退拒绝和私库恢复见[软件治理](adr/0031-package-recovery.md)。业务提供方负责[文件库](adr/0029-library-compensation.md)及[相册](adr/0030-photo-recovery.md)恢复，不向 MCP 开放直接写入文件、模型或共享权限。

## 主脑前置桥接与 `0.2.0-dev.5` / `0.1.0-dev.3` 增量

本轮保持 `@mistyberry/desktop-sdk` 为 `1.1.0-dev.3` 不变（`.artifacts/sdk/npm/` 归档字节一致），新增以下向后兼容能力（见 [ADR 0032](adr/0032-background-yielding-and-tree-limits.md)、[ADR 0033](adr/0033-desktop-governance-and-companion-bridge.md) 与 [ADR 0034](adr/0034-cleanroom-mcp-bridge-subdelegation-and-local-embeddings.md)）：

- **`MistyBerry.AppSdk 0.2.0-dev.5`**：
  - `MistyBerryAppBackendSpec` 新增可选 `MaxTasks` 与 `LowPriorityCpuWeight`，由内核 `AppProcessSupervisor` 转为 `systemd-run --scope` 的 `MemorySwapMax=0`、`TasksMax`、`CPUWeight`、`IOWeight` 参数（无 cgroup 时退化为 `/usr/bin/nice -n 10` 并向子进程注入 `MISTYBERRY_RESOURCE_QUOTA_MODE` 与 `MISTYBERRY_MAX_MEMORY_MB`）。
  - 伴生状态与提议卡片：`PUT/GET /sdk/v1/companion/state`、`POST/GET /sdk/v1/companion/proposals`、`GET /sdk/v1/companion/proposals/{proposalId}`（需 `companion.manage` 能力）；桌面端通过 `GET /api/desktop/companion/snapshot` 与 `POST /api/desktop/companion/proposals/{id}/decide` 持久化决策，`rejected` / `grounded` 后相同 `dedupeKey` 不再重复弹窗。
  - 脱敏活跃度聚合：`POST /api/desktop/presence`（浏览器节流上报 `active`/`idle`/`locked`、空闲秒数与焦点）与 `GET /sdk/v1/desktop/presence`（需 `presence.read` 能力）。
  - 账号级持久后台只读委托：`GET /api/governance/delegations`、`PUT/DELETE /api/governance/delegations/{appId}` 及 `POST /sdk/v1/delegations/lease`（最长 300 秒、剥离 Sudo）；配合 `McpTool.AllowBackgroundRead` 仅放行只读工具，暂停或撤销立即吊销关联票据。
  - 单层受限 MCP 子委托：`POST /sdk/v1/tickets/subdelegate`（严禁递归二跳，工具与范围必须收敛为父票据子集，额度与期限不得超过父票据剩余值；撤销父票据或同批次立即级联失效子票据）。
  - 洁净室 CLI 扩展：`MistyBerrySdkAiCliTurnRequest` 新增可选 `McpSignedTicket` 与 `McpServerName`，内核在 `cleanroom` 模式下写入受控 `AGENTS.md`，并通过 `mistyberry-mcp-bridge` 与单轮 Unix 套接字接入唯一绑定的能力票据。
- **`MistyBerry.Inference 0.1.0-dev.3`**：
  - 新增 `ProcessTreeResourceMonitor`（递归采集 Linux `/proc/{pid}/task/*/children` 与 `statm` 真实 RSS）、`CpuInferencePoolDiagnostics`、`InferenceResourceLimitException` 与 `ExecuteTransientCommandAsync`（将短时解码/识别子进程纳入同一进程树物理内存硬上限与 90% 高水位空闲驱逐）。
  - 新增 `LocalTextEmbeddingEngine` 与 `LocalTextEmbeddingManifest`：内核 `POST /sdk/v1/ai/embeddings` 支持 `protocol == "local-cpu"`，执行零出网 CPU 推理、权重 SHA-256 校验、冷启动 L2 归一化探针（误差 `<= 1e-4`）并按零费用记账；缺失清单返回 `503 local_embedding_model_missing`，校验或执行失败返回 `502 local_embedding_verification_failed`。
- **`MistyBerry.McpBridge`**：独立零引用 Native AOT CLI（`mistyberry-mcp-bridge --socket <path>`），仅转发有长度上限（256 KiB）的 JSON-RPC 2.0 行帧，不接触内核套接字或任何凭据。
- **受控派工与工具目录扩容**：静态 MCP 目录增至 33 项，新增 `agent.tasks.create`、`agent.tasks.status`（允许后台只读委托）与 `agent.tasks.cancel`，由 `mistyberry-agent 1.4.0` 的 `tasks` 服务（`/dispatch/tasks*`）按 `(owner, operationId)` 幂等执行。
- **Forge 离线源构建验证**：`scripts/verify/forge-sandbox-verify.sh` 新增 `--build-source`、`--sdk-dir` 与 `--nuget-cache`，在 `bwrap --unshare-net`（隔离签名私钥与宿主机根目录）下执行 `--locked-mode` 离线还原、测试与 Native AOT 发布，并在报告 JSON 写入 `offlineBuild` 字段。

## Wave 2 增量（`MistyBerry.AppSdk 0.2.0-dev.6` 与 `mistyberry-agent 1.5.0`）

本轮保持 `@mistyberry/desktop-sdk` 为 `1.1.0-dev.3` 字节不变，仅导出 `MistyBerry.AppSdk 0.2.0-dev.6` NuGet 制品（详见 [ADR 0035](adr/0035-mind-prerequisites-wave2-pulse-worktree-onnx-forge.md)）：

- **`GET /sdk/v1/ai/budget-summary`（`GetAiBudgetSummaryAsync`）**：需 `ai.invoke` 能力，返回 `MistyBerrySdkAiBudgetSummaryResponse`（当日 UTC 已消费/预占/未核对金额、策略作用域与在途并发、以及非阻塞的本机 CLI 配额缓存快照 `CliQuotas`）。
- **MCP 静态工具 `ai.quota`**：静态目录由 33 项增至 34 项；声明 `AllowBackgroundRead: true` 与 `Reusable: true`，严禁泄露私钥、token 或原始 prompt。
- **MistyBerry Agent `1.5.0` `/dispatch/tasks` 闭环**：
  - `POST /dispatch/tasks` 后台真实执行 `read-only-analysis`（`plan` 模式）或 `isolated-worktree`（创建 `mistyberry-dispatch/{taskId}` 分支工作树并登记为共享工作区，绝不写入主分支），采集 `baseCommit`、`worktreeBranch`、`changedFilesCount`、`insertions`、`deletions`、`diffStat` 与 `diffSummary`。
  - 新增 `GET /dispatch/tasks/{id}/rework` 对比基准提交与当前隔离工作树状态；`SdkMcpAgentDispatch.cs` 白名单投影同步返回上述遥测字段。

## 中间版本升级（`@mistyberry/desktop-sdk 1.2.1` 与 `MistyBerry.AppSdk 0.3.0`）

22 个系统包与原有 8 款独立应用及新增的 [MistyBerry Browser](../apps/mistyberry-browser/README.md) 于 `1.2.0` / `0.3.0` 周期完成标准布局与 SDK 升级（设计决策见 [ADR 0036](adr/0036-sdk-layout-motion-and-ecosystem-v2.md)）。随后 `@mistyberry/desktop-sdk` 发布补丁版本 **`1.2.1`**，以内置零依赖合成层 rAF 动效引擎（`@desktop/ui/motionEngine`）替换专有许可依赖 `gsap`（见 [ADR 0039](adr/0039-zero-dependency-motion-engine.md)），100% 保持既有公开 API、过渡时长与缓动语义兼容，同时严格保留已发布的 `1.2.0` 归档字节不变。前端应用按锁定版本消费 `@mistyberry/desktop-sdk` 归档，后端按实际引用锁定 NuGet 依赖；升级时核对归档摘要。

| 制品名称 | 该次升级版本 | 导出产物路径 | 核心增量摘要 |
| --- | --- | --- | --- |
| `@mistyberry/desktop-sdk` | `1.2.1` | `.artifacts/sdk/npm/mistyberry-desktop-sdk-1.2.1.tgz` | 标准布局体系（`AppSidebarLayout` 可收缩图标侧栏等）、内置零依赖合成层动效引擎（`1.2.1` 移除 `gsap`）、`AppPageTransition`、`useAppLoading`、`useMistyBerryDesktop`、`useAppFeedback`、`createAppClient`、`appBackend` JSON/二进制/SSE/`MistyBerryBackendError`、`createTranslator` 插值、`startDesktopPreview` 浮动调试栏 |
| `MistyBerry.AppSdk` | `0.3.0` | `.artifacts/sdk/nuget/MistyBerry.AppSdk.0.3.0.nupkg` | `IMistyBerryKernelSdkClient`、`WithDelegatedTask` / `WithCallerTrace` 显式作用域、`MistyBerryAppHost` 零反射宿主套件（`AddMistyBerryApp`、`UseMistyBerryGateway`、`MISTYBERRY_DEV_LISTEN_HTTP`）、`MistyBerryMcpCanonicalizer`、`FakeMistyBerryKernelSdkClient` |
| `MistyBerry.Sqlite` | `0.3.0` | `.artifacts/sdk/nuget/MistyBerry.Sqlite.0.3.0.nupkg` | 与 `0.3.0` SDK 对齐的嵌入式 SQLite（WAL）写门控与迁移运行时 |
| `MistyBerry.Vector` | `0.2.0` | `.artifacts/sdk/nuget/MistyBerry.Vector.0.2.0.nupkg` | 定长小端 Float32 向量计算语义化中间版本基线 |
| `MistyBerry.Inference` | `0.2.0` | `.artifacts/sdk/nuget/MistyBerry.Inference.0.2.0.nupkg` | CPU 推理进程池、进程树 RSS 监控与端侧本地文本向量引擎中间版本基线 |

### 前端 SDK `3.0.x` 公开 API 与示例（当前基线 `3.0.0`）

所有应用统一使用 3.0.0。[桌面 SDK 发布记录](../web/desktop-sdk.lock.json)列出每个应用的确切版本和各版归档的 SHA-512。升级时按[工程手册](engineering.md)同步应用依赖、锁文件与归档。

前端 3.0.0 保持握手协议版本 1。`desktopCliEngines` 和 `isDesktopCliEngine` 统一引擎标识校验。工作区目录保留 `loginRequired` 和 `off` 推理档位。应用只能调用当前 Shell 明确提供的可选能力。已归档的 1.5.0 包内 README 开头和构建示例仍写有 1.2.1，版本以 [package.json](../web/packages/module-sdk/package.json)、归档名和消费方锁文件为准。重新导出时保留归档原始内容。

| Shell 握手字段 | 最早支持的桌面 SDK | 缺少该字段时的处理 |
| --- | --- | --- |
| `windowFrame` | 1.3.0 | 保留系统标题栏 |
| `windowToolbar` | 1.4.0 | 在应用内显示工具栏 |
| `windowDrag` | 1.5.0 | 由应用处理自身可捕获的拖动，指针越出窗口后可能中断 |

#### 应用接管标题栏

`1.3.0` 新增可选的窗口能力，协议版本仍为 1。默认使用系统标题栏。普通应用在握手结果包含 `windowFrame` 时可请求无标题栏。旧 Shell、组件、移动分享与独立预览保持默认布局。仅控制调用方自己的窗口。

```ts
const { client, context } = useMistyBerryDesktop()
const frame = shallowRef<DesktopWindowFrameState>()
const stop = client.window.onFrameChanged(value => { frame.value = value })
onBeforeUnmount(stop)

async function showLauncher() {
  if (!context.value?.windowFrame) return
  frame.value = await client.window.setFrame({
    header: false,
    compactSize: { width: 610, height: 54 },
  })
}
```

| 调用 | 行为 |
| --- | --- |
| `setFrame({ header: false })` | 隐藏桌面标题栏并恢复常规窗口尺寸。可选的 `compactSize` 为临时外框尺寸，宽 240–960、高 40–640，单位为整数 CSS 像素，受可用桌面范围限制 |
| `setFrame({ header: true })` | 恢复系统标题栏和原布局，不能同时指定小尺寸 |
| `drag({ phase, pointerId, screenX, screenY, x, y })` | 1.5.0 起，握手含 `windowDrag` 时可登记普通无标题栏窗口的主指针拖动。仅操作当前窗口，坐标均为整数 CSS 像素 |
| `moveBy(dx, dy)` | 仅平移可移动的无标题栏窗口，位移须为绝对值不超过 16384 的整数。用指针捕获与屏幕坐标的差值避免抖动 |
| `minimize()`、`maximize()`、`restore()`、`close()` | 最小化、最大化、还原和请求关闭。还原沿用 `window.snap`，关闭沿用桌面未保存确认 |
| `onFrameChanged(listener)` | 订阅含 `header`、`compact`、`maximized` 的实际状态，返回取消订阅函数。应用也可通过 `setFrame` 的返回值获得当前状态 |

通过公开组件 `WindowControls` 或自绘按钮提供窗口操作。应用只能在 `header === false` 时绘制替代按钮，必须保留可访问的关闭入口。用户右键点击任务栏图标可强制恢复系统标题栏，当前连接后续隐藏请求返回系统布局。重连时恢复默认配置。临时尺寸不会覆盖常规布局。参见 [0063](adr/0063-window-frame.md)。

#### 跨窗口拖动

从 `1.5.0` 起，按下主指针时发送 `prepare`，以应用客户区内的初始位置作为固定的 `x` 与 `y`，`screenX` 与 `screenY` 随同一指针更新。确认属于窗口拖动后发送 `move`，松开时发送 `finish`，取消或误触时发送 `cancel`。未获确认的移动不改变窗口。指针越出跨源应用时，Shell 可接续位置和松开事件，不向应用回传桌面数据。失焦、连接释放或超时结束跟踪。旧 Shell 使用 `moveBy`。参见[浏览器输入决策](adr/0065-browser-desktop-input.md)。

#### 桌面浮动工具栏

从 `1.4.0` 起，握手返回 `windowToolbar: true` 的普通应用可以在非紧凑的无标题栏窗口调用 `client.window.setToolbar(items)`。工具栏位于桌面，平移范围独立于应用。传入空数组删除。系统标题栏恢复、进入紧凑布局和断线都会清除。最小化时工具栏随窗口隐藏。

每个按钮提供唯一 `id`、标题 `title` 和本地 Lucide 图标名 `icon`。可附加短文本 `label`、按下状态 `pressed` 及一层 `menu`。最多 8 个按钮，每个菜单最多 32 项。菜单项仅包含 `id` 和 `title`。所有标识在当前工具栏内唯一，最多 80 个字母、数字或 `_.:-`，标题及短文本最长 100 字符。Shell 仅将点击发给所属应用的 `client.commands.onExecute` 监听器。应用需保留旧桌面的回退入口。

```ts
const stopToolbar = client.commands.onExecute(({ id }) => {
  if (id === "refresh") reloadCurrentView()
})
onBeforeUnmount(stopToolbar)
if (context.value?.windowToolbar && frame.value?.header === false && !frame.value.compact) {
  await client.window.setToolbar([{ id: "refresh", title: t("refresh"), icon: "refresh-cw" }])
}
```

详见 [0064](adr/0064-browser-desktop-controls.md)。

#### 常规能力

- **客户端门面与组合函数**：
  - `createAppClient(options?)`：面向第三方应用的精简公开客户端门面，仅暴露通用应用能力（窗口、对话框、剪贴板、存储、通知、意图、`tip`、`message`、`appBackend` 等），隐藏 20+ 系统私有管理接口；`createDesktopClient()` 保持 100% 向后兼容供 22 项系统包使用。
  - `useMistyBerryDesktop(options?)`：自动封装客户端初始化、`bindModuleTheme` 主题绑定、`client.ready()` 握手、`window-opened` 监听与卸载自动回收，暴露响应式 `context`、`mode`、`isWidget`、`locale`、`timeZone`、`isReady`、`error`；配套提供 `useWindowIntent` 与 `useDesktopStorage`。
  - `useAppFeedback(client?)`：封装宿主级 `tip`（`info` / `success` / `warning` / `error` / `failed`）、`message`（`info` / `success` / `warning` / `error` / `failed` / `question` / `confirm`）与 `notifyError(err, fallbackMessage)`（自动识别 `MistyBerryBackendError` / `Error` 提取本地化消息并调用 `client.tip.error`）。**所有应用严禁在页面内手写提示横幅（`.banner` / `.alert`）、页内自建 Toast 或调用 `window.alert` / `confirm`，统一通过 `useAppFeedback()` / `client.tip.*` / `client.message.*` 交由桌面外壳弹出。**
- **标准布局、页面过渡与防闪烁加载（详见 [UI 设计规范](ui-design-system.md)）**：
  - `@mistyberry/desktop-sdk/ui/layout`（及根入口）：`AppSidebarLayout`（展开 `204px` / 收缩仅图标 `52px`、窄窗自动折叠、键盘方向键导航、右侧无重复 `<h1>` 双标题）、`AppTopTabsLayout`、`AppSplitPaneLayout`、`AppSinglePageLayout`、`AppContextBar` 与 `useAppLayout`。
  - `AppPageTransition`：基于内置零依赖合成层动效引擎（`@desktop/ui/motionEngine`，`1.2.1` 起移除 `gsap` 依赖，详见 [ADR 0039](adr/0039-zero-dependency-motion-engine.md)）的页面/Tab 切换过渡（`<= 220ms`，自动尊重 `prefers-reduced-motion`），与 `useMotion`、`MotionTransition`、`vInteractive` 保持 100% 公开 API 兼容。
  - `useAppLoading(options?)` + `AppLoadingOverlay` / `AppLoadingState`：并发引用计数与默认 `100ms` 防闪烁延迟控制器（`isLoading`、`visible`、`text`、`start`、`stop`、`withLoading`）。
  - 合规原子组件：`SquareSwitch`、`SearchBox`、`EmptyState`、`AppIcon`、`FormModal`、`EnumTag`、`CopyButton`、`MotionTransition`（`FeedbackToast` 仅供宿主外壳与本地预览层渲染，业务应用严禁页内自建挂载，统一走 `useAppFeedback()` / `client.tip.*` / `client.message.*`）。
- **强类型 `appBackend`、国际化插值与本地预览**：
  - `client.appBackend` 支持 `getJson<T>`、`postJson<T>`、`putJson<T>`、`deleteJson<T>`、`requestBytes`（支持 `Uint8Array` / `ArrayBuffer` 请求体、`timeoutMs` 与 `AbortSignal`）以及基于 `createStreamTicket` + `fetch` 流逐帧解析的 `streamSse`（支持 `GET`/`POST`）；非 2xx 响应统一抛出 `MistyBerryBackendError`（含 `status`、`code`、`message`）。
  - `createTranslator` 支持类型安全占位符插值 `t("summary.count", { count: 5 })`，配套导出 `useDesktopFormatters()`。
  - `@mistyberry/desktop-sdk/devtools` 的 `startDesktopPreview` 默认强调色对齐 `#0067C0`，内置可折叠浮动调试栏（一键热切换 Light/Dark、6 组预设强调色、`zh-CN`/`en-US`、`window`/`widget`）、完整宿主级浮动 `feedback.tip` 与 `feedback.message` 预览渲染（不抛 `PREVIEW_NOT_CONFIGURED`）及宿主能力默认模拟回退。

```vue
<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import {
  AppSidebarLayout,
  SearchBox,
  createTranslator,
  useAppFeedback,
  useAppLoading,
  useMistyBerryDesktop,
  type AppNavItem,
} from "@mistyberry/desktop-sdk";

const t = createTranslator({
  overview: { "zh-CN": "概览", "en-US": "Overview" },
  logs: { "zh-CN": "运行日志", "en-US": "Runtime Logs" },
  searchPlaceholder: { "zh-CN": "筛选条目", "en-US": "Filter items" },
  loadedSummary: { "zh-CN": "已加载 {count} 条记录", "en-US": "Loaded {count} items" },
  loadFailed: { "zh-CN": "加载记录失败", "en-US": "Failed to load items" },
});

const { client } = useMistyBerryDesktop();
const feedback = useAppFeedback(client);
const loading = useAppLoading({ delayMs: 100 });

const activeTab = ref("overview");
const collapsed = ref(false);
const keyword = ref("");
const total = ref(0);

const navItems = computed<readonly AppNavItem[]>(() => [
  { id: "overview", label: t("overview"), icon: "lucide:layout-dashboard" },
  { id: "logs", label: t("logs"), icon: "lucide:scroll-text" },
]);

async function reload(): Promise<void> {
  try {
    const data = await loading.withLoading(() =>
      client.appBackend.getJson<{ total: number }>("/items", { timeoutMs: 8000 }),
    );
    total.value = data.total;
  } catch (err) {
    await feedback.notifyError(err, t("loadFailed"));
  }
}

onMounted(() => {
  void reload();
});
</script>

<template>
  <AppSidebarLayout
    v-model="activeTab"
    v-model:collapsed="collapsed"
    :items="navItems"
    :loading="loading.visible.value"
    persistence-key="demo.sidebar"
  >
    <template #toolbar>
      <span>{{ t("loadedSummary", { count: total }) }}</span>
      <SearchBox v-model="keyword" :placeholder="t('searchPlaceholder')" />
    </template>
    <section v-if="activeTab === 'overview'">
      <!-- 当前 Tab 内容（无重复窗口标题 h1，零页内手写错误/成功提示条） -->
    </section>
  </AppSidebarLayout>
</template>
```

### 后端 SDK `0.3.0` 公开 API 与示例

- **`IMistyBerryKernelSdkClient` 与显式身份作用域**：
  - `MistyBerryKernelSdkClient` 实现 `IMistyBerryKernelSdkClient`，便于依赖注入与纯内存测试替换。
  - `client.WithDelegatedTask(string delegatedTaskToken)` 与 `client.WithCallerTrace(string traceId)` 返回轻量级不可变 `IMistyBerryKernelSdkClient` 视图，在该视图发出的全部 HTTP 与 WebSocket 请求上显式注入 `X-MistyBerry-Task-Token` 或 `X-MistyBerry-Trace-Id`。当应用在后台 `Channel<T>` 或异步工作器中脱离当前 `HttpContext` 时，必须持有显式绑定了委托任务令牌的作用域客户端，严禁依赖 `AsyncLocal` 或隐式身份回退。
  - 客户端内部统一采用定长源生成 `JsonBody` 序列化，并对幂等 `GET` 在目标 UDS 首次唤醒瞬态连接失败（尚未写入请求字节）时执行 1–2 次安全短退避重试。
- **`MistyBerryAppHost` 零反射宿主套件**：
  - `MistyBerryAppHost.CreateAppBuilder(args)`：存在 `MISTYBERRY_APP_SOCKET` 时监听标准 Unix 域套接字；仅当未设置 `MISTYBERRY_APP_SOCKET` 且未设置 `MISTYBERRY_APP_INSTANCE_TOKEN`、并显式配置 `MISTYBERRY_DEV_LISTEN_HTTP`（仅接受 `127.0.0.1` 或 `localhost` 回环地址）时，绑定本地回环 HTTP 端口用于独立开发调试；同时保留 `CreateSlimSocketBuilder` 向后兼容。
  - `builder.AddMistyBerryApp(params JsonSerializerContext[] jsonContexts)`：自动串联业务 `JsonSerializerContext` 与 `MistyBerryAppSdkJsonContext.Default`，注册 `MistyBerryAppRuntime`（`DataDir`、`IsKernelHosted`、`MaxMemoryMb`、`ResourceQuotaMode`）及 `IMistyBerryKernelSdkClient`（独立回环开发模式下可回退默认 `FakeMistyBerryKernelSdkClient`）。
  - `app.UseMistyBerryGateway(MistyBerryGatewayOptions? options = null)`：解析网关转发的 `MistyBerryCallerIdentity` 存入 `HttpContext.Features`，统一将 `UnauthorizedAccessException`（`401 caller_required`）、`MistyBerrySdkException`（透传 `StatusCode` 与 `ErrorCode`）、`HttpRequestException`（`502 sdk_unavailable`）及超时 `OperationCanceledException`（`504 sdk_timeout`）按 `Accept-Language` 转换为中英双语 `MistyBerrySdkErrorResponse`。
  - 端点辅助：`httpContext.GetMistyBerryCaller()`、`RequireMistyBerryAdmin()`、`RequireMistyBerrySudo()`、`app.MapMistyBerryLifecycleHooks(...)` 与 `app.MapMistyBerryFileLibrary(pathPrefix, handler)`（强类型 `MistyBerryFileLibraryRoot`）。
- **`MistyBerryMcpCanonicalizer` 与 `FakeMistyBerryKernelSdkClient`**：
  - `MistyBerryMcpCanonicalizer.ComputeArgumentDigest(JsonObject? arguments)` 与 `BuildSingleToolScopeJson(string toolName, JsonObject? arguments)` 零反射完成 `JsonObject` 递归字典序紧凑 JSON 序列化与 SHA-256 小写十六进制摘要计算；`client.CallSingleTicketMcpToolAsync(batchId, toolName, arguments, ttlSeconds, ct)` 一站式完成摘要计算、单次票据申请与 `CallMcpToolAsync`。
  - `MistyBerry.AppSdk.Testing.FakeMistyBerryKernelSdkClient` 提供零反射内存测试桩及请求头构造辅助，可按测试场景模拟上下文、密钥、通知、工作区、事件、任务与 MCP 响应。
- **`MistyBerry.Packager` 配套升级**：`mistyberry-packager new` 动态发现 `.artifacts/sdk/` 最新 SDK 版本并支持 `--frontend-only`、`--with-sqlite`；新增 `mistyberry-packager schema <output-file>`（导出 `docs/schemas/manifest.schema.json`）与 `mistyberry-packager check <project-dir>`，详见[软件包生命周期](packaging.md)。

```csharp
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MistyBerry.AppSdk;

namespace Demo.Server;

/// <summary>
/// 示例应用状态响应契约
/// </summary>
/// <param name="AccountName">当前在途账号名称</param>
/// <param name="DataDir">应用私有数据目录</param>
public sealed record DemoStatusResponse(string AccountName, string DataDir);

/// <summary>
/// 示例应用编译期 JSON 序列化上下文
/// </summary>
[JsonSerializable(typeof(DemoStatusResponse))]
internal sealed partial class DemoJsonContext : JsonSerializerContext
{
}

/// <summary>
/// 示例应用零反射宿主入口
/// </summary>
public static class Program
{
    /// <summary>
    /// 构建并启动 MistyBerry 托管或本地回环开发应用宿主
    /// </summary>
    /// <param name="args">命令行参数</param>
    public static void Main(string[] args)
    {
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp(DemoJsonContext.Default);

        var app = builder.Build();
        app.UseMistyBerryGateway();
        app.MapMistyBerryLifecycleHooks(onShutdown: (_, _) => Task.CompletedTask);

        app.MapGet("/status", (HttpContext http, MistyBerryAppRuntime runtime) =>
        {
            var caller = http.GetMistyBerryCaller();
            return Results.Json(
                new DemoStatusResponse(caller.Username, runtime.DataDir),
                DemoJsonContext.Default.DemoStatusResponse);
        });

        app.MapPost("/pulse", async (IMistyBerryKernelSdkClient sdk, CancellationToken ct) =>
        {
            var result = await sdk.CallSingleTicketMcpToolAsync(
                batchId: "pulse-check",
                toolName: "host.pulse",
                arguments: new JsonObject(),
                ttlSeconds: 30,
                ct: ct);
            return Results.Json(result, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpToolCallResult);
        }).RequireMistyBerryAdmin();

        app.Run();
    }

    /// <summary>
    /// 在脱离请求 HttpContext 的后台工作器中以显式委托任务身份执行通知发送
    /// </summary>
    /// <param name="sdk">注入的内核 SDK 客户端抽象</param>
    /// <param name="delegatedTaskToken">内核签发的剥离 Sudo 委托任务令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    public static async Task RunBackgroundWorkerAsync(
        IMistyBerryKernelSdkClient sdk,
        string delegatedTaskToken,
        CancellationToken ct)
    {
        var scopedSdk = sdk.WithDelegatedTask(delegatedTaskToken);
        await scopedSdk.GetContextAsync(ct);
    }
}
```

## AI 服务兼容性

[Runtime 管理库](../apps/system/ai-runtime/management/MistyBerry.AiRuntime.Management.csproj) 独立导出为 `MistyBerry.AiRuntime.Management 1.4.1`。在完整仓库完成根还原、构建后执行 `bash scripts/sdk/export-sdk-artifacts.sh --nuget-only`，再锁定还原 AI 配置和 MistyBerry Agent 后端。管理库使用与 CLI 相同的目标、所有权和预览算法。更新库需递增制品版本、消费方引用与锁文件，不覆盖旧包。桌面适配器使用 [ADR 0057](adr/0057-ai-settings-management.md) 所述的应用私有路由。仅调用模型且不使用能力目录的应用无需依赖此制品。

仅调用 AI 的应用继续使用既有内核 SDK 路由和身份票据，无需新增能力或直连运行时。普通对话、流式输出、CLI 轮次和控制请求保持原有数据契约。宿主需随首次内核升级预置 [MistyBerry AI Runtime](../apps/system/ai-runtime/README.md)。服务断线时已派发的调用可能进入待核对状态，调用方应检查原调用回执，避免重复计费。

AI 配置 1.4.0 通过 `client.appBackend.request` 调用[本应用后端](../apps/system/ai-settings/server/Program.cs)。下表中的路径只在该应用的代理内有效。服务端按在途管理员和非 root Linux UID 隔离清单，拒绝委托任务。写操作还要求 `ai.settings/edit`、`audit.write` 和有效的短时提权。

| 操作 | 输入与结果 |
| --- | --- |
| `GET /management` | 返回清单、版本、引擎目录及写权限标记。写权限标记不代表已经提权。 |
| `POST /management/save` | 提交 `version` 和完整 `profile`，返回新快照。旧版本返回 409，刷新后重新核对改动。 |
| `POST /management/plan` | 提交当前 `version`，返回变更列表、托管项及 `reviewId`。同账号的新预览会使旧预览失效。 |
| `POST /management/apply` | 提交 `version` 和 `reviewId`。五分钟内限用一次，执行前重新检查目标文件。超时或断连后重新预览，避免重放写入。 |

### 工作区 CLI 引擎

`MistyBerry.AppSdk 1.0.0` 的 `Engine` 接受 `codex`、`agy`、`opencode`、`deepseek-harness` 和 `cursor`。新增三项只可在有 `workspaces.read` 与 `workspaces.rw` 的前台工作区发起流式轮次，拒绝委托任务、洁净室和独立补全。历史和审批请求需传入原引擎。平台命令行参数与可执行文件由内核控制。

`SessionOperations`、`Modes`、模型输入和推理档位来自本次协商。原生模式 `default` 允许写入，`plan` 只在引擎声明时开放。保留模型 ID 原文，包括看似 JSON 的 DeepSeek Harness 标识。目录没有模型时先检查 `LoginRequired` 和警告。`canLoad=false` 的可续接记录可以关联，禁止伪造正文和分叉。用量估算不能当作厂商剩余额度。见[第六阶段验证范围](ai-roadmap.md#第六阶段的引擎接入)。

## MistyBerry Agent 模型轮次

[Agent 1.13.0](../apps/mistyberry-agent/README.md#选择会话引擎) 使用 Runtime 管理库读取能力，不读取用户目录。以下字段和路由由应用自身定义，见 [ADR 0058](adr/0058-agent-api-modes.md)。

- 项目选择逻辑模型时使用 `defaultEngine=custom` 和 `defaultApiMode`。模型会话的 `apiMode` 必须是 `direct` 或 `assistant`。创建、续发和入队都要显式传入该策略，后端派发时按已保存的会话复核，拒绝切换策略和跨引擎参数。
- 创建会话、续发或派发队首后，窗口取得运行中模型会话的 `id` 和 `turnKey`。窗口立即通过应用代理发起 `POST /sessions/{id}/run`，请求体仅需 `turnKey`。该请求保持前台账号有效，直到完成本轮模型调用、工具执行及上报。事件仍走会话流。
- 核验在途身份和会话归属后按账号、会话和轮次原子领取。重复领取相同轮次只返回状态。未领取 30 秒后标记为中断，执行最长 30 分钟。停止操作或执行请求断开会取消本轮。传输异常时读取已有事件，不自动重发。中断不会撤销已发生的费用或文件变更。
- 直连只构造 `Messages=[{role:"user",content:原文}]`，保留模型路由和系统预算。编程助手通过 `GET /engines?engine=custom` 返回 `assistantPolicy` 供核对。CLI 会话由各自原生协议管理，无需领取模型轮次。

### 编程助手与协作接口

`assistantPolicy` 返回 `version`、`systemPrompt`、`historyTurns`、`contextChars`、`maxCalls`、`maxTools`、`maxOutputTokens` 与 `maxTokensPerCall`。助手可按轮提交 `skipHistory: true`，由应用在选取历史之前处理。`workspaceTools` 和 `mode` 只控制当前轮。`plan` 可读文件，`accept-edits` 另开放 `apply_patch`，`sandbox` 另开放 `run_tests`。工具声明和后台执行都检查授权。直连拒绝扩展字段，不带编程提示词。

以下操作由包内客户端使用 `POST /workbench/{operation}` 发出，请求体为 `{ "args": [...] }`。只接受前台账号请求，禁止委托任务。参数顺序见[工作台契约](../web/packages/contracts/src/devWorkbench.ts)。

| 操作 | 校验与返回 |
| --- | --- |
| `previewEdit`、`previewTask` | 按会话与当前审批标识读取临时快照。文件差异、测试清单或输出及本次版本不写入审批通知 |
| `approveAction` | 确认写入时传入 `editRevision`。运行和输出分别传入 `task.revision`，只有输出审批可以开启 `shareOutput`。未获准的输出不进入模型和会话记录 |
| `sessionGoal`、`advanceGoal` | 保存、预约、暂停、清空、验收和按版本推进。可预约前台提醒，`offline: true` 被拒绝。推进时检查会话游标、队列、期限和目标额度。助手继续通过 `/run` 领取轮次 |
| `projectTeam`、`mergeTeam` | 按项目保存团队，成员只能依赖在自己之前的会话。派工需匹配团队版本。合并需要同账号短期凭证，执行前重验分支、提交、路径和团队版本 |

授权和状态以受理时的服务端检查为准。订阅只用于唤醒重新读取，流中断不会触发计费重试。详见[审批和派工决策](adr/0069-agent-harness.md)。

## 轮次事件、能力与上下文

MistyBerry.AppSdk 1.0.0 的模型列表通过 `InputModalities` 返回输入类型。模型元数据 `capabilities` 中的 `Vision` 允许图片。原生目录使用 `InputModalities` 和 `SessionOperations`，ACP 按握手结果收敛。`MistyBerrySdkAiMessage.Images` 和 `MistyBerrySdkAiCliTurnRequest.Images` 使用 `MistyBerrySdkAiImage(MimeType, Data)`，只接收带格式校验的 Base64 图片，拒绝远程地址。逻辑模型网关再核对路由，禁止非用户角色携带图片。

`MistyBerrySdkAiStreamChunk` 在结束帧中提供可选的 `PromptTokens` 与 `CompletionTokens`。调用方必须收到结束帧并检查 `FinishReason`。Agent 在 `GET /sessions/{id}/events` 和事件流中提供相同的 `metadata`，`schema` 为 `mistyberry.turn.v1`。按会话和 `sequence` 增量读取，按 `turnId` 关联。`type` 包括 `turn.start`、`message.delta`、`reasoning.delta`、`tool.update`、`usage`、`plan`、`permission.request` 和 `turn.end`。工具用 `toolId`、`status` 关联。终态 `terminal=true`，`status` 取 `completed`、`interrupted` 或 `failed`。导入历史是对话摘录，不代表执行了一次新推理。

`POST /workbench/{operation}` 使用 `args` 位置参数，类型见[工作台契约](../web/packages/contracts/src/devWorkbench.ts)。`beginAttachment`、`uploadAttachmentPart`、`completeAttachment` 按账号和工作区校验文件。`previewAttachment`、`previewQuote`、`previewSource` 返回绑定范围和版本的 `reference`。新建、续发及排队分别在 `attachments`、`quotes`、`references` 中传引用。提交时重新读取，过期返回 409，队首不出队。API 直连拒绝这些字段。具体配额见[附件和引用](../apps/mistyberry-agent/README.md#核对本轮上下文)。

原生控制请求增加 `Engine`。使用 `agy` 时仅开放列表、预览、整段分叉、单次审批和中断。内核验证前台身份、工作区和写权限，Runtime 绑定当前会话和一次性申请。当前客户端不代管厂商 OAuth 令牌。管理预览返回 `resources`、`blocked`，每项含 `target`、`kind`、`name`、`authorized`、`managed` 和 `state`。冲突时不返回 `reviewId`，提交成功后返回重新核对的结果。

## Codex 工作区交互

[ADR 0054](adr/0054-codex-interactions.md) 与 [MistyBerry Agent 1.7.0](../apps/mistyberry-agent/README.md) 对应 MistyBerry.AppSdk 0.5.0。应用先用 `OpenAiCliTurnStreamAsync` 打开流，为前台 Codex 工作区提供新的 `ControlId`（每轮独立的 N 格式 GUID）。0.6.0 也允许前台 agy 工作区携带此字段。洁净室和委托任务不携带。自定义 `IMistyBerryKernelSdkClient` 实现升级时需增加 `ControlCodexAsync`。

`POST /sdk/v1/ai/cli/codex` 使用 `MistyBerrySdkCodexRequest`，返回 `MistyBerrySdkCodexResponse.Data`。每次必须有前台调用身份、`ai.invoke`、`workspaces.read` 及有效的当前账号工作区。应用不得传入宿主路径。

| Action | 参数和约束 |
| --- | --- |
| `steer`、`interrupt` | 当前轮次的 ControlId。追加文本由 Text 提供，RPC 使用实际线程和轮次编号 |
| `approve`、`decline`、`answer` | ControlId 与一次性 RequestId。answer 按问题顺序提交二维字符串数组。过期、重复或跨轮次操作拒绝 |
| `list`、`archived`、`read` | 分页游标使用 Text，预览使用 ThreadId。仅返回相同工作目录的线程 |
| `fork`、`archive`、`unarchive` | 需要 workspaces.rw、ThreadId 和预览 Revision。分叉可指定 ThroughTurnId |
| `tools` | 还需 mcp.invoke。枚举已配置服务的工具名称、说明和版本，不输出服务地址、密钥或原始配置 |

交互流增加 `activity`、`approval`、`question`、`interrupted` 事件。工具和交互事件的 Content 是过滤后的 JSON。中断通知后仍需消费终帧。服务端请求只允许当前交互式轮次按类型回应。权限请求仅支持显式确认本轮网络权限。MCP 仅支持无需额外字段的确认表单。未知方法拒绝。原有 CLI 扩展查询和变更端点也要求前台身份，操作 MCP 时需 mcp.invoke。扩展启停第一次取得 ReviewId，经用户确认后以相同目标提交第二次请求。

部署先升级内核再升级应用。旧应用保留原有 NuGet 锁。回退按相反顺序执行。工作区目录不匹配或原生续接失败时，交互流报告失败，避免在新线程中丢失上下文。
