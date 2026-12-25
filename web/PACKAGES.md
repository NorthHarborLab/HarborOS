# 桌面应用包协议

每个独立桌面应用的源码清单为 `desktop-package.jsonc`，由 `@harbor/desktop-sdk` 打包 CLI 编译并校验产出 ZIP 根目录的标准 `desktop-package.json`。清单声明应用 ID、版本号、宿主能力、启动与可选权限及默认窗口约束，不包含由运行环境动态拼装的 `entryUrl`。

## 构建与安装

在单个模块目录执行 `pnpm package`，或在 `web/desktop` 目录执行：

```bash
pnpm package:app task-management
```

也可在仓库根目录运行 `python3 scripts/ops/build-desktop-packages.py` 批量打包全部 30 个独立应用。打包流程执行生产构建并输出 `<appId>-<version>.zip`：

- 应用 `package.json` 的 `version` 必须与 `desktop-package.jsonc` 一致，所有静态资源保持相对路径引用。
- 本机可经包源的 `/packages/user-management/{version}/desktop-package.json` 核验用户管理清单。连接来源和请求主机均须为回环 IP，仅返回已安装且已启用的当前版本的清单字段。其他清单请求仍返回 404。
- 已发布的同 `appId` + `version` 内容不可变；任何代码或清单修订均须递增版本号。
- ZIP 归档仅包含编译后的 `desktop-package.json`、`index.html` 与静态资源，严格拒绝符号链接、父目录穿越（`..`）与越界路径。当前服务端与打包器共同强制：压缩包上限 `20 MiB`、解压总大小上限 `64 MiB`、文件总数上限 `2000`、单文件上限 `8 MiB`、清单文件上限 `64 KiB`。
- `Packages` 模块（`Harbor.Packages`）负责安装、升级、启停、逻辑卸载与版本回滚；构建出 ZIP 不代表已安装，安装成功也不自动为账号授予业务权限。

单包默认采用源码版本，可用 `--version` 和 `--output` 指定交付版本和输出。批量脚本在源版本与提供的活动版本中取较高者再递增补丁号。安装时使用 `--build-dir`、`--url` 和 `--expected-packages 30`。[启动种子](../../docs/development.md#桌面应用安装与升级) 通过 `DesktopPackages__SeedDirectory` 选择每个 ID 的最高版本并激活。下文描述常规在线安装。

## 受控本地资产与跨源静态分发

1. **受控本地目录持久化**：在线安装时服务端解包并将每个静态文件通过 `LocalAssetFileStore` 原子写入宿主机受控本地目录（默认 `<Database:DataDirectory>/system-assets/desktop-packages`，可通过 `DesktopPackages:AssetsDirectory` 覆写）；`packages` Schema 仅记录应用版本、相对路径、媒体类型、本地文件 ID、字节长度与 SHA-256 摘要，版本切换与回滚直接复用既有文件索引，不再依赖对象存储逻辑桶。
2. **写后回读校验**：每个文件落盘后立即回读核对实际字节长度与 SHA-256，全部校验通过后才在同一数据库事务内登记文件索引、切换活动版本并写入审计事件；失败或卸载时自动清理对应静态文件。
3. **独立跨源加载**：浏览器从独立包源（`DesktopPackages__PublicOrigin`，单节点 Compose 默认 `http://127.0.0.1:8081`）的 `/packages/{appId}/{version}/{path}` 加载静态资源，不直接接触底层目录，且与桌面 Shell 主源（默认 `http://127.0.0.1:8080`）保持跨源 iframe 隔离。

## 权限、菜单与 SDK 边界

- `permissions` 声明启动必需动作（默认 `all` 模式），`optionalPermissions` 声明进入应用后的可选动作（缺失可选动作不阻断应用启动）；清单仅为前端能力声明，不能替代服务端逐请求鉴权。
- [角色权限](../../src/services/Harbor.Identity/management/permission-management/desktop-package.jsonc) 1.1.0 使用 SDK 1.0.209。升级时从种子目录移出 `permission-catalog`，旧包在宿主启动时退役。
- [用户管理](../../src/services/Harbor.Identity/management/user-management/desktop-package.jsonc) 1.2.0 使用 SDK 1.0.208，只声明 `userManagement: true`。会话与设备的读取和撤销列为可选权限。种子目录移除两个旧包后，宿主启动会清理已下线版本。
- [Harbor Info](applications/harbor-info/desktop-package.jsonc) 使用 `menuId: "identity.security"` 和空启动权限，同时声明 `systemStatus: true` 与 `identityAdministration: "security"`。SDK 1.0.208 允许该组合将安全策略读取、编辑列为可选动作，并拒绝已合并的两个旧应用 ID。
- `menuId` 绑定共享桌面菜单分类，最终可启动目录由 `Identity` 综合当前账号有效权限、包启用状态与菜单配置动态计算。
- `icon` 支持 `lucide:<kebab-name>`、内置专属多层矢量图标 `harbor:<app-id>` 以及包内相对路径 `.svg` / `.png` / `.webp` 图片资源（禁止外部 URL、绝对路径或 `..` 穿越）；使用包内图片资源时，目录接口校验并下发绑定到 `:8081/packages/{appId}/{version}/{path}` 的 `iconUrl`。
- `selfService`、`systemStatus` 及各领域管理能力均经 `Shell` 固定强类型 bridge 校验转发，模块无法自行指定任意后端 HTTP 路径。
- 当前仓库共 **28 个服务管理模块** 与 **2 个桌面框架应用**（共 30 个独立应用，由 `scripts/application-catalog.mjs` 自动发现），SDK 源码版本见 [package.json](packages/module-sdk/package.json)，各独立应用在自身 `vendor/` 目录锁定各自消费的 SDK 制品版本，详见 [桌面部署说明](README.md) 与 [验证指南](../../docs/testing.md)。

## 运行时协作

从 SDK 1.0.174 开始，应用可以在 `desktop-package.jsonc` 的 `widgets` 数组声明卡片和可选浮层。打包工具、配置安装服务与 Shell 均校验标识、尺寸上下界和初始大小。应用入口通过 [SDK 公共接口](packages/module-sdk/README.md#桌面小组件) 区分窗口、卡片和浮层。

`@harbor/desktop-sdk@1.0.118` 定义的 [13 项 DesktopAppIntent](../../docs/desktop-module-permissions.md#跨应用意图) 通过 Shell 在应用间传递启动参数。`hostGateway`、`hostLogs`、`hostBackup` 各自声明受控能力。六布局磁吸分屏、浏览器标签页内的窗口管理与 `Ctrl+K` 开发者指令由 [Shell](README.md#桌面操作) 统一管理。`:8082` 是开发服 HTTP/WebSocket HMR 预览源，不能用作包入口。
