using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Docker.Server;

/// <summary>
/// 保存单个作业的有界日志及一致的轮询游标
/// </summary>
/// <param name="owner">作业所属账号</param>
/// <param name="target">操作对象</param>
/// <param name="action">操作名称</param>
internal sealed class Job(long owner, string target, string action)
{
    /// <summary>
    /// 账号隔离标识
    /// </summary>
    internal long Owner { get; } = owner;

    /// <summary>
    /// 内核任务中心与本地轮询共用的标识
    /// </summary>
    internal string Id { get; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// 可展示且不包含编排内容的任务标题
    /// </summary>
    internal string Title { get; } = $"Docker {action} {target}";

    /// <summary>
    /// 项目或镜像标识
    /// </summary>
    internal string Target { get; } = target;

    /// <summary>
    /// 内核启动帧已发送的信号
    /// </summary>
    internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 日志和状态的同步锁
    /// </summary>
    private readonly Lock gate = new();

    /// <summary>
    /// 最近一批控制台输出
    /// </summary>
    private readonly Queue<JsonObject> lines = new();

    /// <summary>
    /// 后台作业开始执行的时间
    /// </summary>
    private readonly DateTimeOffset start = DateTimeOffset.UtcNow;

    /// <summary>
    /// 作业退出时记录的完成时间
    /// </summary>
    private DateTimeOffset? end;

    /// <summary>
    /// 上次分配的日志序号
    /// </summary>
    private int seq;

    /// <summary>
    /// 执行作业的子进程返回的退出状态
    /// </summary>
    private int? exit;

    /// <summary>
    /// 终态错误摘要
    /// </summary>
    private string? error;

    /// <summary>
    /// 指示作业是否已经结束, 不代表执行成功
    /// </summary>
    internal bool Done
    {
        get
        {
            lock (gate)
            {
                return exit.HasValue;
            }
        }
    }

    /// <summary>
    /// 按序追加有界输出
    /// </summary>
    /// <param name="text">文本内容</param>
    /// <param name="channel">输出通道</param>
    internal void Append(string text, string channel = "stdout")
    {
        lock (gate)
        {
            foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                lines.Enqueue(new JsonObject
                {
                    ["seq"] = ++seq, ["timestamp"] = DateTimeOffset.UtcNow.ToString("O"),
                    ["stream"] = channel, ["line"] = line[..Math.Min(line.Length, 2048)]
                });
                if (lines.Count > 512)
                {
                    lines.Dequeue();
                }
            }
        }
    }

    /// <summary>
    /// 设置作业终态
    /// </summary>
    /// <param name="code">错误码</param>
    /// <param name="message">状态说明</param>
    internal void Finish(int code, string? message)
    {
        lock (gate)
        {
            exit = code;
            end = DateTimeOffset.UtcNow;
            error = message;
        }
    }

    /// <summary>
    /// 复制指定游标之后的日志与当前状态
    /// </summary>
    /// <param name="after">已读序号</param>
    /// <returns>增量作业快照</returns>
    internal JsonObject Snapshot(int after)
    {
        lock (gate)
        {
            return new JsonObject
            {
                ["jobId"] = Id, ["target"] = Target, ["action"] = action, ["startedAt"] = start.ToString("O"),
                ["status"] = exit is null ? "running" : exit == 0 ? "succeeded" : "failed",
                ["completedAt"] = end?.ToString("O"), ["exitCode"] = exit, ["errorMessage"] = error, ["nextSeq"] = seq,
                ["logs"] = new JsonArray(lines.Where(x => x.Number("seq") > after).Select(x => x.DeepClone()).ToArray())
            };
        }
    }
}

/// <summary>
/// 管理后台拉取和编排任务并同步桌面任务中心
/// </summary>
/// <param name="sdk">内核能力客户端</param>
/// <param name="log">应用日志</param>
/// <param name="stopping">宿主停止令牌</param>
internal sealed class Jobs(IMistyBerryKernelSdkClient sdk, ILogger log, CancellationToken stopping)
{
    /// <summary>
    /// 控制并发数并限制已完成作业的驻留数量
    /// </summary>
    private readonly Dictionary<string, Job> jobs = new();

