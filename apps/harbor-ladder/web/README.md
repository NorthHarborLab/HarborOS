# Harbor Ladder

Ladder 管理运行 Harbor.HostAgent 的 Linux 宿主。概览显示最近一分钟的采样，应用分流页可以在列表和流向图之间切换。选择的对象来自系统桌面条目和进程可执行路径。脚本、浏览器子进程和共享解释器可能共用同一路径，建议在实时连接里核对。

## 使用

1. 在代理节点页导入分享链接、Base64、二维码图片或 Clash YAML 的 `proxies`。支持 SS、VMess、VLESS（含 REALITY）、Trojan、Hysteria2、TUIC、HTTP 和 SOCKS5 的部分参数。添加或更新 HTTPS 订阅时，按条目跳过参数无效或使用不支持的插件和传输方式的节点。订阅列表中的跳过数量可打开最近一次导入结果，查看节点名称、位置和原因。没有可用节点时保留原草稿。手动粘贴仍按整批校验。HTTPS 订阅仅访问公网 IPv4，禁止重定向。间隔为 0 时只手动刷新，其他订阅每五分钟检查是否到期。更新只改草稿。
2. 可创建手动、自动、故障切换和负载均衡代理组。应用可绑定单个节点、代理组、直连或拒绝。手动组选择首个有效成员。已失效的绑定或没有有效成员的组拒绝连接。
3. 草稿依次匹配系统保护、拒绝、强制绑定、进程或 UID 条件、指定目标、普通绑定、通用规则、默认出口。同层按列表顺序执行。条件支持全部、任意和单项取反。所有调整仅更新草稿，发布后生效。
4. 本机混合端口默认是 `127.0.0.1:17890`。未使用 TUN 时只处理主动使用代理的流量。共享端口仅允许指定的私有 IPv4 网段（/24 至 /32），无密码验证。TUN 排除本机、内网、管理来源地址及自定义网段。经反向代理访问时，请在额外排除网段里填写实际管理端及 VPN 地址。已有其他 TUN 时禁止接管。
5. 启动或发布前检查配置和出口。发布会重启内核，现有连接会中断。验证管理通道后在 30 秒内确认，否则独立的 systemd 定时器恢复上一份配置和运行状态。回滚保留草稿。流向图的实际出口来自活动连接，配置关系显示应用绑定或默认值，条件例外以真实命中为准。实时连接最多显示 1024 条。日志只列出服务操作。

## VLESS + REALITY

使用节点分享链接、二维码、Base64 订阅或 Clash YAML 导入。链接读取 `security=reality`、`pbk`、`sid`、`sni` 和 `fp`，Clash 使用 `reality-opts.public-key`、`reality-opts.short-id`、`servername` 和 `client-fingerprint`。支持 TCP（含 raw）与 gRPC，Vision 仅配合 TCP。未指定指纹时使用 chrome。Short ID 可以为空，非空时使用最多 16 位偶数长度十六进制文本。导入后代理节点页显示 VLESS + REALITY，旧订阅需更新一次。发布需要支持 REALITY 的 HostAgent。

