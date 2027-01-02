<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="web/apps/shell/public/login-assets/mistyberry-logo-dark.png" />
  <img src="web/apps/shell/public/login-assets/mistyberry-logo.png" alt="MistyBerry 雾莓 Logo" width="360" />
</picture>

# MistyBerry

**一台常开 Linux 主机，你的个人工作与数据平台**

**简体中文** · [English](README.en.md)

[![.NET 11 Native AOT](https://img.shields.io/badge/.NET%2011-Native%20AOT-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![Vue 3](https://img.shields.io/badge/Vue%203-Pinia%20%2B%20Fluent%20UI-42B883?style=flat-square&logo=vuedotjs)](https://vuejs.org/)
[![SQLite WAL](https://img.shields.io/badge/Storage-Embedded%20SQLite%20WAL-003B57?style=flat-square&logo=sqlite)](https://www.sqlite.org/)
[![Linux](https://img.shields.io/badge/OS-Debian%20%2F%20Ubuntu%20x64-E95420?style=flat-square&logo=linux)](#快速开始)
[![License](https://img.shields.io/badge/License-MITNC--1.0%20%2B%20Commercial%20Notice-0067C0?style=flat-square)](LICENSE)

<br />

<img src="docs/screenshots/desktop-hero.png" alt="MistyBerry 深色桌面全景与开始菜单" width="100%" />

</div>

---

## MistyBerry 是什么？

**MistyBerry（雾莓）** 是运行在现有 Linux 系统之上的自托管个人工作与数据平台，集主机管理、个人 NAS、AI Agent 与轻量代码研发于一体。它不是操作系统，不替代 Linux。

底层由 **`.NET 11` Native AOT** 微内核与特权守护进程驱动，上层提供 **Windows 11 Fluent 级多窗口桌面**、**签名隔离的 `.mbpkg` 全栈软件包生态**，以及覆盖 **服务器运维、文件存储、Docker、数据库、API 调试、在线 IDE 与 AI 编程** 的完整套件。

开发时可在本机或受控网络使用 `http://<服务器IP>:81`。生产和公网访问须配置 HTTPS/WSS。接显示器的主机还可以启用 **全屏 Linux 桌面模式**。

---

## 核心特性

| 维度 | 核心能力 |
| --- | --- |
| **极轻 Native AOT 微内核** | `mistyberry-kernel` + `mistyberry-host-agent` 由 `.NET 11` Native AOT 编译为 Linux 原生程序。内核使用 5 类本地 SQLite（WAL）库，部署时随附 `libe_sqlite3.so`。 |
| **浏览器多窗口桌面体验** | Vue 3 + Pinia + 内置零依赖合成层动效引擎；支持深浅双模、自定义强调色与壁纸、多窗口吸附/置顶/最小化、`Ctrl+K` 全局命令面板、桌面小组件、鼠标前进/后退侧键导航（桌面防退出）与中英双语免刷新热切换。 |
| **`.mbpkg` 全栈软件生态** | 所有系统工具与第三方应用均以 ECDSA P-256 / SHA-256 签名 `.mbpkg` 形式分发；支持 APT 系统依赖自动预检补齐、能力声明审批、桌面小组件与文件关联注册；后端经 Unix 域套接字通信，由清单指定按需唤醒或常驻。 |
| **三源物理隔离 · IP 直连友好** | `:81`（Shell 与受控 API）、`:82`（跨源只读应用沙箱，自动剥离 Cookie/Authorization）、`:83`（60 秒单次加密票据本地开发预览代理）；三源按请求 `Host` 动态派生，非安全上下文需要兼容降级。 |
| **宿主机原生身份与安全** | 直接对接 Linux PAM 账号体系，支持 TOTP 双因素认证、可选硬件 **TPM 2.0** 密钥保护、Sudo 短时提权、30 秒防失联防火墙回滚、按月滚动审计库与分级外部通知（Webhook / SMTP / Telegram）。 |
| **无头服务 + 开机直进双模** | 默认以无头 `systemd` 服务运行（零 X11/桌面环境强依赖）；需要接显示器时，可一键安装最小 `Debian + Xorg/Wayland + Chromium` Kiosk 模式，两者可在同一主机并存。 |

---

## 界面预览

<table>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/software-center.png" alt="软件中心与 .mbpkg 生态" />
      <p align="center"><b>软件中心（.mbpkg 生态）</b><br />签名校验、能力授权审批、实时进程唤醒/休眠状态管理</p>
    </td>
    <td width="50%">
      <img src="docs/screenshots/resource-monitor.png" alt="实时资源监控" />
      <p align="center"><b>MistyBerry Resources 资源监控</b><br />CPU、内存、磁盘、网卡与进程实时遥测（HostAgent 直采）</p>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/system-settings.png" alt="微内核子系统状态与系统设置" />
      <p align="center"><b>微内核子系统健康面板</b><br />浅色 Fluent 视觉 · 8 大微内核核心子系统实时状态总览</p>
    </td>
    <td width="50%">
      <img src="docs/screenshots/command-palette.png" alt="Ctrl+K 全局命令面板" />
      <p align="center"><b>Ctrl+K 全局命令面板</b><br />一键检索并启动应用、切换窗口布局、执行系统与模块命令</p>
    </td>
  </tr>
  <tr>
    <td colspan="2" align="center">
      <img src="docs/screenshots/login-screen.png" alt="MistyBerry 登录界面" width="76%" />
      <p align="center"><b>登录界面</b> · 对接 Linux PAM 账号体系与 TOTP 双因素认证，支持深浅模式一键切换</p>
    </td>
  </tr>
</table>

---

## 内置套件与官方 `.mbpkg` 生态

### 1. 十一款官方独立应用（`.mbpkg`）

可从软件中心按需安装。每个应用的清单列出所需权限、系统依赖和后端生命周期。

| 应用 | 核心功能 |
| --- | --- |
| **[MistyBerry Mind](apps/mistyberry-mind/README.md)** | [主脑 0.1.17](apps/mistyberry-mind/README.md#0117-只读派工与验收) 支持手动续接、分步只读派工和跨应用验收。可按战绩选择引擎、核对逐轮费用并反馈返工原因。从输入框旁[选择浏览器设备](apps/mistyberry-mind/README.md#0113-选择浏览器)。[浏览器指令](apps/mistyberry-mind/README.md#0112-浏览器指令) 支持在文字对话中打开网页、滚动与人工接管。提供成长与资料、七日趋势、战绩反馈和提醒审批。支持独立审议、微应用、历史复盘、闲时演练和 [Ark 离线交接](sdk/MistyBerry.Ark/README.md)。支持按项目确认、纠错和遗忘记忆。经独立复核的只读流程可手动启用，每次仍需核权。可按[本地策略](docs/sdk.md#候选路由)调整只读卡片顺序，支持文字与语音对话。左侧显示相册、个人白板的 MCP 调用状态，右侧跟随流式回复滚动。波形固定在对话区背景，适配深浅主题。支持 API、隔离 CLI 和离线模式。 |
| **MistyBerry Code** | 独立全栈代码工作台：Monaco 多标签编辑、共享工作区文件锁、全文检索、LSP/语言支持与 Git 集成 |
| **MistyBerry Agent** | AI 编程工作台，对接系统 AI 路由与 CLI 工具，在共享工作区审阅变更、管理 Git 和终端，并通过 MistyBerry Browser [验证开发页面](apps/mistyberry-agent/README.md#验证开发页面)。参见[升级顺序与权限](docs/deployment.md#agent-开发页面验证升级) |
| **MistyBerry Board** | 个人白板与任务画布：多工作空间、双向状态绑定泳道（拖拽自动流转状态）、任务图片附件、开始/截止/提醒时间管理、依赖连线、桌面小组件与受控 MCP 任务服务 |
| **MistyBerry Docker** | 容器与 Compose 管理：容器/镜像/网络/数据卷全生命周期控制、实时日志流与交互式 Exec 终端 |
| **[MistyBerry DB](apps/mistyberry-db/README.md)** | 多引擎数据库开发工作台（2.1.0）：管理 SQLite、PostgreSQL、MySQL 与 Redis，采用分区活动栏与文件夹树形资源管理器、后端连接池与大表秒开、可视化设计器、单元格原地直编 SQL 提交、词条式 22 类组合筛选与表头直接排序、PG 大小写敏感智能补全与 EXPLAIN、结构/数据同步、7 格式流式导入导出、个人密钥双模录入及键值编辑 |
| **MistyBerry ApiMan** | 接口调试工作台：集合与环境变量管理，支持 HTTP、SSE 与 WebSocket 调试及 `.http` 导入导出 |
| **[MistyBerry Browser](apps/mistyberry-browser/README.md)** | 0.2.14 支持[本机 Chrome 与容器扩展](apps/mistyberry-browser/README.md#连接扩展)。手动打开默认使用带加密封存的[个人浏览](apps/mistyberry-browser/README.md#浏览模式)，主脑只可操作协作会话，两种模式分开保存登录资料。[管理窗口](apps/mistyberry-browser/README.md#管理窗口)使用可收起的左侧菜单，浏览时整个管理窗口折叠为小条，拖动 Chrome 顶栏或使用原生按钮可控制桌面窗口，支持会话内网授权、两种上传来源、原生收藏同步和鼠标侧键导航，[悬浮菜单栏](apps/mistyberry-browser/README.md#悬浮菜单栏)可拖出浏览器，可在选择引擎时构建缺少的镜像、[调整容器资源并自检](apps/mistyberry-browser/README.md#桌面环境与自检)。支持容器会话声音，在受控 HTTP 下支持 H.264 视频和[实时性能面板](apps/mistyberry-browser/README.md#实时性能)。桌面和主脑按账号配置新建会话，默认使用系统沙箱。一次授权即可启用 [Docker + Selkies](apps/mistyberry-browser/README.md#selkies)。在桌面操作远程 Chrome，人工接管期间主脑无法观察或操作网页。探索舱和 Agent 的[开发页面验证](apps/mistyberry-browser/README.md#开发页面验证)始终使用系统沙箱。 |
| **MistyBerry Ladder** | 宿主机应用分流编排：策略规则集、节点订阅、DNS 探测与受控 TUN 代理编排 |
| **[MistyBerry Photos](docs/mistyberry-photos.md)** | 按日、月、年浏览多个授权目录的照片和视频。媒体分析和目录扫描可分别设置并发数。支持后台缩略图与本机人物、场景、地点分类，手动和条件相册，可向指定账号动态共享手动相册。文件管理的“相册”库聚合各来源。支持离线隐私检查、独立口令加密、中文搜图、单张 JPEG 元数据写回和 Android 定时投递。搜图模型可按需下载或离线导入。 |
| **MistyBerry DevKit** | 官方全栈 SDK 示例包：演示私有数据持久化、桌面小组件、文件关联与系统能力桥接 |

### 2. 二十四项内置系统包（受保护系统 `.mbpkg`，支持在线升级与出厂回退）

- **文件与存储**：`文件管理 (MistyBerry File)`（应用注册的文件库、本地目录树、归档解压与云桶统一挂载）、`对象存储`（S3 / R2 / MinIO / OSS 供应商与逻辑桶）、`磁盘管理 (MistyBerry Disks)`（分区、挂载、SMART 健康、LUKS2 与 RAID）、`系统备份 (MistyBerry Backup)`（五库在线加密归档与校验）
- **宿主机运维与网络**：`终端 (MistyBerry Terminal)`（本机/SSH 伪终端 + SFTP）、`资源监控 (MistyBerry Resources)`、`系统服务 (MistyBerry Services)`（systemd 单元与日志）、`软件包管理 (MistyBerry Apt)`、`MistyBerry FW`（iptables 防火墙 + 30 秒防失联自动回滚）、`网关管理 (MistyBerry Gateway)`（反向代理）、`网络端口 (MistyBerry Net)`（端口巡检与 `:83` 开发预览）、`系统日志`
- [MistyBerry AI Runtime](apps/system/ai-runtime/README.md) 在后台处理 Codex、agy、OpenCode、DeepSeek Harness、Cursor 和模型协议。首次配套安装后可独立升级，桌面内核继续运行。
- [MistyBerry Agent 1.13.0](apps/mistyberry-agent/README.md#编程助手的补丁与测试) 支持按轮控制历史和费用、审阅补丁、隔离测试、按依赖推进工作树团队。第六阶段环境可[单独升级 Agent](docs/deployment.md#第七阶段-agent-升级)。
- [AI 配置](apps/system/ai-settings/web/README.md) 可检查引擎和认证状态，管理技能、MCP 服务及平台专用正文，在五个 CLI 之间选择同步目标。参阅[安装顺序](docs/deployment.md#第六阶段引擎升级)和[第六阶段的验证结果](docs/ai-roadmap.md#第六阶段的引擎接入)。
- **AI 与自动化**：`AI 配置`（多供应商计费、能力路由与[可选离线分类](docs/offline-decision.md)、[线上决策授权](docs/online-decision.md)及[本地重排](docs/adr/0049-local-rerank.md)）、`AI 测试`（多模态演练、选路预览和合成样例）、`调用与用量`（路由记录、限额与桌面余量小组件）、`任务管理`（Cron 定时调度器）
- **平台治理与安全**：`软件中心`、`用户管理`（账号、Sudo 提权与软件授权开关）、`密钥管理`（加密保管库与软件借用白名单）、`系统审计`（按月滚动审计库与导出）、`通知中心`、`通知配置`（Webhook / SMTP / Telegram 分级路由）
- **桌面原生小工具**：`计算器`、`日历（含农历）`、`备忘列表（带定时提醒）`

---

## 系统架构

```mermaid
flowchart TB
    Browser["浏览器 / Kiosk Chromium"]
    Kernel["mistyberry-kernel (.NET 11 Native AOT)"]
    DBs["5 个嵌入式 SQLite WAL 数据库 (core / secrets / ops / ai / audit)"]
    Agent["mistyberry-host-agent (PTY / 磁盘 / iptables / systemd / APT)"]
    Apps[".mbpkg 全栈独立应用 (MistyBerry Code / Agent / Docker / DB / ApiMan)"]

    Browser -->|81 端口 Shell 与受控网关| Kernel
    Browser -->|82 端口 跨源只读静态沙箱| Kernel
    Browser -->|83 端口 加密票据开发预览| Kernel

    Kernel -->|SQLite WAL| DBs
    Kernel -->|Unix Socket| Agent
    Kernel <-->|双 UDS 与应用生命周期管理| Apps
```

### 三源端口说明

| 默认端口 | 角色 | 说明 |
| --- | --- | --- |
| `:81` | **Shell & API** | Vue 3 桌面外壳、身份认证、系统控制 API 与 `.mbpkg` 受控反向网关 |
| `:82` | **Package Sandbox** | 跨源只读静态资源沙箱，隔离加载全部系统包与第三方 `.mbpkg` 前端，自动剥离 Cookie/Authorization |
| `:83` | **Dev Preview** | 通过 60 秒单次加密票据兑换的本地开发服 HTTP / WebSocket HMR 预览代理 |

---

## 快速开始

**从旧实例迁入数据时**，先备份并验证恢复，再全新安装 MistyBerry。请按[旧实例数据迁移与验收](docs/deployment.md#旧实例数据迁移与验收)核对账号、应用数据、目录授权和定时任务。下方开发启动脚本会替换本地运行实例。

### 环境要求

- **操作系统**：Debian 12 / 13 或 Ubuntu 22.04 / 24.04（`linux-x64`）
- **构建依赖**：`.NET 11 SDK`、`Node.js 24 LTS`、[工作区指定的 pnpm](web/package.json)、`clang` / `zlib1g-dev`（Native AOT 链接所需）

### 1. 构建与验收

请使用独立开发环境。下列脚本会替换构建产物、清理本机 MistyBerry.AppSdk 缓存并执行应用构建。正式系统包、独立应用测试及无网检查须按[验收矩阵](docs/testing.md)补齐。

```bash
git clone https://github.com/NorthHarborLab/MistyBerry.git
cd MistyBerry

# 执行仓库里程碑脚本，覆盖范围见 docs/testing.md
bash scripts/verify/verify-mistyberry.sh
```

### 2. 隔离环境开发启动

脚本使用 `sudo -n`、替换本地运行实例并监听所有网卡。仅在隔离测试主机运行，禁止直接暴露到公网或用于生产。

```bash
bash scripts/dev/start-mistyberry.sh
```

启动后用测试账号访问 `http://127.0.0.1:81`。生产环境按[部署手册](docs/deployment.md)配置服务身份、凭据与加密入口。

### 3. 可选：配置接显示器开机直进桌面（Kiosk 模式）

如需将最小安装的 Debian 主机直接变为接显示器开机进入 MistyBerry 的桌面一体机，按需执行：

```bash
# 支持 xorg (Xorg + Openbox + Chromium) 或 wayland (Cage + Chromium)
sudo bash deploy/kiosk-optional/install-debian-kiosk.sh wayland
```

---

## 仓库结构

| 目录 | 职责 |
| --- | --- |
| `kernel/` | T0 Native AOT 核心工程（`MistyBerry.Kernel`、`MistyBerry.HostAgent`、`MistyBerry.HostBridge`、`MistyBerry.Sqlite`、`MistyBerry.Crypto`） |
| `sdk/` | 面向 `.mbpkg` 全栈软件的 `MistyBerry.AppSdk` 与 ECDSA P-256 / SHA-256 签名打包工具 `MistyBerry.Packager` |
| `web/` | Vue 3 桌面 Shell（`apps/shell`）、共享 UI/协议/存储包（`packages/*`）及前端自动化测试 |
| `apps/system/` | 24 项内置系统 `.mbpkg` 软件包源码与打包脚本 |
| `apps/mistyberry-*/` | 十款独立应用的源码、清单、依赖锁文件与构建脚本 |
| `deploy/` | `systemd` 后台服务单元与可选 `kiosk-optional/` 开机桌面安装脚本 |
| `tests/` | 内核、SQLite 迁移、密码学、三源网关与 `.mbpkg` 运行时自动化测试 |
| `docs/` | [文档索引](docs/README.md)、[工程手册](docs/engineering.md) 与 [前端 UI 设计规范](docs/ui-design-system.md) |
| `AGENT.md` | 全仓 Native AOT、物理隔离、编码规范与验证门禁标准 |
| `AGENTS.md` | AI 代理阅读入口与协作约束 |

---

## 文档索引

完整导航见[工程文档索引](docs/README.md)。另见[参与贡献](CONTRIBUTING.md)、[安全报告](SECURITY.md)与[变更日志](CHANGELOG.md)。

- **[AGENT.md](AGENT.md)** — 工程化强制标准与架构红线（必读）
- **[AGENTS.md](AGENTS.md)** — AI 代理阅读顺序与协作规范
- **[docs/engineering.md](docs/engineering.md)** — 工程开发、`.mbpkg`/SDK 锁文件、安全防线与生产部署手册
- **[软件中心 JSON 包源](docs/software-repositories.md)** — 发布带图标与安装包地址的签名索引，支持按账号选版、分片续传、更新审批及离线镜像
- **[docs/ui-design-system.md](docs/ui-design-system.md)** — 前端 UI 视觉与交互设计规范（Windows 11 Fluent Design / 双模 Token / 零依赖合成层动效）

---

## 许可协议

本项目采用基于 **MIT + NO CLAUDE License (MITNC-1.0)** 扩展的自定义许可协议（完整条款见 [LICENSE](LICENSE)）：

- 个人自托管、学习与非商业研究可免费使用、修改与分发（须遵守第 2 条 `NO CLAUDE EXCLUSION` 条款）；
- **商业用途前置要求**：在将本项目（或其衍生作品）用于任何商业用途（包括但不限于商业产品集成、SaaS / 托管服务、收费分发或企业营利性生产部署）**之前，必须先联系仓库拥有者获取书面授权**：
  - 仓库拥有者：[NorthHarborLab](https://github.com/NorthHarborLab)
  - 联系邮箱：`hopeyan788@gmail.com`
