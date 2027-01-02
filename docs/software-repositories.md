# 软件中心 JSON 包源

软件中心先同步 `index.json`，从中展示名称、描述、版本、图标和安装包地址。用户选择安装或更新后，内核才从该源读取对应的签名 `.mbpkg`。宿主机 APT 继续负责包内声明的系统依赖。设计依据见 [ADR 0016](adr/0016-store-json-index.md)。

## 订阅和使用

1. 打开「软件中心 → 包源管理 → 添加包源」。远程源填写完整索引地址，例如 `https://repo.example.org/stable/index.json`。本地源填写**宿主机**上的 JSON 文件绝对路径或目录，例如 `/srv/mistyberry/repo/index.json`。
2. 启用后选择「保存并同步」。进入「软件仓库」，按名称、应用 ID 或描述搜索。展开「安装包地址」查看来源。同源、同发布者、同一应用只显示一个优先版本，历史版本仍可保留在索引中。不同源独立显示。
3. 「发布者受信」表示本机已信任该密钥，归档在安装时验签。「已验签」表示本机扫描过相应归档并完成验签。未信任的包不能从仓库安装。新增信任前通过独立渠道核对公钥。管理包源、安装和更新需要短时提权。
4. 发布新版本后，在「包源管理」同步对应源。同步失败时，同一地址保留上次成功的列表，可重试。修改地址或类型时丢弃旧索引。停用源后不再列出其中的软件，也不能通过该源安装。已安装应用不受影响。

