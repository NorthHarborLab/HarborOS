using System.Security.Cryptography;
using System.Text;
using MistyBerry.Sqlite;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 在单次写事务内裁决冲突, 保存证据, 并拒绝已失效的异步写入
/// </summary>
internal sealed partial class MindStore
{
    /// <summary>
    /// 处理用户手工提交, 只有带版本的明确编辑才能修改现行内容
    /// </summary>
    /// <param name="accountId">账号标识</param>
    /// <param name="input">用户提交的记忆与编辑意图</param>
    /// <param name="sourceRef">由服务端提供的来源引用</param>
    /// <param name="prefersEnglish">首次初始化时的语言偏好</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已提交的现行或待确认记忆</returns>
    public async Task<MindMemoryItemDto> UpsertMemoryAsync(long accountId, MindUpsertMemoryRequest input,
        string? sourceRef, bool prefersEnglish, CancellationToken ct = default)
    {
        await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct);
        return await WriteMemoryAsync(accountId, input, sourceRef ?? "manual-crystal", null, ct) ?? throw StaleMemory();
    }

    /// <summary>
    /// 以来源事件和推理前的修订号提交对话结果, 未确认的建议不得改写事实
    /// </summary>
    /// <param name="accountId">已初始化的账号</param>
    /// <param name="input">本地规则决定的写入动作</param>
    /// <param name="sourceRef">带唯一来源事件号的对话引用</param>
    /// <param name="revision">开始判断前读取的修订号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>实际提交条目, 修订失效或来源已删除时返回空值</returns>
    internal Task<MindMemoryItemDto?> CommitChatMemoryAsync(long accountId, MindUpsertMemoryRequest input,
        string sourceRef, long revision, CancellationToken ct) =>
        WriteMemoryAsync(accountId, input, sourceRef, revision, ct);

    /// <summary>
    /// 在写队列内复核授权修订, 去重来源事件并写入条目和证据
    /// </summary>
    /// <param name="accountId">当前账号</param>
    /// <param name="input">请求条目</param>
    /// <param name="source">服务端提供的来源</param>
    /// <param name="revision">对话写入所需的修订, 手工编辑传空</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>提交回执或过期结果的空值</returns>
    private Task<MindMemoryItemDto?> WriteMemoryAsync(long accountId, MindUpsertMemoryRequest input, string source,
        long? revision, CancellationToken ct) =>
        CommitWithFenceAsync<MindMemoryItemDto?>(async (tx, token) =>
        {
            if (!await CheckMemoryFenceAsync(tx, accountId, token))
            {
                if (revision.HasValue)
                {
                    return null;
                }
                throw RestoreMismatch();
            }
            if (revision.HasValue && revision != await tx.QueryScalarInt64Async(
                "SELECT memory_revision FROM mind_accounts WHERE account_id=$a;", p => p.AddWithValue("$a", accountId), token))
            {
                return null;
            }

            var now = NowMs();
            var items = await ReadMemoriesAsync(tx, accountId, now, token);
            string? eventKey = null;
            if (revision.HasValue)
            {
                var key = $"{source}\n{input.Purpose ?? "chat"}";
                eventKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
                var prior = await tx.QuerySingleOrDefaultAsync("""
                    SELECT memory_id,version FROM mind_memory_receipts WHERE account_id=$a AND event_key=$key;
                    """, r => (Found: true, Id: r.GetNullableString(0), Version: r.GetNullableInt64(1)), p =>
                {
                    p.AddWithValue("$a", accountId);
                    p.AddWithValue("$key", eventKey);
                }, token);
                if (prior.Found)
                {
                    return items.FirstOrDefault(x => x.MemoryId == prior.Id && x.Version == prior.Version);
                }
            }

            var next = ResolveMemory(items, input, source, now);
            await tx.ExecuteAsync("DELETE FROM mind_memories WHERE account_id=$a AND expires_at_ms<=$now;", p =>
            {
                p.AddWithValue("$a", accountId);
                p.AddWithValue("$now", now);
            }, token);
            var old = items.Find(x => x.MemoryId == next.MemoryId);
            if (old?.Version != next.Version)
            {
                await SaveMemoryVersionAsync(tx, accountId, next, items, token);
            }
            await tx.ExecuteAsync("""
                INSERT OR IGNORE INTO mind_memory_evidence(account_id,memory_id,version,source_ref,recorded_at_ms)
                    VALUES($a,$id,$v,$source,$now);
                INSERT INTO mind_memory_receipts(account_id,event_key,memory_id,version)
                    SELECT $a,$key,$id,$v WHERE $key IS NOT NULL;
                """, p =>
            {
                p.AddWithValue("$a", accountId);
                p.AddWithValue("$id", next.MemoryId);
                p.AddWithValue("$v", next.Version);
                p.AddWithValue("$source", source);
                p.AddWithValue("$now", now);
                p.AddWithValue("$key", (object?)eventKey ?? DBNull.Value);
            }, token);
            var result = (await ReadMemoriesAsync(tx, accountId, now, token)).Single(x => x.MemoryId == next.MemoryId);
            await ReviseMemoryAsync(tx, accountId, token);
            return result;
        }, ct);

    /// <summary>
    /// 以项目, 用途和标题确定属性, 仅在有明确依据时生成新版本
    /// </summary>
    /// <param name="items">当前账号有效记忆</param>
    /// <param name="request">原始请求</param>
    /// <param name="source">服务端标识的来源</param>
    /// <param name="now">提交时间戳, 单位毫秒</param>
    /// <returns>待写入版本或只需要补证据的原条目</returns>
    private static MindMemoryItemDto ResolveMemory(List<MindMemoryItemDto> items, MindUpsertMemoryRequest request,
        string source, long now)
    {
        var action = request.Action ?? "upsert";
        var target = items.Find(x => x.MemoryId == request.MemoryId);
        if (action is "correct" or "confirm")
        {
            if (target is null || target.Version != request.ExpectedVersion ||
                target.Status != (action == "confirm" ? "pending" : "active"))
            {
                throw StaleMemory();
            }
            if (action == "confirm")
            {
                request = request with
                {
                    Kind = target.Kind, Title = target.Title, Content = target.Content, ProjectId = target.ProjectId,
                    Purpose = target.Purpose, Sensitivity = target.Sensitivity, Locked = target.Locked
                };
            }
        }
        else if (action is not ("suggest" or "change" or "upsert") || request.MemoryId is not null)
        {
            throw StaleMemory();
        }

        var title = (request.Title ?? "").Trim();
        var text = (request.Content ?? "").Trim();
        var project = MindCortexService.NormalizeProject(request.ProjectId ?? target?.ProjectId);
        var purpose = request.Purpose ?? target?.Purpose ?? "chat";
        var kind = request.Kind?.Trim().ToLowerInvariant() ?? "fact";
        var sensitivity = request.Sensitivity;
        if (title.Length is 0 or > 120 || text.Length is 0 or > 2000 || purpose is not ("chat" or "journal") ||
            sensitivity is not ("normal" or "local_only") || request.TtlHours is < 0 or > 8760 ||
            kind is not ("preference" or "fact" or "episodic" or "ephemeral"))
        {
            throw new MindApiException(400, "invalid_request", "记忆内容或范围无效", "Invalid memory content or scope.");
        }
        var slot = items.Where(x => x.ProjectId == project && x.Purpose == purpose &&
            string.Equals(x.Title, title, StringComparison.OrdinalIgnoreCase)).ToList();
        var active = slot.Find(x => x.Status == "active");
        if (action == "correct")
        {
            if (target!.ProjectId != project || target.Purpose != purpose || active is not null && active != target)
            {
                throw StaleMemory();
            }
            active = target;
        }
        else if (action == "confirm")
        {
            if (active?.Locked == true || active?.MemoryId != target!.ConflictWith ||
                active?.Sensitivity == "local_only" && sensitivity != "local_only")
            {
                throw StaleMemory();
            }
        }
        else
        {
            var duplicate = slot.Find(x => x.Kind == kind && x.Content == text && x.Sensitivity == sensitivity &&
                (x.Status == "active" || action == "suggest" || x.ConflictWith == active?.MemoryId && active is not null));
            if (duplicate is not null && !(action == "change" && duplicate.Status == "pending" && active?.Locked == false))
            {
                return duplicate;
            }
        }

        var pending = action == "suggest" || active is not null &&
            (action == "upsert" || action == "change" && (active.Locked || active.Sensitivity != sensitivity));
        var previous = pending ? null : active ?? target;
        if (previous is null && items.Count >= MaxMemoriesPerAccount)
        {
            throw new MindApiException(429, "memory_limit_reached", "记忆条目数量已达上限", "Memory capacity limit reached.");
        }
        var locked = source.StartsWith("explicit-chat:", StringComparison.Ordinal) && previous?.Locked == true ||
            action != "suggest" && request.Locked;
        long? expires = request.TtlHours switch
        {
            > 0 => now + request.TtlHours.Value * 3600_000L,
            _ when pending => now + 7 * 86400_000L,
            null when action == "correct" => previous?.ExpiresAtMs,
            null when action == "confirm" && active?.ExpiresAtMs is long deadline => deadline,
            _ when kind == "ephemeral" => now + 48 * 3600_000L,
            _ => null,
        };
        var related = request.RelatedIds ?? (previous?.Sensitivity == sensitivity ? previous.RelatedIds : null) ?? [];
        return new MindMemoryItemDto(previous?.MemoryId ?? NewId("mem"), kind, title, text, source, sensitivity, locked,
            (previous?.Version ?? 0) + 1, expires, now, project, pending ? "pending" : "active", purpose, 1,
            related, pending ? active?.MemoryId : null, now);
    }

    /// <summary>
    /// 保留旧版本区间, 更新当前记录与一跳关系, 删除已被明确纠正的旧建议
    /// </summary>
    /// <param name="tx">已核对授权和修订号的事务</param>
    /// <param name="accountId">账号编号</param>
    /// <param name="item">待写入的记忆版本</param>
    /// <param name="items">本次变更前同账号有效记忆</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>版本和关联保存任务</returns>
    private static async Task SaveMemoryVersionAsync(SqliteWriteSession tx, long accountId, MindMemoryItemDto item,
        List<MindMemoryItemDto> items, CancellationToken ct)
    {
        var old = items.Find(x => x.MemoryId == item.MemoryId);
        if (item.Status == "active" && (old?.Content != item.Content || old.Title != item.Title || old.Status == "pending"))
        {
            await tx.ExecuteAsync("""
                DELETE FROM mind_memories WHERE account_id=$a AND status='pending' AND memory_id<>$id AND
                    (conflict_with=$id OR (project_id=$project AND purpose=$purpose AND title=$title COLLATE NOCASE));
                """, p =>
            {
                p.AddWithValue("$a", accountId);
                p.AddWithValue("$id", item.MemoryId);
                p.AddWithValue("$project", item.ProjectId);
                p.AddWithValue("$purpose", item.Purpose);
                p.AddWithValue("$title", item.Title);
            }, ct);
        }
        await tx.ExecuteAsync("""
            INSERT INTO mind_memories(memory_id,account_id,kind,title,content,source_ref,sensitivity,locked,auth_generation,
                expires_at_ms,version,created_at_ms,updated_at_ms,project_id,purpose,status,conflict_with)
            VALUES($id,$a,$kind,$title,$text,$source,$sens,$locked,(SELECT auth_generation FROM mind_accounts WHERE account_id=$a),
                $exp,$ver,$now,$now,$project,$purpose,$status,$conflict)
            ON CONFLICT(memory_id) DO UPDATE SET kind=$kind,title=$title,content=$text,source_ref=$source,
                sensitivity=$sens,locked=$locked,expires_at_ms=$exp,version=$ver,created_at_ms=$now,updated_at_ms=$now,
                status=$status,conflict_with=$conflict WHERE account_id=$a AND version=$ver-1;
            """, p =>
        {
            p.AddWithValue("$id", item.MemoryId);
            p.AddWithValue("$a", accountId);
            p.AddWithValue("$kind", item.Kind);
            p.AddWithValue("$title", item.Title);
            p.AddWithValue("$text", item.Content);
            p.AddWithValue("$source", item.SourceRef!);
            p.AddWithValue("$sens", item.Sensitivity);
            p.AddWithValue("$locked", item.Locked);
            p.AddWithValue("$exp", (object?)item.ExpiresAtMs ?? DBNull.Value);
            p.AddWithValue("$ver", item.Version);
            p.AddWithValue("$now", item.UpdatedAtMs);
            p.AddWithValue("$project", item.ProjectId);
            p.AddWithValue("$purpose", item.Purpose);
            p.AddWithValue("$status", item.Status);
            p.AddWithValue("$conflict", (object?)item.ConflictWith ?? DBNull.Value);
        }, ct);

        var targets = (item.RelatedIds ?? []).Distinct(StringComparer.Ordinal).ToArray();
        foreach (var id in targets)
        {
            var target = items.Find(x => x.MemoryId == id);
            if (targets.Length > 8 || id == item.MemoryId || target is null || target.Status != "active" ||
                target.ProjectId != item.ProjectId || target.Sensitivity != item.Sensitivity || target.Purpose != item.Purpose ||
                target.RelatedIds is { Length: >= 8 } && !target.RelatedIds.Contains(item.MemoryId))
            {
                throw new MindApiException(400, "invalid_memory_relation", "无法关联所选记忆", "Invalid memory relation.");
            }
            await tx.ExecuteAsync("""
                INSERT INTO mind_memory_edges(account_id,origin,origin_version,target,target_version,source_ref)
                VALUES($a,$id,$v,$to,$toVer,$source);
                """, p =>
            {
                p.AddWithValue("$a", accountId);
                p.AddWithValue("$id", item.MemoryId);
                p.AddWithValue("$v", item.Version);
                p.AddWithValue("$to", id);
                p.AddWithValue("$toVer", target.Version);
                p.AddWithValue("$source", item.SourceRef!);
            }, ct);
        }
    }
}
