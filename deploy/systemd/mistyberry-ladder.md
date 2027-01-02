# MistyBerry Ladder 宿主服务

## 故障边界

Ladder 控制面通过签名的 `.mbpkg` 安装。转发内核由宿主的 `mistyberry-ladder.service` 托管，启用开机启动，异常退出后由 systemd 重启。它和独立流量采集器都不依赖 MistyBerry 管理进程。宿主仍在运行、网络可达时，关闭桌面或管理服务不影响已确认配置、内核测速或内核内的故障切换。管理进程恢复前不能修改或确认配置、刷新订阅及在线查看日志。待确认变更仍由独立定时器在 30 秒后回滚。

宿主停机、系统内核故障、物理断网或代理服务本身故障都会中断转发。应用锁定只约束进入代理的流量。应用直接访问未接管网段，以及代理服务退出后宿主恢复普通路由的流量，都超出这条策略的范围。

## 更新已有安装

以下操作供宿主管理员在仓库根目录执行。已安装的服务须提供动态用户、运行目录、缓存目录、网络权限和 `LoadCredential=config.json:/var/lib/mistyberry-ladder/config.json`，并通过已有 `/opt/mistyberry/ladder/control` 管理版本与回滚。保留该目录、原服务、现有权限和 DNS 刷新配置。提前备份服务覆盖配置、应用数据库和上一次发布文件，备份仅允许管理员读取。

```bash
sudo install -m 0755 deploy/systemd/mistyberry-ladder-{reserve,geodata,engine} /usr/local/libexec/
sudo install -D -m 0644 deploy/systemd/mistyberry-ladder-tailscale.conf /etc/systemd/system/mistyberry-ladder.service.d/20-tailscale.conf
sudo systemctl daemon-reload
sudo systemctl enable mistyberry-ladder.service
sudo bash deploy/systemd/install-mistyberry-ladder-stats.sh Asia/Shanghai
```

系统服务的运行目录只向应用账号授予遍历权限。账号需要能访问控制套接字并读取版本、待确认期限和事件。禁止公开配置、旧配置或节点链接。若已有管理员预装的 control 和 dns-test 要求特权，须由宿主管理员事先授权这两个固定程序。桌面中的网络变更仍需临时 Sudo 确认。

Ladder 1.6.0 的「虚拟网卡」使用已有的 `host.network` 能力和当前请求身份，访问内核 SDK 的 `GET /sdk/v1/host/net/snapshot`。宿主内核需提供该快照，WireGuard 对端探测需要宿主支持 wireguard-tools。Ladder 不向前端传递密钥，不额外申请 sudoers 授权。已识别网卡但缺失对端时可从草稿回填或手动填写。

在软件中心安装签名应用后，从 Ladder 预览并发布。确认前验证管理端 SSH、新建代理连接、Tailscale 和预期分流。确认失败时保留控制工具的独立回滚机制。恢复旧服务覆盖文件时同时恢复与之匹配的内核配置。

## 独立规则数据和流量

首次发布新的地理数据版本时，启动准备程序从应用数据目录读入指定版本，校验两个摘要后在 `/var/lib/mistyberry-ladder-core` 按摘要保存副本。后续启动优先使用该副本。服务运行时的文件在 `/var/cache/mistyberry-ladder` 下。不得清理当前版本或回滚版本引用的数据。

在安装 MistyBerry Ladder 1.4.5 前，按上方的 `install-mistyberry-ladder-stats.sh` 命令更新独立采集器。沿用已有时区，安装脚本只重启采集服务。用 `systemctl is-active mistyberry-ladder-stats.service` 确认运行状态。回退时可恢复备份的采集器并重启该服务，保留累计值文件。

采集器每秒读取兼容控制接口的双向累计字节数。日、月按指定时区切换。运行文件位于 `/run/mistyberry-ladder-stats/`，持久化检查点位于 `/var/lib/mistyberry-ladder-stats/`。两处目录只允许服务账号访问。不会保存目标域名、目标地址或单条连接日志。

- `totals.json` 记录累计字节、采样时间、进程代次和统计日历。实时文件附带最近八个速率点。
- `rates.json` 按时间顺序保存最近一小时的速率，每点仅含 UTC 毫秒、下载字节每秒和上传字节每秒。关闭窗口或应用后端休眠期间仍会采集。内核换代、计数器重置或间隔超过 2.5 秒时跳过该次速率计算，不能采样时仍淘汰过期记录。
- `usage.json` 按节点标识与应用可执行路径持久化双向累计字节数，跨代理重启、订阅刷新和主机重启持续累加，不自动清理历史记录。

历史从新版采集器建立基线后开始。采集器每分钟保存一次速率检查点，正常退出时再保存一次。重启后优先恢复运行文件，缺失或损坏时读取检查点。异常断电可能丢失最近一分钟的速率样本。旧版采集器只支持窗口内实时曲线。

## 每日地理库更新

在设置中选择本机的 GeoIP 和 GeoSite 版本。规则集页面只配置具体分类和出口。更换本机版本时，若已启动代理，先核对整个草稿，再发布并在倒计时内确认。首次安装需先发布一个有效版本。

