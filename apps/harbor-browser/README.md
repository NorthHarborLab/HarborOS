# Harbor Browser

`harbor-browser` 是 HarborOS 的独立全栈零信任沙箱浏览器软件包（`.hpkg`），提供人机同屏协同浏览、主脑受控自动化（`browser-mcp`）、物理断网出站代理守卫、隐私幕布硬锁与加密会话仓。

## Selkies

### 切换浏览器引擎

1. 打开 Harbor Browser，点击左栏第三项 **会话仓与代理**（盾牌图标）。也可以从空白浏览视口点击 **管理会话仓与代理**。
2. 在页面顶部的 **新会话的浏览器引擎** 下拉框中，将 **系统沙箱（默认）** 改为 **Docker + Selkies**。按提示确认一次短时 Sudo 授权。找不到下拉框时，在软件中心检查已安装版本是否为 0.2.0 或更高，关闭旧窗口并重新打开。
3. 关闭要切换的旧会话，再从桌面或主脑新建。容器会话会在浏览视口的工具栏显示 **Docker + Selkies**。已有会话保持原引擎，主脑也可能复用已有的匿名会话。

设置按账号保存。提权到期后，新建普通会话无需逐次确认。容器启动失败时会提示错误，可手动切回系统沙箱。首次部署请先按[升级说明](../../docs/deployment.md#浏览器双引擎与主脑升级)准备镜像和应用权限。

容器中的 Chrome 以最大化窗口运行。现有同屏画布直接显示原生地址栏、标签页和菜单，原有接管与隐私幕布继续生效。屏幕按启动时可用空间确定，宽高为偶数，范围为 640×480 到 2560×1440，窗口变化时等比缩放。画面支持 JPEG 分条，在支持 WebCodecs 的安全上下文可使用 H.264，解码失败回退到 JPEG。生产环境使用 HTTPS 和 WSS。本版本不传输桌面音频、摄像头或系统剪贴板。

`browser.observe`、`browser.interact`、`browser.takeover` 的参数与返回值保持不变。主脑仍可指定 `sessionId`，或按仓复用最近的会话。没有可复用会话时，`browser.observe` 按当前账号的配置直接启动，无需先从桌面打开。MCP 不携带短时提权身份，也不能修改授权。探索舱始终使用系统沙箱。主脑只能观察和操作网页，切换原生标签后需要重新观察，多个可见窗口导致目标不明确时先关闭多余窗口。

### 准备镜像和授权

1. 使用 Linux amd64、支持 API v1.45 的本机 Docker Engine、默认 UID 映射、支持 POSIX ACL 的桥接目录和 `setfacl`。宿主策略须允许 Chrome 的用户命名空间沙箱。若 AppArmor 等策略禁止嵌套用户命名空间，Chrome 可能在创建 CDP 通道前退出。请检查宿主审计记录并切回系统沙箱，保留 Chrome 自身的安全限制。保留现有宿主浏览器和 Xvfb 供系统沙箱使用。
2. 准备已验证来源的 Google Chrome Stable amd64 Debian 安装包和 [Selkies 2.3.2 的 x86_64 wheel](https://pypi.org/project/selkies/2.3.2/#files)。镜像构建时校验 wheel 的 SHA-256。先在仓库根目录构建应用及其配套的 netbridge，再在运行 HarborOS 的 Docker 主机上预置固定标签的镜像。以下命令假设构建与运行在同一台机器，替换两个本地输入文件路径。

```bash
bash apps/harbor-browser/build-hpkg.sh
bash apps/harbor-browser/selkies/build.sh \
  /path/to/google-chrome-stable_current_amd64.deb \
  /path/to/selkies-2.3.2-py3-none-manylinux_2_17_x86_64.whl
docker image inspect harbor-browser-selkies:0.2.0
```

3. 按常规流程打包、签名和安装应用。容器模式需要额外批准 `host.docker`，再由有权限的账号在配置时授权固定的启动规格。应用通过内核代理创建和回收容器，不在线拉取镜像。容器使用 UID/GID 65534、只读根文件系统和独立无网环境，只挂载会话桥接目录，不发布端口。串流和 CDP 走私有 Unix 套接字，出站流量沿用 Harbor 代理。配套 [seccomp 策略](server/SandboxAssets/selkies-seccomp.json) 以 [Moby 默认策略](https://github.com/moby/profiles/blob/8c7b0d245fcc96dcb12ded02e1c2a976933cda90/seccomp/default.json) 为基础，补充 Chrome 内层沙箱所需的 clone、unshare 和 chroot，附带[上游许可证](server/SandboxAssets/moby-LICENSE.txt)。

容器镜像额外写入 Chrome 的 [DeveloperToolsAvailabilityAllowlist](https://chromeenterprise.google/intl/en_au/policies/developer-tools-availability-allowlist/)，允许 `about://*`、`http://*` 和 `https://*`。Chrome 需要先附加到空白页，再通过私有 CDP 管道操作网页。匹配的页面也允许本地开发者工具。其他页面沿用默认禁止策略，系统沙箱策略不变。旧测试镜像若缺少该配置，请重新构建并在浏览器设置中重新授权。

### 授权范围

前台选择容器引擎时，服务端检查本机预置镜像，将账号、镜像 ID、启动配置和 seccomp 策略的摘要随偏好一起保存。应用不保留登录凭据或 Sudo 令牌。每个新会话都会复核规格，按不可变镜像 ID 创建独立的无特权临时容器。主脑的隐私幕布、个人仓访问和敏感操作审批规则不变。

- 旧配置只有引擎选择，或者镜像 ID、隔离规格发生变化时，启动会返回 `selkies_approval_required`。在设置中点击「重新授权 Docker + Selkies」确认新规格。
- 缺少镜像或应用的 Docker 能力时会拒绝启动，不自动回退。切回「系统沙箱」不需要提权，会清除账号的启动授权。需要立即停止已运行的容器时请同时关闭对应会话。

### 验证和回退

- 本机已安装 Chrome、Xvfb 和 xauth 时，可在上述构建后执行 `bash apps/harbor-browser/tests/selkies-desktop.sh /path/to/selkies`，参数为 wheel 内的 `selkies-2.3.2.data/scripts/selkies` 可执行文件。此检查使用独立临时屏幕、真实图像与键鼠、CDP 和模拟 Docker 接口。回环开发模式不启动容器。
- 安装 [Harbor Mind 0.1.12](../harbor-mind/README.md#0112-浏览器指令) 并批准浏览器 MCP 服务能力。在已授权的真实主机上等待提权到期，关闭测试账号已有的匿名会话。在主脑文字输入框发送 `/browser open https://example.com/`，再用回执中的会话编号测试滚动与人工接管。会话运行时在仓库根目录运行 `bash apps/harbor-browser/tests/selkies-docker.sh` 核对镜像、进程、挂载与网络隔离。多个会话时追加容器 ID。关闭后用 `sudo docker ps -a --filter label=harbor.browser.unit` 核对该容器已回收。确认它直接启动 Selkies，无需前台再确认。分别验证匿名仓和测试个人仓。确认容器未发布端口，浏览、切换标签和断线重连正常，人工接管期间观察与交互均返回 423，交还后可重新观察。关闭后检查容器及桥接目录已回收，重新打开个人仓确认登录状态。跨引擎复用个人仓前请核对两个 Chrome 版本的配置目录兼容性。
- 回退时先关闭容器会话，再切回系统沙箱，最后可撤销 `host.docker`。详见[双运行引擎决策](../../docs/adr/0060-browser-selkies.md)。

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

## 开发页面验证

0.2.0 保留 0.1.12 的开发页面验证服务和 `workspaces.read`、`preview.ticket` 授权。Harbor Agent 经 `service.harbor-browser.dev-verify` 调用 `/dev-verify/review` 和 `/dev-verify/run`。验证仍使用独立的临时系统沙箱和只读预览通道，不复用个人会话，也不受普通会话的引擎设置影响。

在[工作台](../harbor-agent/README.md#验证开发页面)发起。Browser 需要 `workspaces.read`、`preview.ticket` 及原有系统隔离、审计权限。调用方需要 `service.harbor-browser.dev-verify`。服务仅接受带前台用户的请求，未向 MCP 注册工具。

- `POST /dev-verify/review` 核对账号的共享工作区及完整计划。浏览器只保留摘要，返回 60 秒有效的随机编号。审阅不创建浏览器，不兑换预览票据。
- `POST /dev-verify/run` 再次校验并原子消费本账号、本工作区最近的编号。会话、端口、路径、截图选项或步骤变化均拒绝。每个账号同时最多执行一次。使用系统沙箱和独立临时配置，退出时请求删除单元。
- 通过内核预览票据固定一个端口。临时页面看到虚拟同源地址，收不到预览凭据。仅允许 GET，每轮最多 256 个请求，单个响应最多 4 MiB，合计最多 16 MiB。拒绝重定向、跨源、写入与下载，不接通普通浏览器的出站代理。每轮限时 24 秒。操作前和最终画面均为按需返回的 JPEG，单张上限 512 KiB。
- 页面加载失败、目标缺失或不唯一、遮挡、悬停后目标变化、受限控件和文本不匹配均不能算作通过。普通浏览器、探索舱和 MCP 的会话独立运行。详见[架构决定](../../docs/adr/0061-agent-browser-verification.md)。

## 0.1.11 探索舱分享修正

探索舱使用 Minimal API 的 `IRequestSizeLimitMetadata` 设置请求体上限，移除打包器拒绝的 MVC 命名空间引用。`POST /scout` 和 `POST /scout/share` 的整个请求体最多 768 KiB，超限返回 HTTP 413。截图本身仍须满足下文的 512 KiB 限制。沿用 0.1.10 的权限、依赖及私库版本。

截图解码按输入大小分配缓冲区，资料序列化在进入数据库写事务前完成。保存后重新打开探索舱，应能看到原有截图和文字。构建媒体组件时，依赖清单生成与编译均使用 `-buildvcs=false`，支持没有 Git 元数据的源码目录。

## 0.1.10 探索舱（Harbor Scout Pod）

在可选的 Harbor Browser 左侧打开「探索舱」。默认没有来源，不会自动访问网页或读取剪贴板。每个账号可在私有 SQLite 库中保存 8 个来源与 24 条主动分享，其中截图最多 4 张。应用权限、宿主依赖与 SDK 版本保持不变。

### 来源与复核

1. 填入公开 HTTPS 地址，选择 JSON 接口、RSS / Atom 或隔离浏览。只接受标准端口的域名，不接受内嵌身份、查询串或片段。确认地址路径不含密钥。设置访问间隔（1 到 720 分钟）与总尝试次数（1 到 24 次），点击「授权 24 小时」。创建授权本身不访问来源。
2. 点击「读取一次」。每次访问前持久化扣减次数并更新下次允许时间，失败也计次。公开 API 和订阅只发起无凭据的 GET，最长 12 秒，每次响应不超过 256 KiB，不跟随跳转，不加载外部实体、附件或订阅中的链接。域名解析沿用下文 0.1.2 的虚拟地址补查机制。连接前检查全部候选 IP 并固定目标，不继承内网授权。
3. 到达下次允许时间后点击「重新读取并复核」。保留首次与最近一次的时间、摘录和 SHA-256 摘要。接口及订阅比对完整响应，网页比对提取的可见静态文字。摘录最多 4000 个字符，按纯文本显示。摘要一致不代表事实正确。不会把正文当作提示词调用工具，也不会下载或执行外部项目代码。
4. 「撤权并清除」会停止当前来源的在途读取、销毁关联会话并移除其本地记录。到期停止后续访问，已保存记录仍可核对或手动清除。普通活动、读取、复核等审计只记录动作与随机标识，不记录分享内容、摘录或授权 URL。

### 人工浏览

选择隔离浏览后点击「开启人工浏览」，每次开启计一次。临时会话只能通过授权主机的 443 端口隧道联网，带有跨站资源或登录依赖的页面可能无法完成加载。该限制作用于主机和端口，不检查加密隧道内同主机页面请求的内容。浏览期间始终由人接管，主脑无法观察或操作，也不复用加密会话仓或文件传输授权。没有后台浏览自动化，登录和验证只由用户决定。

用户可直接关闭会话取消。要记录网页，请回到授权的完整地址，点击「返回探索舱」和「交还并提取文字」。服务端先断开全部隧道，提取前后复核账号会话、地址与时限，仅保留清洗后的静态文字、段落及标题，不保存控件值。成功或地址变更都会销毁该会话。会话最长联网 10 分钟，不超过来源授权期限，过期后由 30 秒周期的回收器清理临时单元。

### 主动分享

电脑端从「探索舱 → 主动分享」进入。手机端通过浏览器登录同一 Harbor 桌面。窗口宽度小于 1024 像素或高度小于 640 像素时，点击小屏提示页的「分享到探索舱」。入口要求配套 Shell，以及账号可访问且声明了 `mobile-share` 意图的 Harbor Browser 0.1.10 或更高版本。旧版或未授权账号仍显示小屏提示。

小屏入口使用已有应用窗口和 SDK 身份校验，只提供投递表单，退出时关闭窗口。它不拉取收件记录。只有在预览并点击「保存到本机」后才调用 `POST /scout/share`，服务端只返回保存回执。没有公开上传地址或单独的手机凭据。

粘贴你选中的文字或链接，或选择截图检查预览后再保存。截图仅接受不超过 8 MiB 的 PNG、JPEG 或 WebP，在设备上重绘并转为不超过 512 KiB 的 JPEG。分享只进入当前账号的本地收件箱，按类型和接收时间整理。链接不会自动访问，不默认接入 OCR、主脑记忆、系统级分享扩展或外部服务。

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
node apps/harbor-browser/tests/scout-browser.mjs apps/harbor-browser/stage
```

最后一项需已有主仓前端的 `@playwright/test` 和本机 Chrome，可用 `CHROME_EXECUTABLE_PATH` 指定浏览器。它在临时目录运行打包后的 Native AOT 后端、SQLite 与正式前端，使用模拟 Shell 和回环开发模式的模拟浏览器，验证文字、链接、截图、接管、交还、撤权、窄窗口和删除。测试不访问真实网站，不验证真实宿主机的 Xvfb、Chromium、站点登录、手机系统或公网连通性。


配套 Shell 的小屏验收使用已构建的应用前端，模拟已认证账号和收件接口。以下命令在仓库根目录执行。

```bash
(cd web && HARBOR_BROWSER_STAGE="$PWD/../apps/harbor-browser/stage" \
  HARBOR_DESKTOP_PORT=45827 HARBOR_TEST_BASE_URL=http://127.0.0.1:45827 \
  HARBOR_API_URL=http://127.0.0.1:9 HARBOR_TEST_WEB_SERVER_COMMAND="pnpm run dev" \
  pnpm exec playwright test tests/mobile-share.spec.ts --workers=1)
```
