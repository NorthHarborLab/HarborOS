using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using MistyBerry.Crypto;

namespace MistyBerry.Ark;

/// <summary>
/// 描述用户核对后的单条普通记忆, 不含授权或来源载荷
/// </summary>
/// <param name="Id">条目在来源账号下的标识</param>
/// <param name="Version">核对的记忆版本</param>
/// <param name="Text">用户选定的可读文本</param>
/// <param name="UpdatedAt">最后修订时间, UTC 秒</param>
internal sealed record ArkEntry(string Id, int Version, string Text, long UpdatedAt);

/// <summary>
/// 固定主脑与离线工具之间允许交换的最小字段集合
/// </summary>
/// <param name="Format">主脑选择格式版本</param>
/// <param name="Mode">普通迁机, 年度快照或指定传承</param>
/// <param name="Year">封存时的 UTC 年份</param>
/// <param name="AccountId">导出账号</param>
/// <param name="ProjectId">项目标识, 个人范围为空</param>
/// <param name="CreatedAt">本次复核完成的 UTC 秒</param>
/// <param name="Closing">仅年度快照包含结语</param>
/// <param name="Recipient">仅指定传承包含收件人标识</param>
/// <param name="Entries">一至三十二条去重的授权条目</param>
internal sealed record ArkSelection(string Format, string Mode, int Year, long AccountId, string ProjectId,
    long CreatedAt, string Closing, string Recipient, ArkEntry[] Entries)
{
    /// <summary>
    /// 核对交接字段和版本边界, 仅首次封存限制导出时间窗口
    /// </summary>
    /// <param name="fresh">是否首次封存, 历史副本校验不依赖当前机器时钟</param>
    internal void Validate(bool fresh)
    {
        var elapsed = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - CreatedAt;
        if (Format != "mind-selection-v1" || Mode is not ("archive" or "amber" or "heirloom") ||
            AccountId <= 0 || ProjectId.EnumerateRunes().Count() > 64 ||
            ProjectId.EnumerateRunes().Any(c => !Rune.IsLetterOrDigit(c) && c.Value is not ('-' or '_' or '.')) ||
            !IsLabel(Recipient) ||
            (Mode == "heirloom") != (Recipient.Length > 0) ||
            (Mode == "amber" ? string.IsNullOrWhiteSpace(Closing) || Closing.Length > 512 : Closing.Length != 0) ||
            !IsPrintable(Closing) || CreatedAt <= 0 || DateTimeOffset.FromUnixTimeSeconds(CreatedAt).Year != Year ||
            fresh && elapsed is < -60 or > 900 || Entries.Length is < 1 or > 32)
        {
            throw new InvalidDataException();
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Entries)
        {
            if (item is null || item.Id.Length != 24 || !item.Id.StartsWith("mem_", StringComparison.Ordinal) ||
                !item.Id[4..].All(char.IsAsciiHexDigitLower) || !seen.Add(item.Id) || item.Version < 1 ||
                item.UpdatedAt <= 0 || item.UpdatedAt > CreatedAt || string.IsNullOrWhiteSpace(item.Text) ||
                item.Text.Length > 4096 || !IsPrintable(item.Text))
            {
                throw new InvalidDataException();
            }
        }
    }

    /// <summary>
    /// 限制标识长度和允许的字符集合
    /// </summary>
    /// <param name="value">指定收件人</param>
    /// <returns>仅含受支持的标识字符时为真</returns>
    private static bool IsLabel(string value) =>
        value.Length <= 64 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    /// <summary>
    /// 拒绝可改变终端控制状态的字符
    /// </summary>
    /// <param name="value">即将展示的文字</param>
    /// <returns>允许换行和制表的普通文字时为真</returns>
    private static bool IsPrintable(string value) =>
        value.All(c => !char.IsControl(c) || c is '\n' or '\r' or '\t');
}

/// <summary>
/// 记录各固定材料的摘要及格式, 清单随分区认证加密
/// </summary>
/// <param name="Format">清单版本</param>
/// <param name="Year">封存年份</param>
/// <param name="Mode">交接用途</param>
/// <param name="Count">交接条数</param>
/// <param name="Sha256">文件名到摘要的映射</param>
internal sealed record ArkManifest(string Format, int Year, string Mode, int Count, Dictionary<string, string> Sha256);

/// <summary>
/// 封装阅读材料和内层摘要清单, 恢复时不接受任意路径
/// </summary>
/// <param name="Manifest">逐文件摘要</param>
/// <param name="Files">固定名称对应的文件载荷</param>
internal sealed record ArkPayload(ArkManifest Manifest, Dictionary<string, byte[]> Files) : IDisposable
{
    /// <summary>
    /// 交接结束或核验失败后清空解码的文件副本, 重复执行无副作用
    /// </summary>
    public void Dispose()
    {
        foreach (var file in Files.Values)
        {
            CryptographicOperations.ZeroMemory(file);
        }
    }
}

/// <summary>
/// 对外只公开版本和随机分区标识, 采用独立随机密钥加密每次交接
/// </summary>
/// <param name="Format">外层归档格式</param>
/// <param name="Partition">本次交接的随机分区标识</param>
/// <param name="Generation">本次密钥版本</param>
/// <param name="WrappedKey">独立封装的分区密钥</param>
/// <param name="Ciphertext">认证加密的正文和清单</param>
internal sealed record ArkEnvelope(string Format, string Partition, int Generation, byte[] WrappedKey, byte[] Ciphertext);

/// <summary>
/// 每位分持人单独保存的分片及目标分区绑定
/// </summary>
/// <param name="Partition">随机分区标识</param>
/// <param name="Generation">核对用的密钥代次</param>
/// <param name="Share">一份带校验的门限分片</param>
internal sealed record ArkCard(string Partition, int Generation, ShamirShare Share);

/// <summary>
/// 按固定大小写解码归档契约, 未声明字段与重复字段一律拒绝
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true, AllowDuplicateProperties = false, MaxDepth = 10)]
[JsonSerializable(typeof(ArkSelection))]
[JsonSerializable(typeof(ArkManifest))]
[JsonSerializable(typeof(ArkPayload))]
[JsonSerializable(typeof(ArkEnvelope))]
[JsonSerializable(typeof(ArkCard))]
internal sealed partial class ArkJson : JsonSerializerContext;
