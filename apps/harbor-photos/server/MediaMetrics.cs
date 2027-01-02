using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 只保留最近活动账号的分阶段累计值, 不保存文件标识或识别内容
/// </summary>
internal sealed class MediaMetrics
{
    /// <summary>
    /// 各异步工作项独立持有的计时上下文, 前台预览没有上下文
    /// </summary>
    private static readonly AsyncLocal<Attempt?> Current = new();

    /// <summary>
    /// 活跃账号的固定分类计数, 所有读写均在同一把锁内完成
    /// </summary>
    private readonly Dictionary<long, (JsonObject Stages, Pause Manual)> accounts = [];

    /// <summary>
    /// 主机整体验证许可的连续拒绝区间, 不包含在途账号或任务信息
    /// </summary>
    private readonly Pause gate = new();

    /// <summary>
    /// 在应用内共享的临时退让状态, 进程退出后清零
    /// </summary>
    internal MediaSchedule Schedule { get; } = new();

    /// <summary>
    /// 可选进程池诊断回调, 用于向设置页公开真实进程树内存和硬上限驱逐统计
    /// </summary>
    internal Func<MistyBerry.Inference.CpuInferencePoolDiagnostics>? PoolDiagnostics { get; set; }

    /// <summary>
    /// 只用于本次运行中比较重复派发的随机密钥, 不跨进程保存
    /// </summary>
    private readonly byte[] runKey = RandomNumberGenerator.GetBytes(32);

    /// <summary>
    /// 有界窗口内的匿名任务代号和是否已成功提交, 不保留任何媒体标识
    /// </summary>
    private readonly Dictionary<Guid, bool> recent = [];

    /// <summary>
    /// 按首次出现顺序淘汰匿名代号
    /// </summary>
    private readonly Queue<Guid> order = new();

    /// <summary>
    /// 对连续的暂停采样去重并在恢复时累计完整区间
    /// </summary>
    private sealed class Pause
    {
        /// <summary>
        /// 当前阻塞区间的起始时间
        /// </summary>
        private long? since;

        /// <summary>
        /// 已结束区间的累计毫秒数
        /// </summary>
        private long elapsed;

        /// <summary>
        /// 观察到的独立暂停次数
        /// </summary>
        private long count;

        /// <summary>
        /// 按单调时钟切换暂停状态
        /// </summary>
        /// <param name="paused">本次是否处于暂停状态</param>
        internal void Update(bool paused)
        {
            if (paused && since is null)
            {
                count++;
                since = Environment.TickCount64;
            }
            else if (!paused && since is long tick)
            {
                elapsed += Environment.TickCount64 - tick;
                since = null;
            }
        }

        /// <summary>
        /// 把尚未结束的暂停也计入本次查询
        /// </summary>
        /// <returns>暂停次数和总时长</returns>
        internal JsonObject Snapshot() => new()
        {
            ["count"] = count,
            ["ms"] = elapsed + (since is long tick ? Environment.TickCount64 - tick : 0),
            ["active"] = since.HasValue
        };
    }

    /// <summary>
    /// 记录主机调度许可拒绝区间, 具体压力类别由内核保留
    /// </summary>
    /// <param name="allowed">最近一次微批是否获准运行</param>
    /// <param name="renewalMs">重新申请并复核授权所需的毫秒数</param>
    internal void Gate(bool allowed, long renewalMs = 0)
    {
        Schedule.Observe(allowed && renewalMs < 150);
        lock (accounts)
        {
            gate.Update(!allowed);
        }
    }

    /// <summary>
    /// 在锁内取得固定容量的账号统计项
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <returns>本账号的分阶段统计与手动暂停计时</returns>
    private (JsonObject Stages, Pause Manual) Owner(long account)
    {
        if (!accounts.TryGetValue(account, out var owner))
        {
            if (accounts.Count >= 128)
            {
                accounts.Remove(accounts.Keys.First());
            }
            accounts[account] = owner = (new JsonObject(), new Pause());
        }
        return owner;
    }

    /// <summary>
    /// 按当前任务的阶段登记一次模型启动或复用
    /// </summary>
    /// <param name="reused">是否复用了已有模型进程</param>
    /// <param name="poolSize">该用途单账号进程上限, 一次性命令为零</param>
    internal static void Model(bool reused, int poolSize = 0)
    {
        Current.Value?.Add(reused ? "modelReuses" : "modelStarts");
        if (!reused && poolSize > 0)
        {
            Current.Value?.PooledStart(poolSize);
        }
    }

    /// <summary>
    /// 仅在写事务实际接收结果时计入成功
    /// </summary>
    /// <param name="accepted">授权和版本复核后是否提交结果</param>
    internal static void Commit(bool accepted) => Current.Value?.Add(accepted ? "committed" : "rejected");

    /// <summary>
    /// 记录受限后台操作成功或中断前花费的时间
    /// </summary>
    /// <param name="name">编译期固定的时间字段</param>
    /// <returns>当前阶段的计时作用域, 前台调用返回空</returns>
    internal static IDisposable? Time(string name) => Current.Value is { } attempt ? new Timer(attempt, name) : null;

