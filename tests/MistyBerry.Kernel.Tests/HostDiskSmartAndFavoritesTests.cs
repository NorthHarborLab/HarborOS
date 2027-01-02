using System.Numerics;
using MistyBerry.HostBridge.Disks;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证磁盘 SMART 77 项中文知识库播种, 原始值解码, 资产快照持久化与服务收藏表写入
/// </summary>
public sealed class HostDiskSmartAndFavoritesTests : IDisposable
{
    /// <summary>
    /// 隔离测试临时目录
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("mistyberry-smart-tests-").FullName;

    /// <summary>
    /// 清理临时目录
    /// </summary>
    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// 验证内置 SMART 中文知识库完整包含 77 项词条且支持幂等播种与筛选查询
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task SeedsAllSeventySevenBuiltInChineseDefinitionsIdempotently()
    {
        Assert.Equal(77, HostDiskSmartService.BuiltInSeedCount);

        var ops = await OpenOpsDatabaseAsync();
        await HostDiskSmartService.EnsureSeededAsync(ops, CancellationToken.None);
        await HostDiskSmartService.EnsureSeededAsync(ops, CancellationToken.None);

        var all = await HostDiskSmartService.ListDictionaryAsync(ops, 1, 200, null, null, null, CancellationToken.None);
        Assert.Equal(77, all.Total);
        Assert.Equal(77, all.Items.Length);

        var nvme = await HostDiskSmartService.ListDictionaryAsync(ops, 1, 50, "NVMe", null, null, CancellationToken.None);
        Assert.Equal(15, nvme.Total);

        var ata = await HostDiskSmartService.ListDictionaryAsync(ops, 1, 100, "ATA", null, null, CancellationToken.None);
        Assert.Equal(62, ata.Total);

        var keyword = await HostDiskSmartService.ListDictionaryAsync(ops, 1, 20, "ATA", null, "重映射坏扇区", CancellationToken.None);
        Assert.Single(keyword.Items);
        Assert.Equal("5", keyword.Items[0].AttributeKey);
    }

