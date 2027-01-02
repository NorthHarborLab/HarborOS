using System.Globalization;
using System.Reflection;

namespace MistyBerry.Sqlite;

/// <summary>
/// 从程序集清单资源中加载数据库迁移
/// </summary>
public static class SqliteEmbeddedMigrations
{
    /// <summary>
    /// 按版本升序读取指定资源前缀下的迁移脚本
    /// </summary>
    /// <param name="assembly">包含脚本资源的程序集</param>
    /// <param name="resourcePrefix">迁移资源名称前缀</param>
    /// <returns>按版本排序且版本唯一的迁移列表</returns>
    public static IReadOnlyList<SqliteMigration> LoadFromAssembly(Assembly assembly, string resourcePrefix)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(resourcePrefix);
        var migrations = new List<SqliteMigration>();
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            if (!resource.StartsWith(resourcePrefix, StringComparison.Ordinal)
                || !resource.EndsWith(".sql", StringComparison.Ordinal))
            {
                continue;
            }

            var stem = resource[..^4];
            var file = stem[(stem.LastIndexOf('.') + 1)..];
            var separator = file.IndexOf('_');
            if (separator <= 0 || file.AsSpan(0, separator).ContainsAnyExceptInRange('0', '9')
                || !int.TryParse(file.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out var version)
                || separator == file.Length - 1)
            {
                throw new InvalidOperationException($"迁移资源文件名无效: {resource}");
            }

            var name = file[(separator + 1)..];
            if (name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_') || !name.Any(char.IsAsciiLetterOrDigit))
            {
                throw new InvalidOperationException($"迁移名称无效: {resource}");
            }

            using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"无法打开迁移资源: {resource}");
            using var reader = new StreamReader(stream);
            migrations.Add(new SqliteMigration(version, name, reader.ReadToEnd()));
        }

        return ValidateAndSort(migrations);
    }

    /// <summary>
    /// 在写入前检查全部脚本并生成按版本排序的快照
    /// </summary>
    /// <param name="migrations">待检查的迁移集合</param>
    /// <returns>通过检查的脚本快照</returns>
    internal static SqliteMigration[] ValidateAndSort(IReadOnlyList<SqliteMigration> migrations)
    {
        if (migrations.Count == 0)
        {
            throw new InvalidOperationException("迁移列表为空");
        }

        var ordered = migrations.OrderBy(m => m.Version).ToArray();
        var previous = 0;
        foreach (var migration in ordered)
        {
            if (migration.Version <= previous || string.IsNullOrWhiteSpace(migration.Name)
                || string.IsNullOrWhiteSpace(migration.Sql))
            {
                throw new InvalidOperationException($"迁移版本重复或内容无效: {migration.Version}");
            }

            previous = migration.Version;
        }

        return ordered;
    }
}