    /// <summary>
    /// 保护作业目录
    /// </summary>
    private readonly Lock gate = new();

    /// <summary>
    /// 只允许发起账号读取作业日志
    /// </summary>
    /// <param name="caller">网关注入的调用身份</param>
    /// <param name="id">资源标识</param>
    /// <param name="after">已读序号</param>
    /// <returns>作业快照</returns>
    internal JsonObject Snapshot(MistyBerryCallerIdentity caller, string id, int after)
    {
        lock (gate)
        {
            if (!jobs.TryGetValue(id, out var job) || job.Owner != caller.AccountId)
            {
                throw new KeyNotFoundException();
            }
            return job.Snapshot(after);
        }
    }

    /// <summary>
    /// 登记作业并在内核握手完成后返回初始状态
    /// </summary>
    /// <param name="caller">网关注入的调用身份</param>
    /// <param name="target">操作对象</param>
    /// <param name="action">操作名称</param>
    /// <param name="operation">携带显式追踪作用域客户端的后台执行函数</param>
    /// <returns>初始作业快照</returns>
    private async Task<JsonObject> Start(MistyBerryCallerIdentity caller, string target, string action,
        Func<IMistyBerryKernelSdkClient, Job, CancellationToken, Task<int>> operation)
    {
        var scopedSdk = sdk.WithCallerTrace(caller.TraceId);
        var job = new Job(caller.AccountId, target, action);
        lock (gate)
        {
            if (jobs.Values.Count(x => !x.Done) >= 8 || jobs.Values.Any(x => !x.Done && x.Target == target))
            {
                throw new MistyBerrySdkException(409, "job_busy", target);
            }
            if (jobs.Count >= 48)
            {
                jobs.Remove(jobs.Values.First(x => x.Done).Id);
            }
            jobs.Add(job.Id, job);
        }
        _ = Run(scopedSdk, caller, job, operation);
        await job.Started.Task;
        return job.Snapshot(0);
    }

