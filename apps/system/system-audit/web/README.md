# 系统审计

[系统审计](desktop-package.jsonc) 由 MistyBerry.Audit 提供，桌面和开始菜单统一绑定 `audit.system`。权限目录中该资源名为“系统操作审计”。应用使用锁定的 SDK 与 Shell 通信。

## 业务行为

拥有任一类审计读取权限时，应用默认打开“统计图表”。左侧导航按以下顺序显示已授权的栏目，收起后可通过图标提示选择。

- **统计图表**使用 ECharts，按最近选择的审计类型展示每日趋势、分类或结果占比、来源服务和操作、资源、人员主体排行。仅有一类读取权限时，首次请求即使用该类型。可选近 7、30、90 天或自定义北京时间，点击数据项进入相应记录并保留筛选。活跃主体或服务达到前八名上限时显示下限。成功率按可读结果计算。
- **人员审计**需要 `audit.event/read`，可按登录、授权和业务操作筛选记录并查看详情。生成、发布和下载导出还需 `audit.event/export`。
- **系统操作审计**需要 `audit.system/read`，可检索服务间调用、后台任务与系统自动操作。导出还需 `audit.system/export`。

**审计配置**通过窗口标题栏的 SDK 设置按钮打开。应用内拥有 `audit.settings/read` 或 `audit.settings/edit` 时显示该按钮。打开配置后左侧栏目均不选中，可直接点击栏目切换页面。再次点击设置按钮或配置权限被收回时，优先返回上次选择的栏目，其次返回首个可见栏目。仅有配置权限时隐藏左栏，全宽展示配置，再次点击按钮仍停留在配置页。

只读卡片按服务端返回的字段显示，未授权的值显示“无权查看”。立即清理需 `audit.settings/cleanup` 和服务端清理许可，确认后按批次回收过期数据。

“编辑配置”只提交 `editableFields` 允许的字段。`retentionDays` 控制审计记录和投递历史的保留天数（1–3650 天），以及自动清理和日分区维护计划。两项计划可使用 Cron 表达式或固定间隔（至少 60 秒），共用调度时区。任务中心只读展示 `mistyberry-audit.retention` 与 `mistyberry-audit.partitions`。`exportMaxRows` 可单独编辑，范围为 1–10000 行。

统计通过 SDK 的 `audit.stats` 访问 `GET /api/audit/stats`（`catalogVersion: 19`），默认近 30 个北京时间自然日。仅展示有明文权限的维度，读取权限撤销后清除对应数据。

相关业务见 [Audit 接口](../../../../kernel/MistyBerry.Kernel/SystemTools/AuditEndpoints.cs)。

## 清单与权限

| 项目         | 当前源码声明                                                                                 |
| ------------ | -------------------------------------------------------------------------------------------- |
| 应用 ID      | `system-audit`                                                                               |
| 包名 / 版本  | `@mistyberry/system-audit` / `1.2.2`                                                             |
| 菜单绑定     | `audit.system`                                                                               |
| 启动权限模式 | `any`                                                                                        |
| 启动权限     | `audit.event/read`, `audit.system/read`, `audit.settings/read`                               |
| 可选动作     | `audit.event/export`, `audit.system/export`, `audit.settings/edit`, `audit.settings/cleanup` |
| SDK 制品     | [mistyberry-desktop-sdk-1.2.3.tgz](vendor/mistyberry-desktop-sdk-1.2.3.tgz)              |

桌面启动需要上表中的任一读取权限。若应用运行期间只剩 `audit.settings/edit`，仍可编辑获准字段，配置值保持隐藏。

底层桥接能力沿用 `auditManagement: "person"`。

来源为 [desktop-package.jsonc](desktop-package.jsonc)、[package.json](package.json)和[pnpm-lock.yaml](pnpm-lock.yaml)。这是源码版本，不代表目标环境已安装该版本。菜单显示、目录过滤与接口授权分别验证。

## 源码入口

[App.vue](src/App.vue) 应用入口；[main.ts](src/main.ts) 挂载；[src/domain](src/domain) 按业务组织的页面、API、组件和定义。修改沿用已有业务目录，不引用宿主或其他模块源码。

## 命令与验证

在本目录执行：

```sh
corepack pnpm install --frozen-lockfile
corepack pnpm format
corepack pnpm format:check
corepack pnpm lint
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```

开发使用 `corepack pnpm dev`。打包不等于安装和浏览器实操完成。

遵守 [AGENT.md](../../../../AGENT.md)。独立复制构建见[模块工程](../../../../docs/packaging.md)，验证方式见[验证指南](../../../../docs/testing.md)。
