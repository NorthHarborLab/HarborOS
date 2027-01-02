using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 只读模型清单, 仅信任构建时固定的权重与配套清单, 不接受客户端指定的来源或本机路径
/// </summary>
internal static class ModelCatalog
{
    /// <summary>
    /// 一个随包模型的固定权重与可选的配套权重布局文件
    /// </summary>
    /// <param name="Id">稳定模型标识</param>
    /// <param name="Name">模型名称</param>
    /// <param name="File">随包权重文件名</param>
    /// <param name="Size">权重字节数</param>
    /// <param name="Digest">权重摘要</param>
    /// <param name="ManifestSize">配套布局文件字节数</param>
    /// <param name="ManifestDigest">配套布局文件摘要</param>
    private sealed record Artifact(string Id, string Name, string File, int Size, string Digest,
        int ManifestSize = 0, string? ManifestDigest = null);

    /// <summary>
    /// 与打包脚本中锁定的 face-api 和 NudeNet 版本一一对应
    /// </summary>
    private static readonly Artifact[] BuiltIn =
    [
        new("tiny", "Tiny Face Detector", "tiny_face_detector_model.bin", 193321,
            "b7503ce7df31039b1c43316a9b865cab6a70dd748cc602d3fa28b551503c3871",
            3219, "5d1af4849ac48d5b985f4a9b16010c512353ddd6fcc63d50fd0bc9e9e64296e5"),
        new("ssd", "SSD MobileNet v1", "ssd_mobilenetv1_model.bin", 5616957,
            "2835640602d53718aa6ae9a42896327eaa21beefed056c218d32ca7d79e1e2f8",
            28233, "888f744dffbc84f5f060d1f8427d9742341943a2dfaaf9205d10029b7e7a2955"),
        new("landmark", "Face Landmark 68 Tiny", "face_landmark_68_tiny_model.bin", 77224,
            "b98e9f2f7da76f8a6dda9741a36ed485b224b889d552de2b2c1bb16217f67bfc",
            4806, "9a1a5dd19fd814fd5095c3cb58f8e0d3193b8c5b9a6715b30a69d559aea31ad4"),
        new("recognition", "Face Recognition", "face_recognition_model.bin", 6444032,
            "b413e420d6840b2775fba32008db6f3cddb07d485967fb42cfcf379c16a8c589",
            19615, "cbaffa501b0b9275a12b63357a6843e7e30c054e1c9151e1a5f879b26e32986b"),
        new("privacy", "NudeNet 320n", "320n.onnx", 12150158,
            "c15d8273adad2d0a92f014cc69ab2d6c311a06777a55545f2c4eb46f51911f0f")
    ];

    /// <summary>
    /// 限制并发读取模型清单的磁盘压力, 不占用推理进程
    /// </summary>
    private static readonly SemaphoreSlim Inspection = new(1);

    /// <summary>
    /// 逐流核对文件大小和摘要, 将异常映射为稳定的无路径状态
    /// </summary>
    /// <param name="path">服务端固定的制品路径</param>
    /// <param name="size">预期字节数</param>
    /// <param name="digest">可信内容摘要</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>已核实, 缺失, 损坏或无法读取</returns>
    internal static async Task<string> InspectAsync(string path, long size, string digest, CancellationToken ct)
    {
        try
        {
            var file = new FileInfo(path);
            if (file.LinkTarget != null)
            {
                return "invalid";
            }
            if (!file.Exists)
            {
                return "missing";
            }
            if (file.Length != size)
            {
                return "invalid";
            }
            await using var stream = file.OpenRead();
            var hash = await SHA256.HashDataAsync(stream, ct);
            return Convert.ToHexStringLower(hash) == digest ? "verified" : "invalid";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "unreadable";
        }
    }

    /// <summary>
    /// 仅在工作器独占期间复用本进程已核验的文件, 进程回收后缓存随进程对象失效
    /// </summary>
    private static readonly ConditionalWeakTable<Process, Dictionary<string, (long Size, long Modified, long Created, string Digest)>> Verified = new();

