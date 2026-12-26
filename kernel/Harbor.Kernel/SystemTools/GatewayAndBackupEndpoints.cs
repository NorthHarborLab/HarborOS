using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Harbor.Crypto;
using Harbor.HostBridge;
using Harbor.HostBridge.Tpm2;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.SystemTools;
using Harbor.Sqlite;

namespace Harbor.Kernel.Core;

/// <summary>
/// 承载 Harbor Gateway 反向代理路由管理, 上游健康探测, 配置导出与 Harbor Backup 在线加密备份接口
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 备份信封关联认证数据常量
    /// </summary>
    private static readonly byte[] BackupEnvelopeAad = Encoding.UTF8.GetBytes("harbor.os.backup.hbk.v1");

    /// <summary>
    /// TPM 2.0 硬件密封备份归档魔数头
    /// </summary>
    private static readonly byte[] BackupTpmMagic = "HTPM\x01"u8.ToArray();

    /// <summary>
    /// 注册反向代理网关与在线加密备份路由
    /// </summary>
    /// <param name="routes">API 路由组</param>
    /// <param name="invoke">请求处理器包装委托</param>
    internal static void MapGatewayAndBackups(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/gateway/status", invoke(api => api.WithAccess("harbor-gateway", api.GatewayStatus)));
        routes.MapGet("/system/gateway/routes", invoke(api =>
            api.WithAccess("harbor-gateway", () => api.ListGatewayRoutes())));
        routes.MapPost("/system/gateway/routes", invoke(api =>
            api.WithAccess("harbor-gateway", async () => await api.SaveGatewayRoute(await api.Read(KernelJsonContext.Default.GatewayRouteInput)), "gateway.route.created")));
        routes.MapPut("/system/gateway/routes/{id}", invoke(api =>
            api.WithAccess("harbor-gateway", async () => await api.SaveGatewayRoute(await api.Read(KernelJsonContext.Default.GatewayRouteInput)), "gateway.route.updated")));
        routes.MapDelete("/system/gateway/routes/{id}", invoke(api =>
            api.WithAccess("harbor-gateway", () => api.DeleteRecord(api.Ops, "DELETE FROM gateway_routes WHERE id=$id"), "gateway.route.deleted")));
        routes.MapPost("/system/gateway/routes/{id}/probe", invoke(api =>
            api.WithAccess("harbor-gateway", () => api.ProbeGatewayUpstream(), "gateway.route.probe")));
        routes.MapGet("/system/gateway/config-preview", invoke(api =>
            api.WithAccess("harbor-gateway", () => api.PreviewGatewayConfig())));

        routes.MapGet("/system/backups", invoke(api =>
            api.WithAccess("harbor-backup", () => api.ListBackups())));
        routes.MapPost("/system/backups", invoke(api =>
            api.WithSudoAccess("harbor-backup", async () => await api.CreateOnlineBackup(await api.Read(KernelJsonContext.Default.CreateBackupInput)), "backup.created")));
        routes.MapPost("/system/backups/{id}/verify", invoke(api =>
            api.WithAccess("harbor-backup", async () => await api.VerifyOnlineBackup(await api.Read(KernelJsonContext.Default.VerifyBackupInput)), "backup.verified")));
        routes.MapGet("/system/backups/{id}/download", invoke(api =>
            api.WithAccess("harbor-backup", () => api.DownloadBackupFile())));
        routes.MapDelete("/system/backups/{id}", invoke(api =>
            api.WithSudoAccess("harbor-backup", () => api.DeleteBackupArchive(), "backup.deleted")));
    }

    /// <summary>
    /// 读取全部已配置的反向代理网关路由
    /// </summary>
    /// <returns>路由 DTO 集合</returns>
    private Task<List<GatewayRouteDto>> QueryGatewayRoutesAsync() =>
        Ops.QueryListAsync(
            """
            SELECT id,name,domain,path_prefix,upstream_url,tls_mode,cert_secret_ref,
                   preserve_host,websocket_enabled,enabled,last_health_status,last_checked_at_ms,updated_at_ms
            FROM gateway_routes ORDER BY updated_at_ms DESC, id DESC
            """,
            r => new GatewayRouteDto(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetNullableString(6),
                r.GetBoolean(7),
                r.GetBoolean(8),
                r.GetBoolean(9),
                r.GetNullableString(10),
                r.GetNullableInt64(11),
                r.GetInt64(12)),
            cancellationToken: Ct);

    /// <summary>
    /// 列出全部反向代理网关路由
    /// </summary>
    /// <returns>网关路由列表响应</returns>
    private async Task<IResult> ListGatewayRoutes()
    {
        var items = await QueryGatewayRoutesAsync();
        return Results.Json(new GatewayRouteListResponse(items.ToArray()), KernelJsonContext.Default.GatewayRouteListResponse);
    }

    /// <summary>
    /// 新增或更新反向代理网关路由配置
    /// </summary>
    /// <param name="input">路由表单数据</param>
    /// <returns>持久化后的路由 DTO</returns>
    private Task<IResult> SaveGatewayRoute(GatewayRouteInput input) =>
        Ops.ExecuteInWriteTransactionAsync<IResult>(async (tx, _) =>
        {
            var isCreate = HttpMethods.IsPost(context.Request.Method);
            var domain = (input.Domain ?? string.Empty).Trim().ToLowerInvariant();
            var prefix = string.IsNullOrWhiteSpace(input.PathPrefix) ? "/" : input.PathPrefix.Trim();
            if (string.IsNullOrWhiteSpace(input.Name) ||
                domain.Length == 0 ||
                domain.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '*')) ||
                !prefix.StartsWith('/') ||
                !WebUrl(input.UpstreamUrl) ||
                input.TlsMode is not ("none" or "auto" or "custom"))
            {
                return Error();
            }

            var id = AuditTarget = isCreate ? NewId() : TargetId;
            if (!isCreate && string.IsNullOrEmpty(id))
            {
                return Error(404, "not_found");
            }

            var now = Now;
            var certRef = string.IsNullOrWhiteSpace(input.CertSecretRef) ? null : input.CertSecretRef.Trim();
            string? prevHealth = null;
            long? prevChecked = null;

            if (!isCreate)
            {
                var existing = await tx.QuerySingleOrDefaultAsync(
                    "SELECT last_health_status, last_checked_at_ms FROM gateway_routes WHERE id=$id",
                    r => new { Health = r.GetNullableString(0), Checked = r.GetNullableInt64(1) },
                    p => p.AddWithValue("$id", id),
                    Ct);
                if (existing is null)
                {
                    return Error(404, "not_found");
                }

                prevHealth = existing.Health;
                prevChecked = existing.Checked;
            }

            await tx.ExecuteAsync(
                isCreate
                    ? """
                      INSERT INTO gateway_routes(
                          id,name,domain,path_prefix,upstream_url,tls_mode,cert_secret_ref,
                          preserve_host,websocket_enabled,enabled,created_at_ms,updated_at_ms)
                      VALUES($id,$name,$domain,$prefix,$upstream,$tls,$cert,$host,$ws,$enabled,$now,$now)
                      """
                    : """
                      UPDATE gateway_routes
                      SET name=$name,domain=$domain,path_prefix=$prefix,upstream_url=$upstream,tls_mode=$tls,
                          cert_secret_ref=$cert,preserve_host=$host,websocket_enabled=$ws,enabled=$enabled,updated_at_ms=$now
                      WHERE id=$id
                      """,
                p =>
                {
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$name", input.Name.Trim());
                    p.AddWithValue("$domain", domain);
                    p.AddWithValue("$prefix", prefix);
                    p.AddWithValue("$upstream", input.UpstreamUrl.Trim());
                    p.AddWithValue("$tls", input.TlsMode);
                    p.AddWithValue("$cert", (object?)certRef ?? DBNull.Value);
                    p.AddWithValue("$host", input.PreserveHost ? 1 : 0);
                    p.AddWithValue("$ws", input.WebsocketEnabled ? 1 : 0);
                    p.AddWithValue("$enabled", input.Enabled ? 1 : 0);
                    p.AddWithValue("$now", now);
                },
                Ct);

            var dto = new GatewayRouteDto(
                id,
                input.Name.Trim(),
                domain,
                prefix,
                input.UpstreamUrl.Trim(),
                input.TlsMode,
                certRef,
                input.PreserveHost,
                input.WebsocketEnabled,
                input.Enabled,
                prevHealth,
                prevChecked,
                now);
            return Results.Json(
                dto,
                KernelJsonContext.Default.GatewayRouteDto,
                statusCode: isCreate ? StatusCodes.Status201Created : StatusCodes.Status200OK);
        }, Ct);

    /// <summary>
    /// 主动探测指定网关路由上游 HTTP 可达性与响应耗时并持久化状态
    /// </summary>
    /// <returns>探测结果响应</returns>
    private async Task<IResult> ProbeGatewayUpstream()
    {
        var id = TargetId;
        if (string.IsNullOrEmpty(id))
        {
            return Error(404, "not_found");
        }

        var upstreamUrl = await Ops.QuerySingleOrDefaultAsync(
            "SELECT upstream_url FROM gateway_routes WHERE id=$id",
            r => r.GetString(0),
            p => p.AddWithValue("$id", id),
            Ct);
        if (upstreamUrl is null)
        {
            return Error(404, "not_found");
        }

        AuditTarget = id;
        var sw = Stopwatch.StartNew();
        bool healthy;
        int statusCode;
        string detail;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, upstreamUrl);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            using var resp = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            sw.Stop();
            statusCode = (int)resp.StatusCode;
            healthy = statusCode is >= 200 and < 500;
            detail = $"HTTP {statusCode} ({sw.ElapsedMilliseconds} ms)";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            sw.Stop();
            healthy = false;
            statusCode = 0;
            detail = "unreachable";
        }

        var statusBadge = healthy ? $"healthy:{statusCode}:{sw.ElapsedMilliseconds}ms" : "unreachable";
        var checkedAt = Now;
        await Ops.ExecuteWriteAsync(
            "UPDATE gateway_routes SET last_health_status=$status, last_checked_at_ms=$now WHERE id=$id",
            p =>
            {
                p.AddWithValue("$status", statusBadge);
                p.AddWithValue("$now", checkedAt);
                p.AddWithValue("$id", id);
            },
            Ct);

        return Results.Json(
            new GatewayProbeResultDto(id, healthy, statusCode, sw.ElapsedMilliseconds, detail),
            KernelJsonContext.Default.GatewayProbeResultDto);
    }

    /// <summary>
    /// 按已启用的网关路由生成标准化 Caddyfile 或 Nginx 反向代理配置文本
    /// </summary>
    /// <returns>配置文本预览响应</returns>
    private async Task<IResult> PreviewGatewayConfig()
    {
        var engine = context.Request.Query["engine"].ToString().ToLowerInvariant();
        if (engine is not ("caddy" or "nginx"))
        {
            engine = "caddy";
        }

        var routes = (await QueryGatewayRoutesAsync()).Where(r => r.Enabled).ToArray();
        var sb = new StringBuilder();
        if (engine == "caddy")
        {
            sb.AppendLine("# Generated by HarborOS Gateway");
            foreach (var r in routes)
            {
                var site = r.TlsMode == "none" ? $"http://{r.Domain}" : r.Domain;
                sb.Append(site).AppendLine(" {");
                sb.Append("    handle ").Append(r.PathPrefix.TrimEnd('/')).AppendLine("* {");
                sb.Append("        reverse_proxy ").Append(r.UpstreamUrl).AppendLine(" {");
                if (r.PreserveHost)
                {
                    sb.AppendLine("            header_up Host {host}");
                }

                sb.AppendLine("        }");
                sb.AppendLine("    }");
                sb.AppendLine("}");
                sb.AppendLine();
            }
        }
        else
        {
            sb.AppendLine("# Generated by HarborOS Gateway (Nginx)");
            foreach (var r in routes)
            {
                sb.AppendLine("server {");
                sb.AppendLine(r.TlsMode == "none" ? "    listen 80;" : "    listen 443 ssl http2;");
                sb.Append("    server_name ").Append(r.Domain).AppendLine(";");
                sb.Append("    location ").Append(r.PathPrefix).AppendLine(" {");
                sb.Append("        proxy_pass ").Append(r.UpstreamUrl).AppendLine(";");
                if (r.PreserveHost)
                {
                    sb.AppendLine("        proxy_set_header Host $host;");
                }

                if (r.WebsocketEnabled)
                {
                    sb.AppendLine("        proxy_http_version 1.1;");
                    sb.AppendLine("        proxy_set_header Upgrade $http_upgrade;");
                    sb.AppendLine("        proxy_set_header Connection \"upgrade\";");
                }

                sb.AppendLine("    }");
                sb.AppendLine("}");
                sb.AppendLine();
            }
        }

        return Results.Json(
            new GatewayConfigPreviewDto(engine, sb.ToString()),
            KernelJsonContext.Default.GatewayConfigPreviewDto);
    }

    /// <summary>
    /// 列出全部已创建的在线加密备份记录
    /// </summary>
    /// <returns>备份列表响应</returns>
    private async Task<IResult> ListBackups()
    {
        var items = await Ops.QueryListAsync(
            """
            SELECT id,name,include_databases,include_workspace,file_name,size_bytes,sha256_hex,custom_passphrase,created_by,created_at_ms
            FROM backup_records ORDER BY created_at_ms DESC, id DESC
            """,
            r => new BackupRecordDto(
                r.GetString(0),
                r.GetString(1),
                r.GetBoolean(2),
                r.GetBoolean(3),
                r.GetString(4),
                r.GetInt64(5),
                r.GetString(6),
                r.GetBoolean(7),
                r.GetString(8),
                r.GetInt64(9)),
            cancellationToken: Ct);
        return Results.Json(new BackupListResponse(items.ToArray(), options.BackupsDirectory), KernelJsonContext.Default.BackupListResponse);
    }

    /// <summary>
    /// 根据可选自定义口令或内核备份子密钥派生 32 字节 AEAD 密钥
    /// </summary>
    /// <param name="passphrase">可选自定义恢复口令</param>
    /// <param name="backupId">备份唯一标识</param>
    /// <returns>32 字节加密密钥</returns>
    private byte[] ResolveBackupKey(string? passphrase, string backupId)
    {
        if (string.IsNullOrEmpty(passphrase))
        {
            return AesGcmEnvelope.DeriveSubkey(keys.Backup, $"harbor.backup.id.{backupId}");
        }

        var rawPassBytes = Encoding.UTF8.GetBytes(passphrase);
        var masterHash = SHA256.HashData(rawPassBytes);
        return AesGcmEnvelope.DeriveSubkey(masterHash, $"harbor.backup.passphrase.{backupId}");
    }

    /// <summary>
    /// 在线执行 SQLite VACUUM INTO 一致性快照与工作区打包并生成 AES-256-GCM 加密 .hbk 归档
    /// </summary>
    /// <param name="input">创建备份参数</param>
    /// <returns>新建备份记录 DTO</returns>
    private async Task<IResult> CreateOnlineBackup(CreateBackupInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || (!input.IncludeDatabases && !input.IncludeWorkspace))
        {
            return Error();
        }

        var id = AuditTarget = NewId();
        var now = Now;
        var hasCustomPassphrase = !string.IsNullOrEmpty(input.Passphrase);
        var stagingDir = Path.Combine(Path.GetTempPath(), $"harbor-bkp-{id}");
        Directory.CreateDirectory(stagingDir);

        try
        {
            if (input.IncludeDatabases)
            {
                var dbOut = Path.Combine(stagingDir, "databases");
                Directory.CreateDirectory(dbOut);

                var namedDbs = new (string FileName, SqliteDatabase Db)[]
                {
                    ("os_core.db", db),
                    ("os_secrets.db", Vault.Database),
                    ("os_ops.db", Ops),
                    ("os_ai.db", context.RequestServices.GetRequiredKeyedService<SqliteDatabase>("Ai")),
                };

                foreach (var item in namedDbs)
                {
                    var snapshotFile = Path.Combine(dbOut, item.FileName);
                    await item.Db.VacuumIntoAsync(snapshotFile, Ct);
                }

                var auditFile = Path.Combine(dbOut, $"os_audit_{RollingAuditStore.Month(DateTimeOffset.UtcNow).Replace('-', '_')}.db");
                await Audit.SnapshotActiveMonthAsync(auditFile, Ct);
            }

            if (input.IncludeWorkspace && Directory.Exists(options.WorkspaceDirectory))
            {
                var wsZip = Path.Combine(stagingDir, "workspace.zip");
                ZipFile.CreateFromDirectory(options.WorkspaceDirectory, wsZip, CompressionLevel.Fastest, includeBaseDirectory: false);
            }

            var metaLine = $"{{\"id\":\"{id}\",\"createdAtMs\":{now.ToString(CultureInfo.InvariantCulture)},\"kernelVersion\":\"{KernelApplication.KernelVersion}\"}}";
            await File.WriteAllTextAsync(Path.Combine(stagingDir, "backup-meta.json"), metaLine, Encoding.UTF8, Ct);

            byte[] zipBytes;
            using (var ms = new MemoryStream())
            {
                ZipFile.CreateFromDirectory(stagingDir, ms, CompressionLevel.Fastest, includeBaseDirectory: false);
                zipBytes = ms.ToArray();
            }

            var mode = (input.EncryptionMode ?? (hasCustomPassphrase ? "password" : "host-key")).Trim().ToLowerInvariant();
            byte[] encryptedEnvelope;
            if (mode == "tpm2")
            {
                var dek = RandomNumberGenerator.GetBytes(32);
                try
                {
                    var sealedDek = await hostBridge.InvokeAsync(
                        "host.tpm.seal",
                        JsonSerializer.Serialize(
                            new HostTpmSealRequest(Convert.ToBase64String(dek)),
                            HostBridgeJsonContext.Default.HostTpmSealRequest),
                        HostBridgeJsonContext.Default.HostTpmSealResult,
                        Ct);
                    var innerCipher = AesGcmEnvelope.Encrypt(dek, zipBytes, BackupEnvelopeAad);
                    var headerJson = JsonSerializer.SerializeToUtf8Bytes(
                        sealedDek,
                        HostBridgeJsonContext.Default.HostTpmSealResult);
                    encryptedEnvelope = new byte[BackupTpmMagic.Length + 4 + headerJson.Length + innerCipher.Length];
                    BackupTpmMagic.CopyTo(encryptedEnvelope, 0);
                    BinaryPrimitives.WriteInt32LittleEndian(encryptedEnvelope.AsSpan(BackupTpmMagic.Length, 4), headerJson.Length);
                    headerJson.CopyTo(encryptedEnvelope, BackupTpmMagic.Length + 4);
                    innerCipher.CopyTo(encryptedEnvelope, BackupTpmMagic.Length + 4 + headerJson.Length);
                }
                catch (HostBridgeException ex)
                {
                    return Error(ex.StatusCode, ex.ErrorCode ?? "tpm_seal_failed");
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(dek);
                }
            }
            else
            {
                var key = ResolveBackupKey(input.Passphrase, id);
                try
                {
                    encryptedEnvelope = AesGcmEnvelope.Encrypt(key, zipBytes, BackupEnvelopeAad);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(key);
                }
            }

            var sha256Hex = Convert.ToHexStringLower(SHA256.HashData(encryptedEnvelope));
            var fileName = $"harbor-backup-{id}.hbk";
            Directory.CreateDirectory(options.BackupsDirectory);
            var archiveFullPath = Path.Combine(options.BackupsDirectory, fileName);
            await File.WriteAllBytesAsync(archiveFullPath, encryptedEnvelope, Ct);

            await Ops.ExecuteWriteAsync(
                """
                INSERT INTO backup_records(
                    id,name,include_databases,include_workspace,file_name,size_bytes,sha256_hex,custom_passphrase,created_by,created_at_ms)
                VALUES($id,$name,$db,$ws,$file,$size,$sha,$custom,$actor,$now)
                """,
                p =>
                {
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$name", input.Name.Trim());
                    p.AddWithValue("$db", input.IncludeDatabases ? 1 : 0);
                    p.AddWithValue("$ws", input.IncludeWorkspace ? 1 : 0);
                    p.AddWithValue("$file", fileName);
                    p.AddWithValue("$size", encryptedEnvelope.LongLength);
                    p.AddWithValue("$sha", sha256Hex);
                    p.AddWithValue("$custom", hasCustomPassphrase ? 1 : 0);
                    p.AddWithValue("$actor", User.Profile.Username);
                    p.AddWithValue("$now", now);
                },
                Ct);

            var dto = new BackupRecordDto(
                id,
                input.Name.Trim(),
                input.IncludeDatabases,
                input.IncludeWorkspace,
                fileName,
                encryptedEnvelope.LongLength,
                sha256Hex,
                hasCustomPassphrase,
                User.Profile.Username,
                now);
            return Results.Json(dto, KernelJsonContext.Default.BackupRecordDto, statusCode: StatusCodes.Status201Created);
        }
        finally
        {
            if (Directory.Exists(stagingDir))
            {
                try
                {
                    Directory.Delete(stagingDir, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    /// <summary>
    /// 校验加密备份归档的磁盘 SHA-256 摘要, AEAD 认证标签与内嵌快照目录完整性
    /// </summary>
    /// <param name="input">可选自定义恢复口令参数</param>
    /// <returns>备份完整性核验结果</returns>
    private async Task<IResult> VerifyOnlineBackup(VerifyBackupInput input)
    {
        var id = TargetId;
        if (string.IsNullOrEmpty(id))
        {
            return Error(404, "not_found");
        }

        var row = await Ops.QuerySingleOrDefaultAsync(
            "SELECT file_name, sha256_hex, custom_passphrase FROM backup_records WHERE id=$id",
            r => new { FileName = r.GetString(0), ExpectedSha = r.GetString(1), Custom = r.GetBoolean(2) },
            p => p.AddWithValue("$id", id),
            Ct);
        if (row is null)
        {
            return Error(404, "not_found");
        }

        var archivePath = Path.Combine(options.BackupsDirectory, Path.GetFileName(row.FileName));
        if (!File.Exists(archivePath))
        {
            return Error(404, "not_found");
        }

        var envelope = await File.ReadAllBytesAsync(archivePath, Ct);
        var actualSha = Convert.ToHexStringLower(SHA256.HashData(envelope));
        if (!string.Equals(actualSha, row.ExpectedSha, StringComparison.OrdinalIgnoreCase))
        {
            return Error(400, "backup_verification_failed");
        }

        byte[] decryptedZip;
        if (envelope.Length > BackupTpmMagic.Length + 4 && envelope.AsSpan(0, BackupTpmMagic.Length).SequenceEqual(BackupTpmMagic))
        {
            var headerLen = BinaryPrimitives.ReadInt32LittleEndian(envelope.AsSpan(BackupTpmMagic.Length, 4));
            var headerStart = BackupTpmMagic.Length + 4;
            if (headerLen <= 0 || headerStart + headerLen >= envelope.Length)
            {
                return Error(400, "backup_verification_failed");
            }

            var sealedBlob = JsonSerializer.Deserialize(
                envelope.AsSpan(headerStart, headerLen),
                HostBridgeJsonContext.Default.HostTpmSealResult);
            if (sealedBlob is null)
            {
                return Error(400, "backup_verification_failed");
            }

            byte[]? unsealedKey = null;
            try
            {
                var unsealResp = await hostBridge.InvokeAsync(
                    "host.tpm.unseal",
                    JsonSerializer.Serialize(
                        new HostTpmUnsealRequest(sealedBlob.PrivateBlobBase64, sealedBlob.PublicBlobBase64),
                        HostBridgeJsonContext.Default.HostTpmUnsealRequest),
                    HostBridgeJsonContext.Default.HostTpmUnsealResult,
                    Ct);
                unsealedKey = Convert.FromBase64String(unsealResp.PlaintextBase64);
                decryptedZip = AesGcmEnvelope.Decrypt(unsealedKey, envelope.AsSpan(headerStart + headerLen), BackupEnvelopeAad);
            }
            catch (Exception ex) when (ex is CryptographicException or HostBridgeException or FormatException)
            {
                return Error(400, "backup_verification_failed");
            }
            finally
            {
                if (unsealedKey is not null)
                {
                    CryptographicOperations.ZeroMemory(unsealedKey);
                }
            }
        }
        else
        {
            var key = ResolveBackupKey(row.Custom ? input.Passphrase : null, id);
            try
            {
                decryptedZip = AesGcmEnvelope.Decrypt(key, envelope, BackupEnvelopeAad);
            }
            catch (CryptographicException)
            {
                return Error(400, "backup_verification_failed");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        string[] entries;
        using (var ms = new MemoryStream(decryptedZip, writable: false))
        {
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                entries = zip.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            }
        }

        return Results.Json(
            new BackupVerifyResultDto(id, Valid: true, actualSha, entries, $"Verified {entries.Length} archive entries"),
            KernelJsonContext.Default.BackupVerifyResultDto);
    }

    /// <summary>
    /// 下载指定的加密系统备份归档文件 (.hbk)
    /// </summary>
    /// <returns>文件流响应</returns>
    private async Task<IResult> DownloadBackupFile()
    {
        var id = TargetId;
        var fileName = await Ops.QuerySingleOrDefaultAsync(
            "SELECT file_name FROM backup_records WHERE id=$id",
            r => r.GetString(0),
            p => p.AddWithValue("$id", id),
            Ct);
        if (fileName is null)
        {
            return Error(404, "not_found");
        }

        var safeName = Path.GetFileName(fileName);
        var archivePath = Path.Combine(options.BackupsDirectory, safeName);
        if (!File.Exists(archivePath))
        {
            return Error(404, "not_found");
        }

        return Results.File(archivePath, "application/octet-stream", safeName);
    }

    /// <summary>
    /// 删除加密备份归档磁盘文件与元数据记录
    /// </summary>
    /// <returns>无内容响应</returns>
    private async Task<IResult> DeleteBackupArchive()
    {
        var id = AuditTarget = TargetId;
        var fileName = await Ops.QuerySingleOrDefaultAsync(
            "SELECT file_name FROM backup_records WHERE id=$id",
            r => r.GetString(0),
            p => p.AddWithValue("$id", id),
            Ct);
        if (fileName is null)
        {
            return Error(404, "not_found");
        }

        var archivePath = Path.Combine(options.BackupsDirectory, Path.GetFileName(fileName));
        if (File.Exists(archivePath))
        {
            File.Delete(archivePath);
        }

        await Ops.ExecuteWriteAsync("DELETE FROM backup_records WHERE id=$id", p => p.AddWithValue("$id", id), Ct);
        return Results.NoContent();
    }
}