内置源 `local://package-repo` 根据数据目录下的 `package-repo/*.mbpkg` 自动生成索引。登录后可访问 [本机索引接口](#内置源和自定义源)。自定义目录优先使用维护者提供的 `index.json`。目录缺少该文件时扫描顶层包。需要严格控制上架范围时，直接配置 JSON 文件路径，文件丢失即报告同步失败。

## 发布一个静态仓库

只在发布机使用 Python 3 标准库。运行 MistyBerry 的主机无需安装 Python 或额外的软件仓库服务。准备独立的发布目录，只放计划上架且已按[发布流程](packaging.md)验签的包和公开图标。签名私钥、内部构建目录和未发布文件均放在仓库之外。

从源码根目录执行以下命令。将 `REPO` 设为已准备好的发布目录。若已有手工维护的索引，先备份，生成器会整体替换该目录的 `index.json`。

```bash
REPO=/srv/mistyberry/repo
(cd web && pnpm run build:shell)
python3 scripts/packaging/build-index.py "$REPO" \
  --name "MistyBerry 稳定版" --description "已发布的桌面应用" \
  --icons-dir web/apps/shell/dist/store-icons
```

也可省略 `--icons-dir` 和 Shell 构建。图标依次取维护者提供的 `icons/<appId>.png`、`.webp` 或 `.svg`，Shell 同名图标，包内 PNG 或 WebP，最后取 Shell 通用图标。缺少资源时 `iconUrl` 为 `null`，由桌面使用清单图标。包内 SVG 需自行审阅后放入 `icons/`。生成器校验清单记录、计算归档摘要并原子替换索引，独立验签仍按发布流程进行。

把整个目录交给已有的静态站点或作为本地包源。远程发布时先上传图标和不可变的版本包，最后替换索引。保留旧包供尚未同步的客户端使用。生产源使用 HTTPS，受控开发网可使用 HTTP。

## 签名、更新和离线镜像

在发布目录外保管索引签名私钥，客户端只需要公钥。发布者可以为索引和软件包使用不同密钥。以下命令在源码根目录执行，构建产物路径对应 Linux x64。先准备已验签的包、独立公私钥和空闲的镜像目标名。

```bash
CLI=sdk/MistyBerry.Packager/bin/Release/net11.0/linux-x64/publish/mistyberry-packager
REPO=/srv/mistyberry/repo
python3 scripts/packaging/build-index.py "$REPO" --valid-days 30
"$CLI" sign-index "$REPO/index.json" /secure/repo-private.pem
"$CLI" verify-index "$REPO/index.json" /secure/repo-public.pem
python3 scripts/packaging/mirror-index.py "$REPO" /srv/mistyberry/offline-01 \
  --public-key /secure/repo-public.pem --packager "$CLI"
```

1. 发布 `index.json` 及相邻的 `index.json.sig`。签名覆盖用途前缀和原始字节，二次格式化也会失效。`verify-index` 只检查签名。生成器支持 1 至 90 天的有效期，默认 30 天。续期时重新生成再签名。
2. 在「受信任发布者」中核对并导入公钥，添加源时选定索引签名密钥。绑定源需通过验签、时间检查和回放保护。发布时间最多领先本机 5 分钟。旧于最近成功快照或同一发布时间却不同摘要的元数据均被拒绝。同步失败仍能用有效的旧快照，过期或撤信后禁止展示、取图和安装。换地址或密钥重新同步。解除绑定需删除源后重新添加。
3. 未绑定源明确展示索引未验签，归档仍需验证受信发布者。启用 ETag 的 HTTP 源支持条件刷新。图标缓存限 16 MiB、最长 10 分钟。归档按 4 MiB 分片，暂停在请求之间生效。服务端忽略 Range 时从头获取完整归档。摘要或版本改变后重新下载，安装前复核源和归档。
4. 镜像工具也接受 HTTP 或 HTTPS 索引地址。在 Linux 上构建新目录，只接受相对资源地址，保留原始索引和分离签名，逐包核对大小和摘要。目标父目录必须已存在，拒绝覆盖已有目录。离线机绑定同一索引公钥和需要的包发布者公钥。镜像需要包含当前版和计划回退版，且在使用时仍在有效期内。需要宿主 APT 依赖的包须预先满足系统依赖。

### 更新与回退

默认优先稳定版。多源时按账号配置的顺序选取同发布者的可更新版本，同优先级比较语义版本。可单独允许预发布版、锁定或解锁应用。锁定在当前账号的软件中心生效。软件仓库按页渲染，客户端先请求完整目录，超出 4 MiB 的源需拆分。

在「软件中心 → 待升级」中查看每个已安装软件包的推荐版本、来源和大小。侧栏数字为全部待升级数量，收起后悬停图标可查看数量。侧栏收起状态由 SDK 在当前浏览器中记忆。

「待升级」和「已安装」中的「一键升级」会打开审批窗口。按钮上的数量只包含当前搜索和分类筛选结果中可升级的软件包。要升级全部软件包，请在「待升级」中清空搜索。可在批量审批时取消勾选部分软件包，确认后按现有流程提权和安装。切换选项卡不会中断下载。

批量更新前逐项查看权限和依赖变化。审核后版本或授权变动会要求重新确认。失败后先刷新核对已安装版本，再决定是否重试。无法确定同版本重装结果时人工复核。历史版本只能显式选择并确认降级，不能替换已安装的发布者。系统包遵守出厂版本限制。应用数据库回退须按各应用文档恢复备份。普通应用回退应保留签名归档和已验证的离线镜像。

## 索引格式

以下示例用于说明字段。发布者标识、字节数和摘要是示例值，实际发布由[生成脚本](../scripts/packaging/build-index.py)从归档提取。

```json
{
  "schemaVersion": 1,
  "name": "MistyBerry 稳定版",
  "description": "桌面应用",
  "updatedAtMs": 1798400000000,
  "expiresAtMs": 1800992000000,
  "packages": [
    {
      "appId": "mistyberry-photos",
      "name": "相册",
      "description": "浏览照片与视频，整理相册并与指定用户共享",
      "version": "0.7.6",
      "icon": "mistyberry:mistyberry-photos",
      "iconUrl": "icons/mistyberry-photos.svg",
      "fileName": "mistyberry-photos-0.7.6.mbpkg",
      "downloadUrl": "pool/mistyberry-photos-0.7.6.mbpkg",
      "publisherKeyId": "0123456789abcdef",
      "sizeBytes": 52107155,
      "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
      "capabilities": [],
      "aptDependencies": []
    }
  ]
}
```

| 字段或行为 | 约束 |
| --- | --- |
| `schemaVersion`、`packages` | 版本为 1。外部索引最多 4 MiB，同一应用 ID 和版本组合在一个索引内唯一 |
| `name`、`description`、`locales` | 应用名称必填，描述可为空。有对应语言时优先显示本地化名称和描述 |
| `iconUrl`、`icon` | 图标地址可省略。支持 SVG、PNG、WebP，最多 256 KiB。加载失败回退到符号图标 |
| `downloadUrl`、`fileName` | 以索引所在目录解析相对路径。省略地址时使用文件名，省略文件名时由地址末段推导。文件名必须是单个 .mbpkg 名称 |
| `publisherKeyId`、`sizeBytes`、`sha256` | 安装包必须提供发布者标识、精确字节数及 64 位十六进制摘要。单个包最多 256 MiB |
| `capabilities`、`aptDependencies` | 与签名清单一致，缺省视为空集合。安装前比对权限和依赖，防止索引隐去软件实际要求 |
| 其他元数据 | 生成器保留后端标记、语言、组件和文件处理器。外部源自报的验签状态无效 |

远程图标和安装包必须与索引具有相同协议、主机和端口，不跟随重定向。建议仅提供公开的静态地址，避免将任何凭据写入 URL。自定义本地源只接受仓库内的相对路径，禁止目录穿越和资源符号链接。桌面通过同源受控入口读取图标，不直接联系第三方图标主机。

## 内置源和自定义源

| 接口 | 行为 |
| --- | --- |
| `GET /api/system/apps/local-repo/index.json` | 返回内置仓库的 JSON，安装包相对该接口解析。内置仓库自动维护同名文件，请勿手工覆盖 |
| `GET /api/system/apps/overview` | 聚合启用源的本地化条目、安装状态、权限和依赖。内置源复用已验签快照，文件集合、长度、修改时间或发布者变化时重扫。自定义源读取同步缓存 |
| `POST /api/system/apps/sources/{sourceId}/refresh` | 显式同步。内置源强制重扫，自定义源重新读取索引 |
| `GET /api/system/apps/sources/{sourceId}/icon/{appId}?version=…` | 从已同步且启用的源读取对应图标。内置图标由 Shell 的 `/store-icons/` 提供 |
| `POST /api/system/apps/download-source` | 提交 sourceId、appId、version、publisherKeyId、sha256 和空授权数组。每次请求返回 downloadedBytes、totalBytes 和 complete |
| `POST /api/system/apps/install-source` | 桌面提交源、应用、版本、发布者、摘要和授权选择。内核决定下载地址，复核当前源、大小、摘要、签名、权限和系统依赖 |

包源可指定 `indexKeyId`，列表通过 `indexVerified` 和 `indexExpiresAtMs` 报告索引状态。安装时 `expectedUpdatedAtMs` 绑定审阅时的安装记录，首次安装传 0，旧客户端省略时仍检查发布者和降级。只有用户已确认降级才传 `allowDowngrade: true`。

升级时一起更新内核与 Shell。旧索引可继续使用符号图标。缺少大小或摘要、跨站下载、依赖信息不全的旧源需重新生成后同步。已有本地上传和已安装应用保留。恢复旧版前核对[部署与回退](deployment.md)。

## 优化验收表

以下五项已有候选实现。分页为客户端分页，未开启服务器分页。回退依赖可用的历史包或离线镜像。生产切换和真实大仓库的资源指标另验。

| 顺序 | 工作 | 通过条件 |
| --- | --- | --- |
| P1 · 1 | 发布索引签名、过期时间和版本回退保护 | 换源、篡改、过期或回放旧索引时有明确提示并保留上次可信快照。包签名继续独立验证 |
| P1 · 2 | 增量同步、图标缓存和下载断点续传 | 未变化时只做条件请求。中断可恢复，版本或摘要改变时丢弃旧分片，损坏包不得安装 |
| P1 · 3 | 权限与依赖差异确认、批量更新 | 安装前展示新增权限和依赖。拒绝后零安装，部分失败逐项可查、可重试，不自动降级 |
| P2 · 4 | 多源优先级、稳定版渠道、版本锁定及历史包管理 | 选择结果可解释，跨发布者不得静默替换。回退需明确授权，清理保留可恢复版本 |
| P2 · 5 | 大仓库分页、离线镜像和故障演练 | 在固定数据集对比首屏耗时、请求量和峰值内存。断网可用本地镜像完成安装与恢复 |

验收步骤见[软件中心 JSON 包源测试](testing.md#软件中心-json-包源)。
