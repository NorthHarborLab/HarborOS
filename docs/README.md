# HarborOS 文档索引

本目录集中维护 HarborOS 的工程手册与设计规范。新加入的开发者或 AI 代理请先阅读根目录 [AGENT.md](../AGENT.md) 与 [AGENTS.md](../AGENTS.md)。

| 文档 | 定位 | 适用对象与核心内容 |
| --- | --- | --- |
| [AGENT.md](../AGENT.md) | 工程化强制标准（唯一权威入口） | 架构铁律、Native AOT 零反射、安全防线、`.hpkg` 隔离、i18n/纯 HTTP 兼容、C# 注释与静态门禁 |
| [AGENTS.md](../AGENTS.md) | AI 代理阅读入口 | 规定文档查阅顺序、CodeGraph 探索建议与提交 hygiene 约束 |
| [engineering.md](engineering.md) | 工程开发与运维手册 | 仓库分层、C# `partial` 扩展约定、Roslyn AST 门禁、SDK 制品与 `packages.lock.json` 刷新流程、安全防线清单、生产部署与冒烟检查 |
| [ui-design-system.md](ui-design-system.md) | **前端 UI 视觉与交互设计规范** | Windows 11 Fluent Design 双模 CSS Token、字体与窗口字号上限、按钮/开关/表格布局、核心系统界面约定、专属图标与 GSAP 动效、纯 HTTP 与 i18n 必检清单 |
| [README.md](../README.md) | 项目概览（简体中文） | 产品定位、官方 `.hpkg` 套件、三源端口架构、快速启动与许可协议 |
| [README.en.md](../README.en.md) | Project Overview (English) | English introduction, quick start, repository layout, and license |

## 按任务快速直达

- **修改微内核 / `HostAgent` / SQLite 迁移**：[AGENT.md](../AGENT.md) → [engineering.md](engineering.md)
- **修改 `Harbor.AppSdk` 或打包 `.hpkg`**：[engineering.md §3](engineering.md#3-hpkg-打包harborappsdk-制品与锁文件同步)
- **新增或修改 Vue 3 桌面、系统应用与全栈套件界面**：[ui-design-system.md](ui-design-system.md) → [engineering.md §5](engineering.md#5-vue-3-前端纯-http-兼容与设计规范)
- **执行验收测试或生产部署**：[engineering.md §6](engineering.md#6-测试验收与生产部署手册)
