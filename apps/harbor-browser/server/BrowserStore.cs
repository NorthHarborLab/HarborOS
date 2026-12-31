using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Harbor.Sqlite;

namespace Harbor.Browser.Server;

/// <summary>
/// 表示数据库中持久化的单个会话仓内部记录
/// </summary>
/// <param name="Id">会话仓唯一标识</param>
/// <param name="AccountId">归属 OS 账号标识</param>
/// <param name="Name">会话仓名称</param>
/// <param name="Kind">会话仓类型 (anonymous 或 authenticated)</param>
/// <param name="UpstreamProxyUrl">可选上游代理地址</param>
/// <param name="SealedArchiveName">加密封存文件名 (未封存时为空)</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
internal sealed record StoredBrowserProfile(
    string Id,
    long AccountId,
    string Name,
    string Kind,
    string? UpstreamProxyUrl,
    string? SealedArchiveName,
    long CreatedAtMs);

/// <summary>
/// 通过 Harbor.Sqlite 写门控管理账号级隔离的浏览器会话仓, 书签与限时内网授权数据
/// </summary>
internal sealed partial class BrowserStore
{
    /// <summary>
    /// 受写门控保护的软件私有嵌入式 SQLite 数据库实例
    /// </summary>
    private readonly SqliteDatabase _db;

    /// <summary>
    /// 可覆盖的系统时钟委托, 便于单元测试精确验证内网授权 TTL 到期行为
    /// </summary>
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>
    /// 使用已初始化迁移的 SqliteDatabase 创建浏览器数据存储门面
    /// </summary>
    /// <param name="database">嵌入式 SQLite 数据库门控实例</param>
    /// <param name="clock">可选自定义 UTC 时钟源</param>
    public BrowserStore(SqliteDatabase database, Func<DateTimeOffset>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        _db = database;
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// 获取当前时钟的 UTC 毫秒时间戳
    /// </summary>
    /// <returns>UTC Unix 毫秒数</returns>
    public long NowMs() => _clock().ToUnixTimeMilliseconds();

    /// <summary>
    /// 将 UTC 毫秒时间戳格式化为标准 ISO-8601 字符串
    /// </summary>
    /// <param name="timestampMs">UTC 毫秒时间戳</param>
    /// <returns>ISO-8601 UTC 字符串</returns>
    public static string FormatIso(long timestampMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(timestampMs).UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>
    /// 列出指定账号拥有的全部浏览器会话仓, 若首次访问尚无记录则自动创建默认匿名公开仓
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="isEnglish">首选语言是否为英文 (决定首次种子仓名称)</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按创建时间升序排列的会话仓 DTO 列表</returns>
    public async Task<IReadOnlyList<BrowserProfileDto>> ListProfilesAsync(
        long accountId,
        bool isEnglish,
        CancellationToken cancellationToken = default)
    {
        var rows = await QueryStoredProfilesAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            var defaultName = isEnglish ? "Anonymous Public Vault" : "匿名公开沙箱仓";
            await CreateProfileAsync(
                    accountId,
                    new BrowserCreateProfileRequest(defaultName, "anonymous", null),
                    cancellationToken)
                .ConfigureAwait(false);
            rows = await QueryStoredProfilesAsync(accountId, cancellationToken).ConfigureAwait(false);
        }

        return rows.Select(ToProfileDto).ToArray();
    }

    /// <summary>
    /// 按账号与会话仓标识精确查询单条内部会话仓记录
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="profileId">会话仓标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>找到的会话仓记录, 不存在或归属其他账号时返回 null</returns>
    public Task<StoredBrowserProfile?> GetStoredProfileAsync(
        long accountId,
        string profileId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return Task.FromResult<StoredBrowserProfile?>(null);
        }

        return _db.QuerySingleOrDefaultAsync(
            """
            SELECT id, account_id, name, kind, upstream_proxy_url, sealed_archive_name, created_at_ms
            FROM browser_profiles
            WHERE id = $id AND account_id = $account;
            """,
            MapStoredProfile,
            p =>
            {
                p.AddWithValue("$id", profileId.Trim());
                p.AddWithValue("$account", accountId);
            },
            cancellationToken);
    }

