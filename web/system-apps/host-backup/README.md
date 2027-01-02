# MistyBerry Backup

`@mistyberry/host-backup@2.0.2` 是 MistyBerry.Host 的独立桌面应用。[桌面清单](desktop-package.jsonc) 将 `host-backup` 绑定至 `host.backup` 菜单，并启用 `hostBackup`。应用使用本地 [mistyberry-desktop-sdk-1.0.221.tgz](vendor/mistyberry-desktop-sdk-1.0.221.tgz)。

## 核心能力与视图

- **备份包仓库**：统一展示本地、U盘/特殊路径、OSS 逻辑桶与 SFTP 远端备份包，显示目标介质、加密模式、触发来源、DB/路径数量、外层大小与 SHA-256。支持核验、原包下载、零落盘流式解密下载、详情弹窗与删除。
- **定时与条件方案**：支持 Cron（5/6 段 + 时区）与固定间隔调度（保存后自动同步至 `MistyBerry.Tasks` 托管任务 `mistyberry-host.backup-plan.*`，任务中心中仅只读查看）、指定设备插入边沿触发（`by-id` / `UUID` / `USB VID:PID(:Serial)`）、自定义源路径变更静默窗口触发，以及冷却时间、设备在线、CPU 上限与最小可用空间前置守卫。自动方案口令加密仅引用 `Secrets` 密钥库路径，不存储明文密码。
- **存储目标与设备**：实时查看在线块设备与 U 盘稳定标识（支持一键复制和“插入自动备份”快速建方案）、可用的 `MistyBerry.Storage` 逻辑桶（快捷跳转 `object-storage`）、`MistyBerry Terminal` 远程主机及指纹钉扎状态（快捷跳转 `host-terminal` 与 `task-management`）以及硬件 TPM 2.0 就绪状态。

## 权限边界

- `host.backup/read`：查看备份仓库、方案列表、存储目标与设备状态，核验/下载未加密包与口令加密包（口令包须在弹窗中提交正确密码）。
- `host.backup/manage`：浏览宿主机目录、手动创建/删除备份包、管理与立即运行自动方案，以及对 `tpm2` 硬件加密包执行核验和解密下载。

## 加密与安全约束

- `.hbk` 容器采用 `MISTYBERRYBK\x01` 头 + 每包随机 32 字节 DEK + 64 KiB 分块 AES-256-GCM，支持手动密码（PBKDF2-SHA256 210k）和真实硬件 TPM 2.0 密封（设备不可用时失败关闭 `409`，严禁降级为软件密钥）。
- SFTP 目标强制校验 `PinnedFingerprint`（未钉扎返回 `428`）。自定义路径默认支持 `.git`，硬拦截系统伪文件系统及 `.ssh`/`.gnupg`/`.env`/`*.key` 等敏感目录。

## 代码入口

[应用入口](src/App.vue) 连接桌面并订阅主题与权限。[工作区](src/components/BackupWorkspace.vue) 采用左侧可折叠图标导航轨与右侧紧凑工具栏/内容区结构，组织三大视图与表格操作；[创建弹窗](src/components/CreateBackupModal.vue)、[方案弹窗](src/components/BackupPlanModal.vue)、[路径浏览](src/components/PathBrowserModal.vue)、[口令弹窗](src/components/PackageSecretModal.vue) 和 [详情弹窗](src/components/PackageDetailModal.vue) 复用 `FormModal` 与 [字段校验](src/definitions/fields.ts)。

## 独立验证

```sh
corepack pnpm install --frozen-lockfile
corepack pnpm format:check
corepack pnpm lint
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```
