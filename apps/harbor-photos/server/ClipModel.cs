using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Harbor.Photos.Server;

/// <summary>
/// 管理用户下载或导入的固定词表与权重, 串行运行一个限时的本机 CPU 工作器
/// </summary>
/// <param name="root">应用私有数据根</param>
internal sealed partial class ClipModel(string root) : IDisposable
{
    /// <summary>
    /// 固定版本的词表与量化模型顺序拼接后的内容摘要
    /// </summary>
    internal const string Model = "bd75faefa22160d592a6de6edb8c7f8f9eaa2460bf1faa490cc5885dbafb5ed8";

    /// <summary>
    /// 完整模型文件字节数, 同时限制未完成导入的账号占用
    /// </summary>
    internal const int Length = 190951944;

    /// <summary>
    /// 线上与离线交付共用的最小续传单位, 单位为字节
    /// </summary>
    private const int PartSize = 131072;

    /// <summary>
    /// 模型切换, 文件提交和推理共用的互斥门
    /// </summary>
    private readonly SemaphoreSlim gate = new(1);

    /// <summary>
    /// 当前占用模型的工作器, 空闲两分钟后自行退出
    /// </summary>
    private Process? worker;

    /// <summary>
    /// 工作器所属账号, 更换账号前必须释放旧会话
    /// </summary>
    private long owner;

    /// <summary>
    /// 构造仅依赖当前身份与固定摘要的私有文件名
    /// </summary>
    /// <param name="account">内核认证的账号编号</param>
    /// <returns>本机私库内的路径</returns>
    private string Location(long account) => Path.Combine(root, $"clip-{account}-{Model}");

    /// <summary>
    /// 已经成功校验并发布的本地模型才允许开启
    /// </summary>
    /// <param name="account">当前用户</param>
    /// <returns>完整文件是否存在</returns>
    internal bool Installed(long account) => new FileInfo(Location(account)) is { Exists: true, Length: Length };

    /// <summary>
    /// 仅从完整分片恢复, 校验中断时重新接收末片并校验整个模型
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <returns>已暂存字节数</returns>
    internal long Offset(long account)
    {
        var part = new FileInfo(Location(account) + ".part");
        return part.Exists ? Math.Min(part.Length, Length - 1) / PartSize * PartSize : 0;
    }

