using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using MistyBerry.Vector;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 只用于已获分析授权的隔离特征空间
/// </summary>
/// <param name="Account">账号编号</param>
/// <param name="Source">授权根的唯一代次</param>
/// <param name="Kind">特征用途</param>
/// <param name="Model">模型清单指纹</param>
/// <param name="Dimension">模型维度</param>
internal sealed record FeatureSpace(long Account, string Source, string Kind, string Model, int Dimension);

/// <summary>
/// 管理相册特征的双代重建和有界检索
/// </summary>
/// <param name="db">相册私库</param>
/// <param name="capacity">向量缓存字节上限</param>
internal sealed partial class FeatureIndex(SqliteDatabase db, int capacity = 60 * 1024 * 1024)
{
    /// <summary>
    /// 按特征空间和数据代次隔离的缓存键
    /// </summary>
    /// <param name="Space">特征空间</param>
    /// <param name="Revision">数据代次</param>
    /// <param name="After">分页边界</param>
    private sealed record Page(FeatureSpace Space, long Revision, string After);

    /// <summary>
    /// 缓存条目
    /// </summary>
    /// <param name="Path">稳定相对路径</param>
    /// <param name="Version">原件版本</param>
    /// <param name="Blob">原始向量</param>
    internal sealed record Entry(string Path, string Version, byte[] Blob)
    {
        /// <summary>
        /// 仅用于发现内存中的意外位翻转
        /// </summary>
        private readonly uint checksum = Checksum(Blob);

        /// <summary>
        /// 确认缓存行仍与从私库读入时一致
        /// </summary>
        internal bool Intact => checksum == Checksum(Blob);

        /// <summary>
        /// 对长度为四字节倍数的向量计算校验码
        /// </summary>
        /// <param name="data">定长浮点向量</param>
        /// <returns>行校验码</returns>
        private static uint Checksum(ReadOnlySpan<byte> data)
        {
            uint crc = 0;
            foreach (var word in MemoryMarshal.Cast<byte, ulong>(data))
            {
                crc = BitOperations.Crc32C(crc, word);
            }
            return data.Length % 8 == 0 ? crc : BitOperations.Crc32C(crc, MemoryMarshal.Read<uint>(data[^4..]));
        }
    }

    /// <summary>
    /// 最近使用顺序的只读数据块
    /// </summary>
    private readonly LinkedList<(Page Key, List<Entry> Rows, int Bytes)> pages = new();

    /// <summary>
    /// 同步缓存操作
    /// </summary>
    private readonly Lock gate = new();

    /// <summary>
    /// 当前缓存占用字节数
    /// </summary>
    internal int ResidentBytes { get; private set; }

    /// <summary>
    /// 按查询块计数的命中次数
    /// </summary>
    internal long Hits { get; private set; }

    /// <summary>
    /// 实际从缓存移除的块数
    /// </summary>
    internal long Evictions { get; private set; }

    /// <summary>
    /// 对账时立即释放已失效的缓存引用
    /// </summary>
    internal void Clear()
    {
        lock (gate)
        {
            pages.Clear();
            ResidentBytes = 0;
        }
    }

    /// <summary>
    /// 仅为仍在授权内且原件版本一致的资产写入特征
    /// </summary>
    /// <param name="space">特征空间</param>
    /// <param name="job">当前领取的原件版本及租约</param>
    /// <param name="vector">原始特征</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>实际写入行数</returns>
    internal Task<int> PutAsync(FeatureSpace space, ModelLease job, float[] vector, CancellationToken ct)
    {
        if (space.Dimension != vector.Length || space.Model.Length != 64 || !space.Model.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("特征空间无效", nameof(space));
        }
        var data = ExactSearch.Encode(vector);
        return db.ExecuteWriteAsync("""
            INSERT OR IGNORE INTO features(source,path,version,kind,model,dimension,data)
            SELECT a.source,a.path,a.version,$kind,$model,$dim,$blob FROM visible_assets a JOIN sources s ON s.id=a.source
            WHERE s.id=$source AND s.account=$account AND s.expires>unixepoch('subsec')*1000
              AND a.path=$path AND a.version=$version AND EXISTS(
                SELECT 1 FROM model_work w WHERE w.source=a.source AND w.path=a.path AND w.version=a.version
                  AND w.kind=$kind AND w.model=$model AND w.dimension=$dim AND w.id=$id AND w.epoch=$epoch
                  AND w.lease>unixepoch('subsec')*1000)
            """, p =>
        {
            Bind(p, space);
            p.AddWithValue("$id", job.Id);
            p.AddWithValue("$epoch", job.Epoch);
            p.AddWithValue("$path", job.Path);
            p.AddWithValue("$version", job.Version);
            p.AddWithValue("$blob", data);
        }, ct);
    }

