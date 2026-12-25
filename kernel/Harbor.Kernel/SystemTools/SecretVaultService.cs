using System.Security.Cryptography;
using System.Text;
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
