using System.Diagnostics;
using System.Text.Json.Nodes;
using MistyBerry.Vector;
using Xunit;
using Xunit.Abstractions;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 通过匿名管道接收评测用图文向量, 仅输出每类计数与宏平均
/// </summary>
/// <param name="log">不含个人数据的评测结果</param>
public sealed class SceneBenchmarks(ITestOutputHelper log)
{
    /// <summary>
    /// 使用正式相册评分器评测, 无正例的色块只检查拒判
    /// </summary>
    /// <returns>离线评测</returns>
    [Fact]
    public async Task MeasureSceneClassification()
    {
        var inputs = Environment.GetEnvironmentVariable("MISTYBERRY_SCENE_INPUT") ?? throw new InvalidOperationException();
        var labels = Environment.GetEnvironmentVariable("MISTYBERRY_SCENE_LABELS") ?? "--colors";
        var info = new ProcessStartInfo("node")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            ArgumentList =
            {
                inputs, Environment.GetEnvironmentVariable("MISTYBERRY_SCENE_WORKER") ?? throw new InvalidOperationException(),
                Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_CLIP") ?? throw new InvalidOperationException(),
                labels, Environment.GetEnvironmentVariable("MISTYBERRY_SCENE_IMAGES") ?? ""
            }
        };
        var known = SceneLabels.Options().Select(x => x!["key"]!.ToString()).ToHashSet();
        using var worker = Process.Start(info)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        var errors = worker.StandardError.ReadToEndAsync(timeout.Token);
        var rows = new List<(HashSet<string> Expected, HashSet<string> Actual)>();
        try
        {
            while (await worker.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
            {
                var row = JsonNode.Parse(line)!;
                var vector = row["vector"]!.AsArray().Select(x => x!.GetValue<float>()).ToArray();
                var inferred = SceneLabels.Predict(ExactSearch.Encode(vector), row["ocr"]!.ToString(), []);
                var truth = row["expected"]!.AsArray().Select(x => x!.ToString()).ToHashSet();
                Assert.True(truth.IsSubsetOf(known));
                rows.Add((truth, inferred.Select(x => x!["key"]!.ToString()).ToHashSet()));
            }
            await worker.WaitForExitAsync(timeout.Token);
            await errors;
            Assert.Equal(0, worker.ExitCode);
        }
        finally
        {
            if (!worker.HasExited)
            {
                worker.Kill(true);
            }
        }
        var metrics = new List<double>();
        foreach (var key in known)
        {
            var relevant = rows.Count(x => x.Expected.Contains(key));
            var predicted = rows.Count(x => x.Actual.Contains(key));
            var matched = rows.Count(x => x.Actual.Contains(key) && x.Expected.Contains(key));
            if (relevant > 0 || predicted > 0)
            {
                var score = 2d * matched / (predicted + relevant);
                metrics.Add(score);
                log.WriteLine($"{key} support={relevant} predicted={predicted} matched={matched} F1={score:F4}");
            }
        }
        log.WriteLine($"frames={rows.Count} unknown={rows.Count(x => x.Expected.Count == 0)} falsePositive={rows.Count(x => x.Expected.Count == 0 && x.Actual.Count > 0)}");
        if (labels == "--colors")
        {
            Assert.Equal(5, rows.Count);
            Assert.All(rows, x => Assert.Empty(x.Actual));
        }
        else
        {
            Assert.True(rows.Count >= 500 && rows.Any(x => x.Expected.Count > 0) && rows.Any(x => x.Expected.Count == 0));
            log.WriteLine($"macroF1={metrics.Average():F4}");
            Assert.True(metrics.Average() >= 0.80);
        }
    }
}
