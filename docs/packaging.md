# .hpkg 构建、验证与生命周期

发布已验签的归档时，参见[软件中心 JSON 包源](software-repositories.md)。生成索引只需要公开的归档和图标，不需要发布者私钥。

## 发布输入

正式应用的根清单位于 `apps/system/<id>/manifest.json` 或 `apps/harbor-*/manifest.json`。参照[纯前端包](../apps/system/notification-center/manifest.json)、[常驻后端包](../apps/system/host-backup/manifest.json)和[跨应用服务](../apps/system/local-files/manifest.json)。旧前端工具的 `desktop-package.jsonc` 只描述前端构建，不能代替内核安装清单。

| 项目 | 审阅要求 |
| --- | --- |
| 身份与版本 | 当前 `schemaVersion` 为 1。目录、清单、归档、安装记录的 ID 与版本相符。应用代码或清单变更须递增应用版本，同 ID 同版本制品不可覆盖 |
| 桌面入口 | 有界面应用核验 `webEntry`、图标、双语 `locales`、尺寸和可选 `widgets`、`fileHandlers`、`intents`、`commands`。无界面服务显式声明 `backend.headless: true` |
| 进程 | 纯前端使用 `backend: null`。后端按需启动或常驻，内部周期任务必须使用 `lifecycle: "daemon"` 或迁移到内核 Cron。检查 `idleTimeoutSeconds`、`maxMemoryMb` 和 `cpuQuotaPercent` |
| 权限与协作 | `capabilities` 逐项说明用途，`services` 声明服务边界。新增能力核对旧清单差异与审批结果，禁止将 UI 可见性当作授权 |
| 宿主机依赖 | 运行功能依赖的命令必须在 `aptDependencies` 声明提供它的 Debian/Ubuntu 包，按需指定 `minVersion`。核实目标发行版、实际可执行文件和版本。仅探测可选工具时记录缺失行为，不得把必需能力伪装成可选能力 |

## 后台与相册包

- 用 `harbor-packager new photo-probe --headless --daemon` 生成无窗口常驻样例。首次运行 `dotnet restore server -r linux-x64` 创建依赖锁，核对后运行 `./build-hpkg.sh`。无窗口包可以省略 Web 目录与尺寸，必须提供非空的 `server/linux-x64/<entrypoint>`。
- [相册](../apps/harbor-photos/manifest.json) 有桌面窗口，独立安装，后端常驻。文件服务提供只读元数据和另行授权的在途预览，相册维护私库。系统包集合保持 22 项，独立应用共 8 项。
- [系统备份](../apps/system/host-backup/manifest.json) 只收录本地 SQLite 和所选文件。外部数据库目标或不支持的归档条目会明确失败，默认安装无需外部数据库客户端。

## 构建与信任边界

1. 在独立工作目录从固定提交、锁文件和 SDK 构建。禁止将发布私钥交给应用构建脚本、依赖安装脚本、候选应用或无网验证沙箱。各应用的 `build-hpkg.sh` 仅支持无参数构建，锁定还原后生成 `stage/`。请先保存需保留的旧暂存内容。
2. 运行 [Forge 静态检查](../scripts/verify/forge-sandbox-verify.sh)，检查候选内容和能力增量。首次发布可省略 `--baseline`。默认按清单选择模式，也可显式指定 `restricted-frontend` 或 `fullstack`。
3. 经审核的暂存内容交给独立受信任签名步骤。当前 [Harbor.Packager](../sdk/Harbor.Packager/HpkgArchiveBuilder.cs) 的签名算法标识为 `ecdsa-p256-sha256`。保留 `manifest.json`、`signature.json`、文件清单、制品摘要、发布者标识与来源提交。核验使用独立受信任的公钥。
4. 最终归档再执行静态检查和签名验证。记录测试结果和无法验证项。禁止把通过静态扫描解释为已完成签名验证、离线编译或运行测试。

以下命令在仓库根目录分阶段执行。`STAGE`、`CANDIDATE`、`REPORT_DIR`、`PACKAGER` 和密钥变量由受控环境提供路径。报告目录置于候选目录之外。仅签名步骤能访问私钥。

```bash
# 构建后检查，使用不含私钥的环境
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

[系统包批量脚本](../apps/system/build-system-hpkgs.sh)只签署已有暂存内容。受信任发行机可设置 `HARBOR_CANDIDATE_DIR` 读取同批候选，默认读取各应用的 `stage/`。调用格式为 `bash apps/system/build-system-hpkgs.sh "$PRIVATE_PEM" "$PUBLIC_PEM" "$OUTPUT_DIR"`。可通过 `--only host-disks` 选择单包。使用全新输出目录，操作前复核来源与内容摘要。脚本不执行应用构建，核对原清单后执行静态检查、打包、验签和归档复查，拒绝覆盖已发布的同版本文件。

受保护系统包在暂存和归档检查命令后都要追加 `--system-id "$EXPECTED_ID"`，由发行清单提供预期标识，且[审核基线](../scripts/verify/system-package-policy.json)中的能力、后端配置、APT 声明必须完全一致。基线记录当前声明，任何授权仍须经独立审批和内核运行时检查。普通应用不得使用该选项。

## 安装与回退

- 安装必须先核验归档、摘要、发布者与签名，再检查 APT 版本。按 `dpkg --compare-versions` 的 `ge` 语义处理最低版本。缺失时由受控 HostAgent 补装并复验，未达标拒绝激活，保留原可用版本。单列记录对宿主机产生的变更。
- `web/` 进入公开只读目录，`server/linux-x64/` 只进入私有目录。验证路径、链接、大小和入口文件，禁止静态源分发后端二进制、令牌或私钥。
- 系统包由白名单与 Seeder 保护，支持签名升级和预置回退，禁止卸载。其他应用验证安装、启停、升级、卸载及私有数据保留策略。回退前检查数据库向后兼容性及授权变化，避免恢复已撤销权限。
