namespace MistyBerry.Terminal.Server;

/// <summary>
/// 按账号隔离后台文件传输和取消信号
/// </summary>
internal sealed class TransferQueue
{
    /// <summary>
    /// 任务执行状态
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="initial">初始快照</param>
    /// <param name="stop">应用停止信号</param>
    private sealed class Job(long owner, Transfer initial, CancellationToken stop)
    {
        /// <summary>
        /// 标识传输任务归属的用户账号
        /// </summary>
        internal long Owner { get; } = owner;

        /// <summary>
        /// 最新的不可变进度快照
        /// </summary>
        internal volatile Transfer Snapshot = initial;

        /// <summary>
        /// 任务专属取消源
        /// </summary>
        internal CancellationTokenSource Cancellation { get; } = CancellationTokenSource.CreateLinkedTokenSource(stop);
    }

    /// <summary>
    /// 按随机标识索引任务
    /// </summary>
    private readonly Dictionary<string, Job> jobs = [];

    /// <summary>
    /// 限制并发传输进程数
    /// </summary>
    private readonly SemaphoreSlim workers = new(4);

    /// <summary>
    /// 返回本账号的任务
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <returns>任务列表</returns>
    internal Transfers List(long owner)
    {
        lock (jobs)
        {
            return new(jobs.Values.Where(j => j.Owner == owner).Select(j => j.Snapshot)
                .OrderByDescending(j => j.CreatedAt).ToArray());
        }
    }

    /// <summary>
    /// 取消尚未完成的任务
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">任务标识</param>
    /// <returns>最终或取消中的状态</returns>
    internal Transfer Cancel(long owner, string id)
    {
        lock (jobs)
        {
            if (!jobs.TryGetValue(id, out var job) || job.Owner != owner)
            {
                throw new Fault(404, "not_found");
            }
            if (job.Snapshot.Status is "queued" or "running")
            {
                job.Cancellation.Cancel();
                job.Snapshot = job.Snapshot with { Status = "cancelled", UpdatedAt = DateTimeOffset.UtcNow };
            }
            return job.Snapshot;
        }
    }

    /// <summary>
    /// 校验路径并排队
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="target">文件视图</param>
    /// <param name="input">传输请求</param>
    /// <param name="english">英文提示</param>
    /// <param name="stop">应用停止信号</param>
    /// <returns>初始快照</returns>
    internal Transfer Start(long owner, Target target, TransferInput input, bool english, CancellationToken stop)
    {
        var local = target.Local.Resolve(input.LocalPath);
        var remote = target.Resolve(input.RemotePath);
        if (input.Direction is not ("upload" or "download") || target.Remote == null &&
            (Local.Within(local, remote) || Local.Within(remote, local)))
        {
            throw new ArgumentException();
        }
        var now = DateTimeOffset.UtcNow;
        var initial = new Transfer(Guid.NewGuid().ToString("N"), input.HostId, target.Name,
            input.Direction, local, remote, "queued", now, now, FilesTotal: 0);
        lock (jobs)
        {
            var owned = jobs.Values.Where(j => j.Owner == owner).OrderBy(j => j.Snapshot.CreatedAt).ToList();
            if (owned.Count >= 100)
            {
                var old = owned.FirstOrDefault(j => j.Snapshot.Status is "completed" or "failed" or "cancelled")
                    ?? throw new Fault(429, "queue_full");
                jobs.Remove(old.Snapshot.Id);
            }
            var job = new Job(owner, initial, stop);
            jobs.Add(initial.Id, job);
            _ = Task.Run(() => Execute(job, target, input, english));
        }
        return initial;
    }

    /// <summary>
    /// 运行后台任务并记录最终状态
    /// </summary>
    /// <param name="job">传输作业</param>
    /// <param name="target">文件视图</param>
    /// <param name="input">传输请求</param>
    /// <param name="english">英文提示</param>
    /// <returns>后台任务</returns>
    private async Task Execute(Job job, Target target, TransferInput input, bool english)
    {
        var ct = job.Cancellation.Token;
        string? error = null;
        try
        {
            await workers.WaitAsync(ct);
            try
            {
                lock (jobs)
                {
                    ct.ThrowIfCancellationRequested();
                    job.Snapshot = job.Snapshot with { Status = "running", UpdatedAt = DateTimeOffset.UtcNow };
                }
                await Copy(job, target, input, job.Snapshot.LocalPath, job.Snapshot.RemotePath, ct);
            }
            finally
            {
                workers.Release();
            }
        }
        catch (Exception e)
        {
            error = Fault.Describe(e, english).Body.Message;
        }
        finally
        {
            lock (jobs)
            {
                job.Snapshot = job.Snapshot with
                {
                    Status = ct.IsCancellationRequested ? "cancelled" : error == null ? "completed" : "failed",
                    Error = ct.IsCancellationRequested ? null : error,
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                job.Cancellation.Dispose();
            }
        }
    }

    /// <summary>
    /// 不跟随链接地读取本地条目
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <returns>目录项</returns>
    private static Entry? Stat(string path)
    {
        if (!Path.Exists(path))
        {
            return null;
        }
        return Local.Describe(Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path));
    }