兼容范围取决于本机 Mihomo 和服务端实现，详见 [Mihomo TLS 配置](https://wiki.metacubex.one/config/proxies/tls/#reality-opts)。不支持 XHTTP 或要求 pqv 的节点。

## 分流和测试

- 在分流策略页选择全部直连、全局代理、智能分流、仅指定代理或严格白名单。预设仅替换预设生成的规则和默认出口，用户例外与应用绑定保留。首次使用默认直连。智能分流使用 GeoSite 和 GeoIP 的 CN 分类，依赖对应的内核数据库。单个地址自动规范为 /32 或 /128，端口支持 `443/8000-8100`。
- 在规则集新建域名或网段集合。纯文本每行一项，YAML 使用 `payload` 标量列表。域名 `example.org` 表示精确匹配，`+.example.org` 表示域名及子域。公网 HTTPS 订阅禁用重定向，单次上限 1 MiB，间隔为 0 时只手动刷新。快照编译为内联集合，订阅地址只保存在受保护的主机草稿中。移除前需解除 DNS 和策略引用。
- DNS 管理配置默认上游、节点引导 IP 和域名例外。关闭内置解析时使用系统解析器。离线预览按完整域名、最长后缀和域名集估算选择结果，不查询上游。系统转发 DNS 时无法保证识别原始应用。仅打开页面或保存不会创建监听。
- 分流测试使用已保存草稿，在 Host 中离线执行，不依赖宿主守护进程。提供实际联网的可执行路径可判断应用保护和绑定，域名与 IP 可以同时填写。未提供必要数据或依赖地理数据库时展示信息不足与候选出口。代理组只预测到组。未被接管的连接不适用这份结果。
- 可选单次查询依赖新版 HostAgent、Mihomo 和独立测试工具。仅在手动操作时短暂监听回环 1053，使用真实 IP，禁用自动健康检查，代理组使用首个有效成员。查询期间上游可能收到测试域名。不会变更系统 DNS、桌面代理或路由。安装见[本机代理服务说明](../../../../../deploy/tools/Harbor.Ladder/README.md)。

## 权限与实现

| 权限                  | 能力                                                                            |
| --------------------- | ------------------------------------------------------------------------------- |
| `host.ladder/read`    | 打开应用、查看脱敏草稿、系统应用、流量、离线预览与分流测试                      |
| `host.ladder/manage`  | 编辑草稿、管理规则集、订阅和节点、对已发布节点测速                              |
| `host.ladder/inspect` | 查看目标地址和运行记录                                                          |
| `host.ladder/network` | 通过 Sudo 验证后执行单次 DNS 查询、发布、确认、回滚和停止。断开连接还需 inspect |

[界面入口](src/host-ladder/HostLadderApp.vue)通过 SDK 的 `hostLadder` 访问 [Host API](../../Controllers/External/HostLadderController.cs)。网络设置与订阅自动刷新计划通过窗口标题栏设置入口打开（后者见 [RefreshScheduleModal.vue](src/host-ladder/components/RefreshScheduleModal.vue) 及 `GET/PUT /api/host/ladder/refresh-schedule`），托管于 `Harbor.Tasks` 的 `harbor-host.ladder-refresh` 任务（任务中心仅只读展示）。[LadderProfiles](../../Common/Ladder/LadderProfiles.cs)用宿主 Data Protection 加密数据库草稿，升级需保留原密钥环。[策略编译器](../../../../shared/Harbor.HostBridge/Ladder/LadderPolicyCompiler.cs)只输出受支持的配置，控制接口使用本地 Unix 套接字。主机上已发布配置和回滚副本含节点凭据，仅由 root 管理，并通过 systemd 凭据交给内核。

## 部署入口

先按仓库发布流程更新 Workbench、HostAgent、数据库迁移和桌面包。另见 [Linux 代理服务安装说明](../../../../../deploy/tools/Harbor.Ladder/README.md)。未安装服务时可编辑草稿，无法接管系统流量。

## 开发与验证

在本目录使用 `corepack pnpm install --frozen-lockfile`，再分别运行 `corepack pnpm lint`、`corepack pnpm format:check`、`corepack pnpm typecheck`、`corepack pnpm test`、`corepack pnpm build` 和 `corepack pnpm package`。输出位于本机忽略目录 `.artifacts/packages/`。独立 `corepack pnpm dev` 使用 5894 端口及临时模拟数据，生产包不提供预览接口。

在仓库根运行 `dotnet test tests/Harbor.Host.Tests --filter FullyQualifiedName~LadderTests` 和 `dotnet test tests/Harbor.HostBridge.Tests --filter FullyQualifiedName~LadderPolicyTests`。预览运行时，在 web/desktop 执行 `HARBOR_TEST_BASE_URL=http://127.0.0.1:5894 corepack pnpm test:browser tests/host-ladder.spec.ts`。
