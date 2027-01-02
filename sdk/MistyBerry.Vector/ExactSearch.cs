using System.Buffers.Binary;
using System.Numerics;
using Simd = System.Numerics.Vector;

namespace MistyBerry.Vector;

/// <summary>
/// 表示一次精确查询的候选结果
/// </summary>
/// <param name="Id">稳定资产标识</param>
/// <param name="Score">余弦相似度</param>
public readonly record struct Match(string Id, double Score);

/// <summary>
/// 以固定容量保留同一特征空间中得分最高的候选
/// </summary>
public sealed class ExactSearch
{
    /// <summary>
    /// 当前查询的归一化向量
    /// </summary>
    private readonly float[] query;

    /// <summary>
    /// 最大返回数量
    /// </summary>
    private readonly int limit;

    /// <summary>
    /// 堆顶始终保存最弱的候选
    /// </summary>
    private readonly PriorityQueue<Match, Match> hits = new(Comparer<Match>.Create(static (a, b) =>
        a.Score != b.Score ? a.Score.CompareTo(b.Score) : string.CompareOrdinal(b.Id, a.Id)));

    /// <summary>
    /// 创建独立的有界查询
    /// </summary>
    /// <param name="input">查询向量</param>
    /// <param name="k">返回数量上限</param>
    public ExactSearch(ReadOnlySpan<float> input, int k)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(k, 100);
        query = Normalize(input);
        limit = k;
    }

    /// <summary>
    /// 将有效向量编码为第一版小端浮点数据
    /// </summary>
    /// <param name="values">原始浮点特征</param>
    /// <returns>单位向量字节</returns>
    public static byte[] Encode(ReadOnlySpan<float> values)
    {
        var unit = Normalize(values);
        var result = new byte[unit.Length * sizeof(float)];
        for (var i = 0; i < unit.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(result.AsSpan(i * sizeof(float)), unit[i]);
        }
        return result;
    }

    /// <summary>
    /// 拒绝零向量和无效维度并以双精度归一化
    /// </summary>
    /// <param name="values">输入特征</param>
    /// <returns>单位向量</returns>
    private static float[] Normalize(ReadOnlySpan<float> values)
    {
        if (values.Length is < 1 or > 16384)
        {
            throw new ArgumentOutOfRangeException(nameof(values));
        }
        var length = Math.Sqrt(Dot(values, values, false));
        if (!double.IsFinite(length) || length == 0)
        {
            throw new ArgumentException("向量范数无效", nameof(values));
        }
        var result = new float[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            result[i] = (float)(values[i] / length);
        }
        return result;
    }

    /// <summary>
    /// 双精度累加点积并处理非整块尾部
    /// </summary>
    /// <param name="left">左向量</param>
    /// <param name="right">右向量</param>
    /// <param name="accelerate">允许硬件向量化</param>
    /// <returns>点积分数</returns>
    public static double Dot(ReadOnlySpan<float> left, ReadOnlySpan<float> right, bool accelerate = true)
    {
        if (left.Length != right.Length)
        {
            throw new ArgumentException("向量维度不同", nameof(right));
        }
        var index = 0;
        var score = 0d;
        if (accelerate && Simd.IsHardwareAccelerated)
        {
            var sum = Vector<double>.Zero;
            for (; index <= left.Length - Vector<float>.Count; index += Vector<float>.Count)
            {
                Simd.Widen(new Vector<float>(left[index..]), out var a, out var b);
                Simd.Widen(new Vector<float>(right[index..]), out var c, out var d);
                sum += a * c + b * d;
            }
            score = Simd.Sum(sum);
        }
        for (; index < left.Length; index++)
        {
            score += (double)left[index] * right[index];
        }
        return score;
    }

    /// <summary>
    /// 校验第一版向量并流式保留最优项, 损坏行返回假
    /// </summary>
    /// <param name="id">资产唯一标识</param>
    /// <param name="blob">小端特征字节</param>
    /// <returns>候选数据是否有效</returns>
    public bool Add(string id, ReadOnlySpan<byte> blob)
    {
        if (blob.Length != query.Length * sizeof(float))
        {
            return false;
        }
        if (BitConverter.IsLittleEndian)
        {
            return ScoreUnit(id, System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(blob));
        }
        Span<float> unit = stackalloc float[query.Length];
        for (var i = 0; i < unit.Length; ++i)
        {
            unit[i] = BinaryPrimitives.ReadSingleLittleEndian(blob[(i * sizeof(float))..]);
        }
        return ScoreUnit(id, unit);
    }

    /// <summary>
    /// 对已编码单位向量进行有限值检查与精确算分
    /// </summary>
    /// <param name="id">资产标识</param>
    /// <param name="unit">单位向量</param>
    /// <returns>数据是否有效</returns>
    private bool ScoreUnit(string id, ReadOnlySpan<float> unit)
    {
        var norm = Math.Sqrt(Dot(unit, unit));
        if (!double.IsFinite(norm) || Math.Abs(norm - 1) > 1e-5)
        {
            return false;
        }
        var score = Dot(query, unit);
        if (hits.Count == limit && score < hits.Peek().Score - 1e-10)
        {
            return true;
        }
        var hit = new Match(id, Dot(query, unit, false));
        hits.Enqueue(hit, hit);
        if (hits.Count > limit)
        {
            hits.Dequeue();
        }
        return true;
    }

    /// <summary>
    /// 按分数降序和标识升序返回快照
    /// </summary>
    /// <returns>当前最佳候选</returns>
    public Match[] Results() => hits.UnorderedItems.Select(pair => pair.Element)
        .OrderByDescending(hit => hit.Score).ThenBy(hit => hit.Id, StringComparer.Ordinal).ToArray();
}
