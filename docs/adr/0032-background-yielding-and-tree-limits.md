# 0032 后台活跃期抢占退让与进程树资源硬限制

状态: 采纳。补充 [0022 后台资源调度与前台让位](0022-resource-scheduling.md) 与 [0023 本机模型目录与推理进程](0023-cpu-inference.md)。

## 背景和约束

在 `TidalBenchmarks` 七组隔离压力复测中, 停发与在途退出均达标, 但 CPU 高负载, 节电, 过热和内存阻塞四组前台耗时增幅仍超过 10%。原因在于除显式前台通知外, 其余压力信号仅按 250 毫秒间隔轮询, 短前台任务在下一次采样到来前仍与后台争抢 CPU。

另一方面, `CpuInferencePool` 仅按标称常数预留内存, Node `--max-old-space-size` 无法约束 ONNX 原生内存池, `MediaEngine` 中的 `ffmpeg`, `ffprobe`, `tesseract` 短时子进程游离在进程池预算外, 且 `mistyberry-photos` 清单尚未声明 `maxMemoryMb`, `cpuQuotaPercent`, `maxTasks` 与低优调度权重。无 systemd 时回退 `prlimit --as` 会误杀使用虚拟地址映射的 .NET/Node/ONNX 进程。

## 备选方案与决定

1. **活跃期监控退让与分段计时**
   - `TidalGateOptions` 新增可选 `ActiveMonitorInterval` 与 `LowerBackgroundThreadPriority` (默认开启), 保持原位置构造兼容。
   - 显式指定 `PollInterval` 时严格沿用调用方间隔以保证测试确定性; 未显式指定时, 空闲等待仍为 250 毫秒, 活跃工作监控采用 2 毫秒 (注入采样) 或 20 毫秒 (直读 Linux 文件且在 100 毫秒窗口内复用温度与 PSI 采样)。
   - 新增 `TidalPreemptionTiming` 记录检测时刻, 信号停发延迟与退出延迟。
2. **应用进程树 cgroup v2 硬限制**
   - `MistyBerry.AppSdk` 升级至 `0.2.0-dev.5`, `MistyBerryAppBackendSpec` 末尾追加可选 `MaxTasks` 与 `LowPriorityCpuWeight`。
   - `AppProcessSupervisor` 在 systemd scope 可用时配置 `CPUQuota`, `MemoryHigh`, `MemoryMax`, `MemorySwapMax=0`, `TasksMax`, `CPUWeight` 与 `IOWeight`; 不可用时移除 `prlimit --as`, 回退为 `nice -n 10` 软降权并注入 `MISTYBERRY_RESOURCE_QUOTA_MODE` 与 `MISTYBERRY_MAX_MEMORY_MB`。
3. **进程树真实 RSS 采样与统一短进程纳管**
   - `MistyBerry.Inference` 升级至 `0.1.0-dev.3`, 新增 `ProcessTreeResourceMonitor` 通过 Linux `/proc/{pid}/task/*/children` 与 `/proc/{pid}/statm` 统计整棵进程树 RSS 与子进程数。
   - `CpuInferencePool` 新增 `ExecuteTransientCommandAsync` 纳管 `ffmpeg`, `ffprobe`, `tesseract` 与临时脚本进程, 默认注入 `OMP_THREAD_LIMIT=1` 和 `ORT_DISABLE_MEMORY_ARENA=1`, 支持 `nice -n 10` 降权, 达到硬上限 90% 时驱逐空闲会话, 仍超限时抛出 `InferenceResourceLimitException` 供上层保留断点暂停。
   - `mistyberry-photos` 升级至 `0.8.1`, 声明 `maxMemoryMb: 1536`, `cpuQuotaPercent: 200`, `maxTasks: 96`, `lowPriorityCpuWeight: 25`, 并将后台解码/OCR 接入共享池。

## 影响与验证

仅变更 `MistyBerry.HostBridge`, `MistyBerry.AppSdk`, `MistyBerry.Inference`, `MistyBerry.Kernel` 及 `mistyberry-photos`, 不影响其他应用的锁文件。通过 `TidalBenchmarks` 七组压力基准, `TidalSchedulingTests`, `IsolationCgroupAndCleanroomTests` 和相册进程池测试验证。可按组件独立回退, 无需破坏用户数据。
