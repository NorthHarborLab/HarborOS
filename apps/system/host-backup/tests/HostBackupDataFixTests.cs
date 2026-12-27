using Harbor.AppSdk;
using Xunit;

namespace Harbor.Backup.Server.Tests;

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
    /// 原先设置的 HARBOR_DATA_DIR 环境变量值
    /// </summary>
    private readonly string? _prevDataDir;

    /// <summary>
    /// 原先设置的 HARBOR_WORKSPACE_DIR 环境变量值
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
        _root = Path.Combine(Path.GetTempPath(), "harbor-backup-tests-" + Guid.NewGuid().ToString("N"));
        _appDir = Path.Combine(_root, "app-data", "host-backup");
        _workspace = Path.Combine(_root, "workspace");
        Directory.CreateDirectory(Path.Combine(_appDir, "archives"));
        Directory.CreateDirectory(Path.Combine(_root, "system"));
        Directory.CreateDirectory(_workspace);

        _previousTargets = Environment.GetEnvironmentVariable("HARBOR_BACKUP_PG_TARGETS");
        _previousUrl = Environment.GetEnvironmentVariable("HARBOR_BACKUP_PG_URL");
        Environment.SetEnvironmentVariable("HARBOR_BACKUP_PG_TARGETS", null);
        Environment.SetEnvironmentVariable("HARBOR_BACKUP_PG_URL", null);
        _prevDataDir = Environment.GetEnvironmentVariable("HARBOR_DATA_DIR");
        _prevWorkspaceDir = Environment.GetEnvironmentVariable("HARBOR_WORKSPACE_DIR");
        Environment.SetEnvironmentVariable("HARBOR_DATA_DIR", _root);
        Environment.SetEnvironmentVariable("HARBOR_WORKSPACE_DIR", _workspace);
    }

    /// <summary>
    /// 还原环境变量并清理临时测试目录
    /// </summary>
    public void Dispose()
    {
        Environment.SetEnvironmentVariable("HARBOR_BACKUP_PG_TARGETS", _previousTargets);
        Environment.SetEnvironmentVariable("HARBOR_BACKUP_PG_URL", _previousUrl);
        Environment.SetEnvironmentVariable("HARBOR_DATA_DIR", _prevDataDir);
        Environment.SetEnvironmentVariable("HARBOR_WORKSPACE_DIR", _prevWorkspaceDir);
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
        var sdk = new HarborKernelSdkClient("/nonexistent/harbor-sdk.sock", "test-token");
        var archives = new Archives(_appDir, sources, store, sdk);
        return (archives, store);
    }

    /// <summary>
    /// 显式选中的 PostgreSQL 目标不可用时必须返回依赖失败, 不遗留不完整归档或临时快照
    /// </summary>
    /// <returns>完成隔离套接字目录和失败产物检查的任务</returns>
    [Fact]
    public async Task UnavailablePostgresAbortsSelectedBackup()
    {
        var (archives, _) = CreateService();
        Environment.SetEnvironmentVariable("HARBOR_BACKUP_PG_TARGETS", $"host={_root} dbname=unavailable");
        var target = Assert.Single(Sources.PostgresTargets());
        var input = new BackupInput(SelectedDatabases: [target.Name], IncludeWorkspace: true);
        var failure = await Assert.ThrowsAsync<Microsoft.AspNetCore.Http.BadHttpRequestException>(
            () => archives.CreateAsync(input, "admin", CancellationToken.None));
        Assert.Equal(424, failure.StatusCode);
        Assert.Equal("postgres_snapshot_unavailable", failure.Message);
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

        var drill = archives.VerifyRestore(created.Id, null, english: true);
        Assert.True(drill.Valid);
        Assert.True(drill.ManifestValid);
        Assert.True(drill.ExtractedFiles >= 2);
        Assert.Contains(drill.SqliteChecks, c => c.Name == "sample.db" && c.Ok);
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
}
