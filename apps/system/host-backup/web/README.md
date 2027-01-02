# MistyBerry Backup

[桌面应用](src/App.vue) 使用本地 [桌面 SDK 1.2.3](vendor/mistyberry-desktop-sdk-1.2.3.tgz)。[Vite 插件](vite.config.ts) 通过 [SDK 适配器](src/desktopSdkShim.ts) 将 `client.hostBackup` 转交给 [应用后端客户端](src/backupBackendClient.ts)。内核按应用授权控制访问，[后端](../server/Program.cs) 从专属 Unix 套接字请求中提取调用账号。

## 备份与验证

- 服务使用 `MISTYBERRY_APP_DATA_DIR/host-backup.db` 保存索引和方案，在同级 `archives/` 目录存储加密归档。创建后先读取磁盘文件完成自检，再写入索引并尝试记录审计。
- 在内核的 `app-data/host-backup` 布局下，服务从数据根目录的 `system/` 以及应用私有目录发现可读的 SQLite 数据库。在线快照使用只读源连接执行 `VACUUM INTO`。独立启动时可用 `MISTYBERRY_DATA_DIR` 与 `MISTYBERRY_WORKSPACE_DIR` 指定数据根目录和工作区。
- 选择源路径 `/` 表示工作区。其他绝对路径按浏览器允许的宿主目录处理。支持通配符排除，可跳过或拒绝符号链接。单次源数据总量上限为 128 MiB，普通文件最多 10000 个。单个超限或不可读文件会被跳过，归档内的 `backup-meta.json` 记录跳过的数量。合计超限或没有可读内容时创建失败。
- 下载使用应用后端短期直连票据，只传输原始 `.hbk`。核验会比对完整密文的 SHA-256，验证 AES-GCM 认证标签，检查清单标识并逐一读取 ZIP 条目。

## HBK1 格式

文件按顺序包含 ASCII 标记 `HBK1`、12 字节随机 nonce、16 字节认证标签和 AES-256-GCM 密文。附加认证数据为 UTF-8 字符串 `mistyberry.os.backup.hbk.v1`。解密后的 ZIP 包含清单及相应的 `databases/`、`workspace/`、`paths/` 条目。

请保留原文件名 `mistyberry-backup-{id}.hbk` 中的 32 位十六进制备份标识。派生密钥时使用该标识字符串的 UTF-8 字节作为盐。两种模式都以 HKDF-SHA256 派生 32 字节密钥，info 与附加认证数据相同。

- `host-key` 模式使用私有目录下的 32 字节随机主密钥 `backup-master.key`，文件权限为 `0600`。请将主密钥另行安全保管，丢失后将无法解密已有主机密钥归档。旧版 SDK 的默认选项 `none` 在此应用中映射到该模式。
- `password` 模式以 UTF-8 口令和上述盐执行 600000 次 PBKDF2-SHA256，取 32 字节作为 HKDF 输入。手动口令不写入索引，方案仅保存密钥引用并在执行时读取。

## 方案与目标

支持手动执行、固定间隔和按指定时区的五段或六段 Cron 调度。服务运行期间每五秒检查一次，到期方案串行执行。服务休眠期间错过的任务会在下次唤醒后补跑一次。保留策略按方案或手动创建账号分组。当前存储目标为本地仓库，目标页可检测 `/dev/tpmrm0` 和查看获准使用的密钥选项。

## 代码入口

[应用入口](src/App.vue) 连接桌面并订阅主题与权限。[工作区](src/components/BackupWorkspace.vue) 采用左侧可折叠图标导航轨与右侧紧凑工具栏/内容区结构，组织三大视图与表格操作；[创建弹窗](src/components/CreateBackupModal.vue)、[方案弹窗](src/components/BackupPlanModal.vue)、[路径浏览](src/components/PathBrowserModal.vue)、[口令弹窗](src/components/PackageSecretModal.vue) 和 [详情弹窗](src/components/PackageDetailModal.vue) 复用 `FormModal` 与 [字段校验](src/definitions/fields.ts)。

## 独立验证

```sh
pnpm install --no-frozen-lockfile --prefer-offline --ignore-scripts
pnpm run lint
pnpm run typecheck
pnpm run test
pnpm run build
dotnet publish ../server/MistyBerry.Backup.Server.csproj -c Release -r linux-x64
```
