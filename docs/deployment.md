# 生产发布、回退与恢复

适用于 Linux x64 无头服务和可选 Kiosk。部署前阅读[安全规范](security.md)。本手册描述受控生产流程，示例中的服务用户、路径、外部地址须按实际环境核实。

## 独立安装边界

本版本按 [ADR 0074](adr/0074-mistyberry-identities.md) 全新安装。旧实例必须单独备份和验证。禁止复用旧数据库、应用私库、服务凭据和加密密钥。下文的原位升级与回退操作仅适用于同一身份体系内的版本。

## 旧实例数据迁移与验收

先在旧版导出可迁移的业务数据，再在新实例按应用导入。各应用支持的导出格式不同。无法导出或无法验证的项目保留在离线恢复点，记录原因和待办。开发启动脚本会替换本地实例，不提供跨版本数据迁移。

### 切换前建立基线

1. 暂停旧实例写入，保存程序、配置、数据库、应用文件及恢复所需的信任材料。按[数据规范](database.md)取得一致性快照，在隔离环境演练恢复。保留新旧两套 Ladder 运行目录，切换网络前准备独立的管理通道和回退方案。
2. 按账号记录应用版本、业务记录数、原件目录、备份清单、计划和启用状态。核对 Linux 用户名、UID 和主目录归属，在新实例重新创建账号并记录对应关系。不要沿用旧账号 ID、会话、能力票据或授权记录。
3. 安装已签名的新版应用。若新实例已有用户数据，先为其建立恢复点。逐项合并，遇到冲突保留新记录并单列旧值供用户核对。清单和导出文件保存在受限目录，公开报告只写脱敏结果。

### 按应用核对

| 范围 | 验收方法 |
| --- | --- |
| 桌面、Code 与 Agent | 用目标账号检查布局、快捷方式、工作区与历史会话。确认工作区目录存在且归属正确，打开历史卡片检查应用跳转。旧审批、执行租约和待执行任务不随历史记录恢复。 |
| Mind 与 AI 配置 | 核对对话、笔记、供应商、模型、预算和调用历史。重新配置凭据，确认模型引用有效。保留新会话，避免重放历史请求或重复计费。 |
| SSH、数据库与浏览器 | 核对连接配置、密钥引用和浏览器配置。用新实例的密钥库管理凭据，浏览器重新登录。对象存储另行核对桶、实际文件和访问权限。 |
| [相册](mistyberry-photos.md) | 原件、目录授权、索引和私密照片分别验收。目录未授权时先完成下方步骤，避免导入后被清理。 |
| Ladder | 分别核对订阅、节点、分组、绑定和分流规则。比较草稿与实际运行版本，验证 DNS 和转发，再单独检查自动刷新计划。 |
| 主机备份 | 按归档标识核对文件和记录。用对应实例的密钥验证可解密性、文件摘要和归档清单，在隔离目录试恢复。重新加密后应校验新摘要及恢复内容，旧摘要仅用于验证原归档。 |
| 网关、通知与自动任务 | 核对域名、证书、通知接收人、备份目标和清理范围。重新绑定外部账号，确认目标及保留策略后逐项启用，检查下次运行时间。 |

### 相册没有显示原件

1. 由目录所有者核对隐私排除规则，将旧版忽略文件转换为 `.mistyberryignore`，保留 `.nomedia`。确认私密原件不会被普通索引收录，再开启索引。
2. 在「相册目录」选择「添加目录」，选中原件所在目录。按原授权范围选择「读取原件」「后台处理」「大视频分段读取」。无需为迁移开启「对外分享与收集」。
3. 等待首次扫描结束，逐个目录核对可见原件数并抽查预览。关联旧整理数据前核对相对路径、版本和指纹。缩略图、人物匹配和语义向量受权限、模型与处理进度影响，单独记录差异。
4. 私密照片需要所有者在可信设备上用原口令或恢复码解锁，单独转存到新保险箱。重新锁定后再解锁，抽查原件并离线保管新恢复码。普通相册整理备份无法恢复私密原件。

### Ladder 可以转发但未自动刷新

打开「订阅自动刷新计划」，勾选「启用订阅与规则集自动刷新巡检」，按原计划设置时区和检查频率。例如每 5 分钟检查一次，选择「固定间隔」，在「检查间隔（秒）」填写 `300`。保存后重新打开，核对「下次检查」。若提示「内核计划未同步」，检查应用授权后重新保存。巡检只刷新已到期的订阅和远程规则集，间隔为零的项目会跳过。内容变化写入草稿，发布后生效。

### 记录结果与回退

对每项记录旧值、新值、已合并或跳过的原因、验证结果和待办。区分「已导入」「待授权」「待启用」「仅离线保留」。若账号映射错误、数据校验失败或网络转发异常，暂停相关写入，先保全新实例的增量数据。需要回退时停止新版服务及其应用作用域，恢复同一恢复点的旧版程序、数据、服务和信任材料，再核对网络与数据可用性。

## 发布前

