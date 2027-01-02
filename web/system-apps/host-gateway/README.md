# MistyBerry Gateway

[`@mistyberry/host-gateway@1.1.3`](package.json) 是 MistyBerry 宿主机分类下的独立桌面应用。菜单入口为 `host.gateway`，通过 [mistyberry-desktop-sdk-1.0.221.tgz](vendor/mistyberry-desktop-sdk-1.0.221.tgz) 的 `hostGateway` 能力访问当前宿主机。运行界面需要桌面 Shell 的启动参数和消息桥接。

## 操作

- **三引擎反向代理**　统一管理内置 `.NET 11 Kestrel`（`builtin`）、`caddy` 与 `nginx` 三种引擎。`builtin` 引擎免 Sudo 提权即可在进程内原子热更新监听端口与内存 SNI TLS 证书；`caddy` 与 `nginx` 仍通过受控宿主文件桥接校验并重载，失败时自动回滚。
- **高级路由与安全策略**　站点弹窗按标签组织基础入口、域名别名（支持泛域名 `*.example.com`）、多上游负载均衡（`round_robin`、`least_conn`、`ip_hash`）、路径分流子路由（含 `stripPrefix`）、WebSocket 升级、SSE/AI 无缓冲流式转发、HTTP/3 QUIC、响应压缩、连接/读写超时、IP/CIDR 黑白名单、CORS 策略、HSTS 以及自定义请求/响应头。上游地址仅允许无凭据的 HTTP 或 HTTPS 源站，系统拦截宿主保留端口（`8080`、`8081`、`8082`）与同端口 HTTP/TLS 混用。
- **SSL 证书库与 ACME 自动申请**　支持三种来源：原生 RFC 8555 ACME v2 自动签发（`http-01` 验证以及支持泛域名的 `dns-01` 验证，DNS 服务商支持 `cloudflare`、`aliyun` 与 `dnspod` 并从 `Secrets` 密钥库按引用实时解析凭据）、自签名开发证书与 PEM 证书导入。私钥始终受宿主 Data Protection 保护，界面不回显私钥；删除前需先解除站点引用。
- **到期自动续期与任务管理联动**　开启自动续期后的 ACME 证书由系统任务管理中心（`MistyBerry.Tasks`）托管任务 `mistyberry-host.gateway-certificates-renew` 统一调度、记录历史并重试。巡检开关、周期、时区与默认提前续期天数通过窗口标题栏设置入口打开本应用“续期策略”弹窗自行配置（`GET/PUT /api/host/gateway/renewal-schedule`），在 `task-management` 中仅只读展示。
- **配置预览与端口联动**　预览页按所选引擎（`builtin`、`caddy` 或 `nginx`）实时渲染当前可见的全部启用站点配置。启动及窗口再次打开时接收 `open-proxy-port` 意图，预填建议域名和 `http://127.0.0.1:<port>`，不会自动保存。

## 权限和数据流

`host.gateway/read` 用于打开应用、读取概览和预览配置。写操作、ACME 申请、续期策略修改与引擎应用同时要求可选权限 `host.gateway/manage` 和概览中的 `canManage`。仅 `caddy`/`nginx` 应用配置需要桌面 Sudo 提权验证，成功且仍有管理权限时仅重试一次。更新、启停、续期策略及删除使用原始字符串 ID 与数字版本，遇到 409 版本冲突时请刷新后核对记录。

[应用根组件](src/host-gateway/HostGatewayApp.vue) 采用左侧可折叠图标导航轨与右侧紧凑工具栏/工作区结构，处理主题、权限、Intent 和概览刷新。[表格适配](src/host-gateway/useGatewayGrid.ts) 在组件挂载后读取概览中的完整数组，使用表格内部滚动。[接口操作](src/host-gateway/api.ts) 处理版本、提权与错误。[组件](src/host-gateway/components/) 和 [字段与列定义](src/host-gateway/definitions/) 分开维护。

## 构建与验证

在本目录使用 `package.json` 指定的 pnpm 和 `vendor/` 中固定的 SDK 制品执行以下命令。

```sh
pnpm install --frozen-lockfile
pnpm format:check
pnpm lint
pnpm typecheck
pnpm test
pnpm build
pnpm package
```

本地格式化使用 `pnpm format`。构建输出到 `dist/`，打包生成 `host-gateway-1.1.3.zip`。仓库外验证可在 `web/desktop` 目录运行 `node scripts/verify-independent-build.mjs --app host-gateway`。

[Vitest 用例](src/host-gateway.test.ts) 覆盖 Intent、泛域名与高级策略校验、ACME `http-01`/`dns-01` 校验、自动续期开关、版本传递、错误反馈以及内置引擎免提权 / 外部引擎提权重试。写操作使用模拟 SDK，平台安装、菜单授权、公网 ACME 签发及真实 Caddy/Nginx 重载需在已授权的宿主环境单独验收。
