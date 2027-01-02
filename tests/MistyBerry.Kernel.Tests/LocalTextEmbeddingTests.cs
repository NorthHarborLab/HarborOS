using MistyBerry.Inference;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证端侧 CPU 文本向量引擎在真实中文 ONNX 制品与隔离桩下的完整性及语义区分能力
/// </summary>
public sealed class LocalTextEmbeddingTests
{
    /// <summary>
    /// 宿主默认部署的 bge-small-zh-v1.5 制品目录
    /// </summary>
    private const string DefaultModelDir = "/var/lib/mistyberry-os/models/bge-small-zh-v1.5";

    /// <summary>
    /// 验证真实 bge-small-zh-v1.5 模型输出 512 维单位向量且中文语义相似度显著区分无关主题
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task RealChineseOnnxEmbeddingProducesNormalizedSemanticVectors()
    {
        if (!File.Exists(Path.Combine(DefaultModelDir, "manifest.json")))
        {
            return;
        }

        using var pool = new CpuInferencePool(maxProcesses: 1, memoryMiB: 512, hardTreeMemoryLimitMiB: 1024);
        var engine = new LocalTextEmbeddingEngine(pool);
        var (vectors, tokens) = await engine.EmbedAsync(
            DefaultModelDir,
            ["家庭夏日海边旅行照片", "海滩度假合影留念", "Linux 内核调度器与内存管理"],
            accountId: 1);

        Assert.Equal(3, vectors.Length);
        Assert.True(tokens > 0);
        foreach (var vec in vectors)
        {
            Assert.Equal(512, vec.Length);
            var norm = Math.Sqrt(vec.Sum(v => (double)v * v));
            Assert.InRange(norm, 0.99, 1.01);
        }

        var relatedCos = Cosine(vectors[0], vectors[1]);
        var unrelatedCos = Cosine(vectors[0], vectors[2]);
        Assert.True(relatedCos > unrelatedCos + 0.15, $"Expected related ({relatedCos:F4}) > unrelated ({unrelatedCos:F4}) + 0.15");
    }

    /// <summary>
    /// 验证模型目录缺失时返回稳定的 local_embedding_model_missing 错误码
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task MissingModelDirectoryThrowsStableErrorCode()
    {
        using var pool = new CpuInferencePool(maxProcesses: 1, memoryMiB: 128, hardTreeMemoryLimitMiB: 256);
        var engine = new LocalTextEmbeddingEngine(pool);
        var missing = Path.Combine(Path.GetTempPath(), $"mistyberry-missing-model-{Guid.NewGuid():N}");
        var ex = await Assert.ThrowsAsync<LocalEmbeddingException>(() => engine.EmbedAsync(missing, ["测试"], 1));
        Assert.Equal("local_embedding_model_missing", ex.ErrorCode);
    }

    /// <summary>
    /// 计算两个已归一化向量之间的余弦相似度
    /// </summary>
    /// <param name="left">左侧向量</param>
    /// <param name="right">右侧向量</param>
    /// <returns>余弦相似度</returns>
    private static double Cosine(float[] left, float[] right)
    {
        double dot = 0;
        for (var i = 0; i < left.Length; i++)
        {
            dot += (double)left[i] * right[i];
        }

        return dot;
    }
}