1. 记录提交、内核和 SDK 版本、应用 ID 与版本、制品摘要、数据库迁移及兼容范围。完成[验收矩阵](testing.md)，保留上一版完整制品与信任材料。确认维护窗口、值守人和停止发布条件。
2. 备份数据库、应用私有数据、配置与必要的受保护密钥材料。使用[一致性快照](database.md)，在隔离环境验证可恢复性。记录允许的数据损失和恢复时间。不可逆迁移未验证恢复前禁止上线。
3. 检查磁盘、目录权限、系统依赖和服务身份。[HostAgent 单元](../deploy/systemd/mistyberry-host-agent.service)及[内核单元](../deploy/systemd/mistyberry-kernel.service)包含示例 UID、用户、组、HOME 和工具链路径。部署前必须与实际非 root 内核账号、套接字所有者和允许 UID 对齐。
4. 生产入口配置 HTTPS/WSS，保留 Shell、包和预览三个来源。检查外部协议、端口和受信任主机，按需设置 `MistyBerry__PublicPackageOrigin` 和 `MistyBerry__PublicDevPreviewOrigin`。不得直接信任外部转发头或暴露后端监听端口。验证代理下动态地址、Cookie 和 WebSocket。无头模式不得依赖图形组件。

## 文件与服务

| 位置 | 约束 |
| --- | --- |
| `/opt/mistyberry/os/` | 同一发布集的 `mistyberry-kernel`、`mistyberry-mcp-bridge`、`libe_sqlite3.so`、`wwwroot/` 与已签名 `system-packages/*.mbpkg` |
| `/opt/mistyberry/host-agent/` | 受控的 `mistyberry-host-agent` 原生程序 |
| `/opt/mistyberry/ladder/` | **独立运行目录，任何安装、更新、清理、回退均严禁删除或覆盖** |
| `/var/lib/mistyberry-os/` | 持久化库、私有应用、数据和本地发布者材料，禁止随程序目录替换 |
| `/run/mistyberry/` | 运行期套接字和 `host-agent.token`。令牌必须 `0600 root:root`，不能打入制品或备份分发 |
| `/etc/systemd/system/` | 部署匹配版本的服务单元和本机覆盖配置 |

HostAgent 必须配置 `--auth-token-file /run/mistyberry/host-agent.token`。内核只通过 `LoadCredential=host-agent-token:/run/mistyberry/host-agent.token` 获取副本，引用 `%d/host-agent-token`。应用进程不得继承凭据目录或令牌路径。

HostAgent 使用 `RuntimeDirectoryPreserve=yes` 保留令牌。旧进程异常退出后可能遗留 `host-agent.sock`，导致 `ExecStartPost` 提前给旧节点设置归属，新节点却由 root 持有。使用配套的[服务单元](../deploy/systemd/mistyberry-host-agent.service)，在新实例启动前仅清理残留的套接字。遇到链接或普通文件应停止并核查。禁止对整个运行目录递归改权。

### 应用后端停机回收

配额后端通过 `systemd-run --user --scope` 进入用户管理器，内核服务被强制终止时不会自动带走这些进程。必须配套更新内核程序和[内核单元](../deploy/systemd/mistyberry-kernel.service)。内核为每个后端创建 `mistyberry-app-<内核 InvocationID>-<随机标识>.scope`。服务留出 45 秒正常停机时间，退出后由 `ExecStopPost` 仅停止本次启动的作用域。作用域内进程收到终止信号后仍未退出的，3 秒后由用户管理器强制回收。

切换前用内核账号执行 [隔离回收测试](../scripts/verify/backend-scope-cleanup.sh)（`bash scripts/verify/backend-scope-cleanup.sh`），需要可用的 systemd 用户管理器。维护窗口内记录停机前的 `systemctl show mistyberry-kernel.service -p InvocationID --value`，停机后以内核账号执行 `systemctl --user list-units --state=active 'mistyberry-app-<旧 InvocationID>-*.scope'`，将占位符替换为刚才记录的值，确认没有仍在运行的旧作用域。旧版匿名 `run-p*.scope` 不在自动清理范围内，应逐个核实父进程、版本和套接字对端，禁止按名称批量终止。

## 切换与冒烟

先在单独的版本目录校验制品，再按部署环境原子切换。服务单元发生变化才执行 `sudo systemctl daemon-reload`。以下命令只用于已获授权的维护窗口，逐步确认成功。

```bash
sudo systemctl restart mistyberry-host-agent.service
systemctl is-active mistyberry-host-agent.service
test -S /run/mistyberry/host-agent.sock
test "$(stat -c '%U:%G:%a' /run/mistyberry/host-agent.sock)" = 'hope:hope:660'
test "$(stat -c '%U:%G:%a' /run/mistyberry/host-agent.token)" = 'root:root:600'
sudo systemctl restart mistyberry-kernel.service
systemctl is-active mistyberry-kernel.service
curl -fsS http://127.0.0.1:81/health/ready
curl -fsS http://127.0.0.1:81/desktop-config.json
journalctl -u mistyberry-host-agent -u mistyberry-kernel -n 50 --no-pager
```

