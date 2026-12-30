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

### 0.1.8 视频与自适应同屏

- 沙箱 CPU 配额上限从 150% 调到 250%。连续两次半秒采到至少 9 帧时，JPEG 质量调为 60，长边最多 1280、短边最多 720。连续两次半秒各不超过 4 帧后恢复完整视口和质量 80。页面实际布局、输入坐标和主脑截图不随清晰度变化。
- 活跃窗口持续收到至少 16 帧/秒且约 4.5 Mbps 以上的画面时，尝试协商单向 H.264 WebRTC 视频。首帧已显示才停止传输 JPEG。会话输入、状态和人工接管仍走原有连接。无音轨，不请求摄像头或麦克风。无 UDP 通路、客户端不支持、协商超时或播放停滞时继续用 JPEG。
- 每个观看者单独协商，后端同时最多两个视频编码进程。仅使用本机 ICE 候选，不依赖外部 STUN 或 TURN 服务。应用后端探测 FFmpeg 的 VA-API、NVENC 编码能力，未通过时使用 libx264。网页所在 Chrome 仍使用隔离设备与私有网络。详见 [0041](../../docs/adr/0041-browser-video.md)。
- 运行新增系统依赖 `ffmpeg`。构建需要 Go 1.25 或更高版本，可放在 PATH 或仓库的 `.artifacts/toolchains/go/bin`。首次构建前在 `media` 下执行 `go mod download` 缓存依赖，构建按 `go.mod` 和 `go.sum` 校验并附带许可。安装包保留原有 8 项能力，不迁移私库。

### 0.1.7 单行工具栏与自适应网页

- 会话仓、标签页、地址栏和操作按钮共用一行，为网页多留出 42 像素高度。窄窗口可从“更多工具”使用复制、收藏、粘贴和上传。
- 新建会话、调整窗口和收展侧栏时，远程浏览器按内容区的实际宽高排版。连续拖动时合并尺寸更新，超出视口限制时按比例缩放。沿用 0.1.6 的权限、数据与协议。

### 0.1.5 滚动与同屏画面

- 浏览器忙碌时累加同一位置、同方向的滚动距离，保留触控板小数增量。改变目标、反向滚动和点击保持顺序。
- 慢连接只替换队尾连续画面。桌面最多同时解码两帧，额外保留最新一帧等待解码。画布按远程视口绘制，窗口缩放不重新分配高倍画布。沿用 0.1.4 的权限、数据与协议。

### 0.1.4 同屏输入

- 点击远程网页保留键盘与输入法焦点，拖动移出画面仍释放按键。等待浏览器响应时合并连续悬停坐标。页面标题更新保留地址栏草稿。兼容 0.1.3 的权限、数据和消息格式。
- 遇到网站人机验证时请开启人工接管，自行完成验证。希望保留站点会话时请使用同一个加密个人仓。站点仍可能要求再次验证。

### 0.1.3 弹窗布局

- 会话仓、内网授权、书签和粘贴弹窗固定标题和底部操作区。小窗口内表单可纵向滚动，代理说明可换行。从个人仓入口打开时，重置表单保留加密持久模式。

### 0.1.2 虚拟地址和登录状态

- 若系统仅返回 `198.18.0.0/15` 虚拟地址，出站代理对符合条件的域名通过 Cloudflare `https://1.1.1.1/dns-query` 补查 A 和 AAAA，解析服务可见域名。所有结果仍按原策略检查，补查失败拒绝连接。仅使用本地 DNS 的部署请在 Ladder 选用真实地址解析。详见[出站决策](../../docs/adr/0038-harbor-browser-sandbox-and-mind-governance.md)。
- 选「新建加密个人仓」，打开人工接管后自行登录。解除接管后，前台主脑使用 `browser.observe` 指定 `profileKind=authenticated` 和列表中显示的 `profileId`，省略已失效的 `sessionId` 即可按仓恢复。后台委托仍只能使用匿名仓。网站登录有效期由网站决定。
- 联网冒烟可设置 `HARBOR_BROWSER_NETWORK_TEST=1` 再运行下方测试，使用真实网桥与出站代理访问 `https://example.com/`，不启动图形沙箱。

### 0.1.1 兼容性

沿用 0.1.0 的 8 项能力、系统依赖、私库结构和 SDK 版本。首次状态请求完成或失败后均释放加载遮罩。只读绑定时仅为 `sandbox-ro` 末级目录补齐穿越位，私有父目录权限保持不变。同尺寸重连复用已有画面流，缩放和标签切换先结束旧流。若宿主 DNS 将公网域名映射到 `198.18.0.0/15`，该网段仍受内网访问策略约束。

### 本地检查

```bash
dotnet test apps/harbor-browser/tests/Harbor.Browser.Tests.csproj -c Release
(cd apps/harbor-browser/media && go test ./... && go vet ./...)
(cd apps/harbor-browser/web && pnpm typecheck && pnpm lint && pnpm test)
(cd apps/harbor-browser && ./build-hpkg.sh)
```
