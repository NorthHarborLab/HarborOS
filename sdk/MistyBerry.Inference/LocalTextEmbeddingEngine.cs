using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MistyBerry.Inference;

/// <summary>
/// 描述端侧通用 CPU 文本向量模型制品的清单元数据与冷启动自检参数
/// </summary>
/// <param name="ModelId">逻辑模型标识</param>
/// <param name="Version">制品版本号</param>
/// <param name="Entrypoint">位于模型目录内的固定可执行入口相对路径</param>
/// <param name="WeightsFile">位于模型目录内的权重文件相对路径</param>
/// <param name="WeightsSha256">期望的权重文件小写十六进制 SHA-256 摘要</param>
/// <param name="Dimension">期望输出向量维度</param>
/// <param name="MemoryMiB">单工作器预留内存 MiB</param>
/// <param name="ProbeInput">可选冷启动自检输入文本</param>
public sealed record LocalTextEmbeddingManifest(
    string ModelId,
    string Version,
    string Entrypoint,
    string WeightsFile,
    string WeightsSha256,
    int Dimension,
    int MemoryMiB = 256,
    string? ProbeInput = null);

/// <summary>
/// 描述本地文本向量工作器单批输入请求信封
/// </summary>
/// <param name="Texts">待嵌入文本列表</param>
internal sealed record LocalEmbeddingWorkerRequest(IReadOnlyList<string> Texts);

/// <summary>
/// 描述本地文本向量工作器单批输出响应信封
/// </summary>
/// <param name="Vectors">按输入顺序排列的浮点向量集合</param>
/// <param name="Tokens">工作器统计的输入词元数量</param>
internal sealed record LocalEmbeddingWorkerResponse(float[][] Vectors, int Tokens);