    /// <summary>
    /// 仅在新代已经覆盖当前可见资产时原子切换, 旧代可按相同步骤回退
    /// </summary>
    /// <param name="space">候选特征空间</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>实际切换数量</returns>
    internal Task<int> ActivateAsync(FeatureSpace space, CancellationToken ct) => db.ExecuteWriteAsync("""
        INSERT OR REPLACE INTO active_models(source,kind,model,dimension)
        SELECT id,$kind,$model,$dim FROM sources s
        WHERE id=$source AND account=$account AND expires>unixepoch('subsec')*1000
          AND EXISTS(SELECT 1 FROM assets WHERE source=s.id)
          AND NOT EXISTS(SELECT 1 FROM assets a WHERE a.source=s.id AND NOT EXISTS(
            SELECT 1 FROM features f WHERE f.source=a.source AND f.path=a.path AND f.kind=$kind
              AND f.model=$model AND f.dimension=$dim AND f.encoding=1))
        """, p => Bind(p, space), ct);

    /// <summary>
    /// 为每个查询绑定完整的空间边界
    /// </summary>
    /// <param name="p">命令参数</param>
    /// <param name="space">特征空间</param>
    private static void Bind(Microsoft.Data.Sqlite.SqliteParameterCollection p, FeatureSpace space)
    {
        p.AddWithValue("$source", space.Source);
        p.AddWithValue("$account", space.Account);
        p.AddWithValue("$kind", space.Kind);
        p.AddWithValue("$model", space.Model);
        p.AddWithValue("$dim", space.Dimension);
    }

    /// <summary>
    /// 取得可见且活动的模型代次
    /// </summary>
    /// <param name="space">查询空间</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>数据版本或空</returns>
    private Task<long?> RevisionAsync(FeatureSpace space, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync("""
            SELECT revision FROM sources s JOIN active_models m ON m.source=s.id
            WHERE s.id=$source AND s.account=$account AND s.expires>unixepoch('subsec')*1000
              AND m.kind=$kind AND m.model=$model AND m.dimension=$dim
            """, r => (long?)r.GetInt64(0), p => Bind(p, space), ct);

    /// <summary>
    /// 以键集分页读取候选并复核代次
    /// </summary>
    /// <param name="space">特征空间</param>
    /// <param name="input">查询向量</param>
    /// <param name="k">返回上限</param>
    /// <param name="visible">当前有权访问的原件及版本</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>有序的精确结果</returns>
    internal async Task<Match[]> SearchAsync(FeatureSpace space, float[] input, int k, JsonArray visible, CancellationToken ct)
    {
        if (input.Length != space.Dimension || await RevisionAsync(space, ct) is not { } revision)
        {
            return [];
        }
        var allowed = new Dictionary<string, (long Modified, long Size)>(visible.Count, StringComparer.Ordinal);
        foreach (var item in visible)
        {
            allowed.Add(item!["path"]!.GetValue<string>(), (Number(item["modified"]!), Number(item["size"]!)));
        }
        var search = new ExactSearch(input, k);
        var after = "";
        var limit = Math.Clamp(2097152 / (space.Dimension * sizeof(float)), 32, 512);
        var remaining = capacity;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var key = new Page(space, revision, after);
            var rows = Cached(key);
            if (rows is not null)
            {
                foreach (var row in rows)
                {
                    remaining -= Size(row);
                    if (Visible(allowed, row.Path, row.Version))
                    {
                        search.Add(row.Path, row.Blob);
                    }
                }
                if (rows.Count < limit)
                {
                    break;
                }
                after = rows[^1].Path;
                continue;
            }

            // 未命中部分用同一只读快照流式处理, 只有能留在块池中的前缀才复制
            var page = new List<Entry>();
            var bytes = 0;
            await db.VisitAsync("""
                SELECT path,version,data FROM features f
                WHERE source=$source AND kind=$kind AND model=$model
                  AND dimension=$dim AND encoding=1 AND path>$after AND length(data)=4*$dim
                  AND EXISTS(SELECT 1 FROM sources WHERE id=$source AND account=$account AND revision=$rev)
                  AND EXISTS(SELECT 1 FROM visible_assets a WHERE a.source=f.source AND a.path=f.path AND a.version=f.version)
                ORDER BY path
                """, row =>
            {
                var path = row.GetString(0);
                var version = row.GetString(1);
                if (Visible(allowed, path, version))
                {
                    row.VisitBlob(2, (search, path), static (blob, state) => state.search.Add(state.path, blob));
                }
                if (remaining < bytes + 192 + (path.Length + version.Length) * 2 + space.Dimension * 4)
                {
                    remaining = 0;
                    page.Clear();
                    return;
                }
                var entry = new Entry(path, version, row.GetBytes(2));
                page.Add(entry);
                bytes += Size(entry);
                if (page.Count == limit)
                {
                    Remember(new Page(space, revision, after), page, remaining);
                    remaining -= bytes;
                    bytes = 0;
                    after = path;
                    page = new List<Entry>();
                }
            }, p =>
            {
                Bind(p, space);
                p.AddWithValue("$after", after);
                p.AddWithValue("$rev", revision);
            }, ct);
            if (page.Count > 0)
            {
                Remember(new Page(space, revision, after), page, remaining);
            }
            break;
        }
        return await RevisionAsync(space, ct) == revision ? search.Results() : [];
    }