管理员从已验签的 MistyBerry Ladder 1.4.1 或更高版本安装后台工作进程。下例中 `stage` 指对应签名包的已核验目录。升级或回退应用时同步更换后台工作进程，卸载或降级到不支持此功能的版本前执行 `sudo systemctl disable --now mistyberry-ladder-geo-update.timer`。

```bash
sudo bash deploy/systemd/install-mistyberry-ladder-geo-update.sh "$stage/server/linux-x64"
systemctl list-timers mistyberry-ladder-geo-update.timer
sudo journalctl -u mistyberry-ladder-geo-update.service -n 10
```

每天北京时间 04:15 执行，错过计划后由 systemd 补跑。应用设置中的开关要求临时 Sudo 确认。下载和私库访问使用普通应用账号。后台进程仅从受限的 GitHub 仓库获取正式版，校验同一版本的两份摘要、数据结构和所需分类。下载完成后再次检查配置和版本。未确认的网络变更、草稿中已另选地理库、停机或其他内核都会阻止切换。若草稿仅有其他修改，更新后仍保留原运行策略版本，草稿只更新地理库并递增版本。

宿主仅替换已确认配置中的地理库版本及摘要，持有和交互发布相同的控制锁。仅有新版本时才重启服务。启动检查与控制套接字通过后，工作进程对照原始版本提交私库。启动失败或出现版本冲突时恢复旧配置并重启。检查结果位于 `/var/lib/mistyberry-ladder/geo-update.json`。若恢复失败，检查 systemd 日志及仅管理员可读的 `geo-previous.json`，禁止在日志中输出配置或订阅凭据。

## 订阅和 DNS 缓存

同一订阅内，唯一原名标识节点。地址轮换时沿用节点 ID、别名和分流引用。原名重复时优先精确匹配链接或端点，避免将锁定的应用绑到不确定的节点。别名修改不产生新策略版本。定时更新订阅继续使用 MistyBerry 的独立任务，仅修改草稿。

DNS 管理中，本地缓存为应用进程内的 A 和 AAAA 查询结果，节点归属查询共享该缓存。支持逐条删除及清空。内核缓存命中页在打开期间观察 Mihomo 的命中事件，显示可观察的剩余寿命。当前 Mihomo 仅支持整库清空，执行该操作须提权，不清除 Fake-IP 映射。

## 内核适配器

默认使用 `/opt/mistyberry/ladder/mihomo`。备选的 sing-box 1.14.12 需要 Clash API 与 uTLS，Xray 使用 26.12.22。核验官方二进制的版本和摘要后，分别安装为 root 持有的 `/usr/local/bin/sing-box`、`/usr/local/bin/xray`，权限 0755。适配器不包含内核二进制。

```bash
for id in sing-box xray; do
  sudo install -D -m 0755 "deploy/systemd/mistyberry-ladder-adapters/$id/adapter" "/usr/local/libexec/mistyberry-ladder-engines/$id/adapter"
done
```

| 能力 | Mihomo | sing-box | Xray |
| --- | --- | --- | --- |
| 本机混合代理 | 支持 | 支持 | 支持 |
| TUN、局域网、地理和自定义规则集 | 支持 | 不支持 | 不支持 |
| 代理协议 | 见应用导入说明 | TCP VLESS，含 TLS 和 REALITY | TCP VLESS，含 TLS 和 REALITY |
| 选择与回退 | 完整 | URLTest 和单节点锁定，不支持多级回退和全失效直连 | 基础策略组、锁定和回退，使用原生探测 |
| DNS | 高级策略 | 简单 IP 上游 | 简单 IP 上游 |
| 控制接口 | 完整 | 限定的 Clash API | 仅版本，无实时统计、调试日志或批量测速 |

Xray 支持单条件精确进程、部分域名、网段、网络与端口规则。进程识别能力依赖运行权限。sing-box 支持部分组合条件。切换内核时先检查当前策略是否兼容，适配器拒绝不能准确转换的配置。不要为了切换内核自动删除现有分流或关闭 TUN。

自研内核在同一目录布局下安装可执行文件。标识为小写 ASCII 字母开头，最多 32 位，仅允许小写字母、数字和连字符。执行文件及其祖先目录均须由 root 持有，不接受符号链接或组及其他用户可写的路径。应用只能提交标识。

- 调用参数顺序为 `adapter check|run <配置文件> <缓存目录> <控制套接字>`，使用独立服务身份和既有沙箱。
- 输入是 [策略编译器](../../apps/mistyberry-ladder/server/LadderPolicyCompiler.cs) 输出的规范化 JSON，字段 `mistyberry-ladder-schema` 为 1，`mistyberry-ladder-engine` 为所选标识。配置含凭据，禁止输出到命令行或日志。
- `check` 校验完整策略，不能转换时返回非零。热切换期间若启动失败，控制工具恢复上次服务。插件不能静默删减规则。
- `run` 在前台运行，响应 SIGTERM，按给定混合端口提供服务。就绪后在受限目录的 Unix 套接字提供 HTTP `GET /version`。按能力支持 `/connections`、`/proxies`、延迟与日志接口。没有能力时显式返回不支持。
