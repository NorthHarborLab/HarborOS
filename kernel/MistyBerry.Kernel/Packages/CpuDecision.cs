using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Text;
using MistyBerry.HostBridge;
using MistyBerry.Inference;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 在两个版本间共享单工作器配额, 只统计工作器进程树, 不把其他内核子进程混入限额
/// </summary>
internal sealed class CpuDecisionWorkers : IDisposable
{
    /// <summary>
    /// 整组驻留量上限, 单位 MiB
    /// </summary>
    private const int MemoryMiB = 160;

    /// <summary>
    /// 当前沙箱根进程, 生命周期由进程池持有
    /// </summary>
    private volatile Process? current;

    /// <summary>
    /// 忙时立即退让, 防止核权后的请求在其他账号的冷启动后排队
    /// </summary>
    private int busy;

    /// <summary>
    /// 按账号及不可变渠道复用, 取消销毁整棵树, 空闲自动释放
    /// </summary>
    internal CpuInferencePool Pool { get; }

    /// <summary>
    /// 限制全局并发为一, 避免两个版本同时装载
    /// </summary>
    public CpuDecisionWorkers()
    {
        Pool = new CpuInferencePool(1, MemoryMiB, MemoryMiB, Sample);
    }

    /// <summary>
    /// 获取仍由池持有的进程及后代的实时内存
    /// </summary>
    /// <returns>进程退出或被回收时返回零</returns>
    private ProcessTreeMemorySample Sample()
    {
        try
        {
            if (current is { HasExited: false } process)
            {
                return ProcessTreeResourceMonitor.SampleProcessTree(process.Id);
            }
        }
        catch (InvalidOperationException)
        {
            // 上一个租约可能刚被其他账号的请求淘汰
        }
        return new(0, 0);
    }

    /// <summary>
    /// 交付前及冷启动期间复查进程树内存, 超限时由池销毁会话
    /// </summary>
    private void CheckMemory()
    {
        if (Pool.GetDiagnostics().CurrentTreeRssBytes >= MemoryMiB * 1024L * 1024L)
        {
            throw new InferenceResourceLimitException("decision_memory");
        }
    }

    /// <summary>
    /// 逐条交换有界文本与单字节标签, 不向子进程传递账号或应用元数据
    /// </summary>
    /// <param name="account">内核核验的租约账号</param>
    /// <param name="key">通道与版本</param>
    /// <param name="start">固定的禁网启动命令</param>
    /// <param name="query">长度已验证的查询</param>
    /// <param name="ct">截止或抢占信号</param>
    /// <returns>零表示拒判, 一至三为固定分类头</returns>
    internal async Task<byte> ClassifyAsync(long account, string key, Func<ProcessStartInfo> start, string query, CancellationToken ct)
    {
        if (Interlocked.Exchange(ref busy, 1) != 0)
        {
            throw new InferenceResourceLimitException("decision_busy");
        }
        try
        {
            return await Pool.ExecuteAsync(account, key, MemoryMiB, 1, start,
                (process, _, token) => ExchangeAsync(process, query, token), ct);
        }
        finally
        {
            Volatile.Write(ref busy, 0);
        }
    }

    /// <summary>
    /// 最多读取一个分类字节, 冷启动期间每四十毫秒复核驻留量
    /// </summary>
    /// <param name="process">进程池当前租约</param>
    /// <param name="query">本次核权的短查询</param>
    /// <param name="token">取消时由池终止整棵进程树</param>
    /// <returns>固定范围内的标签下标或零</returns>
    private async Task<byte> ExchangeAsync(Process process, string query, CancellationToken token)
    {
        current = process;
        // 仅用于独立 PID 命名空间且启用了 die-with-parent 的沙箱
        // 先终止沙箱监护进程, 避免前台抢占时由进程池同步枚举整机进程
        using var stop = token.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit(50);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // 进程已退出或信号未送达时仍由池执行原有整树清理
            }
        });
        var frame = Convert.ToBase64String(Encoding.UTF8.GetBytes(query));
        await process.StandardInput.WriteLineAsync(frame.AsMemory(), token);
        await process.StandardInput.FlushAsync(token);
        var result = new byte[1];
        var read = process.StandardOutput.BaseStream.ReadExactlyAsync(result, token).AsTask();
        while (!read.IsCompleted)
        {
            await Task.WhenAny(read, Task.Delay(40, token));
            token.ThrowIfCancellationRequested();
            CheckMemory();
        }
        await read;
        CheckMemory();
        return result[0] <= 3 ? result[0] : throw new InvalidDataException();
    }

    /// <summary>
    /// 服务停止时取消在途请求并回收空闲进程
    /// </summary>
    public void Dispose() => Pool.Dispose();
}

