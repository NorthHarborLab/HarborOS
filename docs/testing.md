# 测试与验收

审阅证据须包含提交或工作区差异、工具链、执行目录、命令、实际扫描范围、测试数、失败与跳过原因。以下为仓库验收要求。自动化尚未覆盖的步骤需独立验证，不能据此宣称 CI 已配置。

## 按变更选择检查

各行叠加。只改文档时执行首行，修改生成模板、打包输入或可执行示例还要确认其消费方式。

| 变更 | 合并前至少验证 |
| --- | --- |
| 文档 | 文件和锚点可达、命令参数和执行目录、示例与实现一致，中英文入口同步。检查 `git diff --check` 和新文件 |
| 手写 C# | 下列三项门禁与适用补查，受影响工程锁定还原、构建和非空测试。原生入口或依赖变更验证 Native AOT |
| 数据库 | 空库、升级、中断、重复启动、备份恢复，按[数据规范](database.md)复核 |
| SDK、清单、消息协议 | [兼容组合](sdk.md)、契约序列化与独立消费方构建，检查锁文件、版本和授权差异 |
| Shell、共享 UI | Web 工作区检查，涉及交互时做浏览器验证。共享能力至少加一个独立应用 |
| 独立应用 | 在对应目录执行其前后端检查，核验 SDK 归档、包结构、声明能力、启动与回退 |
| 权限与宿主机 | 正常与拒绝路径、过期与撤销、最小权限、日志脱敏、隔离不可用时的行为。使用隔离测试环境 |
| 里程碑与发布 | 一键脚本、补充检查、实际应用清单与产物比对、候选包验证、恢复演练和部署冒烟 |

## C# 与原生发布

从根目录逐条执行。保留前三条强制命令。第四条展示扩大检查范围，基线如有命中应单列问题和修复责任，不得通过修改扫描根或过滤输出掩盖失败。

```bash
bash scripts/verify/csharp-xml-comments.sh --roots kernel sdk tests apps
bash scripts/verify/csharp-style.sh --roots kernel sdk tests apps
bash scripts/verify/aot-boundary.sh
bash scripts/verify/aot-boundary.sh --roots kernel sdk tests apps
```

