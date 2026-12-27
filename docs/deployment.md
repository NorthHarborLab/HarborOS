# 生产发布、回退与恢复

适用于 Linux x64 无头服务和可选 Kiosk。部署前阅读[安全规范](security.md)。本手册描述受控生产流程，示例中的服务用户、路径、外部地址须按实际环境核实。

## 发布前

1. 记录提交、内核和 SDK 版本、应用 ID 与版本、制品摘要、数据库迁移及兼容范围。完成[验收矩阵](testing.md)，保留上一版完整制品与信任材料。确认维护窗口、值守人和停止发布条件。
2. 备份数据库、应用私有数据、配置与必要的受保护密钥材料。使用[一致性快照](database.md)，在隔离环境验证可恢复性。记录允许的数据损失和恢复时间。不可逆迁移未验证恢复前禁止上线。
3. 检查磁盘、目录权限、系统依赖和服务身份。[HostAgent 单元](../deploy/systemd/harbor-host-agent.service)及[内核单元](../deploy/systemd/harbor-kernel.service)包含示例 UID、用户、组、HOME 和工具链路径。部署前必须与实际非 root 内核账号、套接字所有者和允许 UID 对齐。
4. 生产入口配置 HTTPS/WSS，保留 Shell、包和预览三个来源。检查外部协议、端口和受信任主机，按需设置 `Harbor__PublicPackageOrigin` 和 `Harbor__PublicDevPreviewOrigin`。不得直接信任外部转发头或暴露后端监听端口。验证代理下动态地址、Cookie 和 WebSocket。无头模式不得依赖图形组件。

## 文件与服务

| 位置 | 约束 |
| --- | --- |
| `/opt/harbor/os/` | 同一发布集的 `harbor-kernel`、`libe_sqlite3.so`、`wwwroot/` 与已签名 `system-packages/*.hpkg` |
| `/opt/harbor/host-agent/` | 受控的 `harbor-host-agent` 原生程序 |
| `/opt/harbor/ladder/` | **独立运行目录，任何安装、更新、清理、回退均严禁删除或覆盖** |
| `/var/lib/harbor-os/` | 持久化库、私有应用、数据和本地发布者材料，禁止随程序目录替换 |
| `/run/harbor/` | 运行期套接字和 `host-agent.token`。令牌必须 `0600 root:root`，不能打入制品或备份分发 |
| `/etc/systemd/system/` | 部署匹配版本的服务单元和本机覆盖配置 |

HostAgent 必须配置 `--auth-token-file /run/harbor/host-agent.token`。内核只通过 `LoadCredential=host-agent-token:/run/harbor/host-agent.token` 获取副本，引用 `%d/host-agent-token`。应用进程不得继承凭据目录或令牌路径。

## 切换与冒烟

先在单独的版本目录校验制品，再按部署环境原子切换。服务单元发生变化才执行 `sudo systemctl daemon-reload`。以下命令只用于已获授权的维护窗口，逐步确认成功。

```bash
sudo systemctl restart harbor-host-agent.service
systemctl is-active harbor-host-agent.service
sudo systemctl restart harbor-kernel.service
systemctl is-active harbor-kernel.service
curl -fsS http://127.0.0.1:81/health/ready
curl -fsS http://127.0.0.1:81/desktop-config.json
journalctl -u harbor-host-agent -u harbor-kernel -n 50 --no-pager
```

- 逐项核实两个服务状态、就绪响应、数据库迁移、系统包加载和日志。检查令牌权限，使用隔离测试确认缺失令牌或 UID 不符均拒绝。不得在报告中附原始敏感日志。
- 再从实际外部入口取 `/desktop-config.json`。本机回环请求可以派生回环地址，远程 Host 不得收到硬编码回环地址。验证登录、普通账号访问、静态包、受控 API、事件推送和必要的预览握手。
- 测试授权撤销、敏感操作拒绝、常驻任务恢复及关键读写。使用受控测试账号与可清理数据。启用 Kiosk 时另验开机进入、锁屏与网络中断恢复。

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

在实际目标机运行 `bash scripts/verify/check-service-identity.sh /etc/systemd/system`，按实际单元文件目录替换路径。核对模板时可省略参数。另需检查覆盖配置、启动后有效 UID、套接字和 root 令牌的属主及 0600 权限，并在隔离主机验证错误凭据被拒绝。静态检查不读取密钥、不证明运行时隔离。开发启动使用独立的 `harbor-dev-agent` 与 `harbor-dev-kernel` 临时服务，依赖本机 systemd、非交互 sudo 和已安装工具链。