    /// <summary>
    /// 按账号和仓编号解析观察目标, 只有匿名占位符可按需选择或创建本账号的匿名仓
    /// </summary>
    /// <param name="accountId">当前账号标识</param>
    /// <param name="profileId">请求的会话仓标识</param>
    /// <param name="expectedKind">调用方声明的会话仓类型</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>匹配的内部会话仓记录</returns>
    public async Task<StoredBrowserProfile> ResolveProfileForMcpAsync(
        long accountId,
        string profileId,
        string expectedKind,
        CancellationToken cancellationToken = default)
    {
        var normalizedKind = NormalizeProfileKind(expectedKind);
        var existing = await GetStoredProfileAsync(accountId, profileId, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            if (!string.Equals(existing.Kind, normalizedKind, StringComparison.Ordinal))
            {
                throw new BrowserApiException(
                    400,
                    "profile_kind_mismatch",
                    "请求的会话仓类型与实际配置不一致",
                    "Requested profileKind does not match stored profile kind");
            }

            return existing;
        }

        if (normalizedKind != "anonymous" || profileId != "anon-ephemeral")
        {
            throw new BrowserApiException(
                404,
                "profile_not_found",
                "未找到指定的浏览器会话仓",
                "Browser profile was not found");
        }

        var profiles = await QueryStoredProfilesAsync(accountId, cancellationToken).ConfigureAwait(false);
        var firstAnon = profiles.FirstOrDefault(static p => p.Kind == "anonymous");
        if (firstAnon is not null)
        {
            return firstAnon;
        }

        var created = await CreateProfileAsync(
                accountId,
                new BrowserCreateProfileRequest("Anonymous Ephemeral Vault", "anonymous", null),
                cancellationToken)
            .ConfigureAwait(false);
        return (await GetStoredProfileAsync(accountId, created.Id, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// 校验会话仓类型与可选上游代理地址后创建归属当前账号的新会话仓
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="request">创建请求载荷</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新建会话仓 DTO</returns>
    public async Task<BrowserProfileDto> CreateProfileAsync(
        long accountId,
        BrowserCreateProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length is 0 or > 80)
        {
            throw new BrowserApiException(
                400,
                "invalid_profile_name",
                "会话仓名称长度须在 1 到 80 个字符之间",
                "Profile name must be between 1 and 80 characters");
        }

        var kind = NormalizeProfileKind(request.Kind);
        var upstream = NormalizeUpstreamProxyUrl(request.UpstreamProxyUrl);
        var id = "prf_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var now = NowMs();

        await _db.ExecuteWriteAsync(
                """
                INSERT INTO browser_profiles (id, account_id, name, kind, upstream_proxy_url, sealed_archive_name, created_at_ms, updated_at_ms)
                VALUES ($id, $account, $name, $kind, $proxy, NULL, $now, $now);
                """,
                p =>
                {
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$name", name);
                    p.AddWithValue("$kind", kind);
                    p.AddWithValue("$proxy", (object?)upstream ?? DBNull.Value);
                    p.AddWithValue("$now", now);
                },
                cancellationToken)
            .ConfigureAwait(false);

        return new BrowserProfileDto(id, name, kind, upstream, Sealed: false, FormatIso(now));
    }

    /// <summary>
    /// 更新已登录个人会话仓的加密封存归档文件名记录
    /// </summary>
    /// <param name="accountId">归属账号标识</param>
    /// <param name="profileId">会话仓标识</param>
    /// <param name="sealedArchiveName">封存文件名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>更新完成任务</returns>
    public Task MarkProfileSealedAsync(
        long accountId,
        string profileId,
        string sealedArchiveName,
        CancellationToken cancellationToken = default)
    {
        var now = NowMs();
        return _db.ExecuteWriteAsync(
            """
            UPDATE browser_profiles
            SET sealed_archive_name = $archive, updated_at_ms = $now
            WHERE id = $id AND account_id = $account AND kind = 'authenticated';
            """,
            p =>
            {
                p.AddWithValue("$archive", sealedArchiveName);
                p.AddWithValue("$now", now);
                p.AddWithValue("$id", profileId);
                p.AddWithValue("$account", accountId);
            },
            cancellationToken);
    }

    /// <summary>
    /// 在单个事务中删除归属当前账号的会话仓及关联内网授权记录
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="profileId">待删除会话仓标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>存在并成功删除时返回先前关联的封存归档文件名元组</returns>
    public async Task<(bool Deleted, string? SealedArchiveName)> DeleteProfileAsync(
        long accountId,
        string profileId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return (false, null);
        }

        var cleanId = profileId.Trim();
        return await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var existing = await tx.QuerySingleOrDefaultAsync(
                "SELECT sealed_archive_name FROM browser_profiles WHERE id = $id AND account_id = $account;",
                static r => (Found: true, Archive: r.GetNullableString(0)),
                p =>
                {
                    p.AddWithValue("$id", cleanId);
                    p.AddWithValue("$account", accountId);
                },
                token).ConfigureAwait(false);
            if (!existing.Found)
            {
                return (false, (string?)null);
            }

            await tx.ExecuteAsync(
                "DELETE FROM intranet_grants WHERE profile_id = $id AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$id", cleanId);
                    p.AddWithValue("$account", accountId);
                },
                token).ConfigureAwait(false);

