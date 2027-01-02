# 对象存储（`@mistyberry/object-storage`）

统一配置对象存储供应商（本地目录、S3 兼容、Cloudflare R2、腾讯云 COS、阿里云 OSS）、逻辑桶、逐用户逻辑桶访问权限（只读、仅上传投递箱、读写及可删除）以及只读对象缓存状态与上传会话清理策略。文件浏览、预览、上传下载与跨卷直传由 MistyBerry File（`local-files`）挂载逻辑桶后统一承担。

## 模块信息

| 项目        | 值                                                             |
| ----------- | -------------------------------------------------------------- |
| 应用 ID     | `object-storage`                                               |
| 包名 / 版本 | `@mistyberry/object-storage` / `1.0.0`                             |
| 菜单键      | `storage.bucket`                                               |
| 能力声明    | `storageManagement: "object-storage"`，`permissionMode: "any"` |
| 入口权限    | `storage.bucket/read`、`storage.provider/read`                 |

## 常用命令

```bash
corepack pnpm install --frozen-lockfile
corepack pnpm format:check
corepack pnpm lint
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```