    /// <summary>
    /// 为当前账号建立一次后台阶段的统计范围
    /// </summary>
    /// <param name="job">已取得许可的媒体阶段</param>
    /// <param name="started">开始请求微批许可的单调毫秒数</param>
    /// <returns>生命周期与任务一致的统计上下文</returns>
    internal Attempt Begin(RenderJob job, long started)
    {
        var stage = job.Flags switch
        {
            128 => "privacy", 1 => "thumbnail", 256 => "semantic", 64 => "ocr",
            _ when (job.Flags & 14) != 0 => "classification", _ => "details"
        };
        var input = Encoding.UTF8.GetBytes($"{job.Account}:{job.Source}:{job.Key}:{job.Flags}:{job.Revision}");
        var id = new Guid(HMACSHA256.HashData(runKey, input).AsSpan(0, 16));
        var attempt = new Attempt(this, job.Account, stage, id);
        lock (accounts)
        {
            if (recent.TryGetValue(id, out var committed))
            {
                attempt.Add("repeatedAttempts");
                if (committed)
                {
                    attempt.Add("repeatedCommitted");
                }
            }
            else
            {
                if (order.Count >= 4096)
                {
                    recent.Remove(order.Dequeue());
                }
                recent.Add(id, false);
                order.Enqueue(id);
            }
        }
        Current.Value = attempt;
        attempt.Add("queueMs", Environment.TickCount64 - started);
        return attempt;
    }

    /// <summary>
    /// 独立复制本账号的计数供设置接口使用
    /// </summary>
    /// <param name="account">经验证的设置拥有者</param>
    /// <param name="paused">该账号当前手动暂停选项</param>
    /// <returns>不含其他账号及任何媒体标识的统计值</returns>
    internal JsonObject Snapshot(long account, bool paused)
    {
        lock (accounts)
        {
            var (stages, manual) = Owner(account);
            manual.Update(paused);
            var snapshot = stages.DeepClone().AsObject();
            snapshot["manualPause"] = manual.Snapshot();
            snapshot["permitPause"] = gate.Snapshot();
            snapshot["concurrencyCeiling"] = Schedule.Limit;
            if (PoolDiagnostics?.Invoke() is { } diag)
            {
                snapshot["peakTreeRssBytes"] = diag.PeakTreeRssBytes;
                snapshot["currentTreeRssBytes"] = diag.CurrentTreeRssBytes;
                snapshot["hardTreeLimitMiB"] = diag.HardTreeLimitMiB;
                snapshot["quotaMode"] = diag.QuotaMode;
                snapshot["overLimitEvictions"] = diag.OverLimitEvictions;
            }
            return snapshot;
        }
    }

    /// <summary>
    /// 限定在一次后台工作内的计时器
    /// </summary>
    /// <param name="attempt">所属任务</param>
    /// <param name="name">固定指标名</param>
    private sealed class Timer(Attempt attempt, string name) : IDisposable
    {
        /// <summary>
        /// 当前操作开始时刻
        /// </summary>
        private readonly long start = Stopwatch.GetTimestamp();

        /// <summary>
        /// 合并本次计时, 包含取消前的有效耗时
        /// </summary>
        public void Dispose() => attempt.Add(name, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    /// <summary>
    /// 单次调度持有的局部计数, 只在工作退出后合并
    /// </summary>
    /// <param name="metrics">当前私库的计数器</param>
    /// <param name="account">本次索引的账号</param>
    /// <param name="stage">工作阶段</param>
    /// <param name="id">仅本次进程可比较的临时代号</param>
    internal sealed class Attempt(MediaMetrics metrics, long account, string stage, Guid id) : IDisposable
    {
        /// <summary>
        /// 该阶段进入处理时的单调时钟
        /// </summary>
        private readonly long start = Stopwatch.GetTimestamp();

        /// <summary>
        /// 不含任何原始输入的工作计数
        /// </summary>
        private readonly Dictionary<string, double> values = [];

        /// <summary>
        /// 当前阶段常驻模型可同时运行的最大实例数
        /// </summary>
        private int modelCapacity;

        /// <summary>
        /// 将常驻实例启动与单次命令区分, 仅超过初始槽位数的部分可确定为重启
        /// </summary>
        /// <param name="poolSize">当前用途的单账号进程上限</param>
        internal void PooledStart(int poolSize)
        {
            modelCapacity = poolSize;
            Add("pooledStarts");
        }

        /// <summary>
        /// 累计一个固定名称的指标
        /// </summary>
        /// <param name="name">指标名称</param>
        /// <param name="value">增加的数量或毫秒数</param>
        internal void Add(string name, double value = 1)
        {
            lock (values)
            {
                values[name] = values.GetValueOrDefault(name) + value;
            }
        }

        /// <summary>
        /// 记录与渲染并发的续期等待, 包括超时或被拒绝的请求
        /// </summary>
        /// <param name="milliseconds">本次申请和复核的总毫秒数</param>
        internal void Renewal(long milliseconds)
        {
            Add("renewals");
            Add("renewalMs", milliseconds);
            if (milliseconds >= 150)
            {
                Add("slowRenewals");
            }
        }

        /// <summary>
        /// 清理上下文并把本次工作计入一个账号的一个阶段
        /// </summary>
        public void Dispose()
        {
            Current.Value = null;
            Add("attempts");
            Add("workMs", Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            lock (metrics.accounts)
            {
                if (values.ContainsKey("committed") && metrics.recent.ContainsKey(id))
                {
                    metrics.recent[id] = true;
                }
                var owner = metrics.Owner(account).Stages;
                var result = (owner[stage] ??= new JsonObject()).AsObject();
                foreach (var (name, amount) in values)
                {
                    result[name] = (result[name]?.GetValue<double>() ?? 0) + amount;
                }
                if (modelCapacity > 0)
                {
                    result["modelRestartsMin"] = Math.Max(0, result["pooledStarts"]!.GetValue<double>() - modelCapacity);
                }
            }
        }
    }
}