    /// <summary>
    /// 对每次请求核实文件属性和链接状态, 启动新进程或文件变化后重新读取完整摘要
    /// </summary>
    /// <param name="worker">当前独占的工作器, 空值强制逐字节校验</param>
    /// <param name="path">受信随包文件</param>
    /// <param name="size">白名单字节数</param>
    /// <param name="digest">白名单内容摘要</param>
    /// <param name="ct">取消信号</param>
    /// <returns>当前文件校验状态</returns>
    internal static async Task<string> InspectWorkerAsync(Process? worker, string path, long size, string digest, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (worker == null)
        {
            return await InspectAsync(path, size, digest, ct);
        }
        var cache = Verified.GetOrCreateValue(worker);
        var file = new FileInfo(path);
        if (!file.Exists || file.LinkTarget != null || file.Length != size)
        {
            cache.Remove(path);
            return "invalid";
        }
        var stamp = (file.Length, file.LastWriteTimeUtc.Ticks, file.CreationTimeUtc.Ticks, digest);
        if (cache.TryGetValue(path, out var previous) && previous == stamp)
        {
            return "verified";
        }
        cache.Remove(path);
        var status = await InspectAsync(path, size, digest, ct);
        file.Refresh();
        if (status != "verified" || !file.Exists || file.LinkTarget != null ||
            stamp != (file.Length, file.LastWriteTimeUtc.Ticks, file.CreationTimeUtc.Ticks, digest))
        {
            return "invalid";
        }
        cache[path] = stamp;
        return "verified";
    }

    /// <summary>
    /// 同时核对模型和运行时读取的权重布局文件
    /// </summary>
    /// <param name="directory">随包模型目录</param>
    /// <param name="model">应用认可的权重版本</param>
    /// <param name="ct">请求取消信号</param>
    /// <param name="worker">当前独占工作器, 前台查验时为空</param>
    /// <returns>两份文件共同决定的校验状态</returns>
    private static async Task<string> InspectBuiltInAsync(string directory, Artifact model, CancellationToken ct, Process? worker = null)
    {
        var status = await InspectWorkerAsync(worker, Path.Combine(directory, model.File), model.Size, model.Digest, ct);
        if (status != "verified" || model.ManifestDigest == null)
        {
            return status;
        }
        var manifest = Path.GetFileNameWithoutExtension(model.File) + "-weights_manifest.json";
        return await InspectWorkerAsync(worker, Path.Combine(directory, manifest), model.ManifestSize, model.ManifestDigest, ct);
    }

    /// <summary>
    /// 工作器首次加载前校验所选模型及全部依赖, 未知模型或校验失败时拒绝启动
    /// </summary>
    /// <param name="directory">受信任的服务端目录</param>
    /// <param name="kind">当前需要的检测器或隐私模型</param>
    /// <param name="ct">派发取消信号</param>
    /// <param name="worker">与本次加载绑定的独占工作器, 为空时不使用缓存</param>
    /// <returns>校验任务</returns>
    internal static async Task VerifyBuiltInAsync(string directory, string kind, CancellationToken ct, Process? worker = null)
    {
        if (kind is not ("tiny" or "ssd" or "privacy"))
        {
            throw new InvalidDataException();
        }
        foreach (var item in BuiltIn)
        {
            if ((item.Id == kind || kind != "privacy" && item.Id is "landmark" or "recognition") &&
                await InspectBuiltInAsync(directory, item, ct, worker) != "verified")
            {
                throw new InvalidDataException();
            }
        }
    }

    /// <summary>
    /// 构造适用于前台和受控查询的模型说明, 内存值为整组工作器的预算
    /// </summary>
    /// <param name="id">模型标识</param>
    /// <param name="name">模型名称</param>
    /// <param name="size">权重或可安装制品的大小</param>
    /// <param name="digest">制品摘要</param>
    /// <param name="status">最近一次本地校验结果</param>
    /// <param name="enabled">账号是否启用对应后台用途</param>
    /// <returns>不包含账号和路径的模型说明</returns>
    private static JsonObject Describe(string id, string name, int size, string digest, string status, bool enabled)
    {
        var clip = id == "clip";
        var privacy = id == "privacy";
        var capabilities = id switch
        {
            "privacy" => new JsonArray("privacy.nudity"),
            "clip" => new JsonArray("image.search", "image.classify"),
            "recognition" => new JsonArray("face.embedding"),
            "landmark" => new JsonArray("face.landmarks"),
            _ => new JsonArray("face.detect")
        };
        return new JsonObject
        {
            ["id"] = id, ["name"] = name, ["capabilities"] = capabilities,
            ["version"] = clip ? ClipModel.Revision : privacy ? "3.4.2" : "1.7.15",
            ["source"] = clip ? ClipModel.Repository + "/tree/" + ClipModel.Revision :
                privacy ? "https://pypi.org/project/nudenet/3.4.2/" : "https://www.npmjs.com/package/@vladmandic/face-api/v/1.7.15",
            ["delivery"] = clip ? "optional" : "bundled",
            ["sizeBytes"] = size, ["sha256"] = digest, ["runtime"] = clip || privacy ? "ONNX Runtime 1.22.0" : "face-api 1.7.15",
            ["license"] = clip ? null : privacy ? "AGPL-3.0" : "MIT",
            ["device"] = "cpu", ["cpuThreads"] = clip ? 2 : 1,
            ["memoryMiB"] = clip ? ClipModel.MemoryMiB : privacy ? PhotoModelWorkers.PrivacyMiB : PhotoModelWorkers.AnalysisMiB,
            ["status"] = status, ["installed"] = status == "verified", ["enabled"] = enabled,
            ["available"] = status == "verified", ["offset"] = 0L, ["downloading"] = false
        };
    }

