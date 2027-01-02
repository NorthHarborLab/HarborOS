using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 描述无网沙箱源码验证与未签名产物导出的执行结果
/// </summary>
/// <param name="Passed">是否通过无网沙箱全部校验</param>
/// <param name="AppId">产物清单中的应用标识</param>
/// <param name="Version">产物清单中的版本号</param>
/// <param name="Log">脱敏截断的验证输出摘要</param>
/// <param name="ErrorCode">失败时的稳定错误码</param>
internal sealed record ForgeSandboxVerifyResult(
    bool Passed,
    string AppId,
    string Version,
    string Log,
    string? ErrorCode);

/// <summary>
/// 抽象微应用工厂的无网沙箱构建验证执行器, 便于隔离测试与生产 bwrap 执行分离
/// </summary>
internal interface IForgeSandboxRunner
{
    /// <summary>
    /// 在无网且隔离签发私钥的沙箱内构建验证源码目录并将未签名产物导出到 stagedDirectory
    /// </summary>
    /// <param name="sourceDirectory">规范化后的源码根目录</param>
    /// <param name="stagedDirectory">受控的未签名产物输出目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>验证结果与摘要日志</returns>
    Task<ForgeSandboxVerifyResult> VerifyAsync(
        string sourceDirectory,
        string stagedDirectory,
        CancellationToken ct = default);
}

/// <summary>
/// 调用宿主机 scripts/verify/forge-sandbox-verify.sh 在 bwrap --unshare-net 沙箱内完成构建与未签名产物导出
/// </summary>
/// <param name="options">微内核配置</param>
internal sealed class DefaultForgeSandboxRunner(KernelOptions options) : IForgeSandboxRunner
{
    /// <summary>
    /// 执行无网沙箱脚本并确保私钥目录与环境变量被隔离
    /// </summary>
    /// <param name="sourceDirectory">已校验安全边界的源码目录</param>
    /// <param name="stagedDirectory">未签名产物暂存目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>沙箱执行结果</returns>
    public async Task<ForgeSandboxVerifyResult> VerifyAsync(
        string sourceDirectory,
        string stagedDirectory,
        CancellationToken ct = default)
    {
        var scriptPath = ResolveVerifyScriptPath();
        if (scriptPath is null)
        {
            return new ForgeSandboxVerifyResult(
                false,
                "unknown",
                "0.0.0",
                "forge-sandbox-verify.sh not found",
                "forge_runner_unavailable");
        }

        Directory.CreateDirectory(stagedDirectory);
        var psi = new ProcessStartInfo("bash")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(scriptPath);
        psi.ArgumentList.Add("--build-source");
        psi.ArgumentList.Add(sourceDirectory);
        psi.ArgumentList.Add("--stage-out");
        psi.ArgumentList.Add(stagedDirectory);
        psi.Environment.Remove("SIGNING_KEY");
        psi.Environment.Remove("HARBOR_PRIVATE_KEY");
        psi.Environment.Remove("LOCAL_PUBLISHER_PRIVATE_KEY");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMinutes(10));
        using var process = Process.Start(psi);
        if (process is null)
        {
            return new ForgeSandboxVerifyResult(false, "unknown", "0.0.0", "Failed to start sandbox runner", "forge_runner_failed");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            return new ForgeSandboxVerifyResult(false, "unknown", "0.0.0", "Sandbox verification timed out or cancelled", "forge_verify_timeout");
        }

        var combined = TruncateLog($"{await stdoutTask.ConfigureAwait(false)}\n{await stderrTask.ConfigureAwait(false)}", options.SystemDatabaseDirectory);
        if (process.ExitCode != 0)
        {
            return new ForgeSandboxVerifyResult(false, "unknown", "0.0.0", combined, "forge_verify_failed");
        }

        var manifestPath = Path.Combine(stagedDirectory, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            return new ForgeSandboxVerifyResult(false, "unknown", "0.0.0", combined, "forge_manifest_missing");
        }

