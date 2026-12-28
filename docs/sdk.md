# SDK 契约与版本管理

## 区分制品

| 契约 | 定义位置 | 消费方 | 发布依据 |
| --- | --- | --- | --- |
| `Harbor.Vector` | [向量计算](../sdk/Harbor.Vector/) | 相册等本机计算后端 | `0.1.0-dev.2`，只提供计算，持久化归应用 |
| `Harbor.AppSdk` | [SDK 工程](../sdk/Harbor.AppSdk/) | 独立后端 | `.artifacts/sdk/nuget/` 中的版本化 NuGet 包及 `packages.lock.json` |
| `@harbor/desktop-sdk` | [公开导出](../web/packages/module-sdk/package.json) | 独立前端 | `.artifacts/sdk/npm/` 中带版本的 tgz，复制到应用 `web/vendor/` 后由 `pnpm-lock.yaml` 锁定 |
| 应用清单 | [HarborPackageManifest](../sdk/Harbor.AppSdk/HarborPackageManifest.cs) | Packager、内核、应用 | `manifest.json` 的 `schemaVersion` 与应用 `version` |
| UDS、HTTP、事件与工具 | [后端客户端](../sdk/Harbor.AppSdk/HarborKernelSdkClient.cs)、[桌面协议](../web/packages/contracts/) | 内核、Shell、应用 | 对外路径、字段、权限、错误码和行为的兼容性测试 |

应用版本、清单格式、SDK 版本与内核版本独立演进。禁止把 `@desktop/*`、工作区链接或 SDK 源代码路径泄露到交付包中。

## 版本规则

