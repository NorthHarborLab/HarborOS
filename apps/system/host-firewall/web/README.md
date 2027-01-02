# MistyBerry FW（`@mistyberry/host-firewall`）

MistyBerry FW 是 MistyBerry.Host 的独立防火墙管理模块。应用 ID 仍为 `host-firewall`，菜单仍绑定 `host.firewall`。

## 管理规则

- 左侧切换入站、出站、转发、Docker 与其他宿主机规则链。只有宿主机允许编辑的 INPUT 和 OUTPUT 支持写入。转发与 Docker 链由系统维护，Docker 模板仅供预览。
- 规则表按匹配顺序排列。绿色放行对应 ACCEPT，红色禁行包括静默丢弃 DROP 和拒绝并通知 REJECT。返回和跳转等其他目标单独列出。可以按动作、名称、IP、协议和端口筛选。清除筛选后可上移或下移规则。
- “新增规则”在同一弹窗提供模板与手动配置。模板覆盖 Web 服务、内网端口、封禁来源和回环与回包保护。手动配置可以指定方向、动作、服务、地址与网卡等条件。TCP 和 UDP 的自定义端口需要填写端口或明确选择全部端口。跨应用 `prefill-firewall-port` 直接打开手动表单并预填协议与端口。
- 新增、编辑、移除、排序及默认策略调整先写入本地草稿。应用前核对变更摘要与连接预检结果。应用需要 Sudo 提权，生效后 30 秒内确认保留，逾期由宿主机守护进程回滚。已修改的草稿在刷新前会请求确认。

## 查看命中流量

`client.hostFirewall.state()` 返回已生效规则的累计包数和字节数。应用可见期间约每 5 秒读取一次，使用两次采样的实际时间差换算速率。上方可选近 30 秒或 60 秒，折线在采样后逐步形成。暂停、隐藏页面或读取中断后重新建立采样基线。计数器重置会清空趋势，外部配置发生变化时提示刷新。

汇总只统计当前链上明确放行或禁行的规则，不含默认策略、跳转或其他链的计数，不能据此推算网卡总吞吐量。表格筛选不会改变汇总口径。点击表格命中速率查看单条趋势、每秒包数及在同链同类动作中的字节速率占比。草稿不预测流量。

## 权限与能力清单

| 清单字段              | 值                                                                                                          |
| --------------------- | ----------------------------------------------------------------------------------------------------------- |
| `id`                  | `host-firewall`                                                                                             |
| `version`             | `1.2.4`                                                                                                     |
| `menuId`              | `host.firewall`                                                                                             |
| `icon`                | `mistyberry:host-firewall`                                                                                      |
| `hostFirewall`        | `true`                                                                                                      |
| `permissions`         | `["host.firewall/read"]`                                                                                    |
| `optionalPermissions` | `["host.firewall/manage"]`                                                                                  |
| SDK 依赖              | [mistyberry-desktop-sdk-1.2.3.tgz](vendor/mistyberry-desktop-sdk-1.2.3.tgz)（零 `@desktop/*` 源码引用） |

## 代码结构

- [desktop-package.jsonc](desktop-package.jsonc)：独立桌面应用包清单
- [src/host-firewall/HostFirewallApp.vue](src/host-firewall/HostFirewallApp.vue)：规则链导航、动作筛选栏、`useVbenVxeGrid` 主表与弹窗装配
- [src/host-firewall/useFirewallManagement.ts](src/host-firewall/useFirewallManagement.ts)：草稿状态管理、跨应用 `prefill-firewall-port` 唤醒预填、预检应用编排、Sudo 自动提权与 30 秒倒计时生命周期
- [src/host-firewall/useFirewallTraffic.ts](src/host-firewall/useFirewallTraffic.ts) 与 [速率计算](src/host-firewall/definitions/traffic.ts) 负责只读采样、计数器差分及失效处理。
- [src/host-firewall/api.ts](src/host-firewall/api.ts)：Sudo 自动提权重试封装与回滚令牌会话缓存辅助
- [src/host-firewall/definitions/](src/host-firewall/definitions/)：契约类型、场景向导模板、双向白话格式化、表格列定义与 30 秒倒计时纯状态机
- [src/host-firewall/components/](src/host-firewall/components/)：流量图和行内趋势、新增与编辑弹窗、预检 Diff 审阅弹窗与 30 秒防锁死倒计时确认弹窗
- [src/host-firewall.test.ts](src/host-firewall.test.ts)：Vitest 单元测试套件

## 本地开发与门禁命令

执行前请确保 Node.js 24 工具链在 `PATH` 中：

```bash
node --version
corepack pnpm install --frozen-lockfile
corepack pnpm format
corepack pnpm format:check
corepack pnpm lint
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```