        var manifestBytes = await File.ReadAllBytesAsync(manifestPath, ct).ConfigureAwait(false);
        var manifest = JsonSerializer.Deserialize(manifestBytes, HarborAppSdkJsonContext.Default.HarborPackageManifest);
        if (manifest is null || string.IsNullOrWhiteSpace(manifest.Id) || string.IsNullOrWhiteSpace(manifest.Version))
        {
            return new ForgeSandboxVerifyResult(false, "unknown", "0.0.0", combined, "forge_manifest_invalid");
        }

        return new ForgeSandboxVerifyResult(true, manifest.Id, manifest.Version, combined, null);
    }

    /// <summary>
    /// 定位宿主或工作区内的无网沙箱验证脚本
    /// </summary>
    /// <returns>存在的脚本绝对路径或空值</returns>
    private static string? ResolveVerifyScriptPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "scripts", "verify", "forge-sandbox-verify.sh"),
            Path.Combine(Directory.GetCurrentDirectory(), "scripts", "verify", "forge-sandbox-verify.sh"),
            "/opt/harbor/os/scripts/verify/forge-sandbox-verify.sh"
        };
        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>
    /// 截断验证日志并掩码系统密钥目录路径
    /// </summary>
    /// <param name="raw">原始输出文本</param>
    /// <param name="secretDir">需要脱敏的系统目录</param>
    /// <returns>安全截断后的日志</returns>
    internal static string TruncateLog(string raw, string secretDir)
    {
        var sanitized = (raw ?? string.Empty).Replace(secretDir, "<system>", StringComparison.Ordinal).Trim();
        return sanitized.Length > 8192 ? sanitized[^8192..] : sanitized;
    }
}

