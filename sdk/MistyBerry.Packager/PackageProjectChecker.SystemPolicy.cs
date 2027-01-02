using System.Text.Json;
using System.Text.Json.Nodes;

namespace MistyBerry.Packager;

/// <summary>
/// 将系统包的预期身份与编译时审核基线绑定, 不读取候选目录提供的授权策略
/// </summary>
public static partial class PackageProjectChecker
{
    /// <summary>
    /// 从工具所在仓库定位直属系统包源码或其暂存目录, 拒绝通过链接重定向受信路径
    /// </summary>
    /// <param name="root">规范化后的检查目录绝对路径</param>
    /// <returns>受信目录规定的应用标识, 普通工程或独立工具返回空值</returns>
    private static string? RepositorySystemId(string root)
    {
        var project = new DirectoryInfo(root);
        if (project.Name == "stage" && project.Parent is { } parent)
        {
            project = parent;
        }

        if (project.Parent is not { Name: "system", Parent.Name: "apps" })
        {
            return null;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, "MistyBerry.slnx")))
            {
                continue;
            }

            if (project.Parent.Parent.Parent?.FullName != dir.FullName)
            {
                return null;
            }

            if (project.LinkTarget is not null || project.Parent.LinkTarget is not null ||
                project.Parent.Parent.LinkTarget is not null)
            {
                throw new InvalidOperationException("System package path cannot contain symbolic links");
            }

            return project.Name;
        }

        return null;
    }

    /// <summary>
    /// 比对独立指定的系统包身份及全部受控字段, 与 Forge 一致保留能力数组顺序和重复项
    /// </summary>
    /// <param name="document">已拒绝重复属性的原始清单, 保留未被契约映射的后端字段</param>
    /// <param name="expectedId">由发布流程或仓库目录提供的预期应用标识</param>
    /// <returns>标识和受控字段均符合嵌入基线时返回真</returns>
    private static bool MatchesSystemPolicy(JsonElement document, string expectedId)
    {
        using var stream = typeof(PackageProjectChecker).Assembly.GetManifestResourceStream("system-package-policy.json")
            ?? throw new InvalidOperationException("Missing embedded system package policy");
        using var policy = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowDuplicateProperties = false });
        if (!policy.RootElement.TryGetProperty(expectedId, out var approved) ||
            !document.TryGetProperty("id", out var id) || id.GetString() != expectedId)
        {
            return false;
        }

        var actual = JsonObject.Create(document)!;
        var expected = JsonObject.Create(approved)!;
        // 签名归档会展开默认值, 原始清单允许省略这些字段
        actual.TryAdd("headless", false);
        foreach (var item in new[] { actual, expected })
        {
            if (item["backend"] is JsonObject backend)
            {
                backend.TryAdd("idleTimeoutSeconds", 300);
                backend.TryAdd("lifecycle", "on-demand");
                backend.TryAdd("headless", false);
            }
        }

        return expected.Count == 4 &&
               expected.ContainsKey("capabilities") && expected.ContainsKey("backend") &&
               expected.ContainsKey("aptDependencies") && expected.ContainsKey("headless") &&
               expected.All(field => JsonNode.DeepEquals(field.Value, actual[field.Key]));
    }
}
