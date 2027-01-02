using System.Security.Cryptography;
using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 通过隔离的模型目录验证安装状态, 内容校验和账号的用途选择各自生效
/// </summary>
public sealed class ModelCatalogTests
{
    /// <summary>
    /// 已配置的用途不代表权重可用, 模型传输进度仅对写入者可见
    /// </summary>
    /// <returns>本地静态清单与账户边界验证任务</returns>
    [Fact]
    public async Task CatalogSeparatesAuthorizationAvailabilityAndProgress()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            using var clip = new ClipModel(root.FullName);
            await store.SettingsAsync(1, new JsonObject { ["flags"] = 8, ["paused"] = true, ["quota"] = 64 }, default);
            Assert.True(await store.SelectDetectorAsync(1, "ssd", 0, default));
            await store.ConfigurePrivacyAsync(1, JsonNode.Parse("""{"flags":1,"threshold":55,"words":["private-token"]}""")!.AsObject(), default);
            await clip.AppendAsync(1, 0, new byte[131072], default);
            var catalog = await ModelCatalog.ReadAsync(store, clip, 1, default, root.FullName);
            var rows = catalog["models"]!.AsArray().ToDictionary(x => x!["id"]!.ToString(), x => x!.AsObject());
            Assert.Equal(6, rows.Count);
            Assert.True(catalog["paused"]!.GetValue<bool>());
            Assert.DoesNotContain(root.FullName, catalog.ToJsonString());
            Assert.DoesNotContain("private-token", catalog.ToJsonString());
            Assert.All(rows.Values, row =>
            {
                Assert.False(row["installed"]!.GetValue<bool>());
                Assert.False(row["available"]!.GetValue<bool>());
                Assert.Equal(64, row["sha256"]!.ToString().Length);
                Assert.StartsWith("https://", row["source"]!.ToString());
            });
            Assert.True(rows["ssd"]["enabled"]!.GetValue<bool>());
            Assert.True(rows["privacy"]["enabled"]!.GetValue<bool>());
            Assert.False(rows["tiny"]["enabled"]!.GetValue<bool>());
            Assert.False(rows["clip"]["enabled"]!.GetValue<bool>());
            Assert.Equal("partial", rows["clip"]["status"]!.ToString());
            Assert.Equal(131072, rows["clip"]["offset"]!.GetValue<long>());
            var other = await ModelCatalog.ReadAsync(store, clip, 2, default, root.FullName);
            var model = other["models"]!.AsArray().Single(x => x!["id"]!.ToString() == "clip")!;
            Assert.Equal("missing", model["status"]!.ToString());
            Assert.Equal(0, model["offset"]!.GetValue<long>());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ModelCatalog.ReadAsync(store, clip, 0, default));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 校验拒绝缺失, 同长内容损坏, 软链接和未登记的检测器
    /// </summary>
    /// <returns>本地模型完整性及可选随包实物验证任务</returns>
    [Fact]
    public async Task WeightsRequireMatchingDigestAndRegularFile()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "320n.onnx");
            var digest = Convert.ToHexStringLower(SHA256.HashData("test"u8));
            await File.WriteAllTextAsync(path, "test");
            Assert.Equal("verified", await ModelCatalog.InspectAsync(path, 4, digest, default));
            File.CreateSymbolicLink(path + ".link", path);
            Assert.Equal("invalid", await ModelCatalog.InspectAsync(path + ".link", 4, digest, default));
            using var worker = new System.Diagnostics.Process();
            using var replacement = new System.Diagnostics.Process();
            Assert.Equal("verified", await ModelCatalog.InspectWorkerAsync(worker, path, 4, digest, default));
            Assert.Equal("verified", await ModelCatalog.InspectWorkerAsync(worker, path, 4, digest, default));
            var modified = File.GetLastWriteTimeUtc(path);
            await File.WriteAllTextAsync(path, "xxxx");
            File.SetLastWriteTimeUtc(path, modified);
            Assert.Equal("invalid", await ModelCatalog.InspectWorkerAsync(replacement, path, 4, digest, default));
            File.SetLastWriteTimeUtc(path, modified.AddSeconds(1));
            Assert.Equal("invalid", await ModelCatalog.InspectWorkerAsync(worker, path, 4, digest, default));
            Assert.Equal("invalid", await ModelCatalog.InspectAsync(path, 4, digest, default));
            foreach (var kind in new[] { "ssd", "tiny", "privacy", "unknown" })
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => ModelCatalog.VerifyBuiltInAsync(root.FullName, kind, default));
            }
            if (Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_MODELS") is { Length: > 0 } sample)
            {
                foreach (var kind in new[] { "ssd", "tiny", "privacy" })
                {
                    await ModelCatalog.VerifyBuiltInAsync(sample, kind, default);
                }
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 安装和删除中断后仅处理本账号的固定摘要路径, 拒绝链接转向的分片及校验不通过的索引切换
    /// </summary>
    /// <returns>部分安装和撤销操作的隔离恢复任务</returns>
    [Fact]
    public async Task InterruptedInstallationCanBeRemovedWithoutTouchingOtherAccounts()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "models.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var first = Path.Combine(root.FullName, $"clip-1-{ClipModel.Model}");
            var other = Path.Combine(root.FullName, $"clip-2-{ClipModel.Model}.part");
            using (var model = new ClipModel(root.FullName))
            {
                await model.AppendAsync(2, 0, new byte[131072], default);
                File.CreateSymbolicLink(first + ".part", other);
                await Assert.ThrowsAsync<InvalidDataException>(() => model.AppendAsync(1, 131072, new byte[131072], default));
                await model.ConfigureAsync(1, store, "discard", default);
                await model.AppendAsync(1, 0, new byte[131072], default);
            }
            using var resumed = new ClipModel(root.FullName);
            Assert.Equal(131072, resumed.Offset(1));
            Assert.Equal(131072, resumed.Offset(2));
            await File.WriteAllTextAsync(first, "damaged");
            await store.ConfigureSemanticAsync(1, true, default);
            var ticket = await store.SemanticGenerationAsync(1, default);
            await Assert.ThrowsAsync<InvalidDataException>(() => resumed.ChangeGenerationAsync(1, store, "rebuild", ticket.ToString()!, default));
            Assert.Equal(ticket, await store.SemanticGenerationAsync(1, default));
            await resumed.ConfigureAsync(1, store, "remove", default);
            await resumed.ConfigureAsync(1, store, "remove", default);
            Assert.False(File.Exists(first));
            Assert.Equal(0, resumed.Offset(1));
            Assert.Equal(131072, resumed.Offset(2));
            Assert.Null(await store.SemanticGenerationAsync(1, default));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
