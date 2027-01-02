using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Core;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 对已审批的本地软件变更记录隔离备份与事务内激活凭证
/// </summary>
public sealed partial class MbpkgPackageInstaller
{
    /// <summary>
    /// 持有激活所需的最小恢复证据
    /// </summary>
    /// <param name="Ticket">内核审批编号</param>
    /// <param name="Previous">原活动版本, 首次安装时为空</param>
    /// <param name="Revision">申请时的安装记录时间戳</param>
    /// <param name="Grants">原能力授权和授权者</param>
    /// <param name="Code">原版本程序内容摘要</param>
    /// <param name="Data">停机私库及隔离副本摘要</param>
    private sealed record ApprovedChange(long Ticket, string? Previous, long Revision, string Grants, string Code, string Data);

    /// <summary>
    /// 从已预检的签名包和当前安装状态构造不可替换的申请, 执行前再次验签
    /// </summary>
    /// <param name="service">治理服务</param>
    /// <param name="actor">已提权管理员</param>
    /// <param name="version">软件中心版本</param>
    /// <param name="id">持久操作编号</param>
    /// <param name="file">本地包名</param>
    /// <param name="bytes">本次只读归档快照</param>
    /// <param name="grants">已审阅的授权集合</param>
    /// <param name="request">仅创建申请</param>
    /// <param name="ct">取消信号</param>
    /// <returns>申请或受控安装任务</returns>
    internal async Task ApplyApprovedAsync(GovernanceService service, long actor, string version, string id, string file,
        byte[] bytes, string[] grants, bool request, CancellationToken ct)
    {
        using var stream = new MemoryStream(bytes, false);
        var (_, signature, manifest) = ParseAndVerifyArchiveStructure(stream);
        var app = manifest.Id;
        var pem = await _coreDb.QueryScalarStringAsync("SELECT public_key_pem FROM trusted_publishers WHERE key_id=$key",
            p => p.AddWithValue("$key", signature.KeyId), ct);
        if (SystemPackageWhitelist.IsSystemPackage(app) || !ValidPackageVersion(manifest.Version) ||
            manifest.Backend?.Hooks is { OnInstallPath.Length: > 0 } or { OnUpgradePath.Length: > 0 } or { OnUninstallPath.Length: > 0 } ||
            grants.Distinct(StringComparer.Ordinal).Count() != grants.Length || grants.Except(manifest.Capabilities).Any() ||
            pem == null || PackageSigner.ComputeKeyId(pem) != signature.KeyId ||
            !PackageSigner.VerifyDetached(BuildCanonicalDigestPayload(signature.Files), signature.Signature, pem) ||
            (await CheckAptDependenciesAsync(manifest.AptDependencies, ct)).Any(a => !a.Satisfied))
        {
            throw new UnauthorizedAccessException();
        }
        var prior = await _coreDb.QuerySingleOrDefaultAsync("""
            SELECT active_version,updated_at_ms,publisher_key_id,enabled,is_system,manifest_json,
                (SELECT json_group_array(json_array(capability,approved_by,approved_at_ms) ORDER BY capability)
                 FROM app_capability_grants WHERE app_id=$id)
            FROM installed_apps WHERE app_id=$id
            """, row => new
        {
            Version = row.GetString(0), Revision = row.GetInt64(1), Key = row.GetString(2), Enabled = row.GetBoolean(3),
            System = row.GetBoolean(4), Manifest = row.GetString(5), Grants = row.GetString(6)
        }, p => p.AddWithValue("$id", app), ct);
        if (prior != null && (!prior.Enabled || prior.System || prior.Key != signature.KeyId ||
            !ValidPackageVersion(prior.Version) || !IsOlderPackage(prior.Version, manifest.Version) ||
            IsOlderPackage(manifest.Version, prior.Version)))
        {
            throw new UnauthorizedAccessException();
        }

        var previous = prior == null ? null : JsonSerializer.Deserialize(prior.Manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
        var previousGrants = prior?.Grants ?? "[]";
        var revision = prior?.Revision ?? 0;
        var previousCapabilities = JsonNode.Parse(previousGrants)!.AsArray().Select(g => g![0]!.GetValue<string>());
        var archive = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var target = $"{app} {prior?.Version ?? "-"} -> {manifest.Version} · {signature.KeyId} · SHA-256 {archive} · " +
            $"权限 [{string.Join(',', previousCapabilities)}] -> [{string.Join(',', grants.Order(StringComparer.Ordinal))}] " +
            $"声明 [{string.Join(',', manifest.Capabilities)}] · 依赖 [{Dependencies(previous)}] -> [{Dependencies(manifest)}]";
        var bound = new JsonArray(file, archive, revision, previousGrants, prior?.Manifest,
            new JsonArray([.. grants.Order(StringComparer.Ordinal).Select(value => JsonValue.Create(value))]));
        var intent = new OperationIntent(actor, "mistyberry-store", version, id, id,
            prior == null ? "package.install" : "package.upgrade", target,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(bound.ToJsonString()))), 0, 600);
        if (request)
        {
            await service.RequestOperationAsync(intent, ct);
            return;
        }

