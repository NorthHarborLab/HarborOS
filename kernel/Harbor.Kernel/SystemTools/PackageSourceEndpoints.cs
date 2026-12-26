using System.Security.Cryptography;
using System.Text.Json;
using Harbor.HostBridge;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.Packages;

namespace Harbor.Kernel.Core;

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
            if (source != null)
            {
                await CacheIndex(source, index);
            }

            return Results.Json(index, KernelJsonContext.Default.HarborRepositoryIndexDto);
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
        if (!HpkgPackageInstaller.ValidPackageName(name))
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
            HpkgPackageInstaller.ParseAndVerifyArchiveStructure(stream);
            return Results.File(bytes, "application/octet-stream", name);
        }
        catch (Exception ex) when (ex is HpkgInstallException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return Error(400, "hpkg_invalid_package");
        }
    }

    /// <summary>
    /// 按可选标识加载软件源和对应索引快照
    /// </summary>
    /// <param name="id">指定的软件源</param>
    /// <returns>软件源列表</returns>
    private Task<List<(PackageSourceDto Source, HarborRepositoryIndexDto? Index)>> LoadSources(string? id = null) =>
        db.QueryListAsync("""
            SELECT id,name,kind,url,enabled,is_builtin,last_synced_at_ms,last_error,created_at_ms,updated_at_ms,cached_index_json
            FROM package_sources WHERE $id IS NULL OR id=$id ORDER BY is_builtin DESC,name,id
            """, r =>
        {
            var index = r.GetNullableString(10) is { } json
                ? JsonSerializer.Deserialize(json, KernelJsonContext.Default.HarborRepositoryIndexDto) : null;
            return (new PackageSourceDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetBoolean(4), r.GetBoolean(5), r.GetNullableInt64(6), r.GetNullableString(7),
                index?.Packages.Length ?? 0, r.GetInt64(8), r.GetInt64(9)), index);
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
            (input.Kind == "http" ? !WebUrl(input.Url) :
                input.Url != "local://package-repo" && !Path.IsPathFullyQualified(input.Url)))
        {
            return Error();
        }

        var key = AuditTarget = id ?? NewId();
        var changed = await db.ExecuteWriteAsync(id == null ? """
            INSERT INTO package_sources(id,name,kind,url,enabled,created_at_ms,updated_at_ms)
            VALUES($id,$name,$kind,$url,$enabled,$now,$now)
            """ : """
            UPDATE package_sources SET name=$name,kind=$kind,url=$url,enabled=$enabled,updated_at_ms=$now,
                cached_index_json=CASE WHEN kind=$kind AND url=$url THEN cached_index_json END,
                last_synced_at_ms=CASE WHEN kind=$kind AND url=$url THEN last_synced_at_ms END,last_error=NULL
            WHERE id=$id AND (is_builtin=0 OR (kind=$kind AND url=$url))
            """, p =>
        {
            p.AddWithValue("$id", key);
            p.AddWithValue("$name", input.Name.Trim());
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
    /// 限制本地包大小并拒绝符号链接
    /// </summary>
    /// <param name="path">本地文件路径</param>
    /// <returns>本地包字节</returns>
    private async Task<byte[]> LocalBytes(string path)
    {
        if (!File.Exists(path) || File.ResolveLinkTarget(path, false) != null)
        {
            throw new InvalidDataException();
        }

        await using var file = File.OpenRead(path);
        if (file.Length > PackageLimit)
        {
            throw new InvalidDataException();
        }

        var bytes = new byte[file.Length];
        await file.ReadExactlyAsync(bytes, Ct);
        return bytes;
    }

    /// <summary>
    /// 相对于索引解析下载地址并限制协议
    /// </summary>
    /// <param name="source">软件源</param>
    /// <param name="item">索引条目</param>
    /// <returns>下载地址</returns>
    private static Uri PackageUri(PackageSourceDto source, HarborRepositoryPackageItemDto item)
    {
        var link = string.IsNullOrWhiteSpace(item.DownloadUrl) ? Uri.EscapeDataString(item.FileName) : item.DownloadUrl;
        if (!Uri.TryCreate(new Uri(source.Url), link, out var url) || !WebUrl(url.AbsoluteUri))
        {
            throw new InvalidDataException();
        }

        return url;
    }

    /// <summary>
    /// 读取并规范化远端索引
    /// </summary>
    /// <param name="source">软件源</param>
    /// <returns>已验证的索引</returns>
    private async Task<HarborRepositoryIndexDto> RemoteIndex(PackageSourceDto source)
    {
        var bytes = await DownloadBytes(new Uri(source.Url), 4 * 1024 * 1024);
        var index = JsonSerializer.Deserialize(bytes, KernelJsonContext.Default.HarborRepositoryIndexDto);
        if (index is not { SchemaVersion: 1, Packages: not null })
        {
            throw new InvalidDataException();
        }

        var ids = new HashSet<(string, string)>();
        for (var i = 0; i < index.Packages.Length; i++)
        {
            var item = index.Packages[i];
            if (item == null || !HpkgPackageInstaller.ValidPackageName(item.FileName) || string.IsNullOrWhiteSpace(item.AppId) ||
                string.IsNullOrWhiteSpace(item.Version) || !ids.Add((item.AppId, item.Version)) ||
                string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(item.PublisherKeyId) ||
                item.SizeBytes is < 0 or > PackageLimit ||
                (item.Sha256 is { Length: > 0 } hash && (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit))) ||
                item.AptDependencies?.Any(d => d == null || !HostAptDependencyProbe.IsValidSpec(d.Package, d.MinVersion)) == true ||
                !HpkgPackageInstaller.ValidExtensions(item.Widgets, item.FileHandlers))
            {
                throw new InvalidDataException();
            }

            index.Packages[i] = item with
            {
                DownloadUrl = PackageUri(source, item).AbsoluteUri, Capabilities = item.Capabilities ?? [],
                AptDependencies = item.AptDependencies ?? [], Widgets = item.Widgets ?? [], FileHandlers = item.FileHandlers ?? []
            };
        }

        return index;
    }

    /// <summary>
    /// 保存同步结果并避免覆盖并发修改后的软件源
    /// </summary>
    /// <param name="source">软件源快照</param>
    /// <param name="index">成功时的新索引</param>
    /// <returns>是否成功更新</returns>
    private async Task<bool> CacheIndex(PackageSourceDto source, HarborRepositoryIndexDto? index)
    {
        var json = index == null ? null : JsonSerializer.Serialize(index, KernelJsonContext.Default.HarborRepositoryIndexDto);
        var now = source.IsBuiltin && index != null ? index.UpdatedAtMs : Now;
        return await db.ExecuteWriteAsync("""
            UPDATE package_sources SET cached_index_json=coalesce($json,cached_index_json),
                last_synced_at_ms=CASE WHEN $json IS NULL THEN last_synced_at_ms ELSE $now END,
                last_error=CASE WHEN $json IS NULL THEN 'package_source_failed' END,updated_at_ms=$now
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
        var source = (await LoadSources(SourceId)).SingleOrDefault().Source;
        if (source == null)
        {
            return Error(404, "not_found");
        }

        try
        {
            var index = source.Kind == "http" ? await RemoteIndex(source) :
                (await Installer.ScanCatalogPackagesAsync(source.Url == "local://package-repo" ? null : source.Url, null, Ct)).Index;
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
    /// <returns>安装结果</returns>
    private async Task<IResult> InstallSource(InstallSourcePackageInput input)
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
                index = (await Installer.ScanCatalogPackagesAsync(
                    source.Url == "local://package-repo" ? null : source.Url, null, Ct)).Index;
                if (!await CacheIndex(source, index))
                {
                    return Error(409, "package_source_failed");
                }
            }
            catch (Exception ex) when (SourceFailure(ex))
            {
                return Error(503, "package_source_failed");
            }
        }

        var item = index?.Packages.FirstOrDefault(p => p.AppId == input.AppId && p.Version == input.Version);
        if (source is not { Enabled: true } || item == null || !HpkgPackageInstaller.ValidPackageName(item.FileName))
        {
            return Error(404, "not_found");
        }

        byte[] bytes;
        try
        {
            bytes = source.Kind == "http" ? await DownloadBytes(PackageUri(source, item), PackageLimit) :
                await LocalBytes(Path.Combine(source.Url == "local://package-repo" ? options.PackagesCatalogDirectory : source.Url,
                    item.FileName));
        }
        catch (Exception ex) when (SourceFailure(ex))
        {
            return Error(502, "package_source_failed");
        }

        if ((item.SizeBytes > 0 && item.SizeBytes != bytes.Length) ||
            (!string.IsNullOrEmpty(item.Sha256) && !string.Equals(item.Sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)),
                StringComparison.OrdinalIgnoreCase)))
        {
            return Error(400, "hpkg_invalid_package");
        }

        if (await Authenticate(null, false) is { } denied)
        {
            return denied;
        }

        if ((!User.Profile.AllowSudo && !User.Profile.IsAdmin && User.Profile.LinuxUid != 0) || !(User.Until > Now))
        {
            return Error(403, "sudo_elevation_required");
        }

        using var stream = new MemoryStream(bytes, false);
        return await ExecuteInstallStreamAsync(stream, input.GrantedCapabilities ?? [], input.AutoInstallAptDependencies, item);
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
        List<(PackageSourceDto Source, HarborRepositoryIndexDto? Index)> sources,
        IReadOnlyDictionary<string, string> publishers, IReadOnlyDictionary<string, string> versions, string locale)
    {
        var entries = new List<(PackageSourceDto Source, HarborRepositoryPackageItemDto Item, bool Trusted)>();
        for (var i = 0; i < sources.Count; i++)
        {
            var (source, index) = sources[i];
            if (!source.Enabled)
            {
                continue;
            }

            HashSet<string>? trusted = null;
            if (source.IsBuiltin && source.Kind == "local")
            {
                try
                {
                    (index, trusted) = await Installer.ScanCatalogPackagesAsync(null, publishers, Ct);
                    if (await CacheIndex(source, index))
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
                source.Kind == "http" ? item.DownloadUrl : null;
            var isTrusted = source.IsBuiltin && source.Kind == "local"
                ? trusted
                : publishers.ContainsKey(item.PublisherKeyId);
            return new StoreCatalogPackageDto(item.FileName, item.AppId, text?.Name ?? item.Name,
                text?.Description ?? item.Description, item.Version, item.Icon, item.HasBackend, item.PublisherKeyId,
                isTrusted, item.Capabilities, HpkgPackageInstaller.ResolveMappedAptStatuses(item.AptDependencies, lookup),
                versions.GetValueOrDefault(item.AppId), source.Id, source.Name, url, item.SizeBytes, item.Sha256,
                item.Widgets, item.FileHandlers, SystemPackageWhitelist.IsSystemPackage(item.AppId));
        }).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenByDescending(p => p.Version, StringComparer.Ordinal).ToArray();
    }
}
