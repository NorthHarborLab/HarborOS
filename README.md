# HarborOS

**HarborOS** 是面向开发者与自托管服务器的 **Linux 原生微内核 Web OS**。

底层采用 **100% `.NET 11` Native AOT** 单文件微内核（`harbor-kernel` + `harbor-host-agent`）与原生嵌入式 **SQLite (WAL)**，前端采用完整迁自 `HarborWorkbench` 的 **Vue 3 + Pinia + `@desktop/ui` + `@harbor/desktop-sdk`** 桌面环境（含 Fluent 双模视觉、`vxe-table` 统一表格、OPFS SQLite 双写同步、GSAP 合成层动效、小组件与 `Ctrl+K` 命令面板）。既支持通过 **局域网/远程 IP 地址（`http://<IP>:81`）** 随时访问与调试，也支持通过可选配置一键变为 **最小 Debian + Xorg/Wayland + Chromium 开机直进系统桌面**。

## 核心特性

- **微内核 + `.hpkg` 全栈软件包生态**：系统基座仅提供身份、软件中心、密钥库、审计、通知、Cron 调度、系统 AI 路由、存储/宿主机基础运维工具及平台 SDK；上层生产力软件（如 `Harbor DevKit`、`Harbor ApiMan`、`Harbor DB`、`Harbor Docker`、`Harbor Code`、`Harbor Agent`）打包为前后端一体的 `.hpkg` 安装包，通过双 Unix Domain Socket 实现 **20ms 按需唤醒、闲置 0 内存休眠**。
- **三源动态隔离（IP 直连友好）**：
  - `:81`（`Shell`）：Vue 3 桌面外壳、内置小工具（计算器/日历/备忘录/软件中心）、系统 API 与 `.hpkg` 受控 UDS 网关。
  - `:82`（`Package`）：跨源只读静态资源沙箱，同时隔离分发 T0 系统 Vue 应用（`/system-packages/{appId}/{version}/`）与已安装 `.hpkg` 软件包前端（`/packages/{appId}/{version}/`），自动剥离凭据并物理隔离后端二进制。
  - `:83`（`DevPreview`）：60 秒单次加密票据兑换的本地开发服 HTTP / WebSocket HMR 预览源。
  - 三源地址按当前请求的 `Host` IP/域名动态对齐，完整兼容 `http://<IP>` 非安全上下文。

## 目录结构

| 目录 | 职责 |
| --- | --- |
| [AGENT.md](AGENT.md) | 全仓 Native AOT、Vue 3、极简权限与物理隔离强制规范 |
| `kernel/` | T0 Native AOT 核心工程（`Harbor.Kernel`、`Harbor.HostAgent`、`Harbor.HostBridge`、`Harbor.Sqlite`、`Harbor.Crypto`） |
| `sdk/` | 面向 `.hpkg` 全栈软件的 `Harbor.AppSdk` 与打包签名工具 `Harbor.Packager` |
| `web/` | Vue 3 桌面 Shell（`apps/shell`）、`@desktop/*` 共享包、`@harbor/desktop-sdk`（`packages/module-sdk`）、`applications/` 与 22 项 T0 系统 Vue 应用（`system-apps/`） |
| `apps/` | 同仓物理隔离的官方 `.hpkg` 全栈软件源码（如 `harbor-devkit`，仅消费 `.artifacts/sdk/` 编译制品） |
| `deploy/` | 默认无头 `systemd` / 容器编排，以及可选 `kiosk-optional/` Debian Chromium 开机桌面配置 |
| `tests/` | 内核、SQLite 迁移、密码学、三源动态网关与 UDS 运行时自动化测试 |

## 快速构建与验证

```bash
# 运行全仓 Roslyn 门禁、Vue 3 类型/单测/构建、23 项 T0 应用构建、.NET 测试与 Native AOT 发布
bash scripts/verify/verify-harbor-os.sh
```

## 许可协议

本项目采用基于 **MIT + NO CLAUDE License (MITNC-1.0)** 扩展的自定义许可协议（见 [LICENSE](LICENSE)）：

- 个人自托管、学习与非商业研究可免费使用与修改（受第 2 条 `NO CLAUDE EXCLUSION` 限制）；
- **商用前置要求**：任何商业用途（包括但不限于商业产品集成、SaaS/托管服务、收费分发或企业营利性生产部署）**必须提前联系仓库拥有者获取书面授权**：
  - 仓库拥有者：[NorthHarborLab](https://github.com/NorthHarborLab)
  - 联系邮箱：`hopeyan788@gmail.com`
