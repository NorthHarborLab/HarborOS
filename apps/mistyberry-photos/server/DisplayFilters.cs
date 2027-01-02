using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 单独保存个人显示偏好, 不改变索引范围或任何共享权限
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 限定当前前台账号读取或替换一整组阈值, 零表示不限制该边界
    /// </summary>
    /// <param name="account">在途账号</param>
    /// <param name="input">完整筛选规则, 空值表示只读取</param>
    /// <param name="ct">用户取消信号</param>
    /// <returns>像素数和二进制千字节范围</returns>
    internal async Task<JsonObject> DisplayFilterAsync(long account, JsonObject? input, CancellationToken ct)
    {
        if (account <= 0)
        {
            throw new UnauthorizedAccessException();
        }
        if (input is not null)
        {
            if (input.Count != 4 || input["minPixels"] is not JsonValue low || !low.TryGetValue<int>(out var minPixels) ||
                input["maxPixels"] is not JsonValue high || !high.TryGetValue<int>(out var maxPixels) ||
                input["minKiB"] is not JsonValue small || !small.TryGetValue<int>(out var minKiB) ||
                input["maxKiB"] is not JsonValue large || !large.TryGetValue<int>(out var maxKiB) ||
                minPixels < 0 || maxPixels != 0 && minPixels > maxPixels || minKiB < 0 || maxKiB != 0 && minKiB > maxKiB)
            {
                throw new ArgumentException();
            }
            await db.ExecuteWriteAsync("""
                INSERT INTO display_filters VALUES($account,$minPixels,$maxPixels,$minKiB,$maxKiB)
                ON CONFLICT(account) DO UPDATE SET min_pixels=excluded.min_pixels,max_pixels=excluded.max_pixels,
                  min_kib=excluded.min_kib,max_kib=excluded.max_kib
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$minPixels", minPixels);
                p.AddWithValue("$maxPixels", maxPixels);
                p.AddWithValue("$minKiB", minKiB);
                p.AddWithValue("$maxKiB", maxKiB);
            }, ct);
        }
        return await db.QuerySingleOrDefaultAsync("""
            SELECT min_pixels,max_pixels,min_kib,max_kib FROM display_filters WHERE account=$account
            """, r => new JsonObject
        {
            ["minPixels"] = r.GetInt32(0), ["maxPixels"] = r.GetInt32(1),
            ["minKiB"] = r.GetInt32(2), ["maxKiB"] = r.GetInt32(3)
        }, p => p.AddWithValue("$account", account), ct) ?? new JsonObject
        {
            ["minPixels"] = 0, ["maxPixels"] = 0, ["minKiB"] = 0, ["maxKiB"] = 0
        };
    }
}
