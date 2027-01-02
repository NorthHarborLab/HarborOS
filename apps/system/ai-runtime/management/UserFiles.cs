using System.Text;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 核验用户配置文件的边界, 写入仅由显式管理命令执行
/// </summary>
internal static class UserFiles
{
    /// <summary>
    /// 私有目录仅对当前用户开放
    /// </summary>
    internal const UnixFileMode PrivateDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>
    /// 限制文件访问权限避免暂存原有配置时泄露正文
    /// </summary>
    internal const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// 逐层核验已存在目录与文件, 也拒绝失效链接
    /// </summary>
    /// <param name="file">绝对路径</param>
    internal static void Check(string file)
    {
        if (!Path.IsPathFullyQualified(file) || Directory.Exists(file) || new FileInfo(file).LinkTarget is not null)
        {
            throw new IOException("unsafe_file");
        }
        for (var dir = Directory.GetParent(file); dir is not null; dir = dir.Parent)
        {
            if (dir.LinkTarget is not null || File.Exists(dir.FullName))
            {
                throw new IOException("unsafe_parent");
            }
        }
    }

    /// <summary>
    /// 有界读取用户文本, 不对无效编码做有损替换
    /// </summary>
    /// <param name="file">指定本机文件</param>
    /// <returns>文本或缺失标记</returns>
    internal static string? Read(string file)
    {
        Check(file);
        if (!File.Exists(file))
        {
            return null;
        }
        using var stream = File.OpenRead(file);
        if (stream.Length > 2 * 1024 * 1024)
        {
            throw new IOException("file_too_large");
        }
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    /// <summary>
    /// 使用相同目录内的私有临时文件替换目标, 提交前再次核对内容
    /// </summary>
    /// <param name="file">已验证的目标</param>
    /// <param name="before">预期旧内容</param>
    /// <param name="after">新内容, 空引用表示移除</param>
    internal static void Replace(string file, string? before, string? after)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException();
        }
        Check(file);
        if (after is null)
        {
            if (Read(file) != before)
            {
                throw new IOException("concurrent_edit");
            }
            File.Delete(file);
            return;
        }
        var directory = Path.GetDirectoryName(file)!;
        Directory.CreateDirectory(directory, PrivateDirectory);
        var temp = Path.Combine(directory, ".mistyberry-" + Guid.NewGuid().ToString("N"));
        var bytes = Encoding.UTF8.GetBytes(after);
        if (bytes.Length > 2 * 1024 * 1024)
        {
            throw new IOException("output_too_large");
        }
        var owned = false;
        try
        {
            using (var stream = new FileStream(temp, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, UnixCreateMode = PrivateFile
            }))
            {
                owned = true;
                stream.Write(bytes);
                stream.Flush(true);
            }
            if (Read(file) != before)
            {
                throw new IOException("concurrent_edit");
            }
            File.Move(temp, file, before is not null);
        }
        finally
        {
            if (owned)
            {
                File.Delete(temp);
            }
        }
    }
}
