# 0040 宿主机物理网卡持久化管理、30 秒防失联回滚与内置 WireGuard 虚拟组网

状态：已采纳（关联变更：`kernel/MistyBerry.HostBridge/Network/*`、`kernel/MistyBerry.HostAgent/HostOpsDispatcher.cs`、`kernel/MistyBerry.Kernel/Packages/SdkHostNetwork.cs`、`kernel/MistyBerry.Kernel/Core/SystemPackageWhitelist.cs`、`apps/system/host-network`、`web/packages/ui/src/icons/hostNetworkIcon.ts`、`scripts/verify/system-package-policy.json`）。与 [0001 保持应用制品与内核源码隔离](0001-artifact-boundary.md)、[0002 显式请求身份、私库写入与独立制品](0002-request-and-release.md)、[0003 独立应用的后台运行与数据所有权](0003-app-storage-and-background.md) 及 [0037 MistyBerry Ladder 宿主机网络速率历史](0037-ladder-rate-history.md) 保持一致。

## 背景和约束

MistyBerry 面向私有服务器、家庭实验室与边缘节点，管理员需要在远程浏览器会话中安全完成以下高频网络运维任务：

1. **宿主机物理网卡与路由持久化配置**：不同 Debian/Ubuntu 发行版及云镜像可能分别采用 `NetworkManager`、`systemd-networkd`、`netplan` 或传统 `ifupdown` 管理物理接口。仅通过 `ip addr` 修改内核运行时状态会在宿主机重启后丢失，而仅改写配置文件不同步运行时或混用后端则会造成双栈冲突。
2. **远程改网防失联硬约束**：管理员通常经 `:81`（HTTP/HTTPS）或 `:22`（SSH）远程操作。一旦误将唯一管理网卡设为 `DOWN`、填错静态网关或下发错误的 `0.0.0.0/0` 全局虚拟路由，节点将立即失联且无法远程自愈。
3. **内置 WireGuard 虚拟组网与零明文泄露边界**：提供开箱即用的异地接入（Hub 网关）、站点互联（Site-to-Site）与标准 `.conf` 客户端接入能力，同时必须遵守 MistyBerry 安全铁律：
   - 私钥与预共享密钥（`PresharedKey`）严禁出现在外部进程命令行参数（`/proc/<pid>/cmdline` 全局可读）或以明文落盘至 `/etc/wireguard/*.conf`；
   - 导入外部 `.conf` 时必须彻底阻断 `PreUp` / `PostUp` / `PreDown` / `PostDown` 任意 Shell 命令执行；
   - 全局流量路由不得干扰既有 MistyBerry Ladder（`ladder0`）或管理端口入站原路回包，转发规则不得破坏 `HostIptablesEngine` 与 `DOCKER-USER`；
   - 宿主机或服务重启后必须能按用户持久化的启停意图自动恢复虚拟网卡，同时交互式变更严格遵循零隐式调用方身份（Zero Ambient Authority）。
4. **纯微内核解耦与非安全上下文兼容**：微内核与 `HostBridge` 严禁耦合应用业务表（如 Hub 地址池 IPAM、Peer 档案与客户端配置模板）；桌面前端在 `http://<IP>:81`（`!window.isSecureContext`）无公网环境下仍须支持安全复制与手机 WireGuard 客户端扫码。

## 备选方案与决定

| 维度 | 备选方案 A：在微内核直接维护 WireGuard 业务表并调用 `wg-quick` | 备选方案 B：让应用通过通用 `host.exec` 自行拼装 `ip` / `nmcli` / `wg` 命令 | 最终决定（方案 C）：`HostBridge` 受控网络原语 + SDK Sudo/系统包网关 + 独立常驻系统包 `host-network` |
| --- | --- | --- | --- |
| **微内核边界** | 违反 `AGENT.md` 微内核与业务解耦原则，膨胀 T0 核心库 | 保持内核精简，但将 root 命令拼装暴露给应用层，攻击面过大 | `HostBridge` 仅提供幂等宿主机原语与事务回滚；IPAM、档案加密与向导归入隔离 `.mbpkg` |
| **私钥与导入安全** | `wg-quick` 依赖 `/etc/wireguard/*.conf` 明文文件且默认支持 `PostUp` 脚本 | 难以在内核边界强制阻止命令行明文传参与脚本钩子 | `HostAgent` 仅经进程 `stdin` 喂入 `wg syncconf /dev/stdin`；应用私库信封加密并剥离 `PreUp`/`PostUp` |
| **防失联与重启恢复** | `wg-quick` 无 30 秒确认回滚保护 | 应用崩溃时无法可靠保障宿主机持久化配置原子回滚 | `HostAgent` 内置 `HostNetworkRollbackCoordinator` 30 秒自动回滚；`host-network` 以 `daemon` 启动调用专用 `reconcile` 恢复 |

因此决定采纳**方案 C**，核心架构设计如下：

