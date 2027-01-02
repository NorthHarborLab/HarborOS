using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 用隔离的本机管道和合成样本验证模型工作器复用边界
/// </summary>
public sealed class PhotoModelWorkersTests : IDisposable
{
    /// <summary>
    /// 每个测试独占的脚本目录及同步标记
    /// </summary>
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();

    /// <summary>
    /// 使用生产帧协议运行轻量脚本, 测试进程不依赖下载的模型
    /// </summary>
    public PhotoModelWorkersTests()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "frames.mjs"), Path.Combine(root.FullName, "frames.mjs"));
        const string worker = """
            import { serve } from "./frames.mjs";
            import { writeFileSync } from "node:fs";
            let requests = 0;
            if (process.argv[2] !== "--serve") process.exit(1);
            await serve(5 * 1024 * 1024, async (frame, flags) => {
              if (frame[0] === 1) await new Promise(resolve => setTimeout(resolve, 100));
              if (frame[0] === 2) {
                writeFileSync("busy-" + frame[1], String(process.pid));
                await new Promise(resolve => setTimeout(resolve, 30000));
              }
              if (frame[0] === 3 || frame[0] === 4) {
                const reply = Buffer.alloc(10);
                reply.writeUInt32LE(frame[0] === 3 ? 2 : 131073);
                reply.writeUInt32LE(frame[0] === 3 ? 0 : 2, 4);
                reply.write("{}", 8);
                writeFileSync(1, reply);
              }
              if (frame[0] === 5) process.exit(1);
              return { pid: process.pid, requests: ++requests, flags, score: 0, scene: "night",
                faces: [], length: frame.length, end: frame.at(-1) };
            });
            """;
        File.WriteAllText(Path.Combine(root.FullName, "analyze.mjs"), worker);
        File.WriteAllText(Path.Combine(root.FullName, "privacy.mjs"), worker);
    }

    /// <summary>
    /// 同账号同模型的多帧重用进程, 模型类别及账号切换时隔离, 大帧能跨管道分片
    /// </summary>
    /// <returns>单帧请求与应答的验证任务</returns>
    [Fact]
    public async Task SessionsRespectOwnerModelAndFrameBoundaries()
    {
        using var workers = new PhotoModelWorkers(root.FullName);
        var sample = new byte[4 * MediaEngine.Chunk + 128];
        sample[^1] = 73;
        var large = await workers.AnalyzeAsync(1, 14, true, sample, default);
        var small = await workers.AnalyzeAsync(1, 2, false, new byte[] { 0 }, default);
        var privacy = await workers.PrivacyAsync(1, new byte[] { 0 }, default);
        var next = await workers.AnalyzeAsync(2, 2, false, new byte[] { 0 }, default);
        Assert.Equal(30, large["flags"]!.GetValue<int>());
        Assert.Equal(2, small["flags"]!.GetValue<int>());
        Assert.Equal(0, privacy["flags"]!.GetValue<int>());
        Assert.Equal(sample.Length, large["length"]!.GetValue<int>());
        Assert.Equal(73, large["end"]!.GetValue<int>());
        Assert.Equal(1, small["length"]!.GetValue<int>());
        Assert.Equal(0, small["end"]!.GetValue<int>());
        Assert.Equal(large["pid"]!.ToString(), small["pid"]!.ToString());
        Assert.Equal(2, small["requests"]!.GetValue<int>());
        Assert.NotEqual(large["pid"]!.ToString(), privacy["pid"]!.ToString());
        Assert.NotEqual(large["pid"]!.ToString(), next["pid"]!.ToString());
        Assert.Equal(1, next["requests"]!.GetValue<int>());
    }

    /// <summary>
    /// 四路媒体并发时同一模型独立占用两个位置, 其他请求排队后复用
    /// </summary>
    /// <returns>并发限制及应答匹配验证任务</returns>
    [Fact]
    public async Task ParallelFramesUseAtMostTwoProcesses()
    {
        using var workers = new PhotoModelWorkers(root.FullName);
        var replies = await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
            workers.PrivacyAsync(1, new byte[] { 1, (byte)i }, default)));
        Assert.Equal(2, replies.Select(row => row["pid"]!.ToString()).Distinct().Count());
        Assert.Equal(Enumerable.Range(0, 4), replies.Select(row => row["end"]!.GetValue<int>()));
    }

    /// <summary>
    /// 取消已进入推理的请求时终止子进程并为后续帧启动新会话
    /// </summary>
    /// <returns>取消后重建验证任务</returns>
    [Fact]
    public async Task CancellationDropsBlockedWorker()
    {
        using var workers = new PhotoModelWorkers(root.FullName);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var first = await workers.PrivacyAsync(1, new byte[] { 0 }, cancel.Token);
        var pending = workers.PrivacyAsync(1, new byte[] { 2, 0 }, cancel.Token);
        while (!File.Exists(Path.Combine(root.FullName, "busy-0")))
        {
            await Task.Delay(10, cancel.Token);
        }
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        var next = await workers.PrivacyAsync(1, new byte[] { 0 }, default);
        Assert.NotEqual(first["pid"]!.ToString(), next["pid"]!.ToString());
    }

    /// <summary>
    /// 服务退出同时取消已占用的两条管道和未取得位置的任务
    /// </summary>
    /// <returns>关停与等待队列清理的验证任务</returns>
    [Fact]
    public async Task ShutdownInterruptsActiveAndQueuedRequests()
    {
        using var workers = new PhotoModelWorkers(root.FullName);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var pending = Enumerable.Range(0, 3).Select(i =>
            workers.PrivacyAsync(1, new byte[] { 2, (byte)i }, timeout.Token)).ToArray();
        while (root.GetFiles("busy-*").Length < 2)
        {
            await Task.Delay(10, timeout.Token);
        }
        workers.Dispose();
        foreach (var task in pending)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        }
        Assert.Equal(2, root.GetFiles("busy-*").Length);
    }

    /// <summary>
    /// 错序, 超长回复和提前退出均丢弃独占会话
    /// </summary>
    /// <param name="mode">模拟错误类型</param>
    /// <returns>协议拒绝及重建验证任务</returns>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task InvalidReplyCannotReachAnotherFrame(int mode)
    {
        using var workers = new PhotoModelWorkers(root.FullName);
        var first = await workers.PrivacyAsync(1, new byte[] { 0 }, default);
        var broken = workers.PrivacyAsync(1, new byte[] { (byte)mode }, default);
        if (mode == 5)
        {
            await Assert.ThrowsAnyAsync<IOException>(() => broken);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => broken);
        }
        var next = await workers.PrivacyAsync(1, new byte[] { 0 }, default);
        Assert.NotEqual(first["pid"]!.ToString(), next["pid"]!.ToString());
    }

    /// <summary>
    /// 在创建进程之前拒绝过大的样本和未声明的推理位
    /// </summary>
    /// <returns>输入边界验证任务</returns>
    [Fact]
    public async Task InvalidFramesFailBeforeDispatch()
    {
        using var workers = new PhotoModelWorkers(root.FullName);
        await Assert.ThrowsAsync<InvalidDataException>(() => workers.PrivacyAsync(1, new byte[320 * 320 * 3 + 81], default));
        await Assert.ThrowsAsync<InvalidDataException>(() => workers.AnalyzeAsync(1, 14, false, new byte[4 * MediaEngine.Chunk + 129], default));
        await Assert.ThrowsAsync<InvalidDataException>(() => workers.AnalyzeAsync(1, 64, false, new byte[] { 0 }, default));
        await Assert.ThrowsAsync<InvalidDataException>(() => workers.PrivacyAsync(0, new byte[] { 0 }, default));
    }

    /// <summary>
    /// 删除当前用例创建的隔离文件
    /// </summary>
    public void Dispose()
    {
        root.Delete(true);
    }

    /// <summary>
    /// 在实际模型进程协议下区分首次启动和同账号复用
    /// </summary>
    /// <returns>模型计时和计数检查</returns>
    [Fact]
    public async Task MeasuresWorkerStartsAndReuse()
    {
        var metrics = new MediaMetrics();
        using var workers = new PhotoModelWorkers(root.FullName);
        using (metrics.Begin(new RenderJob(1, "a", "version", 128), Environment.TickCount64))
        {
            await workers.PrivacyAsync(1, new byte[] { 0 }, default);
            await workers.PrivacyAsync(1, new byte[] { 0 }, default);
        }
        var row = metrics.Snapshot(1, false)["privacy"]!;
        Assert.Equal(1, row["modelStarts"]!.GetValue<double>());
        Assert.Equal(1, row["modelReuses"]!.GetValue<double>());
        Assert.True(row["inferenceMs"]!.GetValue<double>() > 0);
        Assert.True(row["modelQueueMs"]!.GetValue<double>() >= 0);
    }
}
