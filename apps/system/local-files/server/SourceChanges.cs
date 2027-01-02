using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.Files.Server;

/// <summary>
/// 在用户文件索引中以不含明文路径的指纹维护单代增量
/// </summary>
internal sealed partial class FileIndex
{
    /// <summary>
    /// 绑定相对路径, 字节数, 节点身份和高精度修改时间
    /// </summary>
    /// <param name="file">经隐私规则过滤的清单项</param>
    /// <returns>版本指纹</returns>
    internal static string Fingerprint(JsonNode file) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(file.ToJsonString())));

    /// <summary>
    /// 仅在快照完整时替换上次清单, 客户端游标丢失或过期则返回全量
    /// </summary>
    /// <param name="grant">授权代次</param>
    /// <param name="cursor">请求方最后一次提交的游标</param>
    /// <param name="snapshot">通过隐私过滤的完整文件集合</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>变更清单及下一次游标</returns>
    internal JsonObject Changes(string grant, string cursor, JsonArray snapshot, CancellationToken ct)
    {
        Execute("""
            CREATE TABLE IF NOT EXISTS source_checkpoints(
              grant_id TEXT PRIMARY KEY, cursor TEXT NOT NULL, fingerprints TEXT NOT NULL, updated INTEGER NOT NULL
            );
            DELETE FROM source_checkpoints WHERE updated<unixepoch()-86400;
            """);
        using var read = Command("SELECT fingerprints FROM source_checkpoints WHERE grant_id=$p0 AND cursor=$p1", grant, cursor);
        var saved = read.ExecuteScalar() as string;
        var previous = saved is null ? null : new HashSet<string>(
            JsonSerializer.Deserialize(saved, FilesJson.Default.StringArray)!, StringComparer.Ordinal);
        var keys = new List<string>(snapshot.Count);
        var files = new JsonArray();
        foreach (var file in snapshot)
        {
            ct.ThrowIfCancellationRequested();
            var key = Fingerprint(file!);
            keys.Add(key);
            if (previous?.Remove(key) != true)
            {
                var item = file!.DeepClone();
                item["key"] = key;
                files.Add(item);
            }
        }
        var next = Guid.NewGuid().ToString("N");
        ct.ThrowIfCancellationRequested();
        Execute("""
            INSERT OR REPLACE INTO source_checkpoints(grant_id,cursor,fingerprints,updated)
              VALUES($p0,$p1,$p2,unixepoch())
            """, grant, next, JsonSerializer.Serialize(keys.ToArray(), FilesJson.Default.StringArray));
        return new JsonObject
        {
            ["files"] = files,
            ["removed"] = previous is null ? null : new JsonArray([.. previous.Select(key => (JsonNode)key)]),
            ["cursor"] = next
        };
    }
}
