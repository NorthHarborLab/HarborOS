# .mbpkg 构建、验证与生命周期

发布已验签的归档时，参见[软件中心 JSON 包源](software-repositories.md)。生成索引只需要公开的归档和图标，不需要发布者私钥。

## 发布输入

正式应用的根清单位于 `apps/system/<id>/manifest.json` 或 `apps/mistyberry-*/manifest.json`，完整字段约束以 Draft 2020-12 JSON Schema 文件 `docs/schemas/manifest.schema.json`（由 `mistyberry-packager schema` 导出）为准。参照[纯前端包](../apps/system/notification-center/manifest.json)、[常驻后端包](../apps/system/host-backup/manifest.json)和[跨应用服务](../apps/system/local-files/manifest.json)。旧前端工具的 `desktop-package.jsonc` 只描述历史前端构建，不能代替内核安装清单。

| 项目 | 审阅要求 |
| --- | --- |
| 身份与版本 | 当前 `schemaVersion` 为 1。目录、清单、归档、安装记录的 ID 与版本相符。应用代码、锁定的 SDK 制品或清单变更须递增应用版本（例如全量生态随 `@mistyberry/desktop-sdk 1.2.0` / `MistyBerry.AppSdk 0.3.0` 升级时统一按中间版本递增 `X.Y.Z` -> `X.(Y+1).0`，见 [ADR 0036](adr/0036-sdk-layout-motion-and-ecosystem-v2.md)），同 ID 同版本制品不可覆盖 |
| 桌面入口 | 有界面应用核验 `webEntry`、图标、双语 `locales`、尺寸和可选 `widgets`、`fileHandlers`、`intents`、`commands`。无界面服务显式声明 `backend.headless: true` |
| 实时刷新 | 含 `widgets` 或实时状态展示的应用，除主动点击刷新、首屏加载与恢复可见同步外，必须通过 Shell 统一 SSE 桥接（`data-invalidated` / `hostMonitor.subscribe`）更新数据；**严禁**后台 `setInterval` 轮询业务接口或由小组件自建常驻 SSE 连接，详见[前端规范](frontend.md#实时数据刷新与统一-sse-推送约束) |
| 进程 | 纯前端使用 `backend: null`。后端按需启动或常驻，内部周期任务必须使用 `lifecycle: "daemon"` 或迁移到内核 Cron。检查 `idleTimeoutSeconds`、`maxMemoryMb` 和 `cpuQuotaPercent` |
| 权限与协作 | `capabilities` 逐项说明用途，`services` 声明服务边界。新增能力核对旧清单差异与审批结果，禁止将 UI 可见性当作授权 |
| 宿主机依赖 | 运行功能依赖的命令必须在 `aptDependencies` 声明提供它的 Debian/Ubuntu 包，按需指定 `minVersion`。核实目标发行版、实际可执行文件和版本。仅探测可选工具时记录缺失行为，不得把必需能力伪装成可选能力 |

## 脚手架、清单校验与后台包

[MistyBerry.Packager](../sdk/MistyBerry.Packager/)（可执行文件名 `mistyberry-packager`）从 `.artifacts/sdk/nuget/` 与 `.artifacts/sdk/npm/` 动态发现最新已导出的 SDK 制品版本（[当前基线](sdk.md)为 `@mistyberry/desktop-sdk 3.0.0`、`MistyBerry.AppSdk 1.0.0`、`MistyBerry.Sqlite 0.3.0`），不硬编码历史预发布版本号。生成的前后端工程默认采用 `AppSidebarLayout` 可收缩图标侧栏（无重复 `<h1>` 双标题）、`useMistyBerryDesktop`、`useAppFeedback`（宿主级提示，零页内手写错误/成功提示条）、`useAppLoading`、`MistyBerryAppHost`（`AddMistyBerryApp` + `UseMistyBerryGateway`）、全量三行中文 XML 注释、显式花括号以及无私钥 `build-mbpkg.sh`。

```bash
# 1. 默认全栈有界面应用（Vue 3 前端 + Native AOT Minimal API 后端）
mistyberry-packager new my-app --name "我的应用"

# 2. 纯前端软件包（manifest.json 中 backend: null，不含 server/ 目录）
mistyberry-packager new my-tool --frontend-only

# 3. 含嵌入式 SQLite 私库的全栈软件包（自动引入 MistyBerry.Sqlite 0.3.0 与版本化迁移示例）
mistyberry-packager new my-store --with-sqlite

# 4. 无窗口常驻后台服务（backend.headless: true, backend.lifecycle: "daemon"）
mistyberry-packager new photo-probe --headless --daemon

# 5. 导出最新 Draft 2020-12 清单 JSON Schema 与对工程目录执行静态预检
mistyberry-packager schema docs/schemas/manifest.schema.json
mistyberry-packager check ./my-app
```

- **首次锁文件初始化与开发联调**：新建含后端的包后，首次运行 `dotnet restore server -r linux-x64` 与 `(cd web && pnpm install)` 生成 `packages.lock.json` 和 `pnpm-lock.yaml`，审阅并运行 `mistyberry-packager check <project-dir>` 核验清单、前后端入口、锁文件存在性及常见越界配置后，再执行 `./build-mbpkg.sh` 产出未签名 `stage/`。无窗口包可以省略 Web 目录与尺寸，但必须提供非空的 `server/linux-x64/<entrypoint>`。日常联调可使用 `mistyberry-packager dev <project-dir>` 接入内核 `:83` 单次票据预览代理；若需脱离内核单独调试后端，可在未设置 `MISTYBERRY_APP_SOCKET` 与 `MISTYBERRY_APP_INSTANCE_TOKEN` 的前提下显式指定 `MISTYBERRY_DEV_LISTEN_HTTP=http://127.0.0.1:5080`（仅允许 `127.0.0.1` / `localhost` 回环地址）。
- [相册](../apps/mistyberry-photos/manifest.json) 有桌面窗口，独立安装，后端常驻。文件服务提供只读元数据和另行授权的在途预览，相册维护私库。系统包集合包含 23 项桌面应用和 1 项无窗口运行时。
- [MistyBerry AI Runtime](../apps/system/ai-runtime/README.md) 使用受保护的标识 `ai-runtime`，启动方式为 `daemon`，能力列表为空。首次从受信工厂包播种。后续允许同一发布者签名的兼容更新。独立签发时使用 `--only ai-runtime`。
- [AI 配置](../apps/system/ai-settings/web/README.md) 从 1.2.0 起提供按需启动的后端。与 1.1.4 相比新增 `audit.write`。可用 `--only ai-runtime,ai-settings` 一起签发。先按 [ADR 0057](adr/0057-ai-settings-management.md) 核验内核能够保留后端系统包的桌面权限，再把 AI 配置放到软件库根目录。Runtime 可以独立上架。保留旧版受信归档，回退内核前先回退 AI 配置。
- [系统备份](../apps/system/host-backup/manifest.json) 只收录本地 SQLite 和所选文件。外部数据库目标或不支持的归档条目会明确失败，默认安装无需外部数据库客户端。

## 构建与信任边界

1. **阶段一（无私钥构建与静态预检）**：在独立工作目录从固定提交、锁文件和 `.artifacts/sdk/` 制品构建。**严禁将发布私钥交给应用构建脚本、依赖安装脚本、候选应用或无网验证沙箱**。各应用的 `./build-mbpkg.sh` 仅支持无参数确定性构建（前端 `--frozen-lockfile`，后端 `--locked-mode` Native AOT 发布），仅产出干净的未签名 `stage/` 目录（不得包含 `signature.json`）。构建前后可调用 `mistyberry-packager check <project-dir>` 核对工程清单与锁文件。请先保存需保留的旧暂存内容。
2. **阶段二（离线洁净室与能力基线核查）**：运行 [Forge 静态与无网检查](../scripts/verify/forge-sandbox-verify.sh)，核验候选内容、能力增量与无网构建可复现性（源码级断网构建可附加 `--build-source`）。首次发布可省略 `--baseline`。默认按清单选择模式，也可显式指定 `restricted-frontend` 或 `fullstack`。
3. **阶段三（受信任环境隔离签名）**：经审核的未签名 `stage/` 暂存目录交给独立受信任签名环境，由 `mistyberry-packager pack` 注入发布者公钥与 `ecdsa-p256-sha256` 签名（[MbpkgArchiveBuilder](../sdk/MistyBerry.Packager/MbpkgArchiveBuilder.cs)）。保留 `manifest.json`、`signature.json`、文件清单、制品摘要、发布者标识与来源提交。
4. **阶段四（独立公钥验签与归档复核）**：最终 `.mbpkg` 归档在仅持有受信任公钥的验证环境中依次执行 `mistyberry-packager verify` 签名验证与归档级 `forge-sandbox-verify.sh` 静态复查。记录测试结果和无法验证项。禁止把通过静态扫描解释为已完成签名验证、离线编译或运行测试。

以下命令在仓库根目录分阶段执行。`PROJECT_DIR`、`STAGE`、`CANDIDATE`、`REPORT_DIR`、`PACKAGER` 和密钥变量由受控环境提供路径。报告目录置于候选目录之外。仅签名步骤能访问私钥。

```bash
# 构建前工程预检与构建后暂存目录检查，均在不含私钥的环境中运行
"$PACKAGER" check "$PROJECT_DIR"
bash scripts/verify/forge-sandbox-verify.sh "$STAGE" --report "$REPORT_DIR/stage.json"
```

```bash
# 经审核的独立签名环境，只执行可信打包工具
"$PACKAGER" pack "$STAGE" "$CANDIDATE" "$PRIVATE_PEM" "$PUBLIC_PEM"
```

```bash
# 独立验证环境只需受信任公钥
"$PACKAGER" verify "$CANDIDATE" "$PUBLIC_PEM"
bash scripts/verify/forge-sandbox-verify.sh "$CANDIDATE" --report "$REPORT_DIR/archive.json"
```

[系统包批量脚本](../apps/system/build-system-mbpkgs.sh)只签署已有暂存内容。受信任发行机可设置 `MISTYBERRY_CANDIDATE_DIR` 读取同批候选，默认读取各应用的 `stage/`。调用格式为 `bash apps/system/build-system-mbpkgs.sh "$PRIVATE_PEM" "$PUBLIC_PEM" "$OUTPUT_DIR"`。可通过 `--only host-disks` 选择单包。使用全新输出目录，操作前复核来源与内容摘要。脚本不执行应用构建，核对原清单后执行静态检查、打包、验签和归档复查，拒绝覆盖已发布的同版本文件。

系统包的工程与暂存检查使用 `"$PACKAGER" check "$PROJECT_DIR" --system-id "$EXPECTED_ID"` 和 `"$PACKAGER" check "$STAGE" --system-id "$EXPECTED_ID"`。预期 ID 来自受信任的发行列表，禁止从候选清单读取后原样传回。仓库内构建的工具可直接识别同仓 `apps/system/<id>` 及其 `stage/`，普通目录不会因清单同名而取得例外。独立工具与外部暂存目录须显式指定系统身份。打包器嵌入审核基线，修改基线后须重新构建。详见 [ADR 0044](adr/0044-packager-system-policy.md)。

受保护系统包在 Forge 暂存和归档检查命令后都要追加 `--system-id "$EXPECTED_ID"`，由发行清单提供预期标识，且[审核基线](../scripts/verify/system-package-policy.json)中的能力、后端配置、APT 声明必须完全一致。基线记录当前声明，任何授权仍须经独立审批和内核运行时检查。普通应用不得使用该选项。

## 安装与回退

### 软件中心显示的版本

桌面从 `builtin-package-manager` 打开内置软件中心。窗口标题采用已激活的 `mistyberry-store` 系统包版本。软件仓库中的最新候选、出厂包和当前运行版本可能不同。核对时以“已安装”页为准。

[桌面注册逻辑](../web/apps/shell/src/features/builtins/registry.ts)只接受同源内核目录中已授权的系统条目，检查启用状态、隐藏导航、正式包源和入口路径。未取得可信条目时保留内置版本。版本同步不会替换组件、切换到预览入口或授予权限。

### 安装与回退检查

- 安装必须先核验归档、摘要、发布者与签名，再检查 APT 版本。按 `dpkg --compare-versions` 的 `ge` 语义处理最低版本。缺失时由受控 HostAgent 补装并复验，未达标拒绝激活，保留原可用版本。单列记录对宿主机产生的变更。
- `web/` 进入公开只读目录，`server/linux-x64/` 只进入私有目录。验证路径、链接、大小和入口文件，禁止静态源分发后端二进制、令牌或私钥。
- 系统包由白名单与 Seeder 保护，支持签名升级和预置回退，禁止卸载。其他应用验证安装、启停、升级、卸载及私有数据保留策略。回退前检查数据库向后兼容性及授权变化，避免恢复已撤销权限。
