namespace MistyBerry.Sqlite;

/// <summary>
/// 描述一个可独立应用的数据库迁移
/// </summary>
/// <param name="Version">迁移版本号</param>
/// <param name="Name">迁移名称</param>
/// <param name="Sql">迁移脚本正文</param>
public sealed record SqliteMigration(int Version, string Name, string Sql);
