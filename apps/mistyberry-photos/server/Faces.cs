using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using MistyBerry.Sqlite;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 对当前账号的逐脸观测做增量匹配, 不把描述向量传给前端
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 约束照片中的归一化人脸框, 容忍图像缩放产生的舍入误差
    /// </summary>
    /// <param name="value">左上角位置和宽高</param>
    /// <returns>校验后的紧凑数组文本</returns>
    private static string FaceCrop(JsonNode? value)
    {
        if (value is not JsonArray { Count: 4 } input)
        {
            throw new ArgumentException();
        }
        var box = input.Select(v => v?.GetValue<double>() ?? double.NaN).ToArray();
        if (box.Any(v => !double.IsFinite(v) || v < 0 || v > 1) ||
            box[2] <= 0 || box[3] <= 0 || box[0] + box[2] > 1.000001 || box[1] + box[3] > 1.000001)
        {
            throw new ArgumentException();
        }
        return input.ToJsonString();
    }

    /// <summary>
    /// 遍历同一模型中每人的最近代表, 将质量不足或相似度接近的观测留给用户复核
    /// </summary>
    /// <param name="tx">与扫描检查点共用的写事务</param>
    /// <param name="account">相册所属账号</param>
    /// <param name="asset">已核权的图像版本</param>
    /// <param name="faces">不超过十六个本机检测结果</param>
    /// <param name="detector">已验证的内置检测器</param>
    /// <param name="recheck">重检时新增框一律留待确认</param>
    /// <param name="ct">取消信号</param>
    /// <returns>人脸和特征的写入任务</returns>
    private static async Task MatchFacesAsync(SqliteWriteSession tx, long account, long asset, JsonArray faces,
        string detector, bool recheck, CancellationToken ct)
    {
        const string model = "face-api-1.7.15/face_recognition_model";
        var candidates = await tx.QueryListAsync("""
            SELECT person,descriptor FROM (
              SELECT x.person,x.descriptor,row_number() OVER (
                PARTITION BY person ORDER BY confirmed DESC,quality DESC,asset DESC,face
              ) AS rank
              FROM face_matches x JOIN people p ON p.id=x.person
              JOIN visible_assets a ON a.asset_id=x.asset JOIN sources s ON s.id=a.source
              WHERE p.account=$account AND s.account=$account AND x.model=$model AND x.ignored=0
              AND p.hidden=0 AND x.descriptor IS NOT NULL AND x.suggestion IS NULL
              AND (x.review=0 OR x.confirmed=1) AND a.fingerprint IS NOT NULL
              AND x.asset!=$asset AND s.expires>unixepoch('subsec')*1000
            ) WHERE rank<=3
            """, r => (Id: r.GetString(0), Vector: r.GetBytes(1)), p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$asset", asset);
            p.AddWithValue("$model", model);
        }, ct);
        var existing = await tx.QueryListAsync("SELECT crop FROM face_matches WHERE asset=$asset",
            r => JsonNode.Parse(r.GetString(0))!.AsArray().Select(n => n!.GetValue<double>()).ToArray(),
            p => p.AddWithValue("$asset", asset), ct);
        var assigned = new HashSet<string>();
        foreach (var face in faces)
        {
            ct.ThrowIfCancellationRequested();
            if (face is not JsonObject data || data["descriptor"] is not JsonArray { Count: 128 } descriptor)
            {
                throw new ArgumentException();
            }
            var crop = FaceCrop(data["crop"]);
            var vector = descriptor.Select(x => x?.GetValue<float>() ?? float.NaN).ToArray();
            if (vector.Any(x => !float.IsFinite(x) || Math.Abs(x) > 4))
            {
                throw new ArgumentException();
            }
            // 重检仅增补漏检, 不能覆盖已确认的框, 隐藏标记或用户排除
            var box = data["crop"]!.AsArray().Select(n => n!.GetValue<double>()).ToArray();
            if (existing.Count >= 128 || existing.Any(other => OverlapsFace(other, box)))
            {
                continue;
            }
            var ranks = new Dictionary<string, float>();
            foreach (var candidate in candidates)
            {
                var other = MemoryMarshal.Cast<byte, float>(candidate.Vector.AsSpan());
                var distance = 0f;
                for (var i = 0; i < vector.Length; i++)
                {
                    var difference = vector[i] - other[i];
                    distance += difference * difference;
                }
                if (distance < 0.56f * 0.56f && distance < ranks.GetValueOrDefault(candidate.Id, float.MaxValue))
                {
                    ranks[candidate.Id] = distance;
                }
            }
            var nearest = ranks.OrderBy(r => r.Value).Take(2).ToArray();
            // 同框的相近面孔与疑似误检不得直接沿用已命名身份
            var suggested = nearest.FirstOrDefault().Key;
            var quality = data["quality"]?.GetValue<int>() ?? 0;
            if (quality is < 0 or > 100)
            {
                throw new ArgumentException();
            }
            var review = recheck || quality == 0 || data["review"]?.GetValue<bool>() != false;
            var confident = suggested is not null && nearest[0].Value < 0.48f * 0.48f &&
                (nearest.Length == 1 || MathF.Sqrt(nearest[1].Value) - MathF.Sqrt(nearest[0].Value) > 0.04f) &&
                !review && assigned.Add(suggested);
            var person = confident ? suggested! : Guid.NewGuid().ToString("N");
            await tx.ExecuteAsync("""
                INSERT OR IGNORE INTO people(id,account) VALUES($person,$account);
                INSERT INTO face_matches(face,asset,person,model,descriptor,crop,suggestion,detector,review,quality)
                  VALUES($face,$asset,$person,$model,$vector,$crop,$suggestion,$detector,$review,$quality);
                """, p =>
            {
                p.AddWithValue("$face", Guid.NewGuid().ToString("N"));
                p.AddWithValue("$person", person);
                p.AddWithValue("$detector", detector);
                p.AddWithValue("$review", review || !confident && suggested != null);
                p.AddWithValue("$quality", quality);
                p.AddWithValue("$account", account);
                p.AddWithValue("$asset", asset);
                p.AddWithValue("$model", model);
                p.AddWithValue("$crop", crop);
                p.AddWithValue("$suggestion", confident || suggested is null ? DBNull.Value : suggested);
                p.AddWithValue("$vector", MemoryMarshal.AsBytes(vector.AsSpan()).ToArray());
            }, ct);
            existing.Add(box);
        }
    }

    /// <summary>
    /// 以交并比判断本次检测是否与原人工框或旧模型观测重叠
    /// </summary>
    /// <param name="previous">上一代归一化框</param>
    /// <param name="next">同一照片版本中的本次归一化框</param>
    /// <returns>两框相交超过四成时为真</returns>
    private static bool OverlapsFace(double[] previous, double[] next)
    {
        var width = Math.Min(previous[0] + previous[2], next[0] + next[2]) - Math.Max(previous[0], next[0]);
        var height = Math.Min(previous[1] + previous[3], next[1] + next[3]) - Math.Max(previous[1], next[1]);
        var overlap = width * height;
        return width > 0 && height > 0 &&
            overlap > 0.4 * (previous[2] * previous[3] + next[2] * next[3] - overlap);
    }
}
