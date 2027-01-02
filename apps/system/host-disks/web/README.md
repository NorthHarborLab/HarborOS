# MistyBerry Disks

独立桌面应用 `@mistyberry/host-disks`，通过本地固定版本的 Desktop SDK 管理主机块设备、MD RAID、LUKS2 和 SMART。入口为 [src/main.ts](src/main.ts)，[src/App.vue](src/App.vue) 订阅桌面主题和 `host.disk/read` 权限。各视图按拓扑返回的权限开放操作，写入前检查 Sudo。

[工作区](src/api.ts) 在断线后按幂等键查找记录，再按操作 ID 核对状态。结果未知或部分写入时请按恢复提示核实设备，避免重复执行。[操作弹窗](src/components/HighRiskOperationModal.vue) 绑定预览身份、拓扑版本和有效期。挂载点限于 `/mnt/mistyberry/<名称>`。离线阵列重组和擦除需指定阵列 UUID 和可用成员。预览契约不区分热备，含热备的估算仅供参考。

自动解锁档案仅绑定 MistyBerry.Secrets 引用和字段。SDK 没有独立头备份预览类型，使用 LUKS 设备身份预览，导出时仅申请一次性票据。下载的头备份需离线保管。

## 本地开发

在本目录使用 package.json 指定的 pnpm 版本。依赖已安装时运行 `pnpm dev`，独立开发页面使用 [模拟数据](src/preview.ts)，不连接真实设备。模拟写盘只返回演示结果，配置数据仅在当前页面内存中生效。生产构建由桌面宿主启动。

```bash
pnpm format
pnpm format:check
pnpm lint
pnpm typecheck
pnpm test
pnpm build
```

[单元测试](src/disks.test.ts) 覆盖容量、挂载路径、物理父盘、密钥槽、预览校验、断线对账和词典分页。设备写入、Sudo 及下载票据需在授权的集成环境中另行验证。
