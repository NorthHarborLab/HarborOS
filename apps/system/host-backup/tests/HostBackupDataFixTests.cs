using System.IO.Compression;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.AppSdk.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MistyBerry.Backup.Server.Tests;

/// <summary>
/// 验证 HBK2 流式加密归档, 摘要校验与隔离恢复演练
/// </summary>
public sealed class HostBackupDataFixTests : IDisposable
{
    /// <summary>
    /// 隔离测试使用的临时根目录
    /// </summary>
    private readonly string _root;

    /// <summary>
    /// 应用数据目录
    /// </summary>
    private readonly string _appDir;

    /// <summary>
    /// 隔离本次备份测试的输入与临时归档目录
    /// </summary>
    private readonly string _workspace;

    /// <summary>
    /// 原先设置的 MISTYBERRY_DATA_DIR 环境变量值
    /// </summary>
    private readonly string? _prevDataDir;

    /// <summary>
    /// 原先设置的 MISTYBERRY_WORKSPACE_DIR 环境变量值
    /// </summary>
    private readonly string? _prevWorkspaceDir;

    /// <summary>
    /// 保存宿主原有的数据库目标设置, 避免测试读取真实连接或向其发起备份
    /// </summary>
    private readonly string? _previousTargets;

    /// <summary>
    /// 还原主目标未设置时生效的单库连接变量
    /// </summary>
    private readonly string? _previousUrl;