- 逐项核实两个服务状态、就绪响应、数据库迁移、系统包加载和日志。检查令牌权限，使用隔离测试确认缺失令牌或 UID 不符均拒绝。不得在报告中附原始敏感日志。
- 再从实际外部入口取 `/desktop-config.json`。本机回环请求可以派生回环地址，远程 Host 不得收到硬编码回环地址。验证登录、普通账号访问、静态包、受控 API、事件推送和必要的预览握手。
- 测试授权撤销、敏感操作拒绝、常驻任务恢复及关键读写。使用受控测试账号与可清理数据。启用 Kiosk 时另验开机进入、锁屏与网络中断恢复。

## 已有主机手动激活 AI Runtime

首次迁移时，若要求用户自行安装，把已验证的基线置于 `/opt/mistyberry/os/system-packages/manual/ai-runtime.mbpkg`，由 root 管理。保留其余系统包。将同一发布者签署的候选放入内置仓库，等待内核切换成功再由管理员从软件中心安装。此间依赖 Runtime 的调用不可用。先确认 `ai-runtime` 作为系统包运行，再更新 MistyBerry Agent。请勿手动编辑仓库索引、授权表或数据库。后续兼容的协议更新只需安装较新版本的 Runtime。

[本机切换脚本](../scripts/dev/switch-local-ai-kernel.sh)仅适用于已有的 hope 用户和指定目录布局。由发布负责人在独立、受保护的目录准备脚本副本 `switch-kernel.sh`、`mistyberry-kernel`、`ai-runtime.mbpkg` 和依据可信制品生成的 `release.sha256`。校验清单应绑定这三个文件及本机旧内核、SQLite 动态库。先使用 `--check`，在维护窗口核实备份空间和回退条件。切换时暂停内核，保存并比对数据归档和旧程序。服务就绪失败时恢复旧程序，保留数据恢复点。此脚本不替代常规整机备份、证书管理和不可逆迁移的独立恢复演练。

## 第六阶段引擎升级