            var removed = await tx.ExecuteAsync(
                "DELETE FROM browser_profiles WHERE id = $id AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$id", cleanId);
                    p.AddWithValue("$account", accountId);
                },
                token).ConfigureAwait(false);

            return (removed > 0, existing.Archive);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 查询指定账号收藏的全部书签列表
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按创建时间倒序排列的书签 DTO 列表</returns>
    public async Task<IReadOnlyList<BrowserBookmarkDto>> ListBookmarksAsync(
        long accountId,
        CancellationToken cancellationToken = default)
    {
        var list = await _db.QueryListAsync(
                """
                SELECT id, title, url, created_at_ms
                FROM browser_bookmarks
                WHERE account_id = $account
                ORDER BY created_at_ms DESC;
                """,
                static row => new BrowserBookmarkDto(
                    row.GetString(0),
                    row.GetString(1),
                    row.GetString(2),
                    FormatIso(row.GetInt64(3))),
                p => p.AddWithValue("$account", accountId),
                cancellationToken)
            .ConfigureAwait(false);
        return list;
    }

    /// <summary>
    /// 校验网址安全协议后为当前账号新增书签收藏
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="request">新增书签请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已持久化的书签 DTO</returns>
    public async Task<BrowserBookmarkDto> CreateBookmarkAsync(
        long accountId,
        BrowserCreateBookmarkRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IpSecurityGuard.TryValidateHttpUrl(request.Url, out var uri))
        {
            throw new BrowserApiException(
                400,
                "invalid_bookmark_url",
                "书签地址必须是合法的 http:// 或 https:// 链接",
                "Bookmark URL must be a valid http:// or https:// address");
        }

        var title = string.IsNullOrWhiteSpace(request.Title)
            ? uri.Host
            : request.Title.Trim();
        if (title.Length > 160)
        {
            title = title[..160];
        }

        var id = "bmk_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var now = NowMs();
        var cleanUrl = uri.AbsoluteUri;

        await _db.ExecuteWriteAsync(
                """
                INSERT INTO browser_bookmarks (id, account_id, title, url, created_at_ms)
                VALUES ($id, $account, $title, $url, $now);
                """,
                p =>
                {
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$title", title);
                    p.AddWithValue("$url", cleanUrl);
                    p.AddWithValue("$now", now);
                },
                cancellationToken)
            .ConfigureAwait(false);

        return new BrowserBookmarkDto(id, title, cleanUrl, FormatIso(now));
    }

    /// <summary>
    /// 删除归属当前账号的指定书签记录
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="bookmarkId">书签标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>命中并删除时返回 true</returns>
    public async Task<bool> DeleteBookmarkAsync(
        long accountId,
        string bookmarkId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(bookmarkId))
        {
            return false;
        }

        var affected = await _db.ExecuteWriteAsync(
                "DELETE FROM browser_bookmarks WHERE id = $id AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$id", bookmarkId.Trim());
                    p.AddWithValue("$account", accountId);
                },
                cancellationToken)
            .ConfigureAwait(false);
        return affected > 0;
    }

    /// <summary>
    /// 列出指定账号当前未过期的内网访问授权记录并顺带清理已过期条目
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>活跃内网访问授权 DTO 列表</returns>
    public async Task<IReadOnlyList<BrowserIntranetGrantDto>> ListActiveIntranetGrantsAsync(
        long accountId,
        CancellationToken cancellationToken = default)
    {
        var now = NowMs();
        await _db.ExecuteWriteAsync(
                "DELETE FROM intranet_grants WHERE account_id = $account AND expires_at_ms <= $now;",
                p =>
                {
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$now", now);
                },
                cancellationToken)
            .ConfigureAwait(false);

        var rows = await _db.QueryListAsync(
                """
                SELECT id, profile_id, host_or_cidr, allowed_ports_json, ttl_minutes, reason, created_at_ms, expires_at_ms
                FROM intranet_grants
                WHERE account_id = $account AND expires_at_ms > $now
                ORDER BY created_at_ms DESC;
                """,
                static row =>
                {
                    var ports = JsonSerializer.Deserialize(row.GetString(3), BrowserJsonContext.Default.Int32Array) ?? [];
                    return new BrowserIntranetGrantDto(
                        row.GetString(0),
                        row.GetString(1),
                        row.GetString(2),
                        ports,
                        row.GetInt32(4),
                        row.GetString(5),
                        FormatIso(row.GetInt64(6)),
                        FormatIso(row.GetInt64(7)));
                },
                p =>
                {
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$now", now);
                },
                cancellationToken)
            .ConfigureAwait(false);
        return rows;
    }

    /// <summary>
    /// 校验目标会话仓归属, 内网范围与 TTL 边界后持久化新建 Sudo 内网访问授权
    /// </summary>
    /// <param name="accountId">已通过 Sudo 核验的账号标识</param>
    /// <param name="request">内网授权创建载荷</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新建的内网访问授权 DTO</returns>
    public async Task<BrowserIntranetGrantDto> CreateIntranetGrantAsync(
        long accountId,
        BrowserCreateIntranetGrantRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var profile = await GetStoredProfileAsync(accountId, request.ProfileId, cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            throw new BrowserApiException(
                404,
                "profile_not_found",
                "授权绑定的会话仓不存在",
                "Target browser profile for intranet grant does not exist");
        }

        if (request.TtlMinutes is < 1 or > 1440)
        {
            throw new BrowserApiException(
                400,
                "invalid_grant_ttl",
                "内网授权有效时长须介于 1 至 1440 分钟之间",
                "Intranet grant TTL must be between 1 and 1440 minutes");
        }

        var reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length is < 2 or > 240)
        {
            throw new BrowserApiException(
                400,
                "invalid_grant_reason",
                "请填写 2 到 240 字的内网访问授权审计原因",
                "Intranet grant reason must be between 2 and 240 characters");
        }

        var distinctPorts = (request.AllowedPorts ?? [])
            .Distinct()
            .OrderBy(static p => p)
            .ToArray();
        if (!IpSecurityGuard.TryValidateIntranetGrantTarget(
                request.HostOrCidr,
                distinctPorts,
                out var normalizedTarget,
                out var errorReason))
        {
            throw new BrowserApiException(
                400,
                "invalid_intranet_target",
                $"内网授权目标校验未通过: {errorReason}",
                "Invalid or forbidden intranet grant target or ports");
        }

        var id = "ing_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var now = NowMs();
        var expiresAt = now + (request.TtlMinutes * 60_000L);
        var portsJson = JsonSerializer.Serialize(distinctPorts, BrowserJsonContext.Default.Int32Array);

        await _db.ExecuteWriteAsync(
                """
                INSERT INTO intranet_grants (id, account_id, profile_id, host_or_cidr, allowed_ports_json, ttl_minutes, reason, created_at_ms, expires_at_ms)
                VALUES ($id, $account, $profile, $target, $ports, $ttl, $reason, $now, $expires);
                """,
                p =>
                {
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$profile", profile.Id);
                    p.AddWithValue("$target", normalizedTarget);
                    p.AddWithValue("$ports", portsJson);
                    p.AddWithValue("$ttl", request.TtlMinutes);
                    p.AddWithValue("$reason", reason);
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$expires", expiresAt);
                },
                cancellationToken)
            .ConfigureAwait(false);

        return new BrowserIntranetGrantDto(
            id,
            profile.Id,
            normalizedTarget,
            distinctPorts,
            request.TtlMinutes,
            reason,
            FormatIso(now),
            FormatIso(expiresAt));
    }

    /// <summary>
    /// 立即吊销删除归属当前账号的指定内网访问授权记录
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="grantId">授权记录标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>命中并吊销时返回 true</returns>
    public async Task<bool> DeleteIntranetGrantAsync(
        long accountId,
        string grantId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(grantId))
        {
            return false;
        }

        var removed = await _db.ExecuteWriteAsync(
                "DELETE FROM intranet_grants WHERE id = $id AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$id", grantId.Trim());
                    p.AddWithValue("$account", accountId);
                },
                cancellationToken)
            .ConfigureAwait(false);
        return removed > 0;
    }

    /// <summary>
    /// 核验指定 (accountId, profileId) 在当前时刻是否拥有精确匹配目标主机/CIDR 与端口的未过期内网授权
    /// </summary>
    /// <param name="accountId">会话归属账号标识</param>
    /// <param name="profileId">会话绑定的会话仓标识</param>
    /// <param name="requestHost">出站请求原始主机名或 IP</param>
    /// <param name="resolvedIp">单次解析得到的目标 IPAddress</param>
    /// <param name="port">目标 TCP 端口</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>存在有效匹配授权时返回匹配的授权 ID, 否则返回 null</returns>
    public async Task<string?> MatchActiveIntranetGrantAsync(
        long accountId,
        string profileId,
        string requestHost,
        IPAddress resolvedIp,
        int port,
        CancellationToken cancellationToken = default)
    {
        var now = NowMs();
        var candidates = await _db.QueryListAsync(
                """
                SELECT id, host_or_cidr, allowed_ports_json
                FROM intranet_grants
                WHERE account_id = $account AND profile_id = $profile AND expires_at_ms > $now;
                """,
                static row => (Id: row.GetString(0), HostOrCidr: row.GetString(1), PortsJson: row.GetString(2)),
                p =>
                {
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$profile", profileId);
                    p.AddWithValue("$now", now);
                },
                cancellationToken)
            .ConfigureAwait(false);

        foreach (var candidate in candidates)
        {
            var ports = JsonSerializer.Deserialize(candidate.PortsJson, BrowserJsonContext.Default.Int32Array);
            if (ports is null || !ports.Contains(port))
            {
                continue;
            }

            if (IpSecurityGuard.MatchesHostOrCidr(candidate.HostOrCidr, requestHost, resolvedIp))
            {
                return candidate.Id;
            }
        }

        return null;
    }

    /// <summary>
    /// 查询账号下原始会话仓记录列表
    /// </summary>
    /// <param name="accountId">账号标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按创建时间升序排列的内部记录</returns>
    private Task<List<StoredBrowserProfile>> QueryStoredProfilesAsync(
        long accountId,
        CancellationToken cancellationToken) =>
        _db.QueryListAsync(
            """
            SELECT id, account_id, name, kind, upstream_proxy_url, sealed_archive_name, created_at_ms
            FROM browser_profiles
            WHERE account_id = $account
            ORDER BY created_at_ms ASC;
            """,
            MapStoredProfile,
            p => p.AddWithValue("$account", accountId),
            cancellationToken);

    /// <summary>
    /// 将数据库行映射为内部会话仓记录
    /// </summary>
    /// <param name="row">SQLite 数据行</param>
    /// <returns>内部会话仓记录</returns>
    private static StoredBrowserProfile MapStoredProfile(SqliteRow row) =>
        new(
            row.GetString(0),
            row.GetInt64(1),
            row.GetString(2),
            row.GetString(3),
            row.GetNullableString(4),
            row.GetNullableString(5),
            row.GetInt64(6));

    /// <summary>
    /// 将内部会话仓记录转换为对外 DTO
    /// </summary>
    /// <param name="stored">内部会话仓记录</param>
    /// <returns>前端会话仓 DTO</returns>
    private static BrowserProfileDto ToProfileDto(StoredBrowserProfile stored) =>
        new(
            stored.Id,
            stored.Name,
            stored.Kind,
            stored.UpstreamProxyUrl,
            Sealed: !string.IsNullOrWhiteSpace(stored.SealedArchiveName),
            FormatIso(stored.CreatedAtMs));

    /// <summary>
    /// 校验并规范化会话仓模式名称
    /// </summary>
    /// <param name="rawKind">原始类型文本</param>
    /// <returns>规范化后的 anonymous 或 authenticated</returns>
    private static string NormalizeProfileKind(string? rawKind)
    {
        var normalized = (rawKind ?? string.Empty).Trim().ToLowerInvariant();
        if (normalized is not ("anonymous" or "authenticated"))
        {
            throw new BrowserApiException(
                400,
                "invalid_profile_kind",
                "会话仓类型仅支持 anonymous 或 authenticated",
                "Profile kind must be either 'anonymous' or 'authenticated'");
        }

        return normalized;
    }

    /// <summary>
    /// 校验并规范化可选上游代理地址 (仅允许无内嵌账号密码的 http:// 或 socks5:// 代理端点)
    /// </summary>
    /// <param name="rawProxyUrl">原始上游代理地址</param>
    /// <returns>清洗后的代理 URL 或 null</returns>
    private static string? NormalizeUpstreamProxyUrl(string? rawProxyUrl)
    {
        if (string.IsNullOrWhiteSpace(rawProxyUrl))
        {
            return null;
        }

        var trimmed = rawProxyUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            throw new BrowserApiException(
                400,
                "invalid_upstream_proxy",
                "上游代理地址格式无效, 仅支持 http://host:port 或 socks5://host:port",
                "Upstream proxy URL must be a valid http://host:port or socks5://host:port");
        }

        var scheme = uri.Scheme.ToLowerInvariant();
        if (scheme is not ("http" or "socks5") ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.Port is <= 0 or > 65535 ||
            uri.PathAndQuery != "/")
        {
            throw new BrowserApiException(
                400,
                "invalid_upstream_proxy",
                "上游代理地址仅支持不带路径与凭据的 http://host:port 或 socks5://host:port",
                "Upstream proxy URL only supports http://host:port or socks5://host:port without path or userinfo");
        }

        return $"{scheme}://{uri.Host}:{uri.Port.ToString(CultureInfo.InvariantCulture)}";
    }
}