        var ticket = await service.ClaimOperationAsync(intent, ct);
        var result = "failed";
        try
        {
            var before = new ApprovedChange(ticket, prior?.Version, revision, previousGrants, "", "");
            await ConfirmPackageAsync(before, app, signature.KeyId, ct);
            using var hold = await _supervisor.HoldStoppedAsync(app, ct);
            var root = Path.GetDirectoryName(BackupPath(ticket))!;
            if (!OperatingSystem.IsLinux() || Directory.Exists(root))
            {
                throw new UnauthorizedAccessException();
            }
            Directory.CreateDirectory(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var oldCode = prior == null ? "-" : await PackageCodeAsync(app, prior.Version, ct);
            if (oldCode == "-:-" || await PackageCodeAsync(app, manifest.Version, ct) != "-:-")
            {
                throw new UnauthorizedAccessException();
            }
            var data = Path.Combine(_options.AppDataRootDirectory, app);
            var backup = BackupPath(ticket);
            var digest = await PackageSnapshot.DigestAsync(data, backup, ct);
            if (digest != await PackageSnapshot.DigestAsync(backup, null, ct) ||
                digest != await PackageSnapshot.DigestAsync(data, null, ct))
            {
                throw new UnauthorizedAccessException();
            }
            var change = before with { Code = oldCode, Data = digest };
            stream.Position = 0;
            result = "unknown";
            await InstallCoreAsync(stream, grants, false, actor, "", change, ct, expectedUpdatedAtMs: revision);
            result = "executed";
        }
        finally
        {
            await service.AdvanceOperationAsync(ticket, "executing", result, null, CancellationToken.None);
        }

        static string Dependencies(MistyBerryPackageManifest? package) => string.Join(',',
            (package?.AptDependencies ?? []).Select(d => d.Package + (d.MinVersion == null ? "" : ">=" + d.MinVersion)));
    }

