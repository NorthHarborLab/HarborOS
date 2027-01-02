namespace MistyBerry.DataStudio;

/// <summary>
/// 校验授权文件的名称与 SQLite 文件头
/// </summary>
public static class SqliteFileProbe
{
    /// <summary>
    /// SQLite 3 标准 16 字节文件魔数头
    /// </summary>
    private static ReadOnlySpan<byte> SqliteMagicHeader => "SQLite format 3\0"u8;

    /// <summary>
    /// 规范化路径并校验文件存在, 当前进程可读且具备 SQLite format 3 文件头或 0 字节新建空文件
    /// </summary>
    /// <param name="filePath">系统解析后的授权文件路径</param>
    /// <returns>已校验文件信息</returns>
    public static DataStudioSqliteFileInfo Inspect(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || filePath.Contains('\0', StringComparison.Ordinal))
        {
            throw new DataStudioException(400, "sqlite_path_invalid", "SQLite 文件路径不能为空或包含空字节");
        }

        if (!Path.IsPathFullyQualified(filePath))
        {
            throw new DataStudioException(400, "sqlite_path_invalid", "SQLite 文件必须使用宿主机绝对路径");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(filePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new DataStudioException(400, "sqlite_path_invalid", "SQLite 文件路径格式无效", ex);
        }

        var name = Path.GetFileName(fullPath).ToLowerInvariant();
        if (Path.GetExtension(name) is not (".db" or ".sqlite" or ".sqlite3") ||
            name is "local-file-index.db" or "db-studio.db" ||
            name.StartsWith("os_", StringComparison.Ordinal) || new FileInfo(fullPath).LinkTarget != null)
        {
            throw new DataStudioException(403, "sqlite_protected", "请选择普通用户数据库文件");
        }

        if (Directory.Exists(fullPath))
        {
            throw new DataStudioException(400, "sqlite_path_is_directory", "请选择 SQLite 数据库文件");
        }

        if (!File.Exists(fullPath))
        {
            throw new DataStudioException(404, "sqlite_file_not_found", "指定的 SQLite 文件不存在");
        }

        long sizeBytes;
        try
        {
            using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                sizeBytes = stream.Length;
                if (sizeBytes > 0)
                {
                    if (sizeBytes < SqliteMagicHeader.Length)
                    {
                        throw new DataStudioException(400, "sqlite_header_invalid", "目标文件不是合法的 SQLite 3 数据库文件");
                    }

                    Span<byte> header = stackalloc byte[16];
                    stream.ReadExactly(header);
                    if (!header.SequenceEqual(SqliteMagicHeader))
                    {
                        throw new DataStudioException(400, "sqlite_header_invalid", "目标文件头不是合法的 SQLite format 3 格式");
                    }
                }
            }
        }
        catch (DataStudioException)
        {
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new DataStudioException(403, "sqlite_file_unreadable", "无法读取授权文件", ex);
        }
        catch (IOException ex)
        {
            throw new DataStudioException(400, "sqlite_file_io_error", "读取 SQLite 文件失败", ex);
        }

        var writable = !File.GetAttributes(fullPath).HasFlag(FileAttributes.ReadOnly);
        return new DataStudioSqliteFileInfo(
            FilePath: fullPath,
            FileName: Path.GetFileName(fullPath),
            SizeBytes: sizeBytes,
            WritableByProcess: writable);
    }
}