/// <summary>
/// 为本地 CPU 文本嵌入制品提供零反射源生成 JSON 序列化上下文
/// </summary>
[JsonSerializable(typeof(LocalTextEmbeddingManifest))]
[JsonSerializable(typeof(LocalEmbeddingWorkerRequest))]
[JsonSerializable(typeof(LocalEmbeddingWorkerResponse))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class LocalEmbeddingJsonContext : JsonSerializerContext;

/// <summary>
/// 描述本地 CPU 文本向量引擎校验或执行失败时抛出的异常
/// </summary>
/// <param name="errorCode">稳定机器错误码</param>
/// <param name="message">简短错误说明</param>
public sealed class LocalEmbeddingException(string errorCode, string message) : Exception(message)
{
    /// <summary>
    /// 获取稳定机器错误码
    /// </summary>
    public string ErrorCode { get; } = errorCode;
}

/// <summary>
/// 基于 CpuInferencePool 驱动离线 CPU 文本向量制品并执行 SHA-256 校验与冷启动探测
/// </summary>
/// <param name="pool">共享推理进程池</param>
public sealed class LocalTextEmbeddingEngine(CpuInferencePool pool)
{
    /// <summary>
    /// 缓存已完成权重哈希与冷启动向量自检的模型键, 避免每次调用重复校验大文件
    /// </summary>
    private readonly ConcurrentDictionary<string, LocalTextEmbeddingManifest> verifiedModels = new(StringComparer.Ordinal);

    /// <summary>
    /// 校验本地模型目录与清单完整性, 首次调用执行权重 SHA-256 与冷启动探针自检后生成向量
    /// </summary>
    /// <param name="modelDirectory">模型制品根目录</param>
    /// <param name="texts">待向量化的非空文本列表</param>
    /// <param name="accountId">归属账号标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>归一化后的向量数组与输入词元统计</returns>
    public async Task<(float[][] Vectors, int Tokens)> EmbedAsync(
        string modelDirectory,
        IReadOnlyList<string> texts,
        long accountId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Count == 0)
        {
            throw new ArgumentException("At least one input text is required", nameof(texts));
        }

        if (string.IsNullOrWhiteSpace(modelDirectory) || !Directory.Exists(modelDirectory))
        {
            throw new LocalEmbeddingException("local_embedding_model_missing", "Local embedding model directory not found");
        }

        var fullDir = Path.GetFullPath(modelDirectory);
        var manifestPath = Path.Combine(fullDir, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            throw new LocalEmbeddingException("local_embedding_model_missing", "Local embedding manifest.json not found");
        }

        LocalTextEmbeddingManifest manifest;
        try
        {
            var json = await File.ReadAllTextAsync(manifestPath, ct).ConfigureAwait(false);
            manifest = JsonSerializer.Deserialize(json, LocalEmbeddingJsonContext.Default.LocalTextEmbeddingManifest)
                ?? throw new LocalEmbeddingException("local_embedding_verification_failed", "Invalid embedding manifest");
        }
        catch (JsonException)
        {
            throw new LocalEmbeddingException("local_embedding_verification_failed", "Failed to parse embedding manifest");
        }

        ValidateManifestOrThrow(manifest);
        var entryPath = ResolveContainedFile(fullDir, manifest.Entrypoint, "local_embedding_model_missing");
        var weightsPath = ResolveContainedFile(fullDir, manifest.WeightsFile, "local_embedding_model_missing");
        var cacheKey = $"{fullDir}|{manifest.Version}|{manifest.WeightsSha256}";

        if (!verifiedModels.ContainsKey(cacheKey))
        {
            var actualHash = await ComputeSha256Async(weightsPath, ct).ConfigureAwait(false);
            if (!string.Equals(actualHash, manifest.WeightsSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new LocalEmbeddingException("local_embedding_verification_failed", "Model weights SHA-256 mismatch");
            }

            var probeText = string.IsNullOrWhiteSpace(manifest.ProbeInput) ? "mistyberry-embedding-probe" : manifest.ProbeInput.Trim();
            var (probeVectors, _) = await InvokeWorkerAsync(entryPath, manifest, [probeText], accountId, ct).ConfigureAwait(false);
            if (probeVectors.Length != 1)
            {
                throw new LocalEmbeddingException("local_embedding_verification_failed", "Cold-start probe returned invalid vector count");
            }

            ValidateVector(probeVectors[0], manifest.Dimension);
            verifiedModels.TryAdd(cacheKey, manifest);
        }

        return await InvokeWorkerAsync(entryPath, manifest, texts, accountId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 调用本地受控 CPU 工作器并严格校验输出维度, 有限性与 L2 范数
    /// </summary>
    /// <param name="entrypointPath">已校验位于模型目录内的入口脚本或可执行文件</param>
    /// <param name="manifest">模型清单</param>
    /// <param name="texts">待嵌入文本列表</param>
    /// <param name="accountId">归属账号标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>验证后的向量数组与输入词元总数</returns>
    private async Task<(float[][] Vectors, int Tokens)> InvokeWorkerAsync(
        string entrypointPath,
        LocalTextEmbeddingManifest manifest,
        IReadOnlyList<string> texts,
        long accountId,
        CancellationToken ct)
    {
        var reqJson = JsonSerializer.Serialize(
            new LocalEmbeddingWorkerRequest(texts),
            LocalEmbeddingJsonContext.Default.LocalEmbeddingWorkerRequest);
        var modelKey = $"embed:{manifest.ModelId}@{manifest.Version}";
        string replyLine;
        try
        {
            replyLine = await pool.ExecuteAsync<string>(
                Math.Max(1L, accountId),
                modelKey,
                Math.Clamp(manifest.MemoryMiB, 32, 2048),
                1,
                () => new ProcessStartInfo(entrypointPath)
                {
                    WorkingDirectory = Path.GetDirectoryName(entrypointPath) ?? Path.GetTempPath()
                },
                async (process, _, token) =>
                {
                    await process.StandardInput.WriteLineAsync(reqJson.AsMemory(), token).ConfigureAwait(false);
                    await process.StandardInput.FlushAsync(token).ConfigureAwait(false);
                    var line = await process.StandardOutput.ReadLineAsync(token).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        throw new InvalidDataException("Empty worker response");
                    }

                    return line;
                },
                ct).ConfigureAwait(false);
        }
        catch (InferenceResourceLimitException)
        {
            throw new LocalEmbeddingException("local_embedding_verification_failed", "Local embedding exceeded process tree memory limit");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or TimeoutException)
        {
            throw new LocalEmbeddingException("local_embedding_verification_failed", "Local embedding worker failed");
        }

        LocalEmbeddingWorkerResponse? response;
        try
        {
            response = JsonSerializer.Deserialize(replyLine, LocalEmbeddingJsonContext.Default.LocalEmbeddingWorkerResponse);
        }
        catch (JsonException)
        {
            throw new LocalEmbeddingException("local_embedding_verification_failed", "Local embedding worker returned invalid JSON");
        }

        if (response is null || response.Vectors is null || response.Vectors.Length != texts.Count)
        {
            throw new LocalEmbeddingException("local_embedding_verification_failed", "Local embedding worker returned invalid vector count");
        }

        foreach (var vector in response.Vectors)
        {
            ValidateVector(vector, manifest.Dimension);
        }

        var tokens = response.Tokens > 0
            ? response.Tokens
            : texts.Sum(t => Math.Max(1, Encoding.UTF8.GetByteCount(t) / 4));
        return (response.Vectors, tokens);
    }

    /// <summary>
    /// 校验向量维度匹配, 所有分量有限非全零且已完成 L2 单位归一化
    /// </summary>
    /// <param name="vector">待检查浮点向量</param>
    /// <param name="expectedDimension">清单声明的期望维度</param>
    private static void ValidateVector(float[]? vector, int expectedDimension)
    {
        if (vector is null || vector.Length != expectedDimension)
        {
            throw new LocalEmbeddingException("local_embedding_verification_failed", "Embedding dimension mismatch");
        }

        double normSq = 0;
        var hasNonZero = false;
        foreach (var v in vector)
        {
            if (!float.IsFinite(v))
            {
                throw new LocalEmbeddingException("local_embedding_verification_failed", "Embedding contains non-finite value");
            }

            if (v != 0f)
            {
                hasNonZero = true;
            }

            normSq += (double)v * v;
        }

        if (!hasNonZero)
        {
            throw new LocalEmbeddingException("local_embedding_verification_failed", "Embedding vector is all zeros");
        }

        var norm = Math.Sqrt(normSq);
        if (Math.Abs(norm - 1.0) > 1e-4)
        {
            throw new LocalEmbeddingException("local_embedding_verification_failed", "Embedding vector is not L2 normalized");
        }
    }

    /// <summary>
    /// 校验清单核心字段合法性
    /// </summary>
    /// <param name="manifest">待检查清单对象</param>
    private static void ValidateManifestOrThrow(LocalTextEmbeddingManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest.ModelId) ||
            string.IsNullOrWhiteSpace(manifest.Version) ||
            string.IsNullOrWhiteSpace(manifest.Entrypoint) ||
            string.IsNullOrWhiteSpace(manifest.WeightsFile) ||
            manifest.WeightsSha256 is not { Length: 64 } ||
            !manifest.WeightsSha256.All(char.IsAsciiHexDigit) ||
            manifest.Dimension is < 1 or > 16384)
        {
            throw new LocalEmbeddingException("local_embedding_verification_failed", "Invalid embedding manifest fields");
        }
    }

    /// <summary>
    /// 确保模型清单引用的入口和权重文件严格位于模型目录内且真实存在
    /// </summary>
    /// <param name="rootDir">规范化模型目录绝对路径</param>
    /// <param name="relativePath">清单中的相对路径</param>
    /// <param name="missingCode">文件缺失时抛出的错误码</param>
    /// <returns>绝对文件路径</returns>
    private static string ResolveContainedFile(string rootDir, string relativePath, string missingCode)
    {
        if (Path.IsPathRooted(relativePath) || relativePath.Contains("..", StringComparison.Ordinal))
        {
            throw new LocalEmbeddingException("local_embedding_verification_failed", "Manifest path escapes model directory");
        }

        var combined = Path.GetFullPath(Path.Combine(rootDir, relativePath));
        var normalizedRoot = rootDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(normalizedRoot, StringComparison.Ordinal))
        {
            throw new LocalEmbeddingException("local_embedding_verification_failed", "Manifest path escapes model directory");
        }

        if (!File.Exists(combined))
        {
            throw new LocalEmbeddingException(missingCode, "Referenced model file not found");
        }

        return combined;
    }

    /// <summary>
    /// 流式计算权重文件的小写十六进制 SHA-256 摘要
    /// </summary>
    /// <param name="filePath">权重文件绝对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>小写十六进制 SHA-256 字符串</returns>
    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }
}