    /// <summary>
    /// 初始化隔离的备份测试环境
    /// </summary>
    public HostBackupDataFixTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "mistyberry-backup-tests-" + Guid.NewGuid().ToString("N"));
        _appDir = Path.Combine(_root, "app-data", "host-backup");
        _workspace = Path.Combine(_root, "workspace");
        Directory.CreateDirectory(Path.Combine(_appDir, "archives"));
        Directory.CreateDirectory(Path.Combine(_root, "system"));
        Directory.CreateDirectory(_workspace);

        _previousTargets = Environment.GetEnvironmentVariable("MISTYBERRY_BACKUP_PG_TARGETS");
        _previousUrl = Environment.GetEnvironmentVariable("MISTYBERRY_BACKUP_PG_URL");
        Environment.SetEnvironmentVariable("MISTYBERRY_BACKUP_PG_TARGETS", null);
        Environment.SetEnvironmentVariable("MISTYBERRY_BACKUP_PG_URL", null);
        _prevDataDir = Environment.GetEnvironmentVariable("MISTYBERRY_DATA_DIR");
        _prevWorkspaceDir = Environment.GetEnvironmentVariable("MISTYBERRY_WORKSPACE_DIR");
        Environment.SetEnvironmentVariable("MISTYBERRY_DATA_DIR", _root);
        Environment.SetEnvironmentVariable("MISTYBERRY_WORKSPACE_DIR", _workspace);
    }

    /// <summary>
    /// 还原环境变量并清理临时测试目录
    /// </summary>
    public void Dispose()
    {
        Environment.SetEnvironmentVariable("MISTYBERRY_BACKUP_PG_TARGETS", _previousTargets);
        Environment.SetEnvironmentVariable("MISTYBERRY_BACKUP_PG_URL", _previousUrl);
        Environment.SetEnvironmentVariable("MISTYBERRY_DATA_DIR", _prevDataDir);
        Environment.SetEnvironmentVariable("MISTYBERRY_WORKSPACE_DIR", _prevWorkspaceDir);
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
        }
        catch (IOException)
        {
        }
    }

    /// <summary>
    /// 构造带工作区文件和 SQLite 数据库的测试归档服务
    /// </summary>
    /// <returns>归档服务与仓库实例</returns>
    private (Archives Archives, BackupStore Store) CreateService()
    {
        var dbPath = Path.Combine(_root, "system", "sample.db");
        using (var db = BackupStore.Open(dbPath))
        {
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "CREATE TABLE notes(id INTEGER PRIMARY KEY, body TEXT NOT NULL); INSERT INTO notes(body) VALUES('ok');";
                cmd.ExecuteNonQuery();
            }
        }
        File.WriteAllText(Path.Combine(_workspace, "readme.txt"), "streaming backup verification payload");

        var store = new BackupStore(_appDir);
        var sources = new Sources(_appDir);
        var sdk = new MistyBerryKernelSdkClient("/nonexistent/mistyberry-sdk.sock", "test-token");
        var archives = new Archives(_appDir, sources, store, sdk);
        return (archives, store);
    }

    /// <summary>
    /// 外部数据库配置必须明确拒绝, 不遗留不完整归档或临时快照
    /// </summary>
    /// <returns>完成隔离套接字目录和失败产物检查的任务</returns>
    [Fact]
    public async Task UnsupportedDatabaseAbortsFullBackup()
    {
        var (archives, _) = CreateService();
        Environment.SetEnvironmentVariable("MISTYBERRY_BACKUP_PG_TARGETS", $"host={_root} dbname=unavailable");
        var input = new BackupInput(IncludeDatabases: true, IncludeWorkspace: true);
        var failure = await Assert.ThrowsAsync<Microsoft.AspNetCore.Http.BadHttpRequestException>(
            () => archives.CreateAsync(input, "admin", CancellationToken.None));
        Assert.Equal(422, failure.StatusCode);
        Assert.Equal("unsupported_database", failure.Message);
        Assert.Empty(Directory.EnumerateFiles(archives.Root, "*.hbk"));
        Assert.Empty(Directory.EnumerateFiles(archives.Root, "*.tmp"));
    }

    /// <summary>
    /// 验证流式 HBK2 归档可正常生成, 验证并在隔离临时目录通过恢复演练
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task StreamingArchive_RoundTripsAndPassesRestoreDrill()
    {
        var (archives, _) = CreateService();
        var core = Path.Combine(_root, "system", "os_core.db");
        using (var original = BackupStore.Open(core))
        {
            using var command = original.CreateCommand();
            command.CommandText = "CREATE TABLE source_grants(id TEXT); INSERT INTO source_grants VALUES('active')";
            command.ExecuteNonQuery();
        }
        Assert.True(Archives.MaxSourceBytes > 128L * 1024 * 1024);

        var created = await archives.CreateAsync(
            new BackupInput(Name: "drill-test", IncludeDatabases: true, IncludeWorkspace: true),
            "admin",
            CancellationToken.None);

        var hbkPath = archives.ArchivePath(created);
        var magic = new byte[4];
        using (var fs = File.OpenRead(hbkPath))
        {
            fs.ReadExactly(magic);
        }
        Assert.Equal("HBK2", System.Text.Encoding.ASCII.GetString(magic));

        var verification = archives.Verify(created.Id, null, english: true);
        Assert.True(verification.Valid);

        var inspected = false;
        var drill = archives.VerifyRestore(created.Id, null, english: true, folder =>
        {
            Assert.Equal("streaming backup verification payload", File.ReadAllText(Path.Combine(folder, "workspace", "readme.txt")));
            using var restored = BackupStore.Open(Path.Combine(folder, "databases", "sample.db"), true);
            using var query = restored.CreateCommand();
            query.CommandText = "SELECT body FROM notes";
            Assert.Equal("ok", query.ExecuteScalar());
            using var restoredCore = BackupStore.Open(Path.Combine(folder, "databases", "os_core.db"), true);
            using var grants = restoredCore.CreateCommand();
            grants.CommandText = "SELECT count(*) FROM source_grants";
            Assert.Equal(0L, grants.ExecuteScalar());
            inspected = true;
        });
        Assert.True(drill.Valid);
        Assert.True(inspected);
        using var live = BackupStore.Open(core, true);
        using var count = live.CreateCommand();
        count.CommandText = "SELECT count(*) FROM source_grants";
        Assert.Equal(1L, count.ExecuteScalar());
        Assert.True(drill.ManifestValid);
        Assert.True(drill.ExtractedFiles >= 2);
        Assert.Contains(drill.SqliteChecks, c => c.Name == "sample.db" && c.Ok);
    }

    /// <summary>
    /// 旧归档中的外部数据库必须逐项报告为未恢复, 即使密文和清单均有效
    /// </summary>
    [Fact]
    public void LegacyDatabaseEntryCannotPassRestoreDrill()
    {
        var (archives, store) = CreateService();
        var id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        const string entry = "postgres/sample.dump";
        var meta = new Metadata(id, "legacy", now.ToUnixTimeMilliseconds(), "host-key", [entry], [], 0);
        var zipPath = Path.Combine(_root, "fixture.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            using (var stream = zip.CreateEntry("backup-meta.json").Open())
            {
                JsonSerializer.Serialize(stream, meta, BackupJson.Default.Metadata);
            }
            using var data = zip.CreateEntry("databases/" + entry).Open();
            data.Write("fixture"u8);
        }
        var item = new BackupItem(id, "legacy", $"mistyberry-backup-{id}.hbk", 0, "", [entry], [], 2,
            true, now, "admin", "host-key", "local", [], null, "manual");
        var (size, sha) = new Envelope(_appDir).SealFile(zipPath, archives.ArchivePath(item), id, null);
        store.Insert(item with { SizeBytes = size, Sha256 = sha }, true);
        var report = archives.VerifyRestore(id, null, english: true);
        Assert.True(report.ManifestValid);
        Assert.False(report.Valid);
        Assert.Equal(entry, Assert.Single(report.UnsupportedChecks).Name);
    }

    /// <summary>
    /// 验证篡改归档密文后完整性验证与恢复演练均会失败
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task StreamingArchive_DetectsTamperedCiphertext()
    {
        var (archives, _) = CreateService();
        var created = await archives.CreateAsync(
            new BackupInput(Name: "tamper-test", IncludeDatabases: true, IncludeWorkspace: true),
            "admin",
            CancellationToken.None);

        var hbkPath = archives.ArchivePath(created);
        var bytes = File.ReadAllBytes(hbkPath);
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(hbkPath, bytes);

        var verification = archives.Verify(created.Id, null, english: true);
        Assert.False(verification.Valid);

        var drill = archives.VerifyRestore(created.Id, null, english: true);
        Assert.False(drill.Valid);
    }

    /// <summary>
    /// 验证基于 IMistyBerryKernelSdkClient 内存桩的密钥发现, 口令方案备份及无身份请求 403 错误映射
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task FakeSdkClient_SupportsSecretPlanBackupAndAccessDeniedMapping()
    {
        var dbPath = Path.Combine(_root, "system", "plan.db");
        using (var db = BackupStore.Open(dbPath))
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = "CREATE TABLE items(id INTEGER PRIMARY KEY); INSERT INTO items VALUES(1);";
            cmd.ExecuteNonQuery();
        }

        var fakeSdk = new FakeMistyBerryKernelSdkClient();
        await fakeSdk.PutSecretAsync(
            "secrets/backup/nightly",
            new MistyBerrySdkSecretPutRequest("Nightly Password", "strong-plan-secret-123"));

        var targets = await Program.TargetsAsync(fakeSdk, CancellationToken.None);
        Assert.Contains(targets.SecretOptions, s => s.Reference == "secrets/backup/nightly");

        var store = new BackupStore(_appDir);
        var sources = new Sources(_appDir);
        var archives = new Archives(_appDir, sources, store, fakeSdk);
        using var gate = new SemaphoreSlim(1, 1);
        var plans = new Plans(store, archives, fakeSdk, gate, NullLogger<Plans>.Instance);

        var saved = plans.Save(
            null,
            new Plan
            {
                Name = "nightly-encrypted",
                EncryptionMode = "password",
                PasswordSecretReference = "secrets/backup/nightly",
                IncludeDatabases = true,
            },
            "admin");

        var created = await plans.RunAsync(saved, "admin", scheduled: false, CancellationToken.None);
        Assert.Equal("password", created.EncryptionMode);
        Assert.True(archives.Verify(created.Id, "strong-plan-secret-123", english: true).Valid);

        var unauthCtx = new DefaultHttpContext();
        unauthCtx.Response.Body = new MemoryStream();
        var ex = Assert.Throws<UnauthorizedAccessException>(() => unauthCtx.GetMistyBerryCaller());
        await Program.ErrorAsync(unauthCtx, ex);
        Assert.Equal(403, unauthCtx.Response.StatusCode);
    }
}
