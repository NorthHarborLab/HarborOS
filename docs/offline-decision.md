# 中文偏好范围离线分类

[ADR 0047](adr/0047-offline-decision.md) 定义可选的 `local.scope-zh`。它只在「仅本轮」「项目偏好」「待确认」之间提出建议。输入「这次用英文」可以选中「仅本轮」，无需逐字匹配。不应据此自动修改设置、记忆、权限或执行工具。

## 模型和运行环境

| 版本 | ONNX 计算 | 用途 |
| --- | --- | --- |
| [1](../scripts/decision/scope-1.json) | FP32 MatMul | 原始权重，对比和回退 |
| [2](../scripts/decision/scope-2.json) | UINT8 输入，INT8 权重，INT32 累加后还原比例 | 量化版，须单独选择 |

两个版本都在 CPU 单线程运行，使用本仓[合成中文训练集和导出脚本](../scripts/decision/train.py)，分发遵守[仓库许可](../LICENSE)。没有使用用户数据。模型包记录目标平台、指令集、分词器、标签顺序、用途、输入长度、校准阈值和权重。[制品清单](../scripts/decision/models.sha256)和内核固定摘要同时约束完整模型。只有训练和重新导出需要 Python 3.12、NumPy 2.3.5、ONNX 1.17.0 和 protobuf 5.29.5。

每个字符和相邻双字符按是否出现编码，另加偏置。三个独立逻辑回归分类头一次输出三个分数。工作器检查输出形状、类型及有限范围。当前校准要求最高分至少 0.85，第二高分严格小于 0.05。分数不作为正确率或操作授权。部分明确的否定、二选一表达提前拒判。模型、词表、标签、规则或用途变动须重新校准，新制品使用新版本，禁止覆盖已发布版本。

## 离线导入

仅适用 Linux x86-64、SSE2、可用的 Bubblewrap 非特权命名空间、系统 Node.js 22 及 glibc 运行库。已验证 Ubuntu 26.04、Node.js 22.22.1。需有 `/usr/bin/node`、`/usr/bin/bwrap`、`/usr/lib64`。准备以下两个原始 npm 压缩包，不要解压或重新打包。可复用相册准备过的缓存，导入不读取图片，也不安装相册。来源及固定 SHA-256 见[导入脚本](../scripts/decision/import.sh)和[相册运行库准备脚本](../apps/mistyberry-photos/worker/stage-privacy.sh)。