    /// <summary>
    /// 同步进度到任务中心且不向任务摘要泄露控制台正文
    /// </summary>
    /// <param name="scopedSdk">绑定调用链路的内核能力客户端</param>
    /// <param name="job">后台作业</param>
    /// <param name="status">状态码</param>
    /// <param name="progress">进度百分比</param>
    /// <param name="message">状态说明</param>
    /// <returns>上报任务</returns>
    private async Task Report(IMistyBerryKernelSdkClient scopedSdk, Job job, string status, double? progress = null, string? message = null)
    {
        try
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            {
                await scopedSdk.UpsertTaskAsync(new(job.Id, job.Title, status, progress, message), timeout.Token);
            }
        }
        catch (Exception error)
        {
            log.LogWarning("Task {Id} update failed ({Type})", job.Id, error.GetType().Name);
        }
    }

    /// <summary>
    /// 独立于轮询请求处理作业超时和结果审计
    /// </summary>
    /// <param name="scopedSdk">绑定调用链路的内核能力客户端</param>
    /// <param name="caller">网关注入的调用身份</param>
    /// <param name="job">后台作业</param>
    /// <param name="operation">携带显式追踪作用域客户端的后台执行函数</param>
    /// <returns>后台运行任务</returns>
    private async Task Run(IMistyBerryKernelSdkClient scopedSdk, MistyBerryCallerIdentity caller, Job job,
        Func<IMistyBerryKernelSdkClient, Job, CancellationToken, Task<int>> operation)
    {
        var code = -1;
        string? message = null;
        try
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping))
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(30));
                await Report(scopedSdk, job, "running", 0);
                code = await operation(scopedSdk, job, timeout.Token);
                if (code != 0)
                {
                    message = $"Docker exit {code}";
                }
            }
        }
        catch (Exception error)
        {
            message = error switch
            {
                MistyBerrySdkException ex => ex.ErrorCode,
                OperationCanceledException => "docker_timeout",
                _ => "docker_job_failed"
            };
            job.Append(message, "system");
        }
        finally
        {
            job.Finish(code, message);
            job.Started.TrySetResult();
        }
        await Report(scopedSdk, job, code == 0 ? "completed" : "failed", code == 0 ? 100 : null, message);
        await Program.Audit(scopedSdk, log, caller, "job.finish", job.Title, code == 0 ? "success" : "failed");
    }

    /// <summary>
    /// 校验镜像引用并启动流式拉取
    /// </summary>
    /// <param name="caller">网关注入的调用身份</param>
    /// <param name="reference">镜像引用</param>
    /// <returns>拉取作业快照</returns>
    internal Task<JsonObject> Pull(MistyBerryCallerIdentity caller, string reference)
    {
        if (reference.Length is < 1 or > 256 || !char.IsAsciiLetterOrDigit(reference[0]) ||
            reference.Contains("..") || reference.Any(c => !char.IsAsciiLetterOrDigit(c) && !"._:/@-".Contains(c)))
        {
            throw new ArgumentException(nameof(reference));
        }
        return Start(caller, reference, "pull", Download);
    }

    /// <summary>
    /// 解码逐行镜像层进度和流内错误
    /// </summary>
    /// <param name="scopedSdk">绑定调用链路的内核能力客户端</param>
    /// <param name="job">后台作业</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拉取结果码</returns>
    private async Task<int> Download(IMistyBerryKernelSdkClient scopedSdk, Job job, CancellationToken ct)
    {
        job.Started.TrySetResult();
        var reference = job.Target;
        var split = reference.IndexOf('@');
        if (split < 0)
        {
            split = reference.LastIndexOf(':');
        }
        var tagged = split > reference.LastIndexOf('/');
        var image = tagged ? reference[..split] : reference;
        var tag = tagged ? reference[(split + 1)..] : "latest";
        var path = $"/images/create?fromImage={Uri.EscapeDataString(image)}&tag={Uri.EscapeDataString(tag)}";
        using (var response = await scopedSdk.OpenDockerStreamAsync(new("POST", path), ct))
        {
            using (var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct)))
            {
                var next = DateTimeOffset.MinValue;
                var received = false;
                while (await reader.ReadLineAsync(ct) is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }
                    var frame = JsonNode.Parse(line);
                    var error = frame.Text("error");
                    if (error.Length == 0)
                    {
                        error = (frame?["errorDetail"]).Text("message");
                    }
                    if (error.Length > 0)
                    {
                        job.Append(error, "stderr");
                        return 1;
                    }
                    received = true;
                    var status = frame.Text("status");
                    job.Append($"{frame.Text("id")} {status} {frame.Text("progress")}".Trim());
                    if (DateTimeOffset.UtcNow >= next)
                    {
                        var detail = frame?["progressDetail"];
                        var total = detail.Number("total");
                        await Report(scopedSdk, job, "running", total > 0 ? Math.Clamp(100d * (detail.Number("current") ?? 0) / total.Value, 0, 99) : null, status);
                        next = DateTimeOffset.UtcNow.AddSeconds(1);
                    }
                }
                return received ? 0 : 1;
            }
        }
    }

    /// <summary>
    /// 仅使用独立参数和受管路径执行编排操作
    /// </summary>
    /// <param name="caller">网关注入的调用身份</param>
    /// <param name="store">编排项目存储</param>
    /// <param name="name">项目名称</param>
    /// <param name="input">操作参数</param>
    /// <returns>编排作业快照</returns>
    internal Task<JsonObject> Compose(MistyBerryCallerIdentity caller, StackStore store, string name, JsonObject input)
    {
        var action = input.Text("action");
        if (action is not ("up" or "down" or "restart" or "pull" or "start" or "stop"))
        {
            throw new ArgumentException(nameof(action));
        }
        _ = store.Read(name);
        List<string> args = ["compose", "-p", name, "-f", "compose.yaml", action];
        if (action == "up")
        {
            args.Add("-d");
            if (input.Flag("forceRecreate"))
            {
                args.Add("--force-recreate");
            }
        }
        if (action is "up" or "down" && input.Flag("removeOrphans"))
        {
            args.Add("--remove-orphans");
        }
        return Start(caller, name, action, (scopedSdk, job, ct) => store.Run(name, stack =>
        {
            var request = new MistyBerrySdkHostExecRequest("docker", args, stack.Text("directory"), 1800, false);
            return KernelSocket.Compose(scopedSdk, request, job, ct);
        }));
    }
}