    /// <summary>
    /// 递归传输普通目录与文件, 拒绝符号链接
    /// </summary>
    /// <param name="job">任务</param>
    /// <param name="target">文件视图</param>
    /// <param name="input">传输选项</param>
    /// <param name="local">本地文件</param>
    /// <param name="remote">对端文件</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>复制任务</returns>
    private static async Task Copy(Job job, Target target, TransferInput input, string local, string remote, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var upload = input.Direction == "upload";
        var sftp = target.Remote;
        var here = Stat(target.Local.Resolve(local));
        var there = sftp == null ? Stat(target.Local.Resolve(remote)) : await sftp.Find(remote, ct);
        var source = (upload ? here : there) ?? throw new FileNotFoundException();
        var dest = upload ? there : here;
        if (source.IsSymlink || dest?.IsSymlink == true)
        {
            throw new UnauthorizedAccessException();
        }
        if (dest != null && (dest.Kind != source.Kind || !input.Overwrite && !input.Resume))
        {
            throw new Fault(409, "sftp_file_conflict");
        }
        if (source.Kind == "directory")
        {
            if (dest == null)
            {
                if (upload && sftp != null)
                {
                    await sftp.Run("mkdir " + Sftp.Quote(remote), ct);
                }
                else
                {
                    Directory.CreateDirectory(upload ? remote : local);
                }
            }
            var children = !upload && sftp != null ? await sftp.List(remote, ct)
                : target.Local.List("local", source.FullPath);
            if (children.CurrentPath != source.FullPath)
            {
                throw new UnauthorizedAccessException();
            }
            foreach (var child in children.Items)
            {
                await Copy(job, target, input, Path.Join(local, child.Name), Path.Join(remote, child.Name), ct);
            }
            return;
        }

        var resume = input.Resume && !input.Overwrite && dest != null;
        var offset = resume ? dest!.SizeBytes : 0;
        if (resume && offset >= source.SizeBytes)
        {
            throw new Fault(409, "sftp_file_conflict");
        }
        var prior = job.Snapshot;
        job.Snapshot = prior with
        {
            FilesTotal = prior.FilesTotal + 1, TotalBytes = prior.TotalBytes + source.SizeBytes,
            ResumedFromBytes = prior.ResumedFromBytes + offset, UpdatedAt = DateTimeOffset.UtcNow
        };
        if (sftp != null)
        {
            var command = upload ? "put" : "get";
            await sftp.Run((resume ? "re" : "") + command + " " + Sftp.Quote(source.FullPath) + " " +
                Sftp.Quote(upload ? remote : local), ct);
        }
        else
        {
            await using var reader = File.OpenRead(source.FullPath);
            await using var writer = new FileStream(upload ? remote : local,
                resume ? FileMode.Append : input.Overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write);
            reader.Position = offset;
            var buffer = new byte[81920];
            while (true)
            {
                var count = await reader.ReadAsync(buffer, ct);
                if (count == 0)
                {
                    break;
                }
                await writer.WriteAsync(buffer.AsMemory(0, count), ct);
                var timestamp = DateTimeOffset.UtcNow;
                if (timestamp - job.Snapshot.UpdatedAt >= TimeSpan.FromMilliseconds(250))
                {
                    job.Snapshot = job.Snapshot with
                    {
                        TransferredBytes = prior.TransferredBytes + reader.Position,
                        UpdatedAt = timestamp
                    };
                }
            }
        }
        var now = DateTimeOffset.UtcNow;
        var bytes = prior.TransferredBytes + source.SizeBytes;
        job.Snapshot = job.Snapshot with
        {
            TransferredBytes = bytes, FilesCompleted = prior.FilesCompleted + 1, UpdatedAt = now,
            SpeedBytesPerSec = (long)((bytes - job.Snapshot.ResumedFromBytes) / Math.Max(0.001, (now - prior.CreatedAt).TotalSeconds))
        };
    }
}
