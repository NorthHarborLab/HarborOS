# 密钥管理

归属 `Harbor.Secrets` 服务，默认绑定菜单 `secret.vault`（目录“密钥管理”）。如管理员已自定义原菜单，将保留原归类。打开需要 `secret.vault/read` 权限。安装前请确保已部署配套的 `Harbor.Secrets`、`Harbor.Packages`、`Harbor.Identity` 与桌面 Shell，以确保 `secret.vault` 权限与最新 SDK 桥接生效。

## 业务行为

- 在左侧创建或选择文件夹，在右侧搜索、查看版本和到期状态。根目录展示全部路径，子目录展示直接下级密钥。列表只返回元数据。明文查看、编辑和 SSH 持有证明受服务端授权与 MFA 策略约束。
- “新建密钥”支持 API Key、访问令牌、签名密钥、SSH 密钥对、TLS / SSL 证书和自定义结构化数据。随机生成的 API Key 需要由使用它的系统另行登记。自定义字段可保存其他密钥格式。
- SSH 支持生成 ECDSA P-256 密钥对，或导入匹配的 PEM 私钥与 OpenSSH 公钥。TLS 支持 PEM 证书及可选配对私钥，生成自签证书时以英文逗号分隔域名与 IP，写入 SAN。自签证书的信任由使用端单独配置。
- 在“SSH CA 授权”选择有效 SSH 密钥、环境、登录账号、来源网段和时长。已绑定的终端核对申请后按界面提示审批，返回窗口检查审批并签发。生产环境和高风险账号需要双人审批。将签发结果保存为对应私钥旁的 `-cert.pub` 文件。关闭后不保留证书正文。可查看最近 100 条证书并吊销，目标主机同步 KRL 后生效。
- SSH 签发依赖已启用的 Identity 审批与环境 CA、允许的账号及有效期、信任该 CA 的目标主机。申请时在服务端解封并签署固定格式的持有证明，审批与签发请求不传私钥。本期只接入终端审批。

## 保护方式和恢复

- 新密钥按三级优先级保护：**TPM 2.0**（`tpm2.1.`）＞ **随身 U 盘加密设备**（`usbkey.1.<keyDiskId>.`，仅经受信任桌面 Shell `:8080` 内存传递）＞ **个人主密码**（`password.1.`，12 至 256 位 Argon2id）。已有记录保留原保护方式，支持显式升级保护等级；设备存在但不可读写时不会自动切换或静默降级。
- 选择左侧文件夹，在文件夹栏点击编辑或删除。重命名会重新加密活动密钥并同步更新子目录路径。外部系统引用的旧路径需自行更新。只能删除空文件夹，软删除记录保留原路径。
- 导出恢复包需要查看、导出及对应字段权限。工作台会按账号策略验证动态码，将当前账号的目录和未删除密钥的当前版本加密下载为 `.harborvault` 文件。恢复包上限 1.5 MiB。历史版本和 SSH CA 授权记录不在包中。
- 导入需要新增权限、恢复包和恢复包密码。目标账号在全新根文件夹下按当前设备能力重新加密，密钥版本从 1 开始。持有包和密码的人可以在另一个有权创建密钥的账号下恢复，请分开保管。使用 HTTPS 或受信任的本机连接。

## 清单与权限

| 项目         | 当前源码声明                                                                                                                                                                              |
| ------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 应用 ID      | `secret-management`                                                                                                                                                                       |
| 包名 / 版本  | `@harbor/secret-management` / `1.2.4`                                                                                                                                                     |
| 菜单绑定     | `secret.vault`                                                                                                                                                                            |
| 启动权限模式 | `all`                                                                                                                                                                                     |
| 启动权限     | `secret.vault/read`                                                                                                                                                                       |
| 可选动作     | `secret.vault/reveal`、`secret.vault/create`、`secret.vault/edit`、`secret.vault/export`、`secret.vault/delete`、`secret.vault/manage-device`、`secret.ssh-ca/read`、`secret.ssh-ca/edit` |
| SDK 制品     | [harbor-desktop-sdk-1.0.208.tgz](vendor/harbor-desktop-sdk-1.0.208.tgz)                                                                                                                   |

能力声明：`secretManagement`=`true`。

权威来源为 [desktop-package.jsonc](desktop-package.jsonc)、[package.json](package.json) 和 [pnpm-lock.yaml](pnpm-lock.yaml)。源码版本不代表目标运行实例已安装该版本；菜单显示、目录过滤与接口授权分别验证。

## 源码入口

[App.vue](src/App.vue) 应用入口；[main.ts](src/main.ts) 挂载；[src/api.ts](src/api.ts) SDK 调用；[src/components](src/components) 页面组件；[src/definitions](src/definitions) 类型、字段与列定义。修改沿用既有分层，不引用宿主或其他模块源码。

## 命令与验证

在本目录执行：

```sh
pnpm install --frozen-lockfile
pnpm lint
pnpm format:check
pnpm typecheck
pnpm test
pnpm build
pnpm package
```

本地预览使用 `pnpm dev`。`test` 未发现用例时记录为无用例，不能仅凭退出码 `0` 算作测试通过；打包完成不等于已安装或完成浏览器验收。

遵守 [AGENT.md](../../../../../AGENT.md)。独立复制构建见[独立管理模块与 SDK](../../../../../docs/independent-management-modules.md)，验证方式见[验证指南](../../../../../docs/testing.md)。
