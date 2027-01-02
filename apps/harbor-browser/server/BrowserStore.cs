using System.Globalization;
using System.Security.Cryptography;
using MistyBerry.Sqlite;

namespace MistyBerry.Browser.Server;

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
/// <param name="CollaborationArchiveName">单独封存的协作环境文件名</param>
/// <param name="PersonalDefault">手动浏览专属的默认仓标志</param>
internal sealed record StoredBrowserProfile(
    string Id,
    long AccountId,
    string Name,
    string Kind,
    string? UpstreamProxyUrl,
    string? SealedArchiveName,
    long CreatedAtMs,
    string? CollaborationArchiveName = null, bool PersonalDefault = false);

/// <summary>
/// 通过 MistyBerry.Sqlite 写门控管理账号级隔离的浏览器会话仓, 书签及代理配置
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
    /// 首次手动打开时按账号创建独立个人仓, 并发请求通过唯一索引收敛到同一记录
    /// </summary>
    /// <param name="account">已校验的桌面账号</param>
    /// <param name="english">首次创建时是否使用英文名称</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>当前账号的个人默认仓, 不自动复用其他登录仓</returns>
    public async Task<BrowserProfileDto> PersonalProfileAsync(long account, bool english, CancellationToken ct)
    {
        await _db.ExecuteWriteAsync("""
            INSERT INTO browser_profiles (id, account_id, name, kind, created_at_ms, updated_at_ms, personal_default)
            VALUES ($id, $account, $name, 'authenticated', $now, $now, 1)
            ON CONFLICT(account_id) WHERE personal_default = 1 DO NOTHING
            """, p =>
            {
                p.AddWithValue("$id", "prf_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)));
                p.AddWithValue("$account", account);
                p.AddWithValue("$name", english ? "Personal browsing" : "个人浏览");
                p.AddWithValue("$now", NowMs());
            }, ct);
        var profile = (await QueryStoredProfilesAsync(account, ct)).SingleOrDefault(item => item.PersonalDefault)
            ?? throw new BrowserApiException(409, "profile_changed", "会话仓已变更，请刷新", "Profiles changed. Refresh and try again");
        return ToProfileDto(profile);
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
            SELECT id, account_id, name, kind, upstream_proxy_url, sealed_archive_name, created_at_ms, collaboration_archive_name, personal_default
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
    /// <param name="collaboration">仅更新协作独立归档时为真</param>
    /// <param name="sealedArchiveName">封存文件名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>更新完成任务</returns>
    public Task MarkProfileSealedAsync(
        long accountId,
        string profileId,
        bool collaboration,
        string sealedArchiveName,
        CancellationToken cancellationToken = default)
    {
        var now = NowMs();
        return _db.ExecuteWriteAsync(
            """
            UPDATE browser_profiles
            SET sealed_archive_name = CASE WHEN $collab = 0 THEN $archive ELSE sealed_archive_name END,
                collaboration_archive_name = CASE WHEN $collab = 1 THEN $archive ELSE collaboration_archive_name END,
                updated_at_ms = $now
            WHERE id = $id AND account_id = $account AND kind = 'authenticated';
            """,
            p =>
            {
                p.AddWithValue("$collab", collaboration ? 1 : 0);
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
    /// 仅同步实际写入 Chrome 的网页书签, 去重并限定修改与移除只能影响同仓同模式导入的记录
    /// </summary>
    /// <param name="profile">当前桌面的所属仓</param>
    /// <param name="collaboration">当前会话是否为主脑协作</param>
    /// <param name="guid">Chrome 生成的书签编号</param>
    /// <param name="change">来自隔离单元的原生书签事件</param>
    /// <returns>是否需要刷新收藏夹</returns>
    internal async Task<bool> SyncChromeBookmarkAsync(StoredBrowserProfile profile, bool collaboration, Guid guid, PortalEvent change)
    {
        if (!IpSecurityGuard.TryValidateHttpUrl(change.Url, out var url) || url.AbsoluteUri.Length > 8192)
        {
            return false;
        }
        var scopedId = $"chrome_{profile.Id}_{(collaboration ? "c" : "p")}_{guid:N}";
        if (change.Kind == "removed")
        {
            return await DeleteBookmarkAsync(profile.AccountId, scopedId);
        }
        var title = string.IsNullOrWhiteSpace(change.Title) ? url.Host : change.Title.Trim();
        var updated = await _db.ExecuteWriteAsync(
            """
            INSERT INTO browser_bookmarks(id, account_id, title, url, created_at_ms)
            SELECT $id, $account, $title, $url, $now
            WHERE NOT EXISTS (SELECT 1 FROM browser_bookmarks WHERE account_id = $account AND url = $url AND id <> $id)
            ON CONFLICT(id) DO UPDATE SET title = excluded.title, url = excluded.url
            WHERE browser_bookmarks.account_id = excluded.account_id;
            """,
            p =>
            {
                p.AddWithValue("$id", scopedId);
                p.AddWithValue("$account", profile.AccountId);
                p.AddWithValue("$title", title[..Math.Min(160, title.Length)]);
                p.AddWithValue("$url", url.AbsoluteUri);
                p.AddWithValue("$now", NowMs());
            });
        return updated > 0;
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
            SELECT id, account_id, name, kind, upstream_proxy_url, sealed_archive_name, created_at_ms, collaboration_archive_name, personal_default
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
            row.GetInt64(6),
            row.GetNullableString(7), row.GetInt64(8) == 1);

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
            FormatIso(stored.CreatedAtMs), stored.PersonalDefault);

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
