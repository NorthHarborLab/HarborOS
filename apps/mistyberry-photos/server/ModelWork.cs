namespace MistyBerry.Photos.Server;

/// <summary>
/// 限定到单个版本原件的特征任务
/// </summary>
/// <param name="Id">任务自增序号</param>
/// <param name="Epoch">领取代次</param>
/// <param name="Path">原件引用</param>
/// <param name="Version">预期原件版本</param>
internal sealed record ModelLease(long Id, long Epoch, string Path, string Version);

/// <summary>
/// 仅在模型用途另获授权后按特征空间安排重建
/// </summary>
internal sealed partial class FeatureIndex
{
    /// <summary>
    /// 为同一特征空间补齐缺项, 只生成尚无有效特征的工作
    /// </summary>
    /// <param name="space">获准的模型目标</param>
    /// <param name="ct">取消信号</param>
    /// <returns>新增任务数</returns>
    internal Task<int> ScheduleAsync(FeatureSpace space, CancellationToken ct)
    {
        if (space.Model.Length != 64 || !space.Model.All(char.IsAsciiHexDigit) || space.Dimension is < 1 or > 16384)
        {
            throw new ArgumentException("模型清单无效", nameof(space));
        }
        return db.ExecuteWriteAsync("""
            INSERT OR IGNORE INTO model_work(source,path,version,kind,model,dimension)
            SELECT a.source,a.path,a.version,$kind,$model,$dim FROM visible_assets a JOIN sources s ON s.id=a.source
            WHERE s.id=$source AND s.account=$account AND s.expires>unixepoch('subsec')*1000
              AND NOT EXISTS(SELECT 1 FROM features f WHERE f.source=a.source AND f.kind=$kind
                AND f.model=$model AND f.path=a.path)
            """, p => Bind(p, space), ct);
    }

    /// <summary>
    /// 在短事务内原子领取待处理工作, 崩溃后允许重新领取
    /// </summary>
    /// <param name="space">获准的模型空间</param>
    /// <param name="now">当前毫秒时间</param>
    /// <param name="ct">取消信号</param>
    /// <returns>工作或空</returns>
    internal Task<ModelLease?> TakeAsync(FeatureSpace space, long now, CancellationToken ct) =>
        db.ExecuteInWriteTransactionAsync((tx, token) => tx.QuerySingleOrDefaultAsync("""
            UPDATE model_work SET epoch=epoch+1,lease=$now+30000 WHERE id=(
              SELECT w.id FROM model_work w JOIN sources s ON w.source=s.id
              JOIN visible_assets a ON a.source=w.source AND a.path=w.path AND a.version=w.version
              WHERE w.source=$source AND w.model=$model AND w.kind=$kind AND w.dimension=$dim
                AND s.account=$account AND s.expires>$now AND w.due<=$now AND w.lease<=$now AND w.failures<5
              ORDER BY w.due,w.id LIMIT 1)
            RETURNING id,epoch,path,version
            """, r => new ModelLease(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3)), p =>
        {
            Bind(p, space);
            p.AddWithValue("$now", now);
        }, token), ct);

    /// <summary>
    /// 隔离异常原件并让其余任务继续
    /// </summary>
    /// <param name="job">当前工作</param>
    /// <param name="now">当前毫秒时间</param>
    /// <param name="ct">取消信号</param>
    /// <returns>本次变更行数</returns>
    internal Task<int> RetryAsync(ModelLease job, long now, CancellationToken ct) => db.ExecuteWriteAsync("""
        UPDATE model_work SET failures=failures+1,lease=0,due=$now+(5000 << failures)
        WHERE id=$id AND epoch=$epoch AND lease>$now
        """, p =>
    {
        p.AddWithValue("$id", job.Id);
        p.AddWithValue("$epoch", job.Epoch);
        p.AddWithValue("$now", now);
    }, ct);
}