    /// <summary>
    /// 将原件清单中的整数统一为长整数
    /// </summary>
    /// <param name="node">数值节点</param>
    /// <returns>清单整数</returns>
    private static long Number(JsonNode node) => node.AsValue().TryGetValue<long>(out var value)
        ? value : node.GetValue<int>();

    /// <summary>
    /// 用当前原件版本过滤候选, 不为每一行拼装字符串
    /// </summary>
    /// <param name="allowed">当前授权集合</param>
    /// <param name="path">相对路径</param>
    /// <param name="version">特征产生时的原件版本</param>
    /// <returns>是否允许算分</returns>
    private static bool Visible(Dictionary<string, (long Modified, long Size)> allowed, string path, string version)
    {
        var split = version.IndexOf('/');
        return split > 0 && allowed.TryGetValue(path, out var current) &&
            long.TryParse(version.AsSpan(0, split), out var modified) && modified == current.Modified &&
            long.TryParse(version.AsSpan(split + 1), out var size) && size == current.Size;
    }

    /// <summary>
    /// 最近命中的块移动至队首
    /// </summary>
    /// <param name="key">页键</param>
    /// <returns>缓存页或空</returns>
    private List<Entry>? Cached(Page key)
    {
        lock (gate)
        {
            for (var node = pages.First; node is not null; node = node.Next)
            {
                if (node.Value.Key == key)
                {
                    pages.Remove(node);
                    if (node.Value.Rows.Exists(static entry => !entry.Intact))
                    {
                        ResidentBytes -= node.Value.Bytes;
                        Evictions++;
                        return null;
                    }
                    pages.AddFirst(node);
                    Hits++;
                    return node.Value.Rows;
                }
            }
            return null;
        }
    }

    /// <summary>
    /// 保守计算路径, 版本, 对象和向量的驻留成本
    /// </summary>
    /// <param name="entry">特征行</param>
    /// <returns>估算字节数</returns>
    private static int Size(Entry entry) => 192 + (entry.Path.Length + entry.Version.Length) * 2 + entry.Blob.Length;

    /// <summary>
    /// 严格控制驻留容量并按最久未访问顺序淘汰
    /// </summary>
    /// <param name="key">页键</param>
    /// <param name="rows">查询结果</param>
    /// <param name="remaining">当前顺序查询尚可保留的字节数</param>
    private void Remember(Page key, List<Entry> rows, int remaining)
    {
        var size = rows.Sum(Size);
        if (size > remaining)
        {
            return;
        }
        lock (gate)
        {
            if (pages.Any(page => page.Key == key))
            {
                return;
            }
            while (ResidentBytes + size > capacity && pages.Last is { } tail)
            {
                ResidentBytes -= tail.Value.Bytes;
                pages.RemoveLast();
                Evictions++;
            }
            pages.AddFirst((key, rows, size));
            ResidentBytes += size;
        }
    }

    /// <summary>
    /// 以倒数排名融合各路已经过授权过滤的候选
    /// </summary>
    /// <param name="k">返回数量</param>
    /// <param name="lists">按相关性排序的路径集合</param>
    /// <returns>融合后的稳定排名</returns>
    internal static string[] Fuse(int k, params IEnumerable<string>[] lists) =>
        lists.SelectMany(list => list.Distinct(StringComparer.Ordinal).Take(Math.Max(100, k * 5))
                .Select((id, index) => (Id: id, Score: 1d / (61 + index))))
            .GroupBy(row => row.Id, StringComparer.Ordinal)
            .OrderByDescending(group => group.Sum(row => row.Score))
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Take(k).Select(group => group.Key).ToArray();
}