/// <summary>
/// 固定中文偏好范围模型, 不读取私库, 不允许下载, 未命中时不改投其他模型
/// </summary>
/// <param name="directory">由宿主管理员离线导入的独立目录</param>
/// <param name="version">固定权重版本</param>
/// <param name="workers">跨版本共享的账号隔离进程池</param>
/// <param name="gate">支持前台抢占的资源门控</param>
internal sealed class CpuDecisionAdapter(string directory, string version, CpuDecisionWorkers workers, ITidalExecutionGate gate)
    : IAiCandidateAdapter
{
    /// <summary>
    /// 本仓训练产物的完整摘要, 覆盖词表, 校准阈值, 标签顺序及权重
    /// </summary>
    private readonly string digest = version switch
    {
        "1" => "9978103cfb620a4359e540dae1b50107e3b5cbf134afa902d2fa10f37f8736e4",
        "2" => "7665dcfb4d7db56e2eff26d19b3dafcc32dd6d1ea2eaaa72b106cd148c7e37cf",
        _ => throw new ArgumentOutOfRangeException(nameof(version))
    };

    /// <summary>
    /// 标签序号只在当前候选集合内解析, 不把模型输出当作对象编号
    /// </summary>
    private static readonly string[] Labels = ["仅本轮", "项目偏好", "待确认"];

    /// <summary>
    /// 管理员显式绑定版本, 单次渠道费用恒为零
    /// </summary>
    public AiCandidateChannel Channel { get; } = new("local.scope-zh", version, "decision", "local", 0, "call",
        Purposes: ["playground", "preference-scope"]);

    /// <summary>
    /// 每次派发前重新校验, 已缓存的进程不能掩盖删除或篡改
    /// </summary>
    public bool Available => UnavailableReason() is null;

    /// <summary>
    /// 只允许读取短小的常规制品, 使用内置摘要而非同目录声明
    /// </summary>
    /// <param name="name">固定相对文件名</param>
    /// <param name="expected">摘要十六进制</param>
    /// <returns>制品是否完整</returns>
    private bool Matches(string name, string expected)
    {
        var file = new FileInfo(Path.Combine(directory, name));
        if (!file.Exists || file.LinkTarget is not null || file.Length is <= 0 or > 65536)
        {
            return false;
        }
        using var stream = file.OpenRead();
        return Convert.ToHexStringLower(SHA256.HashData(stream)) == expected;
    }

    /// <summary>
    /// 区分平台, 隔离环境和权重故障, 不暴露绝对路径
    /// </summary>
    /// <returns>空值表示可以申请算力</returns>
    public string? UnavailableReason()
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64 || !Sse2.IsSupported)
        {
            return "unsupported_isa";
        }
        try
        {
            var name = $"scope-{Channel.Version}.json";
            if (!File.Exists(Path.Combine(directory, name)))
            {
                return "weights_missing";
            }
            if (!Matches(name, digest))
            {
                return "weights_invalid";
            }
            return File.Exists("/usr/bin/bwrap") && File.Exists("/usr/bin/node") &&
                File.Exists(Path.Combine(directory, "ort/dist/index.js")) &&
                Matches("worker.mjs", "27323cbd8f0e5d15ac714686bfc8f2c10065da64f8d6d4d259cb644aefd66502")
                ? null : "cpu_runtime_missing";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "weights_invalid";
        }
    }

    /// <summary>
    /// 构造独立网络和进程命名空间, 只挂载系统运行库及受信制品, 不挂载宿主数据目录
    /// </summary>
    /// <returns>由进程池清空环境并降低优先级的命令</returns>
    private ProcessStartInfo Start()
    {
        var info = new ProcessStartInfo("/usr/bin/bwrap");
        string[] args = ["--unshare-all", "--new-session", "--die-with-parent", "--cap-drop", "ALL",
            "--ro-bind", "/usr/lib", "/usr/lib", "--ro-bind", "/usr/lib64", "/usr/lib64",
            "--ro-bind", "/usr/bin/node", "/usr/bin/node", "--ro-bind-try", "/usr/share/nodejs", "/usr/share/nodejs",
            "--symlink", "nodejs", "/usr/share/node_modules", "--symlink", "usr/lib", "/lib", "--symlink", "usr/lib64", "/lib64",
            "--proc", "/proc", "--dev", "/dev", "--ro-bind", Path.Combine(directory, "ort"), "/model/ort",
            "--ro-bind", Path.Combine(directory, "worker.mjs"), "/model/worker.mjs",
            "--ro-bind", Path.Combine(directory, $"scope-{Channel.Version}.json"), "/weights",
            "--chdir", "/model", "--", "/usr/bin/node", "--max-old-space-size=48", "/model/worker.mjs",
            Channel.Version, digest];
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }
        return info;
    }

    /// <summary>
    /// 完整比较固定标签, 对未知或重复标签, 缺少首选和低置信度结果拒判
    /// </summary>
    /// <param name="input">已核权的短文本与全部候选</param>
    /// <param name="ct">调用取消和超时信号</param>
    /// <returns>原集合唯一编号或零费拒判</returns>
    public async Task<CandidateReceipt> InvokeAsync(CandidateInput input, CancellationToken ct)
    {
        if (input.Query.EnumerateRunes().Count() > 128 || input.Candidates.Any(c => !Labels.Contains(c.Label)) ||
            input.Candidates.DistinctBy(c => c.Label).Count() != input.Candidates.Length)
        {
            return new([], true, 0);
        }
        byte selected = 0;
        var completed = await gate.RunPreemptibleAsync(async token =>
        {
            selected = await workers.ClassifyAsync(input.LocalAccount, Channel.Key, Start, input.Query, token);
        }, ct);
        if (!completed)
        {
            throw new InferenceResourceLimitException("decision_pressure");
        }
        var match = selected == 0 ? null : input.Candidates.SingleOrDefault(c => c.Label == Labels[selected - 1]);
        return match is null ? new([], true, 0) : new([match.Id], false, 0);
    }
}
