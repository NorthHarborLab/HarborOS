# HarborOS

**HarborOS** 是面向开发者与自托管服务器的 **Linux 原生微内核 Web OS**。

底层采用 **100% `.NET 11` Native AOT** 单文件微内核（`harbor-kernel` + `harbor-host-agent`）与原生嵌入式 **SQLite (WAL)**，前端采用 **Svelte 5 (Runes)** 零 Virtual DOM 桌面环境。既支持通过 **局域网/远程 IP 地址（`http://<IP>:8080`）** 随时访问与调试，也支持通过可选配置一键变为 **最小 Debian + Xorg/Wayland + Chromium 开机直进系统桌面**。

## 核心特性

- **微内核 + `.hpkg` 全栈软件包生态**：系统基座仅提供身份、软件中心、密钥库、审计、通知、Cron 调度、系统 AI 路由、存储/宿主机基础运维工具及平台 SDK；上层生产力软件（如 `Harbor ApiMan`、`Harbor DB`、`Harbor Docker`、`Harbor Code`、`Harbor Agent`）打包为前后端一体的 `.hpkg` 安装包，通过双 Unix Domain Socket 实现 **20ms 按需唤醒、闲置 0 内存休眠**。
- **三源动态隔离（IP 直连友好）**：
  - `:8080`（`Shell`）：Svelte 5 桌面外壳、同源直载的 21 项 T0 基础系统工具、系统 API 与 `.hpkg` 受控 UDS 网关。
  - `:8081`（`Package`）：已安装 `.hpkg` 软件跨源静态资源沙箱，自动剥离凭据并物理隔离后端二进制。
  - `:8082`（`DevPreview`）：60 秒单次加密票据兑换的本地开发服 HTTP / WebSocket HMR 预览源。
  - 三源地址按当前请求的 `Host` IP/域名动态对齐，完整兼容 `http://<IP>` 非安全上下文。

## 目录结构

| 目录 | 职责 |
| --- | --- |
| [AGENT.md](AGENT.md) | 全仓 Native AOT、Svelte 5、极简权限与物理隔离强制规范 |
| `kernel/` | T0 Native AOT 核心工程（`Harbor.Kernel`、`Harbor.HostAgent`、`Harbor.HostBridge`、`Harbor.Sqlite`、`Harbor.Crypto`） |
| `sdk/` | 面向 `.hpkg` 全栈软件的 `Harbor.AppSdk` 与打包签名工具 `Harbor.Packager` |
| `web/` | Svelte 5 桌面 Shell、`@harbor/ui`、`@harbor/app-sdk` 与 21 项 T0 基础系统工具 |
| `apps/` | 同仓物理隔离的官方 `.hpkg` 全栈软件源码（仅消费 SDK 编译制品） |
| `deploy/` | 默认无头 `systemd` / 容器编排，以及可选 `kiosk-optional/` Debian Chromium 开机桌面配置 |
| `tests/` | 内核、SQLite 迁移、密码学、三源动态网关与 UDS 运行时自动化测试 |

## 快速构建与验证

```bash
# 运行全部内核与基础库单元测试
dotnet test HarborOS.slnx

# 编译产出 Linux x64 Native AOT 单文件原生二进制
dotnet publish kernel/Harbor.Kernel/Harbor.Kernel.csproj -c Release -r linux-x64
dotnet publish kernel/Harbor.HostAgent/Harbor.HostAgent.csproj -c Release -r linux-x64
dotnet publish sdk/Harbor.Packager/Harbor.Packager.csproj -c Release -r linux-x64
```