    /// <summary>
    /// 限制恢复路径只包含独立版本标识
    /// </summary>
    /// <param name="version">清单或安装记录的版本</param>
    /// <returns>是否可用作独立目录名</returns>
    private static bool ValidPackageVersion(string version) =>
        version.Length is > 0 and <= 128 && char.IsAsciiLetterOrDigit(version[0]) &&
        version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '+');

    /// <summary>
    /// 固定恢复目录, 避免由前端提供任意路径
    /// </summary>
    /// <param name="ticket">内核生成的审批号</param>
    /// <returns>私有备份目录</returns>
    private string BackupPath(long ticket) => Path.Combine(Path.GetFullPath(_options.DataDirectory),
        "package-recovery", ticket.ToString(CultureInfo.InvariantCulture), "data");

    /// <summary>
    /// 绑定同一版本的前端和后端内容
    /// </summary>
    /// <param name="app">软件标识</param>
    /// <param name="version">软件版本</param>
    /// <param name="ct">取消信号</param>
    /// <returns>版本文件摘要</returns>
    private async Task<string> PackageCodeAsync(string app, string version, CancellationToken ct) =>
        await PackageSnapshot.DigestAsync(Path.Combine(_options.PublicPackagesDirectory, app, version), null, ct) + ":" +
        await PackageSnapshot.DigestAsync(Path.Combine(_options.PrivateAppsDirectory, app, version), null, ct);

    /// <summary>
    /// 在解包前复核管理员权限, 仓库可用性, 目标版本和不可逆的来源授权
    /// </summary>
    /// <param name="change">已认领的变更</param>
    /// <param name="app">目标软件</param>
    /// <param name="publisher">受信发布者</param>
    /// <param name="ct">取消信号</param>
    /// <returns>验证任务</returns>
    private async Task ConfirmPackageAsync(ApprovedChange change, string app, string publisher, CancellationToken ct)
    {
        var valid = await _coreDb.QueryScalarInt64Async("""
            SELECT EXISTS(SELECT 1 FROM governed_operations o
              JOIN governance_consent_tickets t ON t.id=o.ticket JOIN accounts a ON a.id=o.actor
              JOIN installed_apps i ON i.app_id=o.app AND i.active_version=o.version
              WHERE o.ticket=$ticket AND t.status='executing' AND t.expires_at_ms>unixepoch('subsec')*1000
                AND a.status='active' AND a.is_admin=1 AND i.enabled=1
                AND EXISTS(SELECT 1 FROM trusted_publishers WHERE key_id=$key)
                AND EXISTS(SELECT 1 FROM package_sources WHERE id='local-default' AND enabled=1)
                AND COALESCE((SELECT updated_at_ms FROM installed_apps WHERE app_id=$app),0)=$revision
                AND NOT EXISTS(SELECT 1 FROM source_grants WHERE app_id=$app)
                AND NOT EXISTS(SELECT 1 FROM source_collections WHERE app_id=$app))
            """, p =>
        {
            p.AddWithValue("$ticket", change.Ticket);
            p.AddWithValue("$app", app);
            p.AddWithValue("$key", publisher);
            p.AddWithValue("$revision", change.Revision);
        }, ct);
        if (valid == 0)
        {
            throw new UnauthorizedAccessException();
        }
    }

    /// <summary>
    /// 解包前登记还原依据, 单独标识未激活的中间产物
    /// </summary>
    /// <param name="change">受控软件变更</param>
    /// <param name="app">目标软件</param>
    /// <param name="version">待安装版本</param>
    /// <param name="ct">取消信号</param>
    /// <returns>登记任务</returns>
    private async Task PreparePackageAsync(ApprovedChange change, string app, string version, CancellationToken ct)
    {
        await _coreDb.ExecuteWriteAsync("""
            INSERT INTO package_recovery(ticket,app_id,active_version,revision,previous_version,previous_grants,previous_code,active_code,data_digest)
            VALUES($ticket,$app,$version,$revision,$previous,$grants,$before,'',$data)
            """, p =>
        {
            p.AddWithValue("$ticket", change.Ticket);
            p.AddWithValue("$app", app);
            p.AddWithValue("$version", version);
            p.AddWithValue("$revision", change.Revision);
            p.AddWithValue("$previous", (object?)change.Previous ?? DBNull.Value);
            p.AddWithValue("$grants", change.Grants);
            p.AddWithValue("$before", change.Code);
            p.AddWithValue("$data", change.Data);
        }, ct);
    }

    /// <summary>
    /// 软件版本和激活凭证必须同事务提交, 禁止因回执丢失重复安装
    /// </summary>
    /// <param name="tx">软件激活写事务</param>
    /// <param name="change">已认领的变更</param>
    /// <param name="app">目标软件</param>
    /// <param name="ct">取消信号</param>
    /// <returns>记录任务</returns>
    private static async Task RecordPackageAsync(SqliteWriteSession tx, ApprovedChange change, string app, CancellationToken ct)
    {
        var recorded = await tx.ExecuteAsync("""
            UPDATE package_recovery AS r SET activated=1,revision=i.updated_at_ms
            FROM installed_apps i JOIN trusted_publishers k ON k.key_id=i.publisher_key_id
            JOIN governed_operations o ON o.ticket=$ticket JOIN governance_consent_tickets t ON t.id=o.ticket
            JOIN accounts a ON a.id=o.actor JOIN installed_apps s ON s.app_id=o.app AND s.active_version=o.version
            WHERE r.ticket=$ticket AND r.activated=0 AND r.active_code<>'' AND r.app_id=$app AND r.active_version=i.active_version
              AND i.app_id=$app AND a.is_admin=1 AND a.status='active' AND s.enabled=1 AND t.status='executing'
              AND t.expires_at_ms>unixepoch('subsec')*1000
              AND EXISTS(SELECT 1 FROM package_sources WHERE id='local-default' AND enabled=1)
            """, p =>
        {
            p.AddWithValue("$ticket", change.Ticket);
            p.AddWithValue("$app", app);
        }, ct);
        if (recorded != 1)
        {
            throw new UnauthorizedAccessException();
        }
    }
}
