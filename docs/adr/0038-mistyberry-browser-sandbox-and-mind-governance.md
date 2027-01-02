# 0038 MistyBerry Browser 瞬态沙箱隔离与主脑受控治理

状态: 采纳。补充 [0026 MCP 受控工具](0026-mcp-tools.md), [0028 操作审批与回执](0028-operation-receipts.md), [0032 后台活跃期抢占退让与进程树资源硬限制](0032-background-yielding-and-tree-limits.md), [0033 统一桌面治理中心, 伴生浮层桥接与后台只读委托](0033-desktop-governance-and-companion-bridge.md) 与 [0034 洁净室 MCP 桥接, 跨包受限子委托, 本地文本嵌入与 Forge 无网构建](0034-cleanroom-mcp-bridge-subdelegation-and-local-embeddings.md)。

## 背景和约束

`MistyBerry Browser` (`apps/mistyberry-browser`) 需要以独立全栈 `.mbpkg` 软件包形态提供人机同屏真实有头浏览器与面向主脑的受控网页自动化服务, 同时严格满足 `AGENT.md` 七项架构铁律:

1. **Ubuntu AppArmor `bwrap` 与 Chromium 内置沙箱双重内核锁死**:
   - 在开启 `kernel.apparmor_restrict_unprivileged_userns = 1` 的 Ubuntu 26.04 LTS 宿主机上, 非 setuid 的 `/usr/bin/bwrap` 依赖 `/etc/apparmor.d/bwrap-userns-restrict` 获取创建用户命名空间权限, 并强制把全部子进程栈式叠加到 `&bwrap//&unpriv_bwrap`。
   - `unpriv_bwrap` 显式声明 `audit deny capability;`, 导致 Chromium 内置 User Namespace 沙箱在子命名空间内挂载隔离 `/proc` 与执行 `chroot` 所需的 `CAP_SYS_ADMIN` / `CAP_SYS_CHROOT` 被内核直接拦截 (`EPERM`)。
   - 同时 `bwrap` 在 `execve` 前硬编码调用 `prctl(PR_SET_NO_NEW_PRIVS, 1)`, 既阻断子进程独立切换到 `/etc/apparmor.d/chromium` (或 `/etc/apparmor.d/chrome`) 以脱离 `unpriv_bwrap`, 也使 Chromium 备用的 `chrome-sandbox` SUID 沙箱彻底失效。工程规范严禁使用 `--no-sandbox` 裸奔或暴露 `--remote-debugging-port` 本地 TCP 调试端口。
2. **微内核与业务解耦红线**: `MistyBerry.HostBridge` 与 `MistyBerry.HostAgent` 严禁耦合任何浏览器路径或业务代码。
3. **SSRF, 内网横向渗透, 隐私偷窥, 已登录只读副作用与间接提示词注入风险**: 服务端浏览器若共享宿主机网络或回环接口会威胁 `:81/:82/:83`, 云元数据与局域网资产; 人类同屏输入口令或二次验证码时存在大模型截图偷窥风险; 已登录会话的 `HTTP GET` 具有真实业务副作用; 恶意网页可通过隐藏无障碍节点诱导跨域任务漂移或高危写提交。

## 备选方案与决定

1. **零业务耦合的 `HostAgent` `systemd-run` 瞬态隔离服务单元原语**
   - 放弃非特权 `bwrap` 套娃与任何弱化浏览器内置沙箱的做法, 在 `MistyBerry.HostBridge` / `MistyBerry.HostAgent` 新增通用瞬态隔离单元原语 (`mistyberry-iso-<appId>-<unitId>.service`), 并通过 `/run/mistyberry/kernel-sdk.sock` 暴露 `/sdk/v1/host/isolated-units/*` 端点 (强制校验应用实例令牌与 `host.sandbox.isolated` 能力授权)。
   - **独立无特权身份与内层 UserNS 沙箱满血保留**: 单元以独立无特权系统身份 (`User=nobody`, `Group=nogroup`, 清空附加组) 运行; 当 `allowInnerUserNamespaceSandbox = true` 时不启用 `NoNewPrivileges=yes` (亦不使用隐式强制 `NoNewPrivileges=yes` 的 `DynamicUser=yes`), 使内层二进制直接命中宿主机 `/etc/apparmor.d/chromium` 或 `/etc/apparmor.d/chrome`, 100% 保留原生 UserNS + Seccomp-BPF + Site Isolation 沙箱。
   - **文件系统黑洞化与桥接目录隔离**: 启用 `ProtectSystem=strict`, `ProtectHome=tmpfs`, `PrivateTmp=yes`, `PrivateDevices=yes`, `InaccessiblePaths=/var/lib/mistyberry-os /opt/mistyberry /run/mistyberry /etc/ssh` 与定额私有共享内存 `TemporaryFileSystem=/dev/shm:rw,nosuid,nodev,noexec,size=<N>m`; 仅将位于核心目录外的专属 IPC 桥接目录 `/run/mistyberry-iso/<appId>/<unitId>` (`2770` 组隔离, 父目录 `/run/mistyberry-iso/<appId>` 为 `0711` 防枚举) 绑定至 `/sandbox`, 并可选将严格校验位于该应用 `private_server_dir` 内的目录只读绑定至 `/sandbox-ro`; 清空继承环境变量, 仅白名单透传 `DISPLAY`, `HOME`, `LANG`, `PATH`, `XDG_RUNTIME_DIR`。
   - **网络命名空间断网与 `cgroup v2` 整组硬控**: 默认启用 `PrivateNetwork=yes` 建立仅含私有 `lo` 的空网络命名空间; 施加 `MemoryHigh`, `MemoryMax`, `MemorySwapMax=0`, `CPUQuota`, `TasksMax` 与 `KillMode=control-group`, 并在 `AppProcessSupervisor` 停止应用实例时自动级联停止与清理该应用名下全部残留隔离单元。
