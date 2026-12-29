# Harbor Browser

`harbor-browser` 是 HarborOS 的独立全栈零信任沙箱浏览器软件包（`.hpkg`），提供人机同屏协同浏览、主脑受控自动化（`browser-mcp`）、物理断网出站代理守卫、隐私幕布硬锁与加密会话仓。

## 核心架构

1. **双层原生沙箱**：通过宿主机 `host.sandbox.isolated` 瞬态 `systemd` 隔离单元建立独立无特权身份、`PrivateNetwork=yes` 空网络命名空间、只读/黑洞文件系统与 `cgroup v2` 硬限，同时完整保留 Chromium / Chrome 内置的 UserNS + Seccomp-BPF + Site Isolation 原生渲染器沙箱。
2. **`harbor-browser-netbridge` + 零 TOCTOU 出站代理守卫**：沙箱内微桥接进程将 `127.0.0.1:18080` 流量经 `/sandbox/egress-proxy.sock` 转发至宿主机侧 `Harbor.Browser.Server`，在连接时刻单次解析 DNS 并阻断回环、云元数据、链路本地与未获 Sudo 授权的内网/Tailscale 网段，可选串联 `harbor-ladder` 洁净出口代理。
3. **零污染真实界面控制与隐私幕布（Privacy Curtain）**：在 `Xvfb` 虚拟屏幕上以真实有头模式运行浏览器并挂载企业托管策略，通过 `--remote-debugging-pipe` 管道桥接 CDP（不开放 TCP 调试端口，不注入主世界脚本）。人工接管期间对主脑观察与交互请求强制返回 `423 privacy_curtain_active`。
4. **防提示词注入与防点击劫持**：提取无障碍树（AXTree）时剔除 `0x0`、屏外与隐藏节点并包裹随机 `nonce` 的 `<untrusted_web_data>`；交互前校验节点摘要与顶层命中坐标，敏感路径与提交动作强制经系统治理审批。

## 运行与接口边界

- 内核托管时使用应用 Unix 套接字、私有 SQLite 库和真实隔离单元。宿主机需要安装 Chromium 或 Google Chrome 以及 Xvfb。通过 `HARBOR_DEV_LISTEN_HTTP` 显式启用的回环开发模式使用模拟内核与浏览器，不用于验证图形沙箱。
- 与支持受控分派的内核一起更新。普通桌面代理会剥离所有外部 `X-Harbor-*` 头。只有静态 MCP 网关可以为 `/mcp-service/{observe,interact,takeover}` 注入 `X-Harbor-Browser-Mcp: 1`。敏感交互还需内核核销的 `consentVerified` 和对应的 `consentId`。
- `browser.observe` 可通过 `anon-ephemeral` 选择当前账号的默认匿名仓。其他会话仓按编号和类型严格匹配。主脑活跃时，人工按下鼠标、键盘输入、输入法提交或粘贴会先开启隐私幕布。解除后须重新观察才能使用节点引用。
- 可选上游代理也经过地址和端口检查。回环、链路本地及元数据地址始终拒绝，内网目标按账号、仓、主机或网段、端口和到期时间核验。文件传输要求显式单文件授权，每次最多 128 MiB。列举和导出下载时检查 256 MiB 检疫区用量。

## 构建与测试

### 0.1.1 兼容性

沿用 0.1.0 的 8 项能力、系统依赖、私库结构和 SDK 版本。首次状态请求完成或失败后均释放加载遮罩。只读绑定时仅为 `sandbox-ro` 末级目录补齐穿越位，私有父目录权限保持不变。同尺寸重连复用已有画面流，缩放和标签切换先结束旧流。若宿主 DNS 将公网域名映射到 `198.18.0.0/15`，该网段仍受内网访问策略约束。

### 本地检查

```bash
dotnet test apps/harbor-browser/tests/Harbor.Browser.Tests.csproj -c Release
(cd apps/harbor-browser && ./build-hpkg.sh)
```