    /// <summary>
    /// 验证中文解码规则, 自定义词条优先匹配, 快照落库与乐观并发巡检设置更新
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task PersistsAssetsSnapshotsAlertsAndCustomDictionaryEntries()
    {
        var ops = await OpenOpsDatabaseAsync();
        await HostDiskSmartService.EnsureSeededAsync(ops, CancellationToken.None);

        var (saveStatus, saveError, created) = await HostDiskSmartService.SaveDictionaryEntryAsync(
            ops,
            new SaveHostSmartDictionaryInput(
                null,
                "NVMe",
                "temperature",
                null,
                "KINGSTON",
                "Composite Temperature",
                "金士顿主控温度",
                "thermal",
                "KelvinToCelsius",
                "HighTempWarn",
                "℃",
                "型号专属覆盖说明",
                null),
            CancellationToken.None);
        Assert.Equal(200, saveStatus);
        Assert.Null(saveError);
        Assert.NotNull(created);
        Assert.False(created.IsBuiltIn);

        var tempDisplay = HostDiskSmartService.FormatDecodedValue("KelvinToCelsius", new BigInteger(300), [0x2C, 0x01], "℃");
        Assert.Equal("27 ℃", tempDisplay);

        var report = new HostSmartDeviceReport(
            DevicePath: "/dev/nvme0n1",
            HardwareKey: "NVMe:KINGSTON SNVS2000G:50026B7684C217D2",
            HardwareKeyReliable: true,
            Protocol: "NVMe",
            MediaKind: "SSD",
            Assessment: HostSmartAssessmentStatus.Passed,
            StatusMessage: "控制器健康检查通过",
            Vendor: null,
            Model: "KINGSTON SNVS2000G",
            Serial: "50026B7684C217D2",
            Firmware: "EDFK5N09",
            Wwn: null,
            CapacityBytes: 2_000_398_934_016L,
            TemperatureCelsius: 27,
            AvailableSparePercent: 100,
            AvailableSpareThresholdPercent: 10,
            LifeUsedPercent: 3,
            PowerOnHours: 11_784,
            PowerCycleCount: 100,
            UnsafeShutdownCount: 10,
            ReallocatedSectors: null,
            PendingSectors: null,
            UncorrectableErrors: null,
            MediaErrorsDecimal: "1",
            ErrorLogCountDecimal: "0",
            DataUnitsReadBytesDecimal: "32818595328000",
            DataUnitsWrittenBytesDecimal: "37576287744000",
            CriticalWarningBits: 0,
            SelfTestStatus: null,
            SelfTestRemainingPercent: null,
            SampledAt: "2026-12-26T00:00:00Z",
            UsedFallbackSmartctl: false,
            Attributes:
            [
                new HostSmartRawAttribute(null, "temperature", null, null, null, null, "300", "2C01", false),
                new HostSmartRawAttribute(null, "media_errors", null, null, null, null, "1", "01", true),
            ]);

        var topology = new HostStorageTopologySnapshot(
            HostAgentConnected: true,
            TopologyComplete: true,
            IncompleteReason: null,
            TopologyVersion: "v1",
            BootId: "boot-1",
            SampledAt: "2026-12-26T00:00:00Z",
            Capabilities: new HostDiskToolCapabilities(
                true, true, true, true, true, true, true, true, true, true,
                true, true, true, true, true, true, true, true, true, true),
            Disks: [],
            RaidArrays: [],
            LuksVolumes: [],
            ManagedMounts: []);

        var overview = await HostDiskSmartService.PersistReportsAsync(ops, [report], topology, "manual", CancellationToken.None);
        Assert.Single(overview.Assets);
        var asset = overview.Assets[0];
        Assert.Equal("critical", asset.HealthGrade);
        Assert.Contains(asset.LatestAttributes, a => a.Key == "temperature" && a.ChineseName == "金士顿主控温度" && a.DecodedDisplayValue == "27 ℃");
        Assert.Contains(overview.ActiveAlerts, a => a.RuleKey == "defect_growth" && a.Severity == "critical");

        var assetId = long.Parse(asset.Id);
        var snapshots = await HostDiskSmartService.ListSnapshotsAsync(ops, assetId, 10, CancellationToken.None);
        Assert.NotNull(snapshots);
        Assert.Single(snapshots);

        var (stOk, stErr, updated) = await HostDiskSmartService.UpdateSettingsAsync(
            ops,
            new SaveHostDiskInspectionSettingsInput(true, "cron", 360, "0 0 */4 * * ?", "Asia/Shanghai", "SkipSleeping", 65, 50, 180, true, 1),
            CancellationToken.None);
        Assert.Equal(200, stOk);
        Assert.Null(stErr);
        Assert.Equal(2, updated?.ConcurrencyVersion);

        var (stConflict, _, _) = await HostDiskSmartService.UpdateSettingsAsync(
            ops,
            new SaveHostDiskInspectionSettingsInput(true, "interval", 360, null, "Asia/Shanghai", "SkipSleeping", 70, 55, 90, false, 1),
            CancellationToken.None);
        Assert.Equal(409, stConflict);
    }

    /// <summary>
    /// 验证服务收藏表支持幂等写入与取消收藏
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task HostServiceFavoritesTableSupportsUpsertAndUnset()
    {
        var ops = await OpenOpsDatabaseAsync();
        await ops.ExecuteWriteAsync(
            "INSERT INTO host_service_favorites(unit_name, is_favorite, updated_at_ms) VALUES($u, 1, $now)",
            p =>
            {
                p.AddWithValue("$u", "ssh.service");
                p.AddWithValue("$now", 100L);
            },
            CancellationToken.None);
        await ops.ExecuteWriteAsync(
            """
            INSERT INTO host_service_favorites(unit_name, is_favorite, updated_at_ms)
            VALUES($u, 0, $now)
            ON CONFLICT(unit_name) DO UPDATE SET is_favorite = excluded.is_favorite, updated_at_ms = excluded.updated_at_ms
            """,
            p =>
            {
                p.AddWithValue("$u", "ssh.service");
                p.AddWithValue("$now", 200L);
            },
            CancellationToken.None);

        var active = await ops.QueryScalarInt64Async(
            "SELECT COUNT(1) FROM host_service_favorites WHERE is_favorite = 1",
            cancellationToken: CancellationToken.None);
        Assert.Equal(0, active);
    }

    /// <summary>
    /// 创建并迁移隔离的运维 SQLite 测试数据库
    /// </summary>
    /// <returns>已就绪的运维数据库实例</returns>
    private async Task<SqliteDatabase> OpenOpsDatabaseAsync()
    {
        var dbPath = Path.Combine(_tempDir, "os_ops.db");
        var db = new SqliteDatabase(dbPath);
        var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(
            typeof(HostDiskSmartService).Assembly,
            "MistyBerry.Kernel.Migrations.Ops.");
        await db.ApplyMigrationsAsync(migrations, CancellationToken.None);
        return db;
    }
}