    /// <summary>
    /// 按顺序附加有限分片, 完整校验前不能交给运行时
    /// </summary>
    /// <param name="account">已认证账号</param>
    /// <param name="offset">预期续传位置</param>
    /// <param name="data">单片二进制数据</param>
    /// <param name="ct">取消信号</param>
    /// <returns>下次应提交的偏移量</returns>
    internal async Task<long> AppendAsync(long account, long offset, byte[] data, CancellationToken ct)
    {
        if (offset < 0 || offset >= Length || offset % PartSize != 0 || data.Length != Math.Min(PartSize, Length - offset))
        {
            throw new InvalidDataException();
        }
        await gate.WaitAsync(ct);
        try
        {
            if (downloads.Contains(account) || Installed(account) || offset != Offset(account))
            {
                throw new InvalidDataException();
            }
            return await WriteBatchAsync(account, offset, data, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 在模型门内写入已确认位置的连续分片, 仅在完整摘要通过后原子发布
    /// </summary>
    /// <param name="account">已认证账号</param>
    /// <param name="offset">已核对的续传字节位置</param>
    /// <param name="data">单次本地分片或已完整接收的下载批次</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>本次写入后的字节位置</returns>
    private async Task<long> WriteBatchAsync(long account, long offset, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        var file = Location(account);
        var partial = file + ".part";
        await using (var output = new FileStream(partial, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
        {
            output.SetLength(offset);
            output.Position = offset;
            await output.WriteAsync(data, ct);
        }
        var next = offset + data.Length;
        if (next == Length)
        {
            byte[] digest;
            await using (var input = File.OpenRead(partial))
            {
                digest = await SHA256.HashDataAsync(input, ct);
            }
            if (Convert.ToHexStringLower(digest) != Model)
            {
                File.Delete(partial);
                throw new InvalidDataException();
            }
            File.Move(partial, file, true);
        }
        return next;
    }

    /// <summary>
    /// 停用时清理代次和特征, 清除断点时仅删除暂存文件, 避免旧窗口误删已安装模型
    /// </summary>
    /// <param name="account">操作账号</param>
    /// <param name="store">当前图库</param>
    /// <param name="action">启用, 停用, 移除或仅清除断点</param>
    /// <param name="ct">取消信号</param>
    /// <returns>状态更新任务</returns>
    internal async Task ConfigureAsync(long account, PhotoStore store, string action, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (downloads.Contains(account))
            {
                throw new InvalidDataException();
            }
            if (action == "discard")
            {
                File.Delete(Location(account) + ".part");
                return;
            }
            var enable = action == "enable";
            if (enable)
            {
                if (!Installed(account))
                {
                    throw new InvalidDataException();
                }
                await EncodeAsync(account, new JsonObject { ["query"] = "一张照片" }, ct);
            }
            await store.ConfigureSemanticAsync(account, enable, ct);
            if (!enable && owner == account)
            {
                Release();
            }
            if (action == "remove")
            {
                File.Delete(Location(account));
                File.Delete(Location(account) + ".part");
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 将文本或缩放后的 RGB 帧经标准输入发送, 不传文件路径与个人元数据
    /// </summary>
    /// <param name="account">本次任务账号</param>
    /// <param name="input">已限制长度的推理请求</param>
    /// <param name="ct">调度停止或前台取消信号</param>
    /// <returns>模型生成的单位向量和可选的图像类别</returns>
    private async Task<(float[] Vector, int? Category)> EncodeAsync(long account, JsonObject input, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        try
        {
            if (worker is null || worker.HasExited || owner != account)
            {
                Release();
                var start = new ProcessStartInfo("node")
                {
                    WorkingDirectory = AppContext.BaseDirectory,
                    RedirectStandardInput = true, RedirectStandardOutput = true,
                    RedirectStandardError = true, UseShellExecute = false,
                    ArgumentList = { "semantic.mjs", Location(account) }
                };
                start.Environment.Clear();
                start.Environment["PATH"] = "/usr/bin:/bin";
                worker = Process.Start(start) ?? throw new InvalidDataException();
                worker.BeginErrorReadLine();
                owner = account;
            }
            await worker.StandardInput.WriteLineAsync(input.ToJsonString().AsMemory(), token);
            await worker.StandardInput.FlushAsync(token);
            var line = await worker.StandardOutput.ReadLineAsync(token);
            if (line is not { Length: > 0 and < 32768 } || JsonNode.Parse(line) is not JsonObject row ||
                row["vector"] is not JsonArray { Count: 512 } features)
            {
                throw new InvalidDataException();
            }
            var vector = features.Select(x => x!.GetValue<float>()).ToArray();
            if (vector.Any(x => !float.IsFinite(x)) || vector.Sum(x => x * x) is < 0.99f or > 1.01f)
            {
                throw new InvalidDataException();
            }
            return (vector, row["category"]?.GetValue<int>());
        }
        catch
        {
            Release();
            throw;
        }
    }

    /// <summary>
    /// 等待独占推理会话后再次核验用途, 不允许陈旧请求重启已停用模型
    /// </summary>
    /// <param name="store">授权代次持有方</param>
    /// <param name="account">调用账号</param>
    /// <param name="generation">当前模型代次</param>
    /// <param name="input">文本或像素</param>
    /// <param name="ct">中断信号</param>
    /// <returns>已核验的 512 维结果与可选类别</returns>
    internal async Task<(float[] Vector, int? Category)> RunAsync(PhotoStore store, long account, long generation, JsonObject input, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (await store.SemanticGenerationAsync(account, ct) != generation)
            {
                throw new UnauthorizedAccessException();
            }
            return await EncodeAsync(account, input, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 终止当前会话并释放子进程管道
    /// </summary>
    private void Release()
    {
        if (worker is null)
        {
            return;
        }
        try
        {
            if (!worker.HasExited)
            {
                worker.Kill(true);
            }
        }
        catch (InvalidOperationException)
        {
            // 空闲工作器恰好自行退出
        }
        worker.Dispose();
        worker = null;
        owner = 0;
    }

    /// <summary>
    /// 应用停止后释放独占会话和互斥门
    /// </summary>
    public void Dispose()
    {
        Release();
        gate.Dispose();
    }
}
