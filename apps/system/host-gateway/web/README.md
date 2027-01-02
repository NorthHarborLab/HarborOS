# MistyBerry Gateway

网关管理以独立软件包运行。[桌面适配器](src/gatewayBackendClient.ts) 通过 `appBackend.request` 调用[应用后端](../server/Program.cs)。Vite 仅替换应用对 SDK 根入口的导入。SDK 的主题、组件、窗口与提权接口继续使用原有实现。

## 站点与配置

- 从桌面启动、再次打开窗口或收到 `open-proxy-port` 意图时，应用可预填建议域名和本机上游端口。保存前不会创建站点。
- `/sites` 和兼容接口 `/routes` 共用 `$MISTYBERRY_APP_DATA_DIR/host-gateway.db`。站点更新、启停和删除使用数字版本。出现 409 时请刷新后核对。域名与别名按监听端口检查，8080、8081 和 8082 为保留端口。
- 预览仅包含已启用站点。Caddy 与内置模式输出 Caddyfile，Nginx 输出独立的 nginx.conf。同一上游池必须使用相同协议。未绑定证书的 TLS 站点使用 Caddy 自动证书或 Nginx 的 `/etc/letsencrypt/live/<domain>/` 证书。
- 应用配置会探测已启用站点的上游。单次请求最多等待 5 秒，不跟随重定向。内置模式仅探测，不启动对外监听器，结果中 `applied` 和 `reloaded` 均为 `false`。
- 外部引擎要求短时提权。应用在私有目录生成候选配置，通过内核 SDK 验证并请求重载。Caddy 使用完整配置重载。Nginx 仅在其主配置已链接到应用私有目录的 `nginx.conf` 时重载。应用不会改写系统主配置或自行建立链接。校验和重载均依赖宿主授权及引擎对配置与证书的访问权限。

## 证书与调度

可创建自签名证书，或导入 PEM 证书链和匹配的 RSA、ECDSA 私钥。私钥以仅属主可读写的文件保存在应用私有目录的 `tls/` 下。数据库保存密钥路径，API 不返回私钥。站点引用的证书不能删除。

续期策略和单例调度设置持久化在本地。当前版本未连接外部 ACME 签发服务或系统调度器，申请 ACME 证书返回 `gateway_acme_unavailable`，调度状态为 `synced: false`。自签名证书可通过 `POST /certificates/{id}/renew` 手动续期。外部证书续期后需重新导入。

## 验证

在本目录执行前端检查与构建。

```sh
pnpm install --no-frozen-lockfile --prefer-offline --ignore-scripts
pnpm run typecheck
pnpm run lint
pnpm run test
pnpm run build
```

在软件包根目录发布并测试原生后端。冒烟测试在临时目录使用 Unix 套接字、模拟内核 SDK 和本机 HTTP 上游，不会重载宿主服务。

```sh
dotnet publish server/MistyBerry.Gateway.Server.csproj -c Release -r linux-x64
python3 server/smoke.py
```
