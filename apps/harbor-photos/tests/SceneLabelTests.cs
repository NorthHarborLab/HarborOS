using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using MistyBerry.Vector;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 用签名词表的方向构造输入, 检查显示和授权逻辑而非模型精度
/// </summary>
public sealed class SceneLabelTests
{
    /// <summary>
    /// 组合固定词表方向用于可重复的评分对照
    /// </summary>
    /// <param name="keys">目标词</param>
    /// <returns>已归一化的测试输入</returns>
    private static byte[] Example(params string[] keys)
    {
        using var file = typeof(SceneLabels).Assembly.GetManifestResourceStream("Scenes.json");
        var labels = JsonNode.Parse(file!)!["labels"]!.AsArray();
        var sum = new float[512];
        foreach (var key in keys)
        {
            var text = labels.Single(x => x!["key"]!.ToString() == key)!["code"]!.ToString();
            var values = Convert.FromBase64String(text).Select(x => (float)unchecked((sbyte)x)).ToArray();
            var length = (float)Math.Sqrt(ExactSearch.Dot(values, values));
            for (var i = 0; i < values.Length; i++)
            {
                sum[i] += values[i] / length;
            }
        }
        return ExactSearch.Encode(sum);
    }

    /// <summary>
    /// 检查未知项拒判, 多标签输出及人工覆盖
    /// </summary>
    [Fact]
    public void RejectsAmbiguityAndKeepsMultipleLabels()
    {
        Assert.Equal(48, SceneLabels.Options().Count);
        Assert.Empty(SceneLabels.Predict(Example("solid"), "菜单", []));
        Assert.Empty(SceneLabels.Predict(new byte[2048], "", []));
        var vector = Example("sign", "building");
        var guesses = SceneLabels.Predict(vector, "", []);
        Assert.Equal(2, guesses.Count);
        var edited = SceneLabels.Predict(vector, "", new JsonObject { ["sign"] = -1, ["road"] = 1 });
        Assert.Equal("road", edited[0]!["key"]!.ToString());
        Assert.DoesNotContain(edited, x => x!["key"]!.ToString() == "sign");
        Assert.DoesNotContain("code", edited.ToJsonString());
    }

    /// <summary>
    /// 验证仅本人授权可见, 纠错不改动共享与向量, 撤权或换片立即失效
    /// </summary>
    /// <returns>隔离私库回归</returns>
    [Fact]
    public async Task AppliesFeedbackOnlyToTheAuthorizedVersion()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync(false);
            var grants = JsonNode.Parse("""
                [{"id":"a","account":1,"expires":9999999999999,"derive":true,"preview":true,"media":true}]
                """)!.AsArray();
            await store.ReconcileAsync(grants, default);
            await store.ConfigureSemanticAsync(1, true, default);
            await store.SettingsAsync(1, new JsonObject { ["flags"] = 2, ["quota"] = 64 }, default);
            await db.ExecuteWriteAsync("""
                INSERT INTO assets(source,path,version,fingerprint) VALUES('a','1.jpg','1/1',printf('%064x',1));
                INSERT INTO semantic_vectors(asset,owner,slot,feature) VALUES(1,1,0,$feature);
                """, p => p.AddWithValue("$feature", Example("sign")));
            var key = 1.ToString("x64");
            Assert.Equal(0, await store.CorrectSceneAsync(2, "a", key, "sign", -1, default));
            Assert.Equal(1, await store.CorrectSceneAsync(1, "a", key, "sign", -1, default));
            Assert.Equal(1, await store.CorrectSceneAsync(1, "a", key, "road", 1, default));
            var first = (await store.PageAsync(1, null, grants, default)).Rows.Single();
            Assert.Equal("road", first["scenes"]![0]!["key"]!.ToString());
            Assert.True(first["sceneEdited"]!.GetValue<bool>());
            Assert.Null((await store.PageAsync(1, null, grants, default, fingerprint: key)).Rows.Single()["scenes"]);
            grants[0]!["media"] = false;
            Assert.Null((await store.PageAsync(1, null, grants, default)).Rows.Single()["scenes"]);
            grants[0]!["media"] = true;
            Assert.Equal(2, await store.CorrectSceneAsync(1, "a", key, "", 0, default));
            Assert.Equal("sign", (await store.PageAsync(1, null, grants, default)).Rows.Single()["scenes"]![0]!["key"]!.ToString());
            Assert.Equal(1, await store.CorrectSceneAsync(1, "a", key, "sign", -1, default));
            await db.ExecuteWriteAsync("UPDATE assets SET version='2/1', fingerprint=printf('%064x',2)");
            Assert.Equal(0, await db.QuerySingleOrDefaultAsync("SELECT count(*) FROM scene_feedback", r => r.GetInt64(0)));
            await store.ConfigureSemanticAsync(1, false, default);
            Assert.Null((await store.PageAsync(1, null, grants, default)).Rows.Single()["scenes"]);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