/// <summary>
/// 在沙箱外部内核进程中将已验证的未签名候选目录打包并签名成标准 .mbpkg 归档
/// </summary>
internal static class ForgePackageSigner
{
    /// <summary>
    /// 打包 manifest.json 及 web/server 声明文件并写入 ECDSA P-256 签名文件
    /// </summary>
    /// <param name="stagedDirectory">无网沙箱导出的未签名产物目录</param>
    /// <param name="outputPackagePath">目标签名 .mbpkg 文件路径</param>
    /// <param name="privateKeyPem">沙箱外发布者私钥 PEM</param>
    /// <param name="publicKeyPem">配套发布者公钥 PEM</param>
    /// <returns>归档文件 SHA-256 小写十六进制摘要与清单对象</returns>
    internal static (string PackageSha256, HarborPackageManifest Manifest) PackAndSign(
        string stagedDirectory,
        string outputPackagePath,
        string privateKeyPem,
        string publicKeyPem)
    {
        var root = Path.GetFullPath(stagedDirectory);
        if (File.Exists(Path.Combine(root, "signature.json")))
        {
            throw new InvalidOperationException("Staged candidate must not contain a pre-existing signature.json");
        }

        var manifestPath = Path.Combine(root, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            throw new InvalidOperationException("Staged candidate is missing manifest.json");
        }

        var manifestBytes = File.ReadAllBytes(manifestPath);
        var manifest = JsonSerializer.Deserialize(manifestBytes, HarborAppSdkJsonContext.Default.HarborPackageManifest)
            ?? throw new InvalidOperationException("Invalid staged manifest.json");
        var files = new SortedDictionary<string, (byte[] Bytes, bool Executable)>(StringComparer.Ordinal)
        {
            ["manifest.json"] = (JsonSerializer.SerializeToUtf8Bytes(manifest, HarborAppSdkJsonContext.Default.HarborPackageManifest), false)
        };

        if (Directory.Exists(Path.Combine(root, "web")))
        {
            CollectSubdirectory(root, "web", files);
        }

        if (Directory.Exists(Path.Combine(root, "server")))
        {
            CollectSubdirectory(root, "server", files);
        }

        var digests = new List<HarborPackageFileDigest>(files.Count);
        foreach (var (entryPath, (bytes, _)) in files)
        {
            digests.Add(new HarborPackageFileDigest(entryPath, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes))));
        }

        var canonical = MbpkgPackageInstaller.BuildCanonicalDigestPayload(digests);
        var signature = PackageSigner.SignDetached(canonical, privateKeyPem);
        if (!PackageSigner.VerifyDetached(canonical, signature, publicKeyPem))
        {
            throw new InvalidOperationException("Publisher keypair mismatch");
        }

        var sigDoc = new HarborPackageSignature(
            PackageSigner.ComputeKeyId(publicKeyPem),
            "ecdsa-p256-sha256",
            digests,
            signature);
        var sigBytes = JsonSerializer.SerializeToUtf8Bytes(sigDoc, HarborAppSdkJsonContext.Default.HarborPackageSignature);

        Directory.CreateDirectory(Path.GetDirectoryName(outputPackagePath)!);
        var tempPath = outputPackagePath + ".tmp";
        using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                foreach (var (entryPath, (bytes, executable)) in files)
                {
                    WriteEntry(zip, entryPath, bytes, executable);
                }

                WriteEntry(zip, "signature.json", sigBytes, false);
            }
        }

        File.Move(tempPath, outputPackagePath, overwrite: true);
        using var verifyRead = File.OpenRead(outputPackagePath);
        var packageSha = Convert.ToHexStringLower(SHA256.HashData(verifyRead));
        return (packageSha, manifest);
    }

    /// <summary>
    /// 递归计算已暂存目录内全部常规文件的稳定 SHA-256 摘要用于绑定审批票据
    /// </summary>
    /// <param name="stagedDirectory">产物目录</param>
    /// <returns>64 位小写十六进制摘要</returns>
    internal static string ComputeStagedTreeDigest(string stagedDirectory)
    {
        var root = Path.GetFullPath(stagedDirectory);
        var entries = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var sha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
            entries.Add($"{rel}:{sha}");
        }

        entries.Sort(StringComparer.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', entries))));
    }

    /// <summary>
    /// 递归收集子目录内的非符号链接文件并拒绝私钥后缀
    /// </summary>
    /// <param name="root">产物根目录</param>
    /// <param name="sub">子目录名称</param>
    /// <param name="target">输出条目字典</param>
    private static void CollectSubdirectory(
        string root,
        string sub,
        SortedDictionary<string, (byte[] Bytes, bool Executable)> target)
    {
        var subPath = Path.Combine(root, sub);
        foreach (var file in Directory.EnumerateFiles(subPath, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            if (info.LinkTarget is not null)
            {
                throw new InvalidOperationException($"Symlink forbidden in staged artifact: {file}");
            }

            var lower = info.Name.ToLowerInvariant();
            if (lower.EndsWith(".pem", StringComparison.Ordinal) ||
                lower.EndsWith(".key", StringComparison.Ordinal) ||
                lower.EndsWith(".pfx", StringComparison.Ordinal) ||
                lower.EndsWith(".p12", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Key material forbidden in staged artifact: {info.Name}");
            }

            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var isExec = !OperatingSystem.IsWindows() &&
                         (File.GetUnixFileMode(file) & UnixFileMode.UserExecute) != 0;
            target[rel] = (File.ReadAllBytes(file), isExec);
        }
    }

    /// <summary>
    /// 以确定性时间戳写入 ZIP 条目并在 Linux 下保留可执行位
    /// </summary>
    /// <param name="zip">目标归档</param>
    /// <param name="entryPath">归一化条目路径</param>
    /// <param name="content">字节内容</param>
    /// <param name="executable">是否标记可执行权限</param>
    private static void WriteEntry(ZipArchive zip, string entryPath, byte[] content, bool executable)
    {
        var entry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        if (executable)
        {
            entry.ExternalAttributes = unchecked((int)0x81ED0000);
        }
        else
        {
            entry.ExternalAttributes = unchecked((int)0x81A40000);
        }

        using var stream = entry.Open();
        stream.Write(content);
    }
}

/// <summary>
/// 暴露微应用工厂无网沙箱验证, 沙箱外签名安装与受控回滚治理端点
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 在 /api/governance/forge 下挂载微应用工厂治理端点
    /// </summary>
    /// <param name="app">应用实例</param>
    /// <param name="db">核心数据库</param>
    /// <param name="keys">用途密钥</param>
    /// <param name="options">内核配置</param>
    /// <param name="hostBridge">宿主机特权守护桥接客户端</param>
    internal static void MapForgeGovernance(
        WebApplication app,
        SqliteDatabase db,
        MasterKeyProvider keys,
        KernelOptions options,
        IHarborHostBridge hostBridge)
    {
        var routes = app.MapGroup("/api/governance/forge");
        routes.MapGet("/builds", Invoke(api =>
            api.WithAccess(null, () => api.ListForgeBuildsAsync())));
        routes.MapPost("/verify", Invoke(api =>
            api.WithAccess(null, async () =>
                await api.VerifyForgeBuildAsync(await api.Read(KernelJsonContext.Default.ForgeVerifyRequest)),
                "governance.forge.verify")));
        routes.MapPost("/builds/{id}/sign-and-install", Invoke(api =>
            api.WithSudoAccess("app-store", async () =>
                await api.SignAndInstallForgeBuildAsync(await api.ReadOptionalForgeSignInstallAsync()),
                "governance.forge.install")));
        routes.MapPost("/builds/{id}/rollback", Invoke(api =>
            api.WithSudoAccess("app-store", async () =>
                await api.RollbackForgeBuildAsync(await api.ReadOptionalForgeRollbackAsync()),
                "governance.forge.rollback")));

        RequestDelegate Invoke(Func<CoreApi, Task<IResult>> handler) => async http =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var api = new CoreApi(http, db, keys, options, hostBridge);
            IResult result;
            try
            {
                result = await handler(api);
            }
            catch (JsonException)
            {
                result = api.Error();
            }
            catch (ArgumentException)
            {
                result = api.Error();
            }
            catch (MbpkgInstallException ex)
            {
                result = Results.Json(
                    new KernelErrorResponse(ex.ErrorCode, ex.Message),
                    KernelJsonContext.Default.KernelErrorResponse,
                    statusCode: ex.StatusCode);
            }

            await result.ExecuteAsync(http);
        };
    }

    /// <summary>
    /// 解析可选的 Forge 签名安装请求体
    /// </summary>
    /// <returns>解析后的请求对象</returns>
    private async Task<ForgeSignInstallRequest> ReadOptionalForgeSignInstallAsync()
    {
        if (context.Request.ContentLength is 0 or null)
        {
            return new ForgeSignInstallRequest();
        }

        return await Read(KernelJsonContext.Default.ForgeSignInstallRequest);
    }

    /// <summary>
    /// 解析可选的 Forge 回滚请求体
    /// </summary>
    /// <returns>解析后的请求对象</returns>
    private async Task<ForgeRollbackRequest> ReadOptionalForgeRollbackAsync()
    {
        if (context.Request.ContentLength is 0 or null)
        {
            return new ForgeRollbackRequest();
        }

        return await Read(KernelJsonContext.Default.ForgeRollbackRequest);
    }

    /// <summary>
    /// 列出近期微应用工厂构建记录 (管理员可见全部, 普通用户仅见本人)
    /// </summary>
    /// <returns>构建列表响应</returns>
    private async Task<IResult> ListForgeBuildsAsync()
    {
        var limit = Number("limit", 50, 200);
        long? ownerFilter = User.Profile.IsAdmin ? null : SnowflakeId.Parse(User.Profile.Id);
        var items = await db.QueryListAsync("""
            SELECT id,app_id,version,source_path,status,consent_ticket_id,package_sha256,
                   previous_version,verification_log,error_code,requested_by_username,created_at_ms,updated_at_ms
            FROM governance_forge_builds
            WHERE ($owner IS NULL OR requested_by_account_id=$owner)
            ORDER BY created_at_ms DESC,id DESC
            LIMIT $limit
            """, r => new ForgeBuildDto(
            r.GetString(0),
            r.GetString(1),
            r.GetString(2),
            r.GetString(3),
            r.GetString(4),
            r.GetNullableString(5),
            r.GetNullableString(6),
            r.GetNullableString(7),
            r.GetString(8),
            r.GetNullableString(9),
            r.GetString(10),
            r.GetInt64(11),
            r.GetInt64(12)), p =>
        {
            p.AddWithValue("$owner", ownerFilter.HasValue ? ownerFilter.Value : DBNull.Value);
            p.AddWithValue("$limit", limit);
        }, Ct);
        return Results.Json(new ForgeBuildListResponse(items.ToArray()), KernelJsonContext.Default.ForgeBuildListResponse);
    }

    /// <summary>
    /// 校验源码目录安全性, 调用无网沙箱验证并在成功后自动生成 forge.install 审批票据
    /// </summary>
    /// <param name="request">验证请求</param>
    /// <returns>新建构建记录响应</returns>
    private async Task<IResult> VerifyForgeBuildAsync(ForgeVerifyRequest request)
    {
        if (!User.Profile.IsAdmin)
        {
            return Error(403, "auth_admin_required");
        }

        var rawSource = request.SourcePath?.Trim() ?? string.Empty;
        if (rawSource.Length == 0 || !Path.IsPathFullyQualified(rawSource) || rawSource.Contains("..", StringComparison.Ordinal))
        {
            return Error(400, "invalid_forge_source");
        }

        var fullSource = Path.GetFullPath(rawSource);
        var systemDir = Path.GetFullPath(options.SystemDatabaseDirectory);
        if (fullSource.StartsWith(systemDir, StringComparison.Ordinal) ||
            !Directory.Exists(fullSource) ||
            File.ResolveLinkTarget(fullSource, false) is not null ||
            !File.Exists(Path.Combine(fullSource, "manifest.json")))
        {
            return Error(400, "invalid_forge_source");
        }

        var buildId = SnowflakeId.NewId();
        var actorId = SnowflakeId.Parse(User.Profile.Id);
        var stagedDir = Path.Combine(Path.GetFullPath(options.DataDirectory), "forge-builds", buildId.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(stagedDir);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(stagedDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var runner = context.RequestServices.GetService<IForgeSandboxRunner>() ?? new DefaultForgeSandboxRunner(options);
        var verifyResult = await runner.VerifyAsync(fullSource, stagedDir, Ct).ConfigureAwait(false);
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string status;
        string? consentTicketId = null;
        string? errorCode = verifyResult.ErrorCode;
        var appId = verifyResult.AppId;
        var version = verifyResult.Version;

        if (verifyResult.Passed && File.Exists(Path.Combine(stagedDir, "signature.json")))
        {
            status = "verify_failed";
            errorCode = "forge_unexpected_signature_in_sandbox";
        }
        else if (verifyResult.Passed)
        {
            var treeDigest = ForgePackageSigner.ComputeStagedTreeDigest(stagedDir);
            var operationDigest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{appId}:{version}:{treeDigest}")));
            var ticket = await Governance.CreateConsentTicketAsync(
                new CreateConsentTicketRequest(
                    "forge.install",
                    operationDigest,
                    $"Forge {appId} {version}",
                    string.IsNullOrWhiteSpace(request.Reason) ? "Offline sandbox verified build awaiting signing and install" : request.Reason.Trim(),
                    3600),
                actorId,
                User.Profile.Username,
                ClientIp,
                Ct).ConfigureAwait(false);
            consentTicketId = ticket.Id;
            status = "verified_pending_approval";
            errorCode = null;
        }
        else
        {
            status = "verify_failed";
        }

        await db.ExecuteWriteAsync("""
            INSERT INTO governance_forge_builds(
                id,app_id,version,source_path,staged_dir,package_path,package_sha256,
                consent_ticket_id,previous_version,status,verification_log,error_code,
                requested_by_account_id,requested_by_username,created_at_ms,updated_at_ms)
            VALUES($id,$appId,$version,$source,$staged,NULL,NULL,$consent,NULL,$status,$log,$err,$actorId,$actorName,$now,$now)
            """, p =>
        {
            p.AddWithValue("$id", buildId);
            p.AddWithValue("$appId", appId);
            p.AddWithValue("$version", version);
            p.AddWithValue("$source", fullSource);
            p.AddWithValue("$staged", stagedDir);
            p.AddWithValue("$consent", consentTicketId is null ? DBNull.Value : SnowflakeId.Parse(consentTicketId));
            p.AddWithValue("$status", status);
            p.AddWithValue("$log", DefaultForgeSandboxRunner.TruncateLog(verifyResult.Log, options.SystemDatabaseDirectory));
            p.AddWithValue("$err", (object?)errorCode ?? DBNull.Value);
            p.AddWithValue("$actorId", actorId);
            p.AddWithValue("$actorName", User.Profile.Username);
            p.AddWithValue("$now", nowMs);
        }, Ct).ConfigureAwait(false);

        await EmitGovernanceUpdatedAsync(actorId, "forge.verified", Ct).ConfigureAwait(false);
        var dto = new ForgeBuildDto(
            buildId.ToString(CultureInfo.InvariantCulture),
            appId,
            version,
            fullSource,
            status,
            consentTicketId,
            null,
            null,
            DefaultForgeSandboxRunner.TruncateLog(verifyResult.Log, options.SystemDatabaseDirectory),
            errorCode,
            User.Profile.Username,
            nowMs,
            nowMs);
        return Results.Json(dto, KernelJsonContext.Default.ForgeBuildDto, statusCode: status == "verified_pending_approval" ? 201 : 422);
    }

    /// <summary>
    /// 在审批通过且管理员具备有效 Sudo 时于沙箱外签名并安装构建产物
    /// </summary>
    /// <param name="request">签名安装参数</param>
    /// <returns>更新后的构建记录</returns>
    private async Task<IResult> SignAndInstallForgeBuildAsync(ForgeSignInstallRequest request)
    {
        if (!User.Profile.IsAdmin)
        {
            return Error(403, "auth_admin_required");
        }

        if (!long.TryParse(TargetId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var buildId))
        {
            return Error(400, "invalid_request");
        }

        var row = await db.QuerySingleOrDefaultAsync("""
            SELECT id,app_id,version,source_path,staged_dir,consent_ticket_id,status,verification_log,requested_by_username,created_at_ms
            FROM governance_forge_builds
            WHERE id=$id
            """, r => (
            Id: r.GetInt64(0),
            AppId: r.GetString(1),
            Version: r.GetString(2),
            SourcePath: r.GetString(3),
            StagedDir: r.GetString(4),
            ConsentTicketId: r.GetNullableInt64(5),
            Status: r.GetString(6),
            Log: r.GetString(7),
            RequestedBy: r.GetString(8),
            CreatedAtMs: r.GetInt64(9)), p => p.AddWithValue("$id", buildId), Ct).ConfigureAwait(false);

        if (row.Id == 0)
        {
            return Error(404, "not_found");
        }

        if (row.Status != "verified_pending_approval" || !row.ConsentTicketId.HasValue)
        {
            return GovernanceError(409, "consent_approval_required");
        }

        var consentStatus = await db.QuerySingleOrDefaultAsync(
            "SELECT status FROM governance_consent_tickets WHERE id=$id",
            r => r.GetString(0),
            p => p.AddWithValue("$id", row.ConsentTicketId.Value),
            Ct).ConfigureAwait(false);
        if (!string.Equals(consentStatus, "approved", StringComparison.Ordinal))
        {
            return Results.Json(
                new KernelErrorResponse("consent_approval_required", "Forge build requires an approved consent ticket before signing."),
                KernelJsonContext.Default.KernelErrorResponse,
                statusCode: 409);
        }

        var previousVersion = await db.QuerySingleOrDefaultAsync(
            "SELECT active_version FROM installed_apps WHERE app_id=$appId",
            r => r.GetString(0),
            p => p.AddWithValue("$appId", row.AppId),
            Ct).ConfigureAwait(false);

        var keyStore = context.RequestServices.GetRequiredService<LocalPublisherKeyStore>();
        var privateKeyPem = await File.ReadAllTextAsync(keyStore.PrivateKeyPath, Ct).ConfigureAwait(false);
        var packagePath = Path.Combine(options.PackagesCatalogDirectory, $"{ArchivePackageId(row.AppId)}-{row.Version}.mbpkg");
        if (File.Exists(packagePath))
        {
            packagePath = Path.Combine(Path.GetFullPath(options.DataDirectory), "forge-builds", $"{ArchivePackageId(row.AppId)}-{row.Version}-{buildId}.mbpkg");
        }

        var (packageSha, manifest) = ForgePackageSigner.PackAndSign(row.StagedDir, packagePath, privateKeyPem, keyStore.PublicKeyPem);
        var grantedCaps = request.GrantedCapabilities ?? manifest.Capabilities.ToArray();
        var installer = context.RequestServices.GetRequiredService<MbpkgPackageInstaller>();
        var actorId = SnowflakeId.Parse(User.Profile.Id);
        await using (var pkgStream = File.OpenRead(packagePath))
        {
            await installer.InstallAsync(
                pkgStream,
                grantedCaps,
                autoInstallAptDependencies: false,
                actorId,
                User.Profile.Username,
                Ct,
                allowDowngrade: false).ConfigureAwait(false);
        }

        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await db.ExecuteWriteAsync("""
            UPDATE governance_forge_builds
            SET status='installed', package_path=$pkg, package_sha256=$sha, previous_version=$prev, error_code=NULL, updated_at_ms=$now
            WHERE id=$id
            """, p =>
        {
            p.AddWithValue("$pkg", packagePath);
            p.AddWithValue("$sha", packageSha);
            p.AddWithValue("$prev", (object?)previousVersion ?? DBNull.Value);
            p.AddWithValue("$now", nowMs);
            p.AddWithValue("$id", buildId);
        }, Ct).ConfigureAwait(false);

        await EmitGovernanceUpdatedAsync(actorId, "forge.installed", Ct).ConfigureAwait(false);
        return Results.Json(
            new ForgeBuildDto(
                buildId.ToString(CultureInfo.InvariantCulture),
                row.AppId,
                row.Version,
                row.SourcePath,
                "installed",
                row.ConsentTicketId.Value.ToString(CultureInfo.InvariantCulture),
                packageSha,
                previousVersion,
                row.Log,
                null,
                row.RequestedBy,
                row.CreatedAtMs,
                nowMs),
            KernelJsonContext.Default.ForgeBuildDto);
    }

    /// <summary>
    /// 在有效 Sudo 会话下回滚已安装的微应用工厂构建产物
    /// </summary>
    /// <param name="request">回滚参数</param>
    /// <returns>更新后的构建记录</returns>
    private async Task<IResult> RollbackForgeBuildAsync(ForgeRollbackRequest request)
    {
        _ = request;
        if (!User.Profile.IsAdmin)
        {
            return Error(403, "auth_admin_required");
        }

        if (!long.TryParse(TargetId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var buildId))
        {
            return Error(400, "invalid_request");
        }

        var row = await db.QuerySingleOrDefaultAsync("""
            SELECT id,app_id,version,source_path,consent_ticket_id,package_sha256,previous_version,status,verification_log,requested_by_username,created_at_ms
            FROM governance_forge_builds
            WHERE id=$id
            """, r => (
            Id: r.GetInt64(0),
            AppId: r.GetString(1),
            Version: r.GetString(2),
            SourcePath: r.GetString(3),
            ConsentTicketId: r.GetNullableInt64(4),
            PackageSha256: r.GetNullableString(5),
            PreviousVersion: r.GetNullableString(6),
            Status: r.GetString(7),
            Log: r.GetString(8),
            RequestedBy: r.GetString(9),
            CreatedAtMs: r.GetInt64(10)), p => p.AddWithValue("$id", buildId), Ct).ConfigureAwait(false);

        if (row.Id == 0)
        {
            return Error(404, "not_found");
        }

        if (row.Status != "installed")
        {
            return Results.Json(
                new KernelErrorResponse("forge_not_installed", "Only installed forge builds can be rolled back."),
                KernelJsonContext.Default.KernelErrorResponse,
                statusCode: 409);
        }

        var installer = context.RequestServices.GetRequiredService<MbpkgPackageInstaller>();
        var actorId = SnowflakeId.Parse(User.Profile.Id);
        if (!string.IsNullOrWhiteSpace(row.PreviousVersion))
        {
            var prevPkg = Path.Combine(options.PackagesCatalogDirectory, $"{ArchivePackageId(row.AppId)}-{row.PreviousVersion}.mbpkg");
            if (!File.Exists(prevPkg))
            {
                return Results.Json(
                    new KernelErrorResponse("forge_rollback_artifact_missing", "Previous signed package archive not found in catalog."),
                    KernelJsonContext.Default.KernelErrorResponse,
                    statusCode: 409);
            }

            await using var prevStream = File.OpenRead(prevPkg);
            await installer.InstallAsync(
                prevStream,
                [],
                autoInstallAptDependencies: false,
                actorId,
                User.Profile.Username,
                Ct,
                allowDowngrade: true).ConfigureAwait(false);
        }
        else
        {
            await installer.UninstallAsync(row.AppId, Ct).ConfigureAwait(false);
        }

        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await db.ExecuteWriteAsync(
            "UPDATE governance_forge_builds SET status='rolled_back', updated_at_ms=$now WHERE id=$id",
            p =>
            {
                p.AddWithValue("$now", nowMs);
                p.AddWithValue("$id", buildId);
            },
            Ct).ConfigureAwait(false);

        await EmitGovernanceUpdatedAsync(actorId, "forge.rolled_back", Ct).ConfigureAwait(false);
        return Results.Json(
            new ForgeBuildDto(
                buildId.ToString(CultureInfo.InvariantCulture),
                row.AppId,
                row.Version,
                row.SourcePath,
                "rolled_back",
                row.ConsentTicketId?.ToString(CultureInfo.InvariantCulture),
                row.PackageSha256,
                row.PreviousVersion,
                row.Log,
                null,
                row.RequestedBy,
                row.CreatedAtMs,
                nowMs),
            KernelJsonContext.Default.ForgeBuildDto);
    }

    /// <summary>
    /// 将旧品牌的应用标识转成雾莓发行文件名, 不改变清单应用标识
    /// </summary>
    /// <param name="appId">已经验证的应用标识</param>
    /// <returns>归档文件名前缀</returns>
    private static string ArchivePackageId(string appId) =>
        appId.StartsWith("harbor-", StringComparison.Ordinal) ? "mistyberry-" + appId["harbor-".Length..] : appId;

}