    /// <summary>
    /// 从本机白名单和账号设置生成只读目录, 查询不会联网, 安装或修改分析选项
    /// </summary>
    /// <param name="store">当前相册私库</param>
    /// <param name="clip">账号隔离的中文图文制品管理器</param>
    /// <param name="account">当前已认证的账号</param>
    /// <param name="ct">请求取消信号</param>
    /// <param name="directory">隔离测试的受信任目录, 生产取程序所在目录</param>
    /// <returns>版本化的模型状态目录</returns>
    internal static async Task<JsonObject> ReadAsync(PhotoStore store, ClipModel clip, long account, CancellationToken ct,
        string? directory = null)
    {
        if (account <= 0)
        {
            throw new UnauthorizedAccessException();
        }
        await Inspection.WaitAsync(ct);
        try
        {
            var face = await store.FaceModelAsync(account, ct);
            var enabled = face["enabled"]!.GetValue<bool>();
            var detector = face["detector"]!.GetValue<string>();
            var privacy = ((await store.PrivacyOptionsAsync(account, ct))["flags"]!.GetValue<int>() & 1) != 0;
            var rows = new JsonArray();
            foreach (var item in BuiltIn)
            {
                var status = await InspectBuiltInAsync(directory ?? AppContext.BaseDirectory, item, ct);
                var selected = item.Id switch
                {
                    "privacy" => privacy,
                    "tiny" or "ssd" => enabled && item.Id == detector,
                    _ => enabled
                };
                var row = Describe(item.Id, item.Name, item.Size, item.Digest, status, selected);
                if (item.ManifestDigest != null)
                {
                    row["manifestSha256"] = item.ManifestDigest;
                    row["manifestSizeBytes"] = item.ManifestSize;
                }
                rows.Add((JsonNode)row);
            }
            var features = rows.Where(x => x!["id"]!.ToString() is "landmark" or "recognition")
                .All(x => x!["installed"]!.GetValue<bool>());
            foreach (var row in rows.Where(x => x!["id"]!.ToString() is "tiny" or "ssd"))
            {
                row!["available"] = features && row["installed"]!.GetValue<bool>();
            }
            var file = await clip.InspectArtifactAsync(account, ct);
            var semantic = Describe("clip", "Chinese CLIP ViT-B/16", ClipModel.Length, ClipModel.Model, file.Status,
                await store.SemanticGenerationAsync(account, ct) is not null);
            semantic["offset"] = file.Offset;
            semantic["downloading"] = file.Downloading;
            rows.Add((JsonNode)semantic);
            return new JsonObject { ["schemaVersion"] = 1, ["paused"] = face["paused"]!.DeepClone(), ["models"] = rows };
        }
        finally
        {
            Inspection.Release();
        }
    }
}

/// <summary>
/// 仅本人前台可查询相册模型状态, 不开放任意路径或远程来源
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 注册本机模型目录, 模型分片和启停操作继续通过原有图文接口完成
    /// </summary>
    /// <param name="app">当前相册服务</param>
    /// <param name="store">相册私库</param>
    /// <param name="clip">本机图文模型管理器</param>
    internal static void MapModels(WebApplication app, PhotoStore store, ClipModel clip)
    {
        app.MapGet("/models", async (HttpContext ctx, CancellationToken ct) =>
        {
            if (ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) || ctx.Request.QueryString.HasValue)
            {
                return Results.StatusCode(403);
            }
            return Results.Json(await ModelCatalog.ReadAsync(store, clip, Account(ctx), ct), PhotoJson.Default.JsonObject);
        });
    }
}
