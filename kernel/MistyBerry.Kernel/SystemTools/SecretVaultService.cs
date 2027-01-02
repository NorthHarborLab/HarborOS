using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 按分区与密钥名绑定密文并控制应用借用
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
    /// 构造认证附加数据并保持 service 分区历史密文兼容
    /// </summary>
    /// <param name="ownerScope">所属分区标识</param>
    /// <param name="name">密钥名</param>
    /// <returns>附加数据</returns>
    internal static byte[] Aad(string ownerScope, string name) =>
        string.Equals(ownerScope, "service", StringComparison.OrdinalIgnoreCase)
            ? Encoding.UTF8.GetBytes("secret:" + name.ToLowerInvariant())
            : Encoding.UTF8.GetBytes("secret:" + ownerScope.ToLowerInvariant() + ":" + name.ToLowerInvariant());

    /// <summary>
    /// 在服务分区加密并清除中间缓冲区
    /// </summary>
    /// <param name="name">密钥名</param>
    /// <param name="plaintext">明文</param>
    /// <returns>加密信封</returns>
    internal byte[] Encrypt(string name, string plaintext) => Encrypt("service", name, plaintext);

    /// <summary>
    /// 按分区与密钥名加密并清除中间缓冲区
    /// </summary>
    /// <param name="ownerScope">所属分区标识</param>
    /// <param name="name">密钥名</param>
    /// <param name="plaintext">明文</param>
    /// <returns>加密信封</returns>
    internal byte[] Encrypt(string ownerScope, string name, string plaintext)
    {
        var bytes = Encoding.UTF8.GetBytes(plaintext);
        try
        {
            return AesGcmEnvelope.Encrypt(key, bytes, Aad(ownerScope, name));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>
    /// 按分区与密钥名解密密文并清除中间缓冲区
    /// </summary>
    /// <param name="ownerScope">所属分区标识</param>
    /// <param name="name">密钥名</param>
    /// <param name="ciphertext">密文信封</param>
    /// <returns>明文字符串</returns>
    internal string Decrypt(string ownerScope, string name, byte[] ciphertext)
    {
        var bytes = AesGcmEnvelope.Decrypt(key, ciphertext, Aad(ownerScope, name));
        try
        {
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>
    /// 为内核或获准应用从服务分区解析密钥
    /// </summary>
    /// <param name="secretKey">密钥名</param>
    /// <param name="callerAppId">调用软件</param>
    /// <param name="ct">取消信号</param>
    /// <returns>可用明文或空值</returns>
    internal async Task<string?> TryResolveSecretByKeyAsync(string secretKey, string? callerAppId, CancellationToken ct) =>
        (await Resolve(secretKey, null, callerAppId, ct, "service"))?.Plaintext;

    /// <summary>
    /// 为终端远程 SSH 按显式分区前缀或服务优先回退个人分区解析密钥
    /// </summary>
    /// <param name="reference">密钥引用文本</param>
    /// <param name="personalOwnerScope">当前账号个人分区标识</param>
    /// <param name="ct">取消信号</param>
    /// <returns>解析到的原始密钥文本或空值</returns>
    internal async Task<string?> ResolveTerminalSecretRawAsync(string reference, string personalOwnerScope, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        var trimmed = reference.Trim();
        if (trimmed.StartsWith("personal:", StringComparison.Ordinal))
        {
            var keyName = trimmed["personal:".Length..].Trim();
            return keyName.Length == 0 ? null : (await Resolve(keyName, null, null, ct, personalOwnerScope))?.Plaintext;
        }

        if (trimmed.StartsWith("service:", StringComparison.Ordinal))
        {
            var keyName = trimmed["service:".Length..].Trim();
            return keyName.Length == 0 ? null : await TryResolveReferenceAsync(keyName, null, ct);
        }

        var fromService = await TryResolveReferenceAsync(trimmed, null, ct);
        if (fromService is not null)
        {
            return fromService;
        }

        return (await Resolve(trimmed, null, null, ct, personalOwnerScope))?.Plaintext;
    }

    /// <summary>
    /// 解析 vault:record:, vault:kv: 或原始 secret_key 格式的服务密钥引用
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
    /// 仅在 JSON 对象显式包含候选属性名时返回可选凭据字段值
    /// </summary>
    /// <param name="rawSecret">原始解密文本</param>
    /// <param name="candidateKeys">精确匹配的候选属性名</param>
    /// <returns>匹配的字段值或空值</returns>
    internal static string? ExtractOptionalField(string? rawSecret, params string[] candidateKeys)
    {
        if (string.IsNullOrWhiteSpace(rawSecret))
        {
            return null;
        }

        var trimmed = rawSecret.Trim();
        if (!trimmed.StartsWith('{'))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var candidate in candidateKeys)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(prop.Name, candidate, StringComparison.OrdinalIgnoreCase) &&
                        prop.Value.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(prop.Value.GetString()))
                    {
                        return prop.Value.GetString()!;
                    }
                }
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// 为获准应用按显式 personal:/service: 前缀或服务优先回退在途用户个人分区解析已授权密钥
    /// </summary>
    /// <param name="reference">请求的密钥引用键名</param>
    /// <param name="callerAppId">调用应用标识</param>
    /// <param name="personalOwnerScope">经内核核验的在途用户个人分区键, 无在途用户时为空</param>
    /// <param name="ct">取消信号</param>
    /// <returns>匹配并授权通过的解密结果或空值</returns>
    internal async Task<SecretRevealDto?> ResolveAppSecretAsync(
        string reference,
        string callerAppId,
        string? personalOwnerScope,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        var trimmed = reference.Trim();
        if (trimmed.StartsWith("personal:", StringComparison.Ordinal))
        {
            var keyName = trimmed["personal:".Length..].Trim();
            if (keyName.Length == 0 || string.IsNullOrWhiteSpace(personalOwnerScope))
            {
                return null;
            }

            var personal = await Resolve(keyName, null, callerAppId, ct, personalOwnerScope);
            return personal is null ? null : personal with { SecretKey = $"personal:{personal.SecretKey}" };
        }

        if (trimmed.StartsWith("service:", StringComparison.Ordinal))
        {
            var keyName = trimmed["service:".Length..].Trim();
            return keyName.Length == 0 ? null : await Resolve(keyName, null, callerAppId, ct, "service");
        }

        var fromService = await Resolve(trimmed, null, callerAppId, ct, "service");
        if (fromService is not null)
        {
            return fromService;
        }

        if (!string.IsNullOrWhiteSpace(personalOwnerScope))
        {
            return await Resolve(trimmed, null, callerAppId, ct, personalOwnerScope);
        }

        return null;
    }

    /// <summary>
    /// 按分区唯一键或记录编号解密
    /// </summary>
    /// <param name="name">密钥名</param>
    /// <param name="id">记录编号</param>
    /// <param name="caller">调用应用</param>
    /// <param name="ct">取消信号</param>
    /// <param name="ownerScope">目标分区标识</param>
    /// <returns>单次解密结果</returns>
    internal Task<SecretRevealDto?> Resolve(
        string? name,
        string? id,
        string? caller,
        CancellationToken ct,
        string ownerScope = "service")
    {
        if (id is not null && name is null)
        {
            return database.QuerySingleOrDefaultAsync("""
                SELECT id,owner_scope,secret_key,allowed_apps_csv,ciphertext
                FROM secret_records WHERE id=$id
                """, r => MapReveal(r, caller), p => p.AddWithValue("$id", id), ct);
        }

        return database.QuerySingleOrDefaultAsync("""
            SELECT id,owner_scope,secret_key,allowed_apps_csv,ciphertext
            FROM secret_records WHERE owner_scope=$scope AND secret_key=$name
            """, r => MapReveal(r, caller), p =>
        {
            p.AddWithValue("$scope", ownerScope);
            p.AddWithValue("$name", (object?)name ?? DBNull.Value);
        }, ct);
    }

    /// <summary>
    /// 校验借用权限并解密单条密钥记录
    /// </summary>
    /// <param name="row">数据库行</param>
    /// <param name="caller">可选调用应用标识</param>
    /// <returns>解密响应或空值</returns>
    private SecretRevealDto? MapReveal(SqliteRow row, string? caller)
    {
        if (caller != null)
        {
            var allowedApps = row.GetString(3).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (!allowedApps.Contains(caller, StringComparer.Ordinal) &&
                !allowedApps.Contains("*", StringComparer.Ordinal))
            {
                return null;
            }
        }

        var rowScope = row.GetString(1);
        var secretKey = row.GetString(2);
        return new SecretRevealDto(row.GetString(0), secretKey, Decrypt(rowScope, secretKey, row.GetBytes(4)));
    }
}
