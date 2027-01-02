using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.Crypto;

namespace MistyBerry.Ark;

/// <summary>
/// 管理离线工具的有界输入, 仅属主输出和密钥生命周期
/// </summary>
internal static class ArkFiles
{
    /// <summary>
    /// 限制归档及分片仅供当前用户读取, 年度快照同样只读
    /// </summary>
    internal const UnixFileMode ReadOnly = UnixFileMode.UserRead;

    /// <summary>
    /// 从同一文件句柄核对大小并按固定契约反序列化
    /// </summary>
    /// <typeparam name="T">离线交换类型</typeparam>
    /// <param name="path">本地输入文件名</param>
    /// <param name="maximum">允许的最大字节数</param>
    /// <param name="type">静态类型契约</param>
    /// <returns>经过结构检查的非空值</returns>
    internal static T Read<T>(string path, int maximum, JsonTypeInfo<T> type) where T : class
    {
        using var stream = File.OpenRead(path);
        if (!stream.CanSeek || stream.Length < 1 || stream.Length > maximum)
        {
            throw new InvalidDataException();
        }
        var bytes = new byte[stream.Length];
        try
        {
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1)
            {
                throw new InvalidDataException();
            }
            return JsonSerializer.Deserialize(bytes, type) ?? throw new InvalidDataException();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>
    /// 采用排他创建并同步落盘, 失败时只清理本次创建的文件
    /// </summary>
    /// <param name="path">不存在的输出路径</param>
    /// <param name="bytes">待写入内容</param>
    internal static void Create(string path, byte[] bytes)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException();
        }
        using var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, UnixCreateMode = ReadOnly
        });
        try
        {
            if (File.GetUnixFileMode(stream.SafeFileHandle) != ReadOnly)
            {
                throw new UnauthorizedAccessException();
            }
            stream.Write(bytes);
            stream.Flush(true);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    /// <summary>
    /// 各代均更换主密钥, 分区密钥和分持材料, 不覆盖历史副本
    /// </summary>
    /// <param name="payload">已核对的本地阅读材料</param>
    /// <param name="generation">正整数密钥代次</param>
    /// <param name="paths">新归档和三份独立文件路径</param>
    internal static void Seal(ArkPayload payload, int generation, string[] paths)
    {
        if (paths.Length != 4 || !paths[0].EndsWith(".mistyberry-ark", StringComparison.Ordinal) ||
            paths.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).Count() != 4)
        {
            throw new InvalidDataException();
        }

        var partition = Guid.NewGuid().ToString("N");
        var master = PartitionKeyEnvelope.CreatePartitionKey();
        var key = PartitionKeyEnvelope.CreatePartitionKey();
        var created = new List<string>();
        ShamirShare[] shares = [];
        byte[] plaintext = [];
        try
        {
            shares = ShamirSecretSharing.Split(master, 2, 3);
            plaintext = JsonSerializer.SerializeToUtf8Bytes(payload, ArkJson.Default.ArkPayload);
            var wrapped = PartitionKeyEnvelope.Wrap(master, partition, key, generation);
            var ciphertext = PartitionKeyEnvelope.Encrypt(master, partition, wrapped, plaintext, "mistyberry-ark-v1"u8, generation);
            var envelope = new ArkEnvelope("mistyberry-ark-v1", partition, generation, wrapped, ciphertext);

            for (var i = 0; i < shares.Length; i++)
            {
                var card = new ArkCard(partition, generation, shares[i]);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(card, ArkJson.Default.ArkCard);
                try
                {
                    Create(paths[i + 1], bytes);
                    created.Add(paths[i + 1]);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(bytes);
                }
            }
            Create(paths[0], JsonSerializer.SerializeToUtf8Bytes(envelope, ArkJson.Default.ArkEnvelope));
        }
        catch
        {
            foreach (var path in created)
            {
                File.Delete(path);
            }
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(master);
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
            foreach (var share in shares)
            {
                CryptographicOperations.ZeroMemory(share.Data);
            }
        }
    }

    /// <summary>
    /// 严格核对两位分持人的独立分片, 归档完整性和线下复核的目标标识
    /// </summary>
    /// <param name="path">只读归档</param>
    /// <param name="first">第一份分片文件名</param>
    /// <param name="second">第二份分片文件名</param>
    /// <param name="identity">原账号或指定传承收件人</param>
    /// <returns>获准阅读的条目, 调用方需释放的材料及当前代次</returns>
    internal static (ArkSelection Selection, ArkPayload Payload, int Generation) Open(
        string path, string first, string second, string identity)
    {
        var envelope = Read(path, 16 * 1024 * 1024, ArkJson.Default.ArkEnvelope);
        if (envelope.Format != "mistyberry-ark-v1" || !Guid.TryParseExact(envelope.Partition, "N", out _) ||
            envelope.Generation <= 0)
        {
            throw new InvalidDataException();
        }

        var shares = new List<ShamirShare>();
        byte[] master = [];
        byte[] plaintext = [];
        try
        {
            foreach (var file in new[] { first, second })
            {
                var card = Read(file, 2048, ArkJson.Default.ArkCard);
                shares.Add(card.Share);
                if (card.Partition != envelope.Partition || card.Generation != envelope.Generation ||
                    card.Share.Index is < 1 or > 3)
                {
                    throw new InvalidDataException();
                }
            }

            master = ShamirSecretSharing.Combine(shares);
            plaintext = PartitionKeyEnvelope.Decrypt(master, envelope.Partition, envelope.WrappedKey,
                envelope.Ciphertext, "mistyberry-ark-v1"u8, envelope.Generation);
            var payload = JsonSerializer.Deserialize(plaintext, ArkJson.Default.ArkPayload) ?? throw new InvalidDataException();
            try
            {
                var selection = ArkReader.Verify(payload);
                var expected = selection.Mode == "heirloom" ? selection.Recipient : selection.AccountId.ToString(CultureInfo.InvariantCulture);
                if (!string.Equals(identity, expected, StringComparison.Ordinal))
                {
                    throw new UnauthorizedAccessException();
                }
                return (selection, payload, envelope.Generation);
            }
            catch
            {
                payload.Dispose();
                throw;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(master);
            CryptographicOperations.ZeroMemory(plaintext);
            foreach (var share in shares)
            {
                CryptographicOperations.ZeroMemory(share.Data);
            }
        }
    }
}
