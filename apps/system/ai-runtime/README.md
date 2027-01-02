# MistyBerry AI Runtime

`ai-runtime` 是受系统保护的无窗口常驻服务。它独立发布为 Linux x64 Native AOT 软件包，使用 MistyBerry.AppSdk 1.0.0 的数据契约。MistyBerry Agent、其他应用和桌面调试页继续使用原有内核接口，无需配置新地址或迁移会话。

## 统一引擎与本机同步

从 1.1.0 起，同一个原生程序在无参数时启动后台服务，带管理子命令时由登录用户显式运行。使用 [本机管理指南](management.md) 和[示例清单](examples/profile.json)预览、同步和移除跨平台技能及 MCP 服务。账号授权和原生插件仍由相应平台管理。现有 SDK 和私有通道兼容 1.0.0。

1.2.0 将引擎定义、技能校验及同步逻辑拆到[本包的管理库](management/)。[AI 配置](../ai-settings/web/README.md) 在构建时通过版本化 NuGet 引用这套规则。升级 Runtime 不会替换已装 AI 配置内的库。若同步规则有变化，需一并更新消费方并分别发包。原生命令和清单格式不变，两个入口共用同一 Linux 用户的托管记录。[首次同步](../ai-settings/web/README.md#首次同步)前请核对要保留的资源。

## 1.4.0 的引擎协议

除 Codex App Server 和 agy 外，新增 OpenCode、DeepSeek Harness 和 Cursor 的前台工作区协议。程序、认证和托管路径见[本机管理指南](management.md#安装与认证)。本次需[配套升级内核与桌面](../../../docs/deployment.md#第六阶段引擎升级)。

[ACP 轮次](server/Acp.cs)按握手能力处理模型、模式、输入和历史。先校验工作区归属，再恢复或加载会话。加载旧消息时不重复计入当前回复。仅允许可写前台会话明确选择一次授权。拒绝请求或中断时不会替用户授予长期权限。历史加载与洁净室不会弹出授权放行请求。未声明文件读写和终端代理能力。

[API 消息](server/Chat.cs)保留显式消息的角色。只有经验证的图片才生成结构化输入。编程助手的系统指令和历史由 Agent 选择。直连由调用方只传一条用户原文。事件、授权和交付边界见[七阶段计划](../../../docs/ai-roadmap.md)。

## 更新范围

| 可独立发布的实现 | 仍由内核负责 |
| --- | --- |
| Codex App Server 的发现、目录、历史、轮次、工具与交互控制 | 调用者和工作区核验、授权复查、宿主机 CLI 启动与取消 |
| agy 及三个新增工作区引擎的双向 ACP、命令、模型和用量归一化 | 可执行文件探测、受限参数、本机技能文件、含凭据的 MCP 配置、写入确认 |
| 上游消息和工具编解码、事件流、结构化决策提示词、远程向量校验、语音请求与转写解析 | HTTP 目标和凭据、输出上限、价格和账本、模型路由、端侧 CPU 推理与本机资源限制 |

Runtime 没有应用 SDK 权限，也不注册公开服务。内核在每次授权成功后经受监管的 Unix 套接字连接 `/runtime/v1`。双方以本次实例的随机密钥和双向随机挑战确认身份。每条连接只服务一次操作，消息上限为 32 MiB。它是处理模型正文和引擎原始数据的受信组件，发布前必须审查。不得记录提示词、协议帧或凭据。

控制请求用独立连接。内核根据应用、账号、工作区、实际目录和控制编号生成绑定键，每次仍须重新核权。账本落库及终态事件由内核完成。断线会释放此次执行，不会自动重放已派发的调用。原生 CLI 会话和应用私库继续保留，在途轮次不能跨进程透明续跑。

## 安装、升级和回退

1. 首次部署需一次配套升级内核，把受信发布者签名的 `ai-runtime` 放进工厂系统包目录。默认从顶层自动播种。若由管理员手动安装，将受信基线单独放在工厂目录下的 `manual/ai-runtime.mbpkg`，不要同时放置顶层归档。启动后从软件中心确认首次安装同发布者的包。这个包不会出现在桌面启动菜单。同名普通应用不会自动取得运行时身份。
2. 以后只改本包兼容的协议实现时，递增清单版本，使用原发布者签名。通过软件中心安装新的 `.mbpkg`，无需重启内核。进程监管器自动唤醒新版本，下一次请求也可按需唤醒。
3. 活动调用期间升级或回退会返回 HTTP 409 和 `ai_runtime_busy`。等待任务及审批结束后重试。主动停止进程或机器故障仍会中断在途调用。
4. 回退使用软件中心的出厂回退操作。请保留受信的工厂包。缺少基线时返回 `ai_runtime_seed_required`，保留已安装版本。若服务缺失，依赖它的调用失败，内核不会把请求转给普通应用或开发预览实例。
5. 新增宿主特权、改变计费语义或不兼容的私有接口升级需要配套修改内核。新引擎若需要新的二进制启动策略，也属于这一类。

## 独立验证

在仓库根目录准备好锁定依赖、已导出的 NuGet 包及已发布的内核和打包器后执行。原生验证需要 Linux 用户命名空间、Bubblewrap、Python 3、iproute2、procps、curl 和 jq。使用临时目录，不接触生产密钥。

```bash
export MISTYBERRY_STAGE_PARENT="$(mktemp -d)"
bash scripts/verify/verify-app.sh apps/system/ai-runtime/manifest.json
export MISTYBERRY_AI_RUNTIME_STAGE="$MISTYBERRY_STAGE_PARENT/ai-runtime"
bash scripts/verify/ai-runtime-native.sh
dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-build --filter 'FullyQualifiedName~AiCliStreamTurnTests|FullyQualifiedName~CompatibleChatAndFailure|FullyQualifiedName~EmbeddingsReserveBeforeDispatchAndReconcileOnRestart'
```

原生验证使用 Bubblewrap 隔离网络、进程与文件系统。在沙箱中用临时发布者签发工厂包，再用同一二进制生成下一补丁版本。通过实际管理 API 验证模型调用、热升级和回退，检查内核进程号不变且后台进程号分别改变。该测试仅使用回环模拟模型。若还保留了上一版候选目录，可将 `MISTYBERRY_AI_RUNTIME_BASELINE_STAGE` 指向旧的单包目录，再执行 `bash scripts/verify/ai-runtime-native.sh manual`。脚本会强制核对二进制不同、版本升高以及手动确认前尚未安装。

使用 `bash scripts/verify/ai-runtime-engines.sh` 验证真实 CLI。可用 `MISTYBERRY_CODEX_CLI` 与 `MISTYBERRY_AGY_CLI` 指向可信的独立原生可执行文件。脚本使用临时用户目录和回环网络，测试两端的 HTTP 及 stdio 目录、Codex 技能发现、ACP 初始化和托管项移除。它不执行实际模型任务。

新增引擎使用[断网联测](../../../docs/testing.md#新引擎离线联测)，验证真实 CLI 与 Runtime 的握手、托管资源、回环模型以及跨进程续接。Cursor 只验证未登录时的行为。

正式签发仍在受信发布环境执行，沿用 [系统包签发流程](../../../docs/packaging.md)。将 `MISTYBERRY_CANDIDATE_DIR` 指向暂存父目录，给 `apps/system/build-system-mbpkgs.sh` 传入既有签名密钥路径与空的输出目录，追加 `--only ai-runtime`。不要将测试密钥或测试归档用于生产。

使用[开发启动脚本](../../../scripts/dev/start-mistyberry.sh)联调时，工厂目录为 `.runtime/bin/system-packages`。首次启动前应放入包括本包在内的完整开发系统包集合，并确保开发实例信任相应的发布者。只放一个系统包会使桌面停止使用旧的回退目录。常规迭代直接在软件中心安装下一版本即可。