| 本地文件名 | 原始归档 |
| --- | --- |
| `onnxruntime-node` | [onnxruntime-node 1.22.0](https://registry.npmjs.org/onnxruntime-node/-/onnxruntime-node-1.22.0.tgz) |
| `onnxruntime-common` | [onnxruntime-common 1.22.0](https://registry.npmjs.org/onnxruntime-common/-/onnxruntime-common-1.22.0.tgz) |

在仓库根目录执行。以下示例只在临时目录准备测试制品。导入脚本要求两个绝对路径，拒绝替换已有目标，在目标旁建临时目录，验证摘要、形状与固定正反例后再改名。归档来自受信源，摘要校验不能替代来源审查。

```bash
cache="${XDG_CACHE_HOME:-$HOME/.cache}/mistyberry-photos/0.6"
work=$(mktemp -d)
bash scripts/decision/import.sh "$cache" "$work/decision-models"
```

正式启用时先按[部署手册](deployment.md)准备回退点。由管理员将已核对的目录放到内核 `MistyBerry:DataDirectory` 下的 `decision-models`，确保仅管理员可写、服务可读。目录含两个模型、工作器、运行库和许可声明。内核启动时才注册这两个版本，未导入时继续使用原有渠道。导入和运行都不会联网下载。启用后复核服务身份能启动沙箱。

1. 在「AI 配置 → 能力路由」选择当前账号、`ai-playground`、`decision`、`playground`。首选 `decision/local/local.scope-zh/2`，费用上限 0，关闭线上和委托，提权保存。仅在允许自动退回原版时，添加 `decision/local/local.scope-zh/1` 作为备用。
2. 在「AI 测试 → 路由试验」选择「这次用英文」。预览不派发，运行返回 `once`。到「调用与用量 → 路由记录」核对调用 ID、实际版本、耗时、位置和零费用。
3. 需要规则回退时选择 `decision/local/local.exact/1`，同一句将拒判。停用策略后返回 `no_route`。停用全部相关策略、移出模型目录并重启内核即可移除渠道。保留历史账本。

## 调用范围与故障

[候选 SDK](sdk.md#候选路由) 无需升级。普通应用使用 `decision` 和 `preference-scope`，由管理员按应用和账号授权，保留 `LocalOnly=true` 和 `MaximumUsd=0`。候选 ID 由应用指定，标签为上述三个中文标签的无重复子集。查询上限为 128 个 Unicode 码点。标签不支持、首选项缺失、标签重复、输入过长或证据不足时拒判，不截断比较。空集不派发。主脑的 `card-order` 使用原有独立策略。管理端会按渠道可选的 `purposes` 过滤用途。

工作器只接收单条短查询并返回一个分类字节。进程池清空宿主环境，禁网沙箱只读挂载 Node、系统库、受信运行库、工作器和当前模型，无法访问主脑私库。一次只允许一个租约，按账号与版本隔离，空闲约 110 秒后回收。工作器组 RSS 限额 160 MiB，按进程树采样，不能保证瞬时峰值绝不超过限额。后台批次由调用方分割，遇到抢占时保存已完成进度，重新核权后再调度，工作器不自主重发。

| 观察结果 | 处理 |
| --- | --- |
| `weights_missing`、`weights_invalid` | 检查已选版本和完整摘要。只会在派发前考虑策略允许的其他版本 |
| `cpu_runtime_missing`、`unsupported_isa`、`unsupported_purpose` | 检查运行环境、目标平台和用途，不能关闭沙箱绕过 |
| `pressure`、`timeout`、`cpu_worker_failed` | 保留原行为。检查负载、前台抢占、时限或进程退出。已派发的本地失败保留零费记录 |
| `revoked`、`expired` | 丢弃结果，不按旧授权交付。已结算的记录保留 |

## 复测

先在根目录执行 `dotnet restore MistyBerry.slnx --locked-mode`。在每台受测主机上分别运行以下命令。脚本验证原始归档、创建临时模型目录、启动真实禁网工作器，记录处理器与运行环境，结束后删除临时目录。需保留控制台输出。本轮第二组按约定使用同机单个逻辑 CPU，不能代表低功耗实机的功耗、热限制或时延。下方第二条命令要求当前进程允许在逻辑 CPU 4 上运行，其他主机应按可用编号调整。

```bash
bash scripts/decision/verify.sh "$cache"
DOTNET_PROCESSOR_COUNT=1 taskset -c 4 bash scripts/decision/verify.sh "$cache"
```

[专项用例](../scripts/verify/CpuDecisionIntegration.cs)用隔离内核和真实 SDK 套接字验证核权、零费结算、撤权、版本切换、损坏回退、停用、超时和前台抢占。36 条回归样本与 24 条独立复核样本分别统计。正确数包括正确拒判，错误采纳指选中错误标签或在反例上作出选择。冷、热请求用毫秒记录 P50/P95。每轮进程池峰值按所有已运行版本累计。前台同时记录读取策略接口的额外耗时和原有固定计算任务的 P95 变化。固定任务按 30 组空闲和抢占对照验收，接口读数单独列出。

浏览器复测按[候选路由验收](testing.md#候选路由验收)准备三款前端和临时端口。将其中的内核联调命令替换为以下命令。取消 `MISTYBERRY_DECISION_STAGE` 可单独复核原规则的拒判路径。

```bash
MISTYBERRY_DECISION_STAGE="$work/decision-models" MISTYBERRY_ROUTING_BROWSER=1 \
  dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore --filter FullyQualifiedName~CandidateRoutingBrowser
```