2. **UDS 出站正向代理窄门与连接期零 TOCTOU 防 SSRF**
   - 沙箱内 `mistyberry-browser-netbridge` 仅在私有 `lo` 接收代理流量并转发至 `/sandbox/egress-proxy.sock`, Chromium 配置 `--host-resolver-rules="MAP * ~NOTFOUND , EXCLUDE 127.0.0.1"` 与禁用非代理 WebRTC UDP。
   - 宿主机侧 `MistyBerry.Browser.Server` 出站代理在每次建连时刻单次解析 DNS 并归一化 IPv4, IPv6, IPv4-mapped IPv6 (`::ffff:0:0/96`), NAT64 (`64:ff9b::/96`), 6to4 (`2002::/16`) 与 Teredo (`2001:0000::/32`) 后直连已核验 IP: 永久阻断 `0.0.0.0/8`, `127.0.0.0/8`, `::1`, `::`, `169.254.0.0/16`, `100.100.100.200/32`, `fe80::/10`, `fd00:ec2::254` 及组播广播段; 默认阻断 RFC 1918, IPv6 ULA (`fc00::/7`) 与 CGNAT/Tailscale (`100.64.0.0/10`), 仅在匹配经 Sudo 提权签发且未过期的 `(accountId, profileId, hostOrCidr, port)` 内网授权单时放行并写入脱敏审计。
3. **Privacy Curtain (隐私幕布硬锁) 与会话仓加密封存**
   - 一旦会话进入人工同屏接管 (`TakeoverActive = true`), 浏览器服务层对一切主脑 MCP `observe` 与 `interact` 调用立即返回 `423 privacy_curtain_active`, 物理阻断口令与验证码画面或 DOM 流入模型上下文。
   - 会话严格按 `(MistyBerryAccountId, ProfileId)` 隔离; `anonymous` 公开仓退出即焚, `authenticated` 个人仓停机后经 `MistyBerry.Crypto` AES-256-GCM 封存并擦除 `/run/mistyberry-iso` 运行目录。
4. **静态 `browser.*` MCP 工具, 会话仓副作用分立与污点子委托**
   - 内核 `McpToolCatalog` 静态登记 `browser.observe`, `browser.interact`, `browser.takeover` 三项工具 (绑定 `Provider: "mistyberry-browser"`, `Capability: "service.mistyberry-browser.browser-mcp"`, `Reusable: false`), **全部强制设置 `AllowBackgroundRead: false`**, 严禁搭便车复用通用后台只读委托。
   - `browser.observe` 在后台受托任务下仅允许 `profileKind == "anonymous"`, 严禁后台触碰 `authenticated` 个人仓; 若传入 `url`, 强制校验绝对 `http`/`https` 地址并在票据 `Scope.AllowedHosts` 非空时校验目标主机白名单匹配, 配合 ADR 0034 单层受限 MCP 子委托与 AXTree 隐藏零面积节点清洗 + `<untrusted_web_data nonce="...">` 边界封装, 阻断间接提示词注入引发的跨域任务漂移。
   - `browser.interact` 仅限前台在途身份调用; 触发 `submit_sensitive` 或 `sensitivity == "sensitive"` 时, 内核在转发前强制核验 `os_core.db` 中当前账号存在状态为 `approved` 且未过期, `operation_kind = 'browser.sensitive'` 并精确绑定 `operationId` 的治理审批票据 (`GovernanceService` / `governance_consent_tickets`), 同时服务端在点击前复核 `expectedNodeDigest` 与顶层命中节点防止动态遮罩点击劫持。

## 影响与验证

`MistyBerry.HostBridge`, `MistyBerry.HostAgent` 与 `MistyBerry.Kernel` 新增通用瞬态隔离单元契约及 `/sdk/v1/host/isolated-units/*` 端点; 静态 MCP 工具目录扩展至 37 项 (`browser.observe`, `browser.interact`, `browser.takeover`), `OperationIntent` 支持 `browser.sensitive` 审批类别; 新增独立全栈软件包 `apps/mistyberry-browser`。通过三项 Roslyn/AOT 静态门禁, `MistyBerry.Kernel` 与 `MistyBerry.HostAgent` Linux x64 Native AOT 发布, 内核沙箱参数/路径越界/能力门禁/跨域漂移/后台已登录仓拒绝/敏感审批拦截单测, 以及 `apps/mistyberry-browser` SSRF/Privacy Curtain/AXTree 清洗与 `forge-sandbox-verify.sh` 洁净室验证。

## 0.1.2 虚拟 DNS 兼容补充

启用代理的 Fake-IP 模式时, 系统可能只返回 198.18.0.0/15 内的映射地址。直接放行该段无法确认实际目标。浏览器后端只对完全由该段组成的域名结果, 排除单标签与本地域名后, 用固定的 Cloudflare HTTPS DNS 地址 1.1.1.1 查询 A 和 AAAA。该服务会看到查询域名。禁止重定向、系统代理、Cookie 和明文降级。合并结果必须全部通过原有出站检查, 只按验证后的 IP 拨号。解析失败拒绝连接。字面量与混合结果不走补查。无新增能力和存储迁移。要求 DNS 不出本地网络的部署应使用真实地址解析模式。