[默认 AOT 检查](../scripts/verify/csharp-guard/Program.cs)只包含 `kernel`、`sdk`，前两项指定的根也不包含 `scripts`。改动工具代码时另用 `--roots scripts` 对相应目录执行三项检查。对照 [C# 规范](csharp.md)人工复核注释语义与实际依赖。扩展检查出现应用特有的规则命中时按根规范逐项审阅。

```bash
dotnet restore HarborOS.slnx --locked-mode
dotnet build HarborOS.slnx -c Release --no-restore
dotnet test HarborOS.slnx -c Release --no-build
dotnet publish kernel/Harbor.Kernel/Harbor.Kernel.csproj -c Release -r linux-x64 --no-restore
dotnet publish kernel/Harbor.HostAgent/Harbor.HostAgent.csproj -c Release -r linux-x64 --no-restore
dotnet publish sdk/Harbor.Packager/Harbor.Packager.csproj -c Release -r linux-x64 --no-restore
```

根解决方案不包含独立应用测试。先准备匹配锁文件的 SDK 制品，在 Bash 中运行以下补查。无匹配工程、测试数为零、构建警告及测试失败均不得计作通过。检查每个测试程序集的摘要与跳过原因。

```bash
(
  set -euo pipefail
  shopt -s nullglob
  projects=(apps/system/*/tests/*.csproj apps/harbor-*/tests/*.csproj)
  (( ${#projects[@]} > 0 )) || exit 1
  for project in "${projects[@]}"; do
    dotnet restore "$project" --locked-mode
    dotnet test "$project" -c Release --no-restore
  done
)
```

## 前端与系统包

在 `web/` 运行[工程手册](engineering.md)列出的工作区命令。`pnpm test` 仅覆盖 [Vitest 配置](../web/vitest.config.ts)中的路径，浏览器测试使用 `pnpm test:browser` 并按 [Playwright 配置](../web/playwright.config.ts)准备环境。独立应用在各自 `web/` 下执行冻结安装和该包定义的 lint、typecheck、test、build。无测试文件时单列缺口。

`modules:check` 仍用于历史目录。完成 SDK 导出后，在根目录运行 `node web/scripts/check-packages.mjs`。它将正式系统包与内核白名单逐一核对，检查独立应用集合、源码边界和全部应用的桌面 SDK 归档字节。新增应用同步更新清单和[能力基线](../scripts/verify/system-package-policy.json)，变更必须经过独立评审。

`bash scripts/verify/verify-harbor-os.sh` 串联根门禁、独立工程、候选构建与无网检查。默认串行，资源充足时设置 `HARBOR_VERIFY_JOBS` 为正整数。默认只收集浏览器用例，设置 `HARBOR_VERIFY_BROWSER=1` 后在隔离的 Shell 夹具下实跑字典、动画、按钮对比度及临时密码键盘回退。该组使用本地模拟接口，不能代替真实三源和完整的端到端测试。默认清除临时候选目录，设置 `HARBOR_CANDIDATE_DIR` 为尚不存在的绝对路径可保留本批候选，供签名前核对。

发布时再核对每个已验签归档的 ID、版本、目标平台与同次构建清单，拒绝缺失、重复、多余或旧版本混入。检查完整发布集合，增量发版须记录未替换包沿用的版本。

### 中文文案复查

在 `web/` 运行 `pnpm check:ui-messages`。默认比较工作树与 HEAD，提交后用 `pnpm check:ui-messages --base=origin/main` 指定可信基线。新增中文模板文本、静态提示属性或常见通知函数的直接中文参数将导致失败。`pnpm check:ui-messages --all` 列出全部存量命中并返回非零。检查覆盖正式应用、桌面与共享包，不包含历史应用副本。还须人工检查绑定表达式、目录数据、英文及技术名称、字典覆盖和后端消息。增量通过不能代替存量整改。

## 持续集成与审阅证据

下表规定自动化任务的输入和通过条件。未接入托管 CI 的步骤由提交者在受控环境执行并将脱敏结果附在 PR 中。合并后应能根据记录重现同一次验证。

| 阶段 | 输入 | 通过条件 |
| --- | --- | --- |
| PR | 固定提交、工具链版本、锁文件、对应 SDK 摘要 | 受影响的强制检查通过，测试真实执行，依赖和产物变化符合预期 |
| 集成 | 干净检出、完整应用集合和目标平台 | 里程碑脚本与补查通过，记录缺失、失败、跳过项和实际覆盖范围 |
| 发布 | 上一阶段的受审内容、批准的能力差异、可信签名环境 | 验签通过，已核对归档摘要、版本及恢复方案，部署使用同一组制品 |

不受信任的 PR 任务不得持有发布凭据、访问生产资源或更新共享制品。缓存按平台、工具链与锁文件区分。失败后记录原始原因再重试，不得用跳过测试、关闭锁定模式或仅保留最后一次成功日志替代排查。

## 场景验收与发布

- 覆盖管理员与普通用户、访问开关与能力开关分别撤销、Sudo 失效、无用户后台任务、SSE 订阅后降权、保留主题拒绝、MCP 票据过期和预算耗尽。
- 覆盖 HTTPS、受控 HTTP、Kiosk、动态 Host、三源凭据隔离、预览票据重复兑换、双语言、时区、键盘、深浅主题及降级存储。UI 附操作和预期，可用脱敏截图佐证。
- 在隔离构建环境执行 `bash scripts/verify/verify-harbor-os.sh`。该脚本会替换构建输出、导出 SDK 并调用应用构建脚本。它没有涵盖上述全部检查，按独立包名和进程退出码核验结果。
- 依据[打包规范](packaging.md)分别核验无网静态报告、签名、生命周期与实际运行，按[部署手册](deployment.md)记录回退点。涉及外部系统或硬件的步骤若无法执行，明确标为未验证并说明上线前置条件。