- SDK 遵循 [SemVer 2.0.0](https://semver.org/lang/zh-CN/)。稳定版的不兼容变更升主版本，兼容新增升次版本，兼容修复升补丁版本。`0.x` 阶段也必须记录破坏性变更，建议升次版本并同步迁移。开发制品用唯一预发布版本，例如 `0.2.0-dev.7`。
- 已发布的同名同版本内容不可变。校验摘要不符时停止，核查来源、构建输入与版本。禁止通过删除锁文件、覆盖已发布包或清空共享缓存来接受未知内容。
- 新字段优先可选，并定义省略、空值和默认值。删除或重命名、缩小取值范围、更改权限或错误语义、改变事件顺序保证前，应先提供迁移文档和弃用期。安全修复需提前中止旧行为时记录影响与替代方案，禁止兼容性降权。
- 错误响应使用稳定 `code` 和本地化 `message`，客户端仅依赖机器码。对写接口注明重复提交行为、超时、取消和并发版本冲突。新增能力由清单显式声明并经审批，升级不得自动扩大授权。

## 开发制品 0.2.0-dev.4

Harbor Agent 1.1.0 使用 `Harbor.AppSdk 0.2.0-dev.4`。旧 `dev.3` 的 Agent 本地缓存与仓库源码导出件摘要不同，旧缓存缺少 `ResponseDrainTimeout = TimeSpan.Zero`。新版本从当前源码重新导出并锁定，保留旧归档，公开 API 和线协议保持不变。其他独立应用沿用各自锁定版本。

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

## 显式身份与版本迁移

参见 [ADR 0002](adr/0002-request-and-release.md)。本轮候选版本为 Harbor.AppSdk 与 Harbor.Sqlite `0.2.0-dev.2`、桌面 SDK `1.1.0-dev.3`。旧版应用缺少在途标识时将无法调用用户级接口。先升级 SDK 和消费方，再切换代理。后台回调使用内核注册的任务凭据，不保留用户提权。非浏览器写请求也须显式提供目标管理源的 Origin。

独立前端通过 `@harbor/desktop-sdk` 使用 `createTranslator`、`desktopLocale`、`resolveDesktopTimeZone`、`createFallbackUuid` 和 `copyTextToClipboard`。使用 `bindModuleTheme` 订阅并在销毁时释放监听。剪贴板失败提供手动复制提示。UUID 回退仅用于请求关联，不可作令牌。归档哈希变更时更新版本、消费者的 vendor 文件与锁，并保留仍被使用的旧制品。

## 后台目录授权

桌面 SDK `1.1.0-dev.3` 起可调用 `client.dialogs.selectDirectory({ backgroundIndex: true })`。需要新版 Shell、内核、文件服务及应用能力 `service.local-files.sources`。系统选择器单独确认账号主目录内的目录及 30 天有效期。取消不签发。普通选择器返回的临时授权不能用于后台索引。后台目录对账只交付授权范围内的文件名、相对路径、版本与节点标识等元数据。选择器中的原件预览默认关闭，勾选后为本次授权设置 `preview` 和 `media`。此时仅允许在途用户读取受限照片和视频。另勾选后台媒体授权才会签发 `derive=true`，允许应用后台按版本读取媒体用于派生图与另行启用的本地分析。可单独选择大视频 `largeVideo=true`。两者均要求原件授权。重新选择会轮换代次，原代次的访问凭据和共享失效。相册仅在核实当前授权和文件一致后承接人工整理。智能分析和指定用户共享需在应用中单独操作。

浏览器用 `appBackend.createStreamTicket` 取得直连 URL。普通流票据只能使用一次。专用 `/_playback/` 路径的 GET 视频引用允许同会话在 30 分钟内多次请求同一路径并按 Range 定位。不可携带额外查询参数，重新登录或重启内核后须重新获取。详见 [ADR 0007](adr/0007-photo-library.md)。

通过 `HarborKernelSdkClient.InvokeAppServiceAsync` 访问目标 `local-files` 的 `sources` 服务。应用实例凭据、在途身份和授权由内核核实，应用不能提供替代根路径。重复授权同一根会轮换代次。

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

负载抢占时暂停并延后重试。文件遍历仍需检查整个授权根，游标用于减少传输及写入量。事件日志最多保留 65,536 条。轮询和 SSE 首次响应头 `X-Harbor-First-Event` 表示最早保留序号。游标过期返回 HTTP 410，重新读取权威快照后从保留窗口起点回放，按业务键去重。不要用事件代替授权核验。

`RunLowPriorityBatchAsync` 只在许可有效时调用工作器。内核按采样结果签发 800 毫秒许可，撤销、过期或失联应停止派发。工作器必须传递取消令牌，在短事务内提交结果并持久化游标。长时文件扫描由内核单独监视，最长 15 秒。

`SqliteDatabase.VisitAsync` 的行与 `VisitBlob` 的字节视图只在同步回调期间有效，跨回调保留数据须自行复制。相册用 `Harbor.Vector` 处理定长小端 Float32，按授权根代次、账号、用途和模型隔离检索。缓存和向量表均由应用管理。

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

提供者实现 `GET <pathPrefix>/roots`，对在途账号核权，返回 JSON 数组，如 `[{"id":"workspace-1","root":"/home/demo/project"}]`。目录必须归当前账号且在主目录内。有限期的授权另返回 `expires` 毫秒时间戳，续期或重新授权须轮换 `id`。禁止返回其他账号路径、令牌和业务数据。实际示例见 [Code](../apps/harbor-code/server/Program.cs)、[Agent](../apps/harbor-agent/server/Workspaces.cs) 和[相册](../apps/harbor-photos/server/Program.cs)。

文件管理通过 `GET /libraries` 获取按键分组的名称，通过 `GET /libraries/{key}` 合并第一层内容，支持 `page`、`pageSize` 和 `search`。根路径由提供者给出，经过文件权限与隐私检查，用户输入不能替换。库无可用提供者时返回 404，全部提供者故障时返回 503，交付前来源变化时返回 409。

### 协作与写入边界

桌面选择器对外发布单独确认。普通目录读取许可不包含分享或写入原件。对方只能访问已发布的版本，角色、原件访问和有效期逐次生效。相册的新共享默认只提供去元数据的派生预览。动态相册同步以发布时目录代次为上限。见[共享说明](harbor-photos.md#共享与收件)。

用户通过 `dialogs.saveFile` 授予单个目标。签发时不存在的文件首次写入遇到重名会失败，避免在选择与提交之间覆盖其他写入。相册导入仅接受匹配格式的媒体，提交后回读核对，既有相同内容可确认成功。移动和回收使用文件管理的 `review-files` 意图，文件管理重查当前普通用户权限并二次确认。

文件管理 1.10.0 的 `sources` 服务新增 `POST replace/{source}/{key}`。相册通过 `InvokeAppServiceAsync` 交付 `grantToken` 和有限的 `patch`。只支持当前前台账号在系统选择器中确认的同一既有 JPEG。内核核对目录授权、文件版本和单项写许可，向文件管理转发核准的目标与期限。成功后旧指纹失效，原件的明文备份留在同目录。异常时先检查文件和备份，禁止无条件重试。详见[单文件写回](adr/0011-photo-writeback.md)。

手机备份复用外部传输隔离域。仅单独签发的 `backup` 凭证和对应访问码可以投递原件。手机不能获取来源清单、桌面会话、审核预览或写文件令牌。交付、撤回和保留范围见[手机备份决策](adr/0012-photo-mobile-backup.md)。相册 0.7.0 的 `/semantic` 仅供相册前台使用，模型、查询和结果不通过 MCP 开放。

## 受控相册查询

相册 0.6.0 在查找与结果兑换时复查隐私可见性。已隔离、检查中和私密相册条目均不交付。客户端口令、密钥、检测类别和私密相册接口不进入 MCP 服务。应用另有权限读取的 Files 原件仍由文件服务自己的授权约束。见[隐私决策](adr/0009-photo-privacy.md)。

从 Harbor Agent 1.2.0 的「搜索相册」手动发起。调用方清单和管理员授权均需 `mcp.tickets`、`mcp.invoke`、`service.harbor-photos.media-search`。不向对话或模型发送查询及结果。提供方相册 0.5.0 声明 `media-search` 服务和 `open-results` 意图。调用入口需有实际前台账号，不允许开发会话代替已安装应用。

1. 在途后端申请仅含 `media.search` 的一次票据，最长使用窗口由本次请求的 120 秒及结果表期限共同限制。通配票据不能调用此工具。
2. 通过 `CallMcpToolAsync` 传入 `{"provider":"harbor-photos","query":"海港 落日"}`。非空查询最多 120 字符，按空格取交集，最多核验 100 个候选。只返回 `{"reference":"一次性引用"}`，不附命中数量、路径、特征或凭据。
3. 用 `client.intents.send({ appId: "harbor-photos", intent: "open-results", payload: { reference } })` 打开相册。相册复核当前版本与目录，内核再检查发起方权限、账号、票据撤销和期限。引用一次性使用，进程重启、过期或容量淘汰后需要重查。未安装、禁用或失权时拒绝交付。
4. [Harbor Agent 请求实现](../apps/harbor-agent/server/Photos.cs)、[内核代理](../kernel/Harbor.Kernel/Packages/SdkMediaSearch.cs)和[相册兑换](../apps/harbor-photos/server/Discovery.cs)构成同一调用链。不能以普通应用服务调用替代票据。

## 预算和审批

管理员在有效 Sudo 内使用 `PUT /api/system/ai/budgets` 配置 `scopeKey`、`dailyLimitUsd`、`maxOutputTokens` 和 `maxConcurrency`。范围为 `global`、`app:<id>`、`account:<id>` 或 `task:<appId>:<taskId>`。受托付费任务需要匹配正在运行且未取消的任务及其独立策略。金额用十进制字符串，按 UTC 日计算。SDK 非模拟聊天与嵌入调用在外发前写入预占记录，按输入字节估计和输出上限计价。该估算不能替代提供方的实际用量回执。未取得回执或重启遗留的预占标为 `unconfirmed`，管理员核对后通过 `PUT /api/system/ai/budgets/{id}/settlement` 提交 `{"cost":"0.012"}`，重复核销返回 409。派发前已知取消时按零费用释放。派发后的超时和无法确认的账单不会自动退款或改走其他渠道。

CLI 的单轮文本调用要求有效在途身份。管理员通过 `PUT /api/system/ai/cli-reservations` 提交 `engine`、`model` 和十进制字符串 `ceilingUsd`。未配置正数上限时拒绝执行。有配置时使用同一预算账本预占并记录用量，CLI 返回的令牌数无法证明实际价格，仍须按原调用号核销。

`Harbor.AppSdk 0.2.0-dev.3` 新增统一流式 CLI 端点 `POST /sdk/v1/ai/cli/turns/stream`（`OpenAiCliTurnStreamAsync` / `StreamAiCliTurnAsync`，参见 [ADR 0004](adr/0004-unified-ai-cli-runtime.md)），支持 `workspace` 与 `cleanroom` 两种运行形态，由内核统一校验调用身份、工作区归属与读写能力、协议归一化、取消强杀及账本落库。后台委托任务必须配置正数 `ceilingUsd` 与预算策略；在途用户的交互式会话在配置了预占上限时走严格原子预占，未配置预占上限时仍受并发策略约束并自动记账。既有的 `/sdk/v1/ai/cli/invocations` 仅保留作 `0.2.0-dev.2` 兼容过渡。

受控导出只开放新建文本文件。登录用户向 `POST /api/governance/exports` 提交 `appId`、`version`、`taskId`、`name` 和 `content`。名称只能使用 ASCII 字母、数字、连字符和下划线。管理员按现有审批接口决定后，申请人使用有效 Sudo 将相同参数提交到 `POST /api/governance/consents/{id}/export`。仅授权了 `workspace.rw` 的启用版本可写入内核隔离目录 `approved-exports/<account>/<app>/<name>.txt`。执行前申请人可调用 `POST /api/governance/consents/{id}/cancel`。执行中断时重试只核对目标，不覆盖已有文件。无法核对时停止并人工检查。

使用同一申请账号、新鲜 Sudo 和相同参数调用 `POST /api/governance/consents/{id}/export/rollback`。只撤回内容仍与批准摘要一致的普通文件，移入同目录下的 `.<id>.reverted`。同一账号和应用不能复用已认领的任务号。回滚不会撤销已发生的上游费用。