1. 等待在途调用和审批结束。保留当前内核、桌面、应用版本和数据恢复点。按用户备份[各平台配置](../apps/system/ai-runtime/management.md#能力边界)与 `~/.config/mistyberry-ai-runtime/managed.json`，保留原所有者与权限。
2. 先更新内核与桌面，刷新已打开的桌面窗口。本次变更新增内核程序白名单和桌面引擎标识，无数据库迁移。后续仅调整 ACP 解析和事件映射时可单独升级 Runtime。
3. 依次安装已验签的 MistyBerry AI Runtime 1.4.0、AI 配置 1.4.0，再按[第七阶段步骤](#第七阶段-agent-升级)安装 MistyBerry Agent 1.13.0。可以从 1.11.0 直接升级，无需先装第六阶段候选 1.12.0。管理库随应用构建，三个应用都要更新。部署不自动下载 CLI、登录厂商或写入用户配置。
4. 用实际工作区所属 Linux 账号安装所需的 CLI，在 AI 配置核对版本和认证。按需选择同步平台，审核文件后再应用。先用临时项目验证[每个引擎](ai-roadmap.md#第六阶段的引擎接入)的能力，特别留意允许写入的原生模式。
5. 回退时，先在新版 AI 配置里取消三个新增目标并复核同步，保留其他平台的托管项。再依次恢复 Agent、AI 配置、Runtime、桌面与内核，以及匹配的数据快照。旧版本无法处理新引擎的会话标识。

## 第七阶段 Agent 升级

已完成[第六阶段](#第六阶段引擎升级)的主机只需更新 MistyBerry Agent 至 1.13.0。沿用原发布者和账号，毋须重启内核或重装 AI Runtime。升级与回退不修改工作区源码。

1. 检查宿主有 Git 2.38 及以上、Bubblewrap 0.8 及以上、util-linux、Python 3 与 Node.js 18 及以上，并验证工作区账号可创建非特权用户命名空间。使用[隔离演练](testing.md#编程助手与团队验收)核对签名、权限与版本。
2. 暂停团队、会话连续推进和队列，关闭自动预约窗口。等待在途轮次结束，确认用户没有待审补丁。停用 Agent，备份完整应用私库并检查恢复副本，保留当前版本的已验签包、授权清单和发布者标识。工作区和未提交的修改单独备份。
3. 用现有软件中心或发布流程安装同一发布者签名的新包。核对旧会话可读、直连策略、审批拒绝、测试隔离、团队版本和费用记录。不要用生产密钥给测试包签名，也不要把沙箱临时发布者加入生产信任清单。
4. 若核对失败，先停用新版本并另存现场。恢复匹配旧包的完整私库，通过软件中心确认降级，核对账号、项目、会话游标及权限。不要把旧备份覆盖到仍在写入的数据库。新版本期间已经写入的文件、Git 提交和实际费用无法通过降级撤销。

## AI 配置 1.2.0 升级与回退

适用于已安装 Runtime、仍使用纯前端 AI 配置的主机。新装主机随同版本内核和工厂包一起部署。旧内核会清空带后端系统包的桌面权限，直接安装 AI 配置 1.2.0 会导致桌面拒绝目录。只更新 Runtime 不受此限制。

1. **保留恢复点。** 保存当前内核、AI 配置 1.1.4、Runtime 旧包、应用授权和数据备份。另行备份目标账号的[平台文件](../apps/system/ai-runtime/management.md#能力边界)与 `~/.config/mistyberry-ai-runtime/managed.json`，按原权限保管。内核维护脚本的备份不包含用户主目录。
2. **验证目录兼容性。** 按[隔离验收](testing.md#ai-配置的本机管理)使用待部署内核演练升级。确认 `ai-settings` 同时有后端、桌面读取权限和可选编辑权限。旧内核需要一次[目录修正](adr/0057-ai-settings-management.md)。在切换并通过健康检查前，将 AI 配置候选包放在本地源扫描范围之外。
3. **手动升级应用。** 将验签后的包放入本地源，刷新软件中心。建议先更新 MistyBerry AI Runtime，再更新 AI 配置。保留 `ai.settings/read`、`ai.settings/edit` 与已有模型授权，核准新增的 `audit.write`。同一管理库版本下，两个软件包可以分别更新。
4. **检查首次同步。** 使用与后端 Linux 身份相同的非 root 管理员打开「AI 配置 → 跨平台同步」。检查原有托管项和撤回列表，确认要保留的项目均在清单内，再按[使用说明](../apps/system/ai-settings/web/README.md#首次同步)确认写入。只检查升级结果时可停在预览页面。

**使用本机维护脚本时**，仅限 `hope` 服务账号及脚本中的默认目录布局。将验签后的 `ai-settings-1.2.0.mbpkg` 放在内置仓库的 `pending-ai-settings-1.2.0/` 子目录。发布负责人在受保护的发布目录准备候选 `mistyberry-kernel` 和[脚本](../scripts/dev/switch-ai-settings-kernel.sh)副本 `switch-kernel.sh`。`baseline.sha256` 记录原内核的绝对路径及摘要，`release.sha256` 记录候选程序、脚本、基线文件及待启用归档的摘要。根据可信构建记录核对所有文件，确认备份空间足够后，在该发布目录执行预检。

```bash
bash switch-kernel.sh --check
```

预检通过后，管理员可在维护窗口执行 `sudo bash switch-kernel.sh`。脚本停止内核，归档并校验数据，再切换程序。启动或健康检查失败时恢复旧程序。检查通过后脚本将候选包链接到仓库根目录，应用仍由管理员在软件中心安装。若基线变化，重新核对实际部署版本和候选程序。

**回退时先处理平台文件，再处理应用，最后处理内核。** 如需撤回本次同步，先在新版本中恢复原清单并预览确认。若遇外部编辑冲突，保留现场并对照备份逐项核查。软件包回退不会还原主目录。恢复旧内核前先将 AI 配置回退到受信的纯前端版本，检查桌面入口和供应商列表，然后按[恢复流程](#回退与灾难恢复)切换内核。

## 桌面与独立浏览器升级

1. **核对发布集合**。核对受保护的 24 个包及其签名。采用手动激活时，23 个桌面包在顶层，AI Runtime 基线在单独的手动安装目录。独立应用按安装清单分别核对。软件仓库中的可选应用不计入已安装数量。记录当前版本、摘要和授权，并保存内核、Host Agent、桌面、应用及数据的同一恢复点。
2. **切换服务与桌面**。按上文流程更新配套的 Host Agent、内核和桌面。确认旧进程已退出、就绪接口正常，再核对软件中心的已安装版本。保留仍在使用的旧静态资源。若原有页面仍显示旧标题，保存工作后重载整个桌面，再打开软件中心检查。
3. **按需安装 MistyBerry Browser**。宿主机需提供可运行的 Chromium 或 Google Chrome。核对[清单](../apps/mistyberry-browser/manifest.json)中的 `ca-certificates`、`xvfb`、`dbus-daemon`、`ffmpeg`、`fonts-noto-cjk` 与本次升级涉及的能力差异，在软件中心完成验签、依赖检查和审批。保留旧归档供回退。
4. **检查真实会话**。打开匿名仓，确认加载遮罩消失且能看到画面。新建、切换标签并调整窗口大小，检查画面继续更新，再关闭测试会话。桌面可以打开而站点访问失败时，分别检查宿主机 DNS 解析结果和出站拒绝记录。代理返回的保留地址可能触发限制。详见[浏览器运行与接口边界](../apps/mistyberry-browser/README.md#运行与接口边界)。

停机后、替换文件前，检查 `systemctl show mistyberry-kernel.service -p Result -p ExecMainCode -p ExecMainStatus -p MainPID` 和本次停机日志。即使主进程已经退出，也要确认 `Result=success` 并核对残留进程。遇到异常退出或数据库锁等待超时，立即中止切换。核对服务状态和残留进程的归属，确认原版本可用并重新校验恢复点。升级后的应用验收见[桌面首屏验收](testing.md#桌面首屏验收)。

## Agent 开发页面验证升级

适用于[第五阶段](ai-roadmap.md#第五阶段的本机部署记录)。已部署第四阶段[轮次与输入契约](adr/0059-ai-input-and-turns.md)的主机可以单独更新应用。旧主机先按[切换与冒烟](#切换与冒烟)补齐内核，待应用任务结束再升级。

| 顺序 | 本机验证版本 | 升级时核对 |
| --- | --- | --- |
| 1 | MistyBerry AI Runtime 1.3.0 | 在软件中心确认常驻服务已激活，等待在途调用结束 |
| 2 | AI 配置 1.3.0 | 核对设置、模型读取及审计权限，检查管理入口 |
| 3 | MistyBerry Browser 0.1.12 | 需要系统沙箱、Chrome 或 Chromium 及 Xvfb。相对 0.1.11 新增 `workspaces.read` 和 `preview.ticket` |
| 4 | MistyBerry Agent 1.11.0 | 核对 `service.mistyberry-browser.dev-verify` 授权和工具栏中的「页面验证」 |

使用其他 Browser 版本时，先确认清单已声明 `dev-verify`，保留所在版本线的引擎与权限。缺少该服务时应在对应版本线集成并重新发包，避免跨版本线降级。

将验签后的归档放在[本地源顶层](software-repositories.md#内置源和自定义源)，由内核生成索引。核对文件名、哈希和大小后，在软件中心按表中顺序升级需要更新的应用。分别检查「已安装」中的版本、启用状态和授权。用测试工作区[验证页面](../apps/mistyberry-agent/README.md#验证开发页面)，按[验收矩阵](testing.md#mistyberry-agent-工作区交互验收)检查取消、隔离和记录。回退时先恢复 Agent，再按依赖逆序恢复相应应用及其授权，涉及数据变更时使用同一恢复点。

## 内核、桌面和五个应用的分批升级

适用于从第五阶段进入[第六阶段引擎](#第六阶段引擎升级)、[第七阶段编程助手](#第七阶段-agent-升级)和[多浏览器协作](#升级到-browser-0214-与-mind-0113)的主机。五个签名归档可以预先放入内置源。同步本地源只更新可用版本，应用安装由管理员单独操作。

1. 先保存工作，结束正在执行的 AI 任务和审批，关闭浏览器会话并等候封存。核对旧包、内核、桌面、数据和授权备份。按[停机检查](#桌面与独立浏览器升级)切换配套内核与桌面，保留旧页面引用的静态资源。已匹配的 Host Agent 和服务单元无需替换。
2. 核对内核就绪、桌面入口和在用进程，确认原有应用的版本、发布者、授权与启用状态未变。若停机异常或出现数据库锁，先中止切换并核实原服务。切换验证失败时恢复成套旧程序与桌面。
3. 刷新桌面，在软件中心同步[内置源](software-repositories.md#内置源和自定义源)，按表逐项升级。每一步确认成功后再继续。仓库已有旧版时无需清理历史包。

| 顺序 | 包 | 本轮升级路径 | 复核事项 |
| --- | --- | --- | --- |
| 1 | AI Runtime | 1.3.0 → 1.4.0 | 常驻服务可用，原引擎仍可调用 |
| 2 | AI 配置 | 1.3.0 → 1.4.0 | 新增同步目标保持未勾选 |
| 3 | MistyBerry Agent | 1.11.0 → 1.13.0 | 可跳过 1.12.0。核对 Git ≥ 2.38、Bubblewrap ≥ 0.8、util-linux、Python 3 和 Node.js ≥ 18 |
| 4 | MistyBerry Browser | 0.2.12 → 0.2.14 | 自动应用迁移 `0007`。使用 Docker 时直接为 `mistyberry-browser-selkies:0.2.4` 构建并授权 |
| 5 | MistyBerry Mind | 0.1.12 → 0.1.13 | 选择指定的协作窗口，确认个人窗口未出现在列表中 |

应用升级失败时先停止新任务或解除共享，按依赖倒序恢复各应用及其升级前私库。使用了新增引擎的平台还须核对已同步配置。Browser 回退同时还原会话仓和镜像授权。详见[验收范围](testing.md#五个应用的本地源验收)。

## 浏览器双引擎与主脑升级

### 升级到 Browser 0.2.14 与 Mind 0.1.13

1. 断开已连接的扩展，结束全部会话，等待会话仓封存。备份两款应用的旧包、私库、加密归档与授权。跨版本升级同时核对[上一版](#升级到-browser-0213)。
2. 软件中心同步本地源，依次升级 Browser 和 Mind。两款应用沿用现有三项 MCP 工具和能力声明。已有支持无标题栏与外部工具条的 Shell 时，单独升级这两款应用不需更换 Shell。同一账号需要两款应用的使用权。
3. 本机 Chrome 按[连接扩展](../apps/mistyberry-browser/README.md#连接扩展)下载并配对。Docker 用户在「浏览器 → 会话仓与代理」检查镜像，缺少 `mistyberry-browser-selkies:0.2.4` 时点「构建并授权」，已有镜像时重新授权。旧标签保留。管理其他扩展的选项默认关闭，开启需前台确认。自检后新建协作窗口，核对主脑的选择器、接管和隐私幕布。
4. 回退前停止共享、卸载本机扩展、关窗并等待封存。恢复成套旧包和备份，重新批准上一版容器规格。避免用旧版直接打开已安装额外扩展的仓。

### 升级到 Browser 0.2.13

1. 先结束所有会话，等待登录仓封存。备份应用私库、加密归档、授权和上一版安装包。更早版本请同时核对[上版迁移要求](#升级到-browser-0212)。
2. 从软件中心升级 Browser。迁移 `0007` 新增个人默认仓标记与桌面配置，不更改旧仓归属。仅打开管理窗口不会创建个人仓。Mind 和桌面 Shell 沿用原版本。
3. Docker 用户请在「浏览器 → 会话仓与代理」检查镜像，缺少 `mistyberry-browser-selkies:0.2.3` 时点击「构建并授权」。已有新镜像则重新授权。主脑不能触发构建或批准规格。此前的 `0.2.2` 标签可保留。系统沙箱用户无需构建。
4. 核对[桌面环境与自检](../apps/mistyberry-browser/README.md#桌面环境与自检)及[会话隔离](adr/0070-browser-desktop-diagnostics.md)。回退时结束会话，恢复成套旧包、数据库与加密归档，切回旧镜像对应的授权规格。

### 升级到 Browser 0.2.12

1. 结束全部浏览器会话，等待登录仓封存。备份应用私库、加密归档、授权记录和上一版软件包。仅关闭桌面窗口可能保留后台会话。
2. 已支持桌面 SDK 1.5.0 的 Shell 与 Mind 0.1.12 均可沿用。需要更新 Shell 时，先备份 `wwwroot`，校验并补齐构建中的哈希资源，保留旧资源和本机配置，最后原子替换 `index.html`。核对入口和资源响应后刷新整个桌面，静态更新无需重启服务。旧版 Shell 可使用应用内工具栏。
3. 从软件中心升级 Browser。系统沙箱新增 `dbus-daemon` 依赖。从 0.2.10 或更早版本升级时，迁移 `0005` 将原有登录数据保留给[个人浏览](../apps/mistyberry-browser/README.md#浏览模式)，协作会话首次使用需要单独登录。迁移 `0006` 清除旧的按仓内网授权。
4. Docker 沿用 `mistyberry-browser-selkies:0.2.2`。两种模式都只读挂载文件与收藏服务，个人模式额外挂载窗口桥。首次启动时由前台用户点「一键授权并重试」，一次确认两种启动规格。更换镜像或修改启动规格后需要重新确认。缺少镜像时可在[引擎设置](../apps/mistyberry-browser/README.md#切换浏览器引擎)构建。
5. 按[界面对照与验收](../apps/mistyberry-browser/design-qa.md)检查浏览器页、文件选择和悬浮条。网络图标只为当前会话开通内网访问，所有标签页共享此次授权。关闭会话后重新打开应恢复默认限制。详见[会话授权决策](adr/0067-browser-desktop-portal.md)。

回退 Browser 时恢复同一备份中的应用包、私库和归档。回退 Shell 静态资源时恢复已备份的入口并刷新桌面。

### 从早期版本接入双引擎

从 Browser 0.1.12 和 Mind 0.1.11 升级前，关闭浏览器会话，备份应用私库、旧包和授权记录。确认内核、HostAgent 与 Docker 正常，内核支持 Docker 代理、隔离单元和浏览器 MCP。已具备这些能力的主机可单独升级应用。Browser 私库迁移 `0003` 和 `0004` 保存账号的引擎偏好与授权摘要，未配置的账号继续使用系统沙箱。

1. 按[镜像准备步骤](../apps/mistyberry-browser/README.md#准备镜像和授权)确认 Docker BuildKit 和下载网络可用，或预置 `mistyberry-browser-selkies:0.2.2`。保留宿主 Chrome 和 Xvfb，供探索舱及 Agent 的开发页面验证使用。
2. 将验签后的两个包放入[本地源](software-repositories.md#内置源和自定义源)，核对索引中的版本、大小和 SHA-256。入库后仍需在软件中心分别升级。先升级 **Browser 0.2.12**，确认新增的 `host.docker`，保留原有的 `workspaces.read`、`preview.ticket` 和 `dev-verify` 服务。再升级 **Mind 0.1.12**，批准 `service.mistyberry-browser.browser-mcp`。
3. 用同一账号打开 Browser，在 **浏览器 → 会话仓与代理 → 新会话的浏览器引擎** 选择 **Docker + Selkies**，缺少镜像时点击 **构建并授权**，已有镜像时按提示授权一次。详见[切换浏览器引擎](../apps/mistyberry-browser/README.md#切换浏览器引擎)。更换镜像或隔离规格后需要重新授权。
4. 确认测试账号没有可复用的匿名协作会话，手动开一个匿名个人会话，等待提权到期。在主脑发送[浏览器指令](../apps/mistyberry-mind/README.md#0112-浏览器指令)，打开允许访问的长网页，确认主脑创建了独立的协作会话，核对引擎、滚动和人工接管。按[验收步骤](../apps/mistyberry-browser/README.md#验证和回退)确认容器隔离与回收。

仅停用容器时，先关闭容器会话，再切回系统沙箱以清除该账号的授权。需要回退应用时，先恢复 Mind，再恢复 Browser，核对原有权限与私库，必要时从同一恢复点还原。

## 候选路由配套升级

适用于 [MistyBerry.AppSdk 0.4.0](sdk.md#候选路由) 和 AI 库迁移 `0006_candidate_routing`。应用可以分别升级。已配置的对话、向量模型不会自动获得 Decision 或 Rerank 能力。

1. **准备恢复点。** 保留旧内核、Shell、应用归档和原有授权记录。备份系统库、私库和必要的受保护材料，验证恢复。在隔离的 AI 库副本运行迁移，核对完整性、原账目和空策略表。停服后再留一份迁移前的 AI 库快照。
2. **切换内核和 Shell。** 先部署带哈希的新静态资源，保留旧入口依赖的资源。切换内核并核对就绪接口、AI 库版本、已有预算与应用授权，再切换 Shell 入口。未登录访问 `/api/system/ai/routing` 和 `/api/system/ai/routing/usage` 应被拒绝。
3. **通过软件中心升级。** 核验签名、版本、能力差异后将四个不可变归档放入[本地源](software-repositories.md)。刷新桌面，打开软件中心同步本地源，再由管理员逐个升级。仅入库不会切换已安装版本。核对本次目标版本与实际激活版本。

| 应用 | 目标版本 | 核验位置 |
| --- | --- | --- |
| AI 配置 | 1.1.4 | 左侧「能力路由」可新增、回读和停用策略 |
| AI 测试 | 1.1.3 | 左侧「路由试验」可预览和运行样例 |
| 调用与用量 | 1.1.7 | 左侧「路由记录」可按能力查找相同的调用 ID |
| MistyBerry Mind | 0.1.7 | 仅在配置本账号的 `card-order` 后尝试调整只读卡片顺序 |

**验证与回退。** 先按[候选路由验收](testing.md#候选路由验收)使用零费用的本地规则。停用对应策略即可恢复原顺序，已发生的费用和未确认记录保留。需要回退程序时先暂停新调用、核对未决费用与启动前后的数据差异，再按[恢复流程](#回退与灾难恢复)处理。禁止直接恢复旧账本后重发未知结果的请求。

## 相册与受控调用的配套升级

从相册 0.7.6 和文件管理 1.10.0 直接升级时，0.7.7、1.10.1 和 Agent 1.2.0 属于中间候选。使用以下顺序区分已发布、已激活和已授权。

| 顺序 | 操作 | 通过条件 |
| --- | --- | --- |
| 1 | 核对当前安装记录与真实能力授权，保存旧内核、宿主代理、Shell、签名包、配置、私库和受保护的密钥备份引用 | 逐库恢复检查和旧版重启演练已通过。在线分库快照需另核对跨库写入，正式回退前保留增量记录 |
| 2 | 同批切换内核、Shell 和匹配的系统包。重启服务并核验加载的程序 | 核心库迁移 0018–0020、运维库 0010–0012、AI 库 0005。22 个系统包可用，文件管理 1.11.0 与软件中心 1.0.1 已激活 |
| 3 | 在[软件中心](software-repositories.md)刷新本地源。管理员对相册 0.8.0 执行更新，激活前停止旧进程并核对私库快照 | 相册私库从 0017 升至 0021，旧进程已退出，新版常驻。媒体数量、来源、人工标注、暂停选项、并发上限与隐私设置一致或差异可解释 |
| 4 | 按需升级 Agent 1.3.0。管理员逐项审阅新增能力，拒绝时保留原授权 | 仅在获准后测试前台单次查询、到期和撤权。拒绝或缺少提供方时不得返回数据。应用可独立使用 |

从 Agent 1.1.0 升级时，新增 `mcp.tickets`、`mcp.invoke`、`service.mistyberry-photos.media-search` 和 `service.local-files.discovery`。它们用于受控取票、调用和文件或媒体检索。该版本未声明 `mcp.write`。发布归档不会代替管理员批准，不在库表中直接改版本或权限。

系统备份 2.3.0 不再声明 `host.exec`，只处理本地 SQLite 和文件。存在外部数据库备份计划的主机须先迁移该计划。旧版单独安装的系统包如仍高于预置版，应分别记录激活版本和出厂版本。已发布同版本归档不可覆盖。

回退时核对[操作回执](adr/0028-operation-receipts.md)和未决费用。相册使用与版本匹配的私库，先核对授权、人工修正和新写入，再恢复索引。不得直接把旧版进程接到新版数据库，也不得用恢复旧快照的方式重发结果未知的操作。

### 主脑前置基础设施升级增量

- `/opt/mistyberry/os/` 需同时放置与 `mistyberry-kernel` 同批构建的 `mistyberry-mcp-bridge`（权限 `0755`），用于洁净室 AI CLI 的单轮 Unix 套接字 MCP 转发。
- 内核启动自动执行增量迁移：核心库 `Core 0021`（`background_app_delegations`）、运维库 `Ops 0013`–`0014`（`companion_states`、`companion_proposals`、`account_presence_states` 以及 `mcp_capability_tickets` 的 `parent_ticket_id` / `issuer_app_id`）。
- 切换前须保留核心、运维、AI、密钥四库在线一致性快照与旧程序副本；`mistyberry-photos 0.8.1` 与 `mistyberry-agent 1.4.0` 仅上架至本地软件源，不自动覆盖已安装版本或授权。

### Wave 2 增量（`Core 0022`, 端侧 ONNX 模型与 Forge 治理）

- 内核启动自动执行增量迁移 `Core 0022`（`governance_forge_builds`），挂载 `/api/governance/forge/*` 与 `GET /api/governance/audit/dissent`。生产部署需同步放置 `scripts/verify/forge-sandbox-verify.sh` 至 `/opt/mistyberry/os/scripts/verify/forge-sandbox-verify.sh`（支持 `--stage-out` 导出未签名构建产物，私钥始终留于沙箱外）。
- 端侧通用中文文本向量模型通过 `bash scripts/inference/prepare-bge-small-zh.sh /var/lib/mistyberry-os/models/bge-small-zh-v1.5` 外置装配（MIT 许可 `Xenova/bge-small-zh-v1.5`，固定提交与 SHA-256 校验，零 Python 依赖）；**严禁将模型权重纳入 Git 仓库**。
- `mistyberry-agent 1.5.0` 上架至 `/var/lib/mistyberry-os/package-repo/` 后刷新 `index.json`，保持已安装的 `mistyberry-photos 0.8.0` / `mistyberry-agent 1.1.0` 与现有授权不变。
- 非 root 内核服务通过 `AppProcessSupervisor` 启动声明了配额的常驻后端时，会为 `systemd-run --user --scope` 临时提供用户总线地址并在子进程入口立即剥离；无活跃用户会话时自动降级为 `nice -n 10` 软限额。
- 停机维护窗口中如需升级权限未扩大的已安装应用，可先停止 `mistyberry-kernel.service`，再以内核账号运行 `mistyberry-kernel --upgrade-installed-package <已签名.mbpkg>`（请求新增能力时返回退出码 `3` 并拒绝自动授权，必须改由软件中心人工逐项审批），完成后重启服务。

## 回退与灾难恢复

服务未就绪、授权异常、数据不一致或关键包不能启动时停止扩大发布。限制新写入，保留故障现场、日志和当前快照。按以下情形处理。

| 情形 | 操作 |
| --- | --- |
| 程序回退且旧版可读当前数据 | 恢复上一版程序、静态资源、单元和匹配依赖。核对实际激活的包版本，重复冒烟 |
| 单个系统包异常 | 使用受信任的已签名回退版本或预置恢复流程。核对私有数据兼容性，禁止卸载受保护系统包 |
| 迁移不兼容或数据损坏 | 停止相关写入，先将同一恢复点的数据与密钥材料恢复到隔离目录。验证完整性、解密、授权和审计连续性，评估恢复点之后的数据差异再切换 |
| 整机恢复 | 在可信主机重建服务身份、依赖和密钥访问，按顺序恢复数据、制品与服务。重新签发运行期凭据并验证旧凭据失效 |

恢复后确认未重新启用已撤销的权限、任务或会话，记录实际恢复时间、数据差异、仍需处理的事项和复盘结论。

## 服务身份预检

先执行 `systemd-analyze verify deploy/systemd/mistyberry-host-agent.service deploy/systemd/mistyberry-kernel.service`，再核对目标机配置。示例中的 `hope:hope` 应替换为内核的实际账号和主组。若内核在启动同步用户时报告套接字拒绝访问，先核实宿主代理正在运行、父目录归 root 所有、当前节点确为监听套接字且不是链接。仅修复该节点的归属和模式，确认令牌仍由 root 独占，再启动内核。同步服务单元并执行 `sudo systemctl daemon-reload` 后复核生效的 `ExecStartPre`，避免下次重启复发。

在实际目标机运行 `bash scripts/verify/check-service-identity.sh /etc/systemd/system`，按实际单元文件目录替换路径。核对模板时可省略参数。另需检查覆盖配置、启动后有效 UID、套接字和 root 令牌的属主及 0600 权限，并在隔离主机验证错误凭据被拒绝。静态检查不读取密钥、不证明运行时隔离。开发启动使用独立的 `mistyberry-dev-agent` 与 `mistyberry-dev-kernel` 临时服务，依赖本机 systemd、非交互 sudo 和已安装工具链。

### MistyBerry Connect 品牌升级

Browser 0.2.15 使用 Connect 1.0.1 与 `mistyberry-browser-selkies:0.2.5`。Docker 扩展签名验证材料因品牌文案变更而更新，镜像身份变更后需在前台重新核对启动规格并授权；保持原有 nativeMessaging 白名单、隔离及用户批准流程。旧版本 `mistyberry-browser-selkies:0.2.4` 与旧应用包留作回退，不覆盖。
