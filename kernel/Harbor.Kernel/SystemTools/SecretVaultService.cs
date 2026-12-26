using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Harbor.Crypto;
using Harbor.Sqlite;
using Harbor.Kernel.Contracts;

namespace Harbor.Kernel.SystemTools;

/// <summary>
/// 按密钥名绑定密文并控制应用借用
/// </summary>
/// <param name="database">密钥库</param>
/// <param name="key">用途子密钥</param>
internal sealed class SecretVaultService(SqliteDatabase database, byte[] key)
{
    /// <summary>
    /// 密钥数据访问入口
    /// </summary>
    internal SqliteDatabase Database => database;

    /// <summary>
    /// 构造认证附加数据
    /// </summary>
    /// <param name="name">密钥名</param>
    /// <returns>附加数据</returns>
    private static byte[] Aad(string name) => Encoding.UTF8.GetBytes("secret:" + name.ToLowerInvariant());

    /// <summary>
    /// 加密并清除中间缓冲区
    /// </summary>
    /// <param name="name">密钥名</param>
    /// <param name="plaintext">明文</param>
    /// <returns>加密信封</returns>
    internal byte[] Encrypt(string name, string plaintext)
    {
        var bytes = Encoding.UTF8.GetBytes(plaintext);
        try
        {
            return AesGcmEnvelope.Encrypt(key, bytes, Aad(name));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>
    /// 为内核或获准应用解析密钥
    /// </summary>
    /// <param name="secretKey">密钥名</param>
    /// <param name="callerAppId">调用软件</param>
    /// <param name="ct">取消信号</param>
    /// <returns>可用明文或空值</returns>
    internal async Task<string?> TryResolveSecretByKeyAsync(string secretKey, string? callerAppId, CancellationToken ct) =>
        (await Resolve(secretKey, null, callerAppId, ct))?.Plaintext;

    /// <summary>
    /// 解析 vault:record:, vault:kv: 或原始 secret_key 格式的密钥引用
    /// </summary>
    /// <param name="reference">密钥引用文本</param>
    /// <param name="callerAppId">调用软件</param>
    /// <param name="ct">取消信号</param>
    /// <returns>解析到的原始密钥文本或空值</returns>
    internal async Task<string?> TryResolveReferenceAsync(string? reference, string? callerAppId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        var trimmed = reference.Trim();
        if (trimmed.StartsWith("vault:record:", StringComparison.Ordinal))
        {
            string path;
            try
            {
                path = Encoding.UTF8.GetString(Base64UrlCodec.Decode(trimmed["vault:record:".Length..]));
            }
            catch (FormatException)
            {
                return null;
            }

            return string.IsNullOrWhiteSpace(path) ? null : await TryResolveSecretByKeyAsync(path, callerAppId, ct);
        }

        if (trimmed.StartsWith("vault:kv:", StringComparison.Ordinal))
        {
            try
            {
                var json = Encoding.UTF8.GetString(Base64UrlCodec.Decode(trimmed["vault:kv:".Length..]));
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                    !doc.RootElement.TryGetProperty("path", out var pathProp) ||
                    pathProp.ValueKind != JsonValueKind.String ||
                    !doc.RootElement.TryGetProperty("key", out var keyProp) ||
                    keyProp.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                var path = pathProp.GetString();
                var field = keyProp.GetString();
                if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(field))
                {
                    return null;
                }

                var raw = await TryResolveSecretByKeyAsync(path, callerAppId, ct);
                return ExtractCredentialField(raw, field);
            }
            catch (Exception ex) when (ex is FormatException or JsonException)
            {
                return null;
            }
        }

        return await TryResolveSecretByKeyAsync(trimmed, callerAppId, ct);
    }

    /// <summary>
    /// 从结构化 JSON 凭据对象或纯文本密钥中提取目标凭据字段
    /// </summary>
    /// <param name="rawSecret">原始解密文本</param>
    /// <param name="preferredKeys">优先匹配的 JSON 属性名列表</param>
    /// <returns>提取后的凭据文本或空值</returns>
    internal static string? ExtractCredentialField(string? rawSecret, params string[] preferredKeys)
    {
        if (string.IsNullOrWhiteSpace(rawSecret))
        {
            return null;
        }

        var trimmed = rawSecret.Trim();
        if (!trimmed.StartsWith('{'))
        {
            return trimmed;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var candidate in preferredKeys)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(prop.Name, candidate, StringComparison.OrdinalIgnoreCase) &&
                        prop.Value.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(prop.Value.GetString()))
                    {
                        return prop.Value.GetString()!.Trim();
                    }
                }
            }

            string? singleString = null;
            var stringCount = 0;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(prop.Value.GetString()))
                {
                    stringCount++;
                    singleString = prop.Value.GetString()!.Trim();
                }
            }

            return stringCount == 1 ? singleString : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// 按唯一键或记录编号解密
    /// </summary>
    /// <param name="name">密钥名</param>
    /// <param name="id">记录编号</param>
    /// <param name="caller">调用应用</param>
    /// <param name="ct">取消信号</param>
    /// <returns>单次解密结果</returns>
    internal Task<SecretRevealDto?> Resolve(string? name, string? id, string? caller, CancellationToken ct) =>
        database.QuerySingleOrDefaultAsync("""
            SELECT id,secret_key,allowed_apps_csv,ciphertext FROM secret_records WHERE secret_key=$name OR id=$id
            """, r =>
        {
            if (caller != null && !r.GetString(2).Split(',', StringSplitOptions.RemoveEmptyEntries).Contains(caller))
            {
                return null;
            }

            var bytes = AesGcmEnvelope.Decrypt(key, r.GetBytes(3), Aad(r.GetString(1)));
            try
            {
                return new SecretRevealDto(r.GetString(0), r.GetString(1), Encoding.UTF8.GetString(bytes));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }, p =>
        {
            p.AddWithValue("$name", (object?)name ?? DBNull.Value);
            p.AddWithValue("$id", (object?)id ?? DBNull.Value);
        }, ct);
}
