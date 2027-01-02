# 架构与依赖方向

[根规范](../AGENT.md)定义不可跨越的边界。本页说明审阅变更时应沿哪些路径检查依赖。

## 编译期边界

| 项目 | 仓内直接工程引用 | 职责 |
| --- | --- | --- |
| MistyBerry.Kernel | MistyBerry.Sqlite、MistyBerry.Crypto、MistyBerry.HostBridge、MistyBerry.AppSdk | 三源网关、授权、调度、包与进程管理 |
| MistyBerry.HostAgent | 仅 MistyBerry.HostBridge | Linux 特权操作，禁止应用业务分支 |
| MistyBerry.HostBridge、MistyBerry.Crypto、MistyBerry.Sqlite | 各自零内部工程引用 | 宿主机协议、密码学原语、数据库访问 |
| MistyBerry.AppSdk | 零内部工程引用 | 独立应用宿主、SDK 客户端和清单契约 |
| MistyBerry.Packager | MistyBerry.AppSdk、MistyBerry.Crypto | 脚手架、构建签名归档与验证 |
| apps 下的独立应用 | 仅消费版本化 SDK 制品，测试可引用本应用工程 | 私有业务与数据，禁止编译期引用内核、SDK 或 Shell 源码 |

[根解决方案](../MistyBerry.slnx)和 [Web 工作区](../web/pnpm-workspace.yaml)分别管理内核侧工程和桌面工程。后者的 `apps/*` 相对 `web/` 解析。禁止在它们中登记仓库根目录的独立应用。审阅还要检查传递依赖、相对路径、符号链接、路径别名和打包后的引用。

## 运行时路径

```mermaid
flowchart LR
    Browser["浏览器"] -->|"81 桌面与 API"| K["MistyBerry.Kernel"]
    Browser -->|"82 静态沙箱"| K
    Browser -->|"83 预览票据"| K
    K --> P["AppProcessSupervisor"]
    P -->|"应用套接字"| App["应用后端"]
    App -->|"内核 SDK 套接字"| S["KernelSdkSocketHost"]
    S -->|"核验能力与服务清单"| P
    P <-->|"专用 Unix 套接字"| R["MistyBerry AI Runtime"]
    K --> B["MistyBerry.HostBridge"]
    S --> B
    B -->|"宿主机套接字"| H["MistyBerry.HostAgent"]
    K --> DB["MistyBerry.Sqlite"]
```

- [KernelApplication](../kernel/MistyBerry.Kernel/KernelApplication.cs) 组装服务、迁移数据库、播种系统包并映射端点。三源是同一宿主的三个访问边界。`:82` 只能读取公开前端资源，后端文件必须单独保存。`:83` 用 60 秒单次票据兑换预览会话。
- [桌面目录](../kernel/MistyBerry.Kernel/Core/DesktopEndpoints.cs)从 `installed_apps` 读取清单并按账号授权过滤。[白名单](../kernel/MistyBerry.Kernel/Core/SystemPackageWhitelist.cs)决定系统包保护范围，不应在 UI 复制一份权限目录。
- [进程监管器](../kernel/MistyBerry.Kernel/Packages/AppProcessSupervisor.cs)负责应用实例与代理。应用调用 [SDK 网关](../kernel/MistyBerry.Kernel/Packages/KernelSdkSocketHost.cs)时，分别校验实例、能力和所需的用户或任务身份。跨应用 RPC 走[服务总线](../kernel/MistyBerry.Kernel/Packages/SdkAppServices.cs)，不得直连目标进程或读取其私有库。
- [事件总线](../kernel/MistyBerry.Kernel/Packages/KernelEventBus.cs)负责持久化与重放。[MCP 网关](../kernel/MistyBerry.Kernel/Packages/McpTicketAndGateway.cs)使用静态工具表与任务票据。新增入口必须复用[授权与审计规则](security.md)。
- [AI 运行时](../apps/system/ai-runtime/README.md) 将模型和编程协议与内核分离。内核保留实际调用身份、预算、密钥和进程执行。安装器与控制请求共享升级互斥机制。引擎适配与用户主动同步的范围见 [ADR 0055](adr/0055-ai-runtime.md) 和 [ADR 0056](adr/0056-runtime-engine-adapters.md)。
- [AI 配置的本机管理](adr/0057-ai-settings-management.md) 通过受信网关和账号绑定调用版本化管理库。应用不向常驻服务或模型开放文件写入。

## 变更审阅

先定位契约、注册点、实现和测试，再核对调用者与数据所有者。存在 CodeGraph 索引时，从仓库根目录执行下列查询。若状态显示增量变化，先运行 `codegraph sync`。

```bash
codegraph status
codegraph callers BuildDesktopConfig
codegraph node --file kernel/MistyBerry.Kernel/Packages/SdkAppServices.cs --symbols-only
```

调用图可能遗漏依赖注入、路由委托和清单引用，必须结合项目文件、配置和运行测试复核。新增跨层依赖、信任边界或持久化格式时写明[决策与迁移路径](adr/README.md)。