1. **三层解耦职责划分**：
   - **`MistyBerry.HostBridge.Network` 与 `MistyBerry.HostAgent`（底层受控原语）**：暴露 `host.net.snapshot`、`host.net.nic.apply`、`host.net.rollback.confirm`、`host.net.rollback.revert`、`host.net.wg.keygen`、`host.net.wg.apply`、`host.net.wg.down` 与 `host.net.diagnose`。使用纯 C# RFC 7748 X25519 实现离线密钥生成与公钥推导；自动识别并适配 `NetworkManager`、`systemd-networkd`、`netplan`（`0600` 权限）与 `ifupdown` 四类持久化后端。
   - **`HostNetworkRollbackCoordinator`（防自锁死与 30 秒超时回滚）**：拒绝直接关闭唯一承载管理端口（`:81` / `:22`）或当前客户端路由的物理管理网卡；当 `requireConfirm == true` 时在内存中完整备份原持久化文件与运行时链路/IP/路由快照，30 秒内未收到 `confirm` 自动恢复磁盘配置与运行时网络状态。
   - **`KernelSdkSocketHost`（`/sdk/v1/host/net/*` 零隐式权限网关）**：统一要求 `host.network` 能力授权。所有交互式写端点（`keygen`、`nic/apply`、`wg/apply`、`wg/down`）强制核验在途 `caller.IsAdmin && caller.SudoActive`（缺失返回 `403 sudo_elevation_required`）并写入按月分片防篡改审计库；`rollback/confirm` 与 `rollback/revert` 核验在途 `caller.IsAdmin`；专用恢复端点 `POST /sdk/v1/host/net/reconcile` 严格限制仅 `SystemPackageWhitelist.IsSystemPackage(identity.AppId)` 可调，强制以 `requireConfirm = false` 幂等同步目标 WireGuard 接口集合并记录 `host.net.reconcile` 系统审计。
   - **受保护全栈系统包 `apps/system/host-network`（`网卡管理` / `MistyBerry NIC`）**：注册入 `SystemPackageWhitelist`（第 23 项受保护系统包，图标 `mistyberry:host-network`）与 `system-package-policy.json`，声明 `backend.lifecycle: "daemon"` 及 APT 依赖 `iproute2`、`wireguard-tools`。后端仅消费 `.artifacts/sdk/nuget/` 中的 `MistyBerry.AppSdk` 与 `MistyBerry.Sqlite` 制品，借助内核 `SecretVault` 托管根密钥对私库 `host_network.db` 中的接口私钥、PSK 与客户端私钥实施 AES-256-GCM 加密，启动时由 `BootReconciler` 自动对账恢复 `enabled` 状态。
2. **WireGuard 路由、防火墙与前端离线二维码规范**：
   - 虚拟网卡名强制匹配 `^wg[a-zA-Z0-9_-]{0,13}$` 且严禁覆盖非 `wireguard` 既有接口；所有密钥仅经 `stdin` 管道传入 `/usr/bin/wg syncconf <iface> /dev/stdin`。
   - 包含 `0.0.0.0/0` 或 `::/0` 时采用独立策略路由表（如 `51820` 与 `FwMark 0xca6c`），保护管理网卡入站连接原路回包且不与 `ladder0` 冲突；NAT 与内网转发统一挂载于独立自定义链 `MISTYBERRY-WG-FWD` / `MISTYBERRY-WG-NAT`。
   - 前端遵循 Windows 11 Fluent Design 双模 Token 与 `AppSidebarLayout` 规范，内置零外部请求纯 TypeScript QR 矩阵编码器直接渲染带高对比白底衬板的内联 `<svg>`，确保离线内网与纯 HTTP 直连下均可正常扫码。

## 影响与验证

- **受影响组件**：
  - 内核与特权桥接：`kernel/MistyBerry.HostBridge/Network/*`、`kernel/MistyBerry.HostBridge/HostBridgeJsonContext.cs`、`kernel/MistyBerry.HostAgent/HostOpsDispatcher.cs`、`kernel/MistyBerry.Kernel/Contracts/HostNetworkSdkContracts.cs`、`kernel/MistyBerry.Kernel/Packages/{KernelSdkSocketHost.cs,SdkHostNetwork.cs}`、`kernel/MistyBerry.Kernel/Core/SystemPackageWhitelist.cs`。
  - 系统应用与共享图标：`apps/system/host-network/{manifest.json,build-mbpkg.sh,server/*,web/*}`、`web/packages/ui/src/{appIcons.ts,icons/mistyberryIconFactory.ts,icons/hostNetworkIcon.ts}`、`scripts/verify/system-package-policy.json`。
- **回退方案**：
  - 单次高危改网异常可在 30 秒窗口内点击立即回滚或等待协调器超时自动恢复原持久化配置与运行时路由；
  - 若升级后的 `host-network` 包存在问题，可通过软件中心 `rollback-factory` 回退至出厂预置版本，或由管理员停用对应 WireGuard 隧道并经 `wg/down` 清理虚拟接口与 `MISTYBERRY-WG-*` 规则链。
- **验证要求**：
  - Roslyn 门禁与 AOT 发布：`csharp-xml-comments.sh`、`csharp-style.sh`、`aot-boundary.sh` 全绿，且 `MistyBerry.HostAgent`、`MistyBerry.Kernel` 与 `MistyBerry.Network.Server` Native AOT（`linux-x64`）零警告编译发布。
  - 自动化测试：`tests/MistyBerry.Kernel.Tests/HostNetworkAndWireGuardTests.cs` 覆盖 X25519 密钥推导、4 类 Linux 持久化后端配置生成与回滚、管理网卡防自锁死拦截、30 秒超时自动回滚、`/sdk/v1/host/net/*` Sudo 鉴权拒绝及系统包 `reconcile` 幂等恢复；前端 Vitest 与 `forge-sandbox-verify.sh --system-id host-network` 离线洁净室校验全部通过。
