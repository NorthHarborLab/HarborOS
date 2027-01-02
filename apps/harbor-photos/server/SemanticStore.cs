using System.Text.Json.Nodes;
using MistyBerry.Vector;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 独立存放中文图文向量, 只在现行目录许可和普通图库可见范围内使用
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 按账号启停图文用途, 新一代阻止旧任务在关闭后重新写入
    /// </summary>
    /// <param name="account">图库所有者</param>
    /// <param name="enable">是否启用已验收的本地模型</param>
    /// <param name="ct">取消信号</param>
    /// <returns>原子更新任务</returns>
    internal Task<int> ConfigureSemanticAsync(long account, bool enable, CancellationToken ct) =>
        db.ExecuteWriteAsync("""
            DELETE FROM semantic_settings WHERE account=$account AND NOT $enable;
            INSERT OR IGNORE INTO semantic_settings(account,generation,model) SELECT $account,random(),$model WHERE $enable;
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$enable", enable);
            p.AddWithValue("$model", ClipModel.Profile);
        }, ct);

    /// <summary>
    /// 检查账号的图文用途代次, 停用或不匹配时不提供检索
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="ct">取消信号</param>
    /// <param name="writing">是否核验后台写入代次</param>
    /// <returns>本账号目前启用的模型代次</returns>
    internal Task<long?> SemanticGenerationAsync(long account, CancellationToken ct, bool writing = false) =>
        db.QuerySingleOrDefaultAsync("SELECT coalesce(CASE WHEN $writing THEN building_generation END,generation) FROM semantic_settings WHERE account=$account AND model=$model",
            r => (long?)r.GetInt64(0), p =>
            {
                p.AddWithValue("$writing", writing);
                p.AddWithValue("$account", account);
                p.AddWithValue("$model", ClipModel.Profile);
            }, ct);

    /// <summary>
    /// 在同一短事务内复核版本和暂停状态, 保存向量并推进本阶段检查点
    /// </summary>
    /// <param name="job">已校验原件的图文工作</param>
    /// <param name="feature">已验证的图像特征</param>
    /// <param name="category">可选自动分类索引</param>
    /// <param name="ct">取消信号</param>
    /// <returns>成功提交时为真</returns>
    internal Task<bool> SaveSemanticAsync(RenderJob job, float[] feature, int? category, CancellationToken ct)
    {
        if (job.Flags != 256 || feature.Length != 512 || category is < 0 or > 27)
        {
            throw new InvalidDataException();
        }
        var encoded = ExactSearch.Encode(feature);
        return db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var asset = await tx.QuerySingleOrDefaultAsync("""
                SELECT a.asset FROM semantic_writers a LEFT JOIN preferences p ON p.account=a.owner
                WHERE a.owner=$account AND a.source=$source AND a.fingerprint=$key AND a.model=$model
                  AND a.generation=$generation AND coalesce(p.paused,0)=0
                """, r => r.GetInt64(0), p =>
            {
                p.AddWithValue("$account", job.Account);
                p.AddWithValue("$source", job.Source);
                p.AddWithValue("$key", job.Key);
                p.AddWithValue("$model", ClipModel.Profile);
                p.AddWithValue("$generation", job.Revision);
            }, token);
            if (asset == 0)
            {
                return false;
            }
            await tx.ExecuteAsync("""
                INSERT INTO semantic_vectors(asset,owner,slot,feature,category)
                SELECT $asset,$account,CASE WHEN building_generation IS NULL THEN active ELSE 1-active END,$feature,$category
                FROM semantic_settings WHERE account=$account
                ON CONFLICT(asset,slot) DO UPDATE SET feature=excluded.feature,category=excluded.category;
                UPDATE renders SET done=done|256 WHERE asset=$asset;
                DELETE FROM semantic_retries WHERE asset=$asset;
                """, p =>
            {
                p.AddWithValue("$asset", asset);
                p.AddWithValue("$account", job.Account);
                p.AddWithValue("$feature", encoded);
                p.AddWithValue("$category", (object?)category ?? DBNull.Value);
            }, token);
            return true;
        }, ct);
    }

    /// <summary>
    /// 仅记录当前用途代次的失败, 在途工作不得复活已关闭或隔离的任务
    /// </summary>
    /// <param name="job">当前语义任务</param>
    /// <param name="ct">取消信号</param>
    /// <returns>成功记录的任务数</returns>
    private Task<int> DeferSemanticAsync(RenderJob job, CancellationToken ct) => db.ExecuteWriteAsync("""
        INSERT INTO semantic_retries(asset,owner,failures,retry)
        SELECT a.asset,a.owner,1,unixepoch()+30 FROM semantic_writers a JOIN renders r ON r.asset=a.asset
        WHERE a.source=$source AND a.fingerprint=$key AND a.owner=$account AND a.generation=$generation
          AND a.model=$model AND (r.done&256)=0
        ON CONFLICT(asset) DO UPDATE SET retry=unixepoch()+(30<<failures),failures=failures+1 WHERE failures<4
        """, p =>
    {
        p.AddWithValue("$source", job.Source);
        p.AddWithValue("$key", job.Key);
        p.AddWithValue("$account", job.Account);
        p.AddWithValue("$generation", job.Revision);
        p.AddWithValue("$model", ClipModel.Profile);
    }, ct);

    /// <summary>
    /// 流式计算当前账号内的有限近邻, 不将向量传往桌面或文件服务
    /// </summary>
    /// <param name="account">当前授权账号</param>
    /// <param name="generation">查询开始时的图文用途代次</param>
    /// <param name="vector">查询文本特征</param>
    /// <param name="ct">取消信号</param>
    /// <param name="skip">之前已经向文件服务核验过的画面候选</param>
    /// <param name="roots">当前仍授权本账号的来源集合</param>
    /// <returns>按相似度排列的待核验版本</returns>
    internal async Task<JsonArray> SemanticMatchesAsync(long account, long generation, float[] vector, CancellationToken ct,
        IReadOnlySet<string>? skip = null, IReadOnlySet<string>? roots = null)
    {
        var search = new ExactSearch(vector, 100);
        await db.QueryListAsync("""
            SELECT a.source,a.fingerprint,i.feature FROM semantic_images i
            JOIN semantic_assets a ON a.asset=i.asset AND a.owner=i.owner
            WHERE a.owner=$account AND a.model=$model AND a.generation=$generation
            """, r =>
        {
            var source = r.GetString(0);
            var id = source + r.GetString(1);
            return (roots is null || roots.Contains(source)) && skip?.Contains(id) != true && search.Add(id, r.GetBytes(2));
        }, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$model", ClipModel.Profile);
            p.AddWithValue("$generation", generation);
        }, ct);
        var result = new JsonArray();
        foreach (var match in search.Results())
        {
            result.Add((JsonNode)new JsonObject { ["source"] = match.Id[..^64], ["key"] = match.Id[^64..] });
        }
        return result;
    }
}
