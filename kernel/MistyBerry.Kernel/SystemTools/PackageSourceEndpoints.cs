using System.Security.Cryptography;
using System.Text.Json;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 处理软件源同步和按版本安装
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 软件包传输字节上限 (256 MiB)
    /// </summary>
    private const int PackageLimit = 256 * 1024 * 1024;

    /// <summary>
    /// 当前操作的软件源标识
    /// </summary>
    private string SourceId => context.Request.RouteValues["sourceId"] as string ?? "";

    /// <summary>
    /// 获取内置仓库的最新索引
    /// </summary>
    /// <returns>索引响应</returns>
    private async Task<IResult> LocalIndex()
    {
        var source = (await LoadSources("local-default")).SingleOrDefault().Source;
        try
        {
            var (index, _) = await Installer.ScanCatalogPackagesAsync(null, null, Ct);
            if (source != null && (source.LastSyncedAtMs != index.UpdatedAtMs || source.LastError != null))
            {
                await CacheIndex(source, index);
            }

            return Results.Json(index, KernelJsonContext.Default.MistyBerryRepositoryIndexDto);
        }
        catch (Exception ex) when (SourceFailure(ex))
        {
            return Error(503, "package_source_failed");
        }
    }

    /// <summary>
    /// 仅提供内置目录内通过结构校验的软件包
    /// </summary>
    /// <returns>软件包文件</returns>
    private async Task<IResult> LocalFile()
    {
        var name = context.Request.RouteValues["fileName"] as string;
        if (!MbpkgPackageInstaller.ValidPackageName(name))
        {
            return Error();
        }

        var path = Path.Combine(options.PackagesCatalogDirectory, name!);
        if (!File.Exists(path) || File.ResolveLinkTarget(path, false) != null)
        {
            return Error(404, "not_found");
        }

        try
        {
            var bytes = await LocalBytes(path);
            using var stream = new MemoryStream(bytes, false);
            MbpkgPackageInstaller.ParseAndVerifyArchiveStructure(stream);
            return Results.File(bytes, "application/octet-stream", name, enableRangeProcessing: true);
        }
        catch (Exception ex) when (ex is MbpkgInstallException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return Error(400, "mbpkg_invalid_package");
        }
    }

    /// <summary>
    /// 按可选标识加载软件源和对应索引快照
    /// </summary>
    /// <param name="id">指定的软件源</param>
    /// <returns>软件源列表</returns>
    private Task<List<(PackageSourceDto Source, MistyBerryRepositoryIndexDto? Index)>> LoadSources(string? id = null) =>
        db.QueryListAsync("""
            SELECT id,name,kind,url,enabled,is_builtin,last_synced_at_ms,last_error,created_at_ms,updated_at_ms,cached_index_json,
                index_key_id,EXISTS(SELECT 1 FROM trusted_publishers WHERE key_id=index_key_id)
            FROM package_sources WHERE $id IS NULL OR id=$id ORDER BY is_builtin DESC,name,id
            """, r =>
        {
            var index = r.GetNullableString(10) is { } json
                ? JsonSerializer.Deserialize(json, KernelJsonContext.Default.MistyBerryRepositoryIndexDto) : null;
            var pin = r.GetNullableString(11);
            var verified = pin != null && r.GetBoolean(12) && index?.IndexDigest != null && index.ExpiresAtMs > Now;
            var usable = pin == null || verified;
            return (new PackageSourceDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetBoolean(4), r.GetBoolean(5), r.GetNullableInt64(6), r.GetNullableString(7),
                usable ? index?.Packages.Length ?? 0 : 0, r.GetInt64(8), r.GetInt64(9), pin, verified, index?.ExpiresAtMs), index);
        }, p => p.AddWithValue("$id", (object?)id ?? DBNull.Value), Ct);

    /// <summary>
    /// 创建软件源或更新配置并在地址改变时丢弃旧缓存
    /// </summary>
    /// <param name="input">软件源配置</param>
    /// <param name="id">编辑目标或空值</param>
    /// <returns>保存后的软件源</returns>
    private async Task<IResult> SaveSource(UpsertPackageSourceInput input, string? id)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 128 || string.IsNullOrWhiteSpace(input.Url) ||
            input.Url.Length > 2048 || input.Url.Contains('\0') || input.Kind is not ("local" or "http") ||
            (input.Kind == "http" ? !WebUrl(input.Url) || input.Url.Contains('#') :
                input.Url != "local://package-repo" && !Path.IsPathFullyQualified(input.Url)))
        {
            return Error();
        }

        if (input.IndexKeyId != null && (input.Url == "local://package-repo" ||
            await RepositoryPublicKey(input.IndexKeyId) == null))
        {
            return Error(400, "mbpkg_untrusted_publisher");
        }

        if (id != null && input.IndexKeyId == null && (await LoadSources(id)).SingleOrDefault().Source?.IndexKeyId != null)
        {
            return Error(409, "package_source_failed");
        }

        var key = AuditTarget = id ?? NewId();
        var changed = await db.ExecuteWriteAsync(id == null ? """
            INSERT INTO package_sources(id,name,kind,url,enabled,created_at_ms,updated_at_ms,index_key_id)
            VALUES($id,$name,$kind,$url,$enabled,$now,$now,$pin)
            """ : """
            UPDATE package_sources SET name=$name,kind=$kind,url=$url,enabled=$enabled,updated_at_ms=max(updated_at_ms+1,$now),index_key_id=$pin,
                cached_index_json=CASE WHEN kind=$kind AND url=$url AND index_key_id IS $pin THEN cached_index_json END,
                last_synced_at_ms=CASE WHEN kind=$kind AND url=$url AND index_key_id IS $pin THEN last_synced_at_ms END,last_error=NULL
            WHERE id=$id AND (index_key_id IS NULL OR $pin IS NOT NULL) AND (is_builtin=0 OR (kind=$kind AND url=$url AND $pin IS NULL))
            """, p =>
        {
            p.AddWithValue("$id", key);
            p.AddWithValue("$name", input.Name.Trim());
            p.AddWithValue("$pin", (object?)input.IndexKeyId ?? DBNull.Value);
            p.AddWithValue("$kind", input.Kind);
            p.AddWithValue("$url", input.Url);
            p.AddWithValue("$enabled", input.Enabled);
            p.AddWithValue("$now", Now);
        }, Ct);
        if (changed == 0)
        {
            return Error(404, "not_found");
        }

        var result = (await LoadSources(key)).SingleOrDefault().Source;
        return Results.Json(result, KernelJsonContext.Default.PackageSourceDto, statusCode: id == null ? 201 : 200);
    }

    /// <summary>
    /// 删除非内置软件源及索引
    /// </summary>
    /// <returns>操作结果</returns>
    private async Task<IResult> DeleteSource()
    {
        AuditTarget = SourceId;
        var rows = await db.ExecuteWriteAsync("DELETE FROM package_sources WHERE id=$id AND is_builtin=0",
            p => p.AddWithValue("$id", SourceId), Ct);
        return rows == 0 ? Error(404, "not_found") : Results.NoContent();
    }

    /// <summary>
    /// 限制响应缓冲大小并覆盖正文读取超时
    /// </summary>
    /// <param name="url">下载地址</param>
    /// <param name="limit">字节上限</param>
    /// <returns>完整响应字节</returns>
    private async Task<byte[]> DownloadBytes(Uri url, int limit)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(limit, timeout.Token);
        return await response.Content.ReadAsByteArrayAsync(timeout.Token);
    }

    /// <summary>
    /// 限制本地索引, 图标和软件包大小并拒绝符号链接
    /// </summary>
    /// <param name="path">本地文件路径</param>
    /// <param name="limit">当前资源的最大字节数</param>
    /// <returns>本地资源字节</returns>
    private async Task<byte[]> LocalBytes(string path, int limit = PackageLimit)
    {
        if (!File.Exists(path) || File.ResolveLinkTarget(path, false) != null)
        {
            throw new InvalidDataException();
        }

        await using var file = File.OpenRead(path);
        var length = file.Length;
        if (length > limit)
        {
            throw new InvalidDataException();
        }

        var bytes = new byte[length];
        await file.ReadExactlyAsync(bytes, Ct);
        return bytes;
    }

    /// <summary>
    /// 保存同步结果并避免覆盖并发修改后的软件源
    /// </summary>
    /// <param name="source">软件源快照</param>
    /// <param name="index">成功时的新索引</param>
    /// <returns>是否成功更新</returns>
    private async Task<bool> CacheIndex(PackageSourceDto source, MistyBerryRepositoryIndexDto? index)
    {
        var json = index == null ? null : JsonSerializer.Serialize(index, KernelJsonContext.Default.MistyBerryRepositoryIndexDto);
        var now = source.IsBuiltin && index != null ? index.UpdatedAtMs : Now;
        return await db.ExecuteWriteAsync("""
            UPDATE package_sources SET cached_index_json=coalesce($json,cached_index_json),
                last_synced_at_ms=CASE WHEN $json IS NULL THEN last_synced_at_ms ELSE $now END,
                last_error=CASE WHEN $json IS NULL THEN 'package_source_failed' END,updated_at_ms=max(updated_at_ms+1,$now)
            WHERE id=$id AND kind=$kind AND url=$url AND updated_at_ms=$previous
            """, p =>
        {
            p.AddWithValue("$id", source.Id);
            p.AddWithValue("$kind", source.Kind);
            p.AddWithValue("$url", source.Url);
            p.AddWithValue("$previous", source.UpdatedAtMs);
            p.AddWithValue("$json", (object?)json ?? DBNull.Value);
            p.AddWithValue("$now", now);
        }, Ct) != 0;
    }

    /// <summary>
    /// 识别可恢复的软件源访问错误
    /// </summary>
    /// <param name="ex">异常</param>
    /// <returns>是否为源访问错误</returns>
    private bool SourceFailure(Exception ex) => !Ct.IsCancellationRequested &&
        ex is IOException or UnauthorizedAccessException or HttpRequestException or InvalidDataException or
            JsonException or OperationCanceledException or UriFormatException;

    /// <summary>
    /// 同步本地或远端软件源并保留最后一次成功索引
    /// </summary>
    /// <returns>同步结果</returns>
    private async Task<IResult> RefreshSource()
    {
        AuditTarget = SourceId;
        var (source, previous) = (await LoadSources(SourceId)).SingleOrDefault();
        if (source == null)
        {
            return Error(404, "not_found");
        }

        try
        {
            var index = await ReadSourceIndex(source, previous);
            if (!await CacheIndex(source, index))
            {
                return Error(409, "package_source_failed");
            }

            return Results.Json((await LoadSources(SourceId)).SingleOrDefault().Source, KernelJsonContext.Default.PackageSourceDto);
        }
        catch (Exception ex) when (SourceFailure(ex))
        {
            await CacheIndex(source, null);
            return Error(502, "package_source_failed");
        }
    }

    /// <summary>
    /// 按启用的软件源和明确版本获取归档并校验摘要
    /// </summary>
    /// <param name="input">安装请求</param>
    /// <param name="downloadOnly">只传输远端归档的下一个分片</param>
    /// <returns>安装结果</returns>
    private async Task<IResult> InstallSource(InstallSourcePackageInput input, bool downloadOnly = false)
    {
        if (string.IsNullOrWhiteSpace(input.SourceId) || string.IsNullOrWhiteSpace(input.Version) || string.IsNullOrWhiteSpace(input.AppId))
        {
            return Error();
        }

        var (source, index) = (await LoadSources(input.SourceId)).SingleOrDefault();
        if (source is { Enabled: true, Kind: "local" } && index == null)
        {
            try
            {
                index = await ReadSourceIndex(source);
                if (!await CacheIndex(source, index))
                {
                    return Error(409, "package_source_failed");
                }

                (source, index) = (await LoadSources(input.SourceId)).SingleOrDefault();
            }
            catch (Exception ex) when (SourceFailure(ex))
            {
                return Error(503, "package_source_failed");
            }
        }

        var item = index?.Packages.FirstOrDefault(p => p.AppId == input.AppId && p.Version == input.Version &&
            (input.PublisherKeyId == null || p.PublisherKeyId == input.PublisherKeyId) &&
            (input.Sha256 == null || string.Equals(input.Sha256, p.Sha256, StringComparison.OrdinalIgnoreCase)));
        if (source is not { Enabled: true } || source.IndexKeyId != null && !source.IndexVerified ||
            downloadOnly && (source.Kind != "http" || input.PublisherKeyId == null || input.Sha256 == null) ||
            item == null || !MbpkgPackageInstaller.ValidPackageName(item.FileName))
        {
            return Error(404, "not_found");
        }

        SourceDownloadDto? progress = null;
        byte[]? bytes;
        try
        {
            if (item.SizeBytes is <= 0 or > PackageLimit || item.Sha256 is not { Length: 64 })
            {
                return Error(400, "mbpkg_invalid_package");
            }

            if (source.Kind == "http")
            {
                (progress, bytes) = await DownloadArchive(source, item, downloadOnly);
                if (progress == null)
                {
                    return Error(400, "mbpkg_invalid_package");
                }
            }
            else
            {
                var link = item.DownloadUrl ?? Uri.EscapeDataString(item.FileName);
                bytes = await LocalBytes(SourcePath(source, link), (int)item.SizeBytes);
            }
        }
        catch (Exception ex) when (SourceFailure(ex))
        {
            return Error(502, "package_source_failed");
        }

        if (!downloadOnly && (bytes == null || item.SizeBytes != bytes.Length ||
            !string.Equals(item.Sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)), StringComparison.OrdinalIgnoreCase)))
        {
            return Error(400, "mbpkg_invalid_package");
        }

        if (await Authenticate(null, false) is { } denied)
        {
            return denied;
        }

        if ((!User.Profile.AllowSudo && !User.Profile.IsAdmin && User.Profile.LinuxUid != 0) || !(User.Until > Now))
        {
            return Error(403, "sudo_elevation_required");
        }

        // 下载期间管理员可能撤销软件源或替换同版本归档, 只继续安装当前仍被列出的选择
        var (current, latest) = (await LoadSources(input.SourceId)).SingleOrDefault();
        if (current is not { Enabled: true } || current.Kind != source.Kind || current.Url != source.Url ||
            current.IndexKeyId != source.IndexKeyId || current.IndexKeyId != null && !current.IndexVerified ||
            latest?.Packages.Any(p => p.AppId == item.AppId && p.Version == item.Version &&
                p.PublisherKeyId == item.PublisherKeyId && p.Sha256 == item.Sha256) != true)
        {
            return Error(409, "package_source_failed");
        }

        if (downloadOnly)
        {
            return Results.Json(progress, KernelJsonContext.Default.SourceDownloadDto);
        }

        using var stream = new MemoryStream(bytes!, false);
        return await ExecuteInstallStreamAsync(stream, input.GrantedCapabilities ?? [], input.AutoInstallAptDependencies,
            item, input.AllowDowngrade, input.ExpectedUpdatedAtMs);
    }

    /// <summary>
    /// 聚合已启用的软件源并批量检查系统依赖
    /// </summary>
    /// <param name="sources">软件源及缓存</param>
    /// <param name="publishers">受信任的密钥</param>
    /// <param name="versions">已安装版本</param>
    /// <param name="locale">当前语言</param>
    /// <returns>软件中心目录</returns>
    private async Task<StoreCatalogPackageDto[]> SourceCatalog(
        List<(PackageSourceDto Source, MistyBerryRepositoryIndexDto? Index)> sources,
        IReadOnlyDictionary<string, string> publishers, IReadOnlyDictionary<string, string> versions, string locale)
    {
        var entries = new List<(PackageSourceDto Source, MistyBerryRepositoryPackageItemDto Item, bool Trusted)>();
        for (var i = 0; i < sources.Count; i++)
        {
            var (source, index) = sources[i];
            if (!source.Enabled || (source.IndexKeyId != null && !source.IndexVerified))
            {
                continue;
            }

            HashSet<string>? trusted = null;
            if (source.IsBuiltin && source.Kind == "local")
            {
                try
                {
                    (index, trusted) = await Installer.ScanCatalogPackagesAsync(null, publishers, Ct);
                    if ((source.LastSyncedAtMs != index.UpdatedAtMs || source.LastError != null) && await CacheIndex(source, index))
                    {
                        sources[i] = (source with
                        {
                            PackageCount = index.Packages.Length, LastSyncedAtMs = index.UpdatedAtMs,
                            UpdatedAtMs = index.UpdatedAtMs, LastError = null
                        }, index);
                    }
                }
                catch (Exception ex) when (SourceFailure(ex))
                {
                    await CacheIndex(source, null);
                    sources[i] = (source with { LastError = "package_source_failed" }, index);
                }
            }

            foreach (var item in index?.Packages ?? [])
            {
                entries.Add((source, item, trusted?.Contains(item.FileName) == true));
            }
        }

        var specs = entries.SelectMany(e => e.Item.AptDependencies)
            .Select(d => new HostAptDependencySpec(d.Package.Trim(), d.MinVersion?.Trim())).Distinct().ToArray();
        var lookup = await Installer.BatchCheckSpecsLookupAsync(specs, Ct);
        return entries.Select(entry =>
        {
            var (source, item, trusted) = entry;
            var text = item.Locales?.GetValueOrDefault(locale);
            var url = source.IsBuiltin ? "/api/system/apps/local-repo/" + Uri.EscapeDataString(item.FileName) :
                item.DownloadUrl;
            var isTrusted = source.IsBuiltin && source.Kind == "local"
                ? trusted
                : publishers.ContainsKey(item.PublisherKeyId);
            return new StoreCatalogPackageDto(item.FileName, item.AppId, text?.Name ?? item.Name,
                text?.Description ?? item.Description, item.Version, item.Icon, item.HasBackend, item.PublisherKeyId,
                isTrusted, item.Capabilities, MbpkgPackageInstaller.ResolveMappedAptStatuses(item.AptDependencies, lookup),
                versions.GetValueOrDefault(item.AppId), source.Id, source.Name, url, item.SizeBytes, item.Sha256,
                item.Widgets, item.FileHandlers, SystemPackageWhitelist.IsSystemPackage(item.AppId),
                CatalogIcon(source, item), trusted);
        }).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenByDescending(p => p.Version, StringComparer.Ordinal).ToArray();
    }
}
