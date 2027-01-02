using System.Security.Cryptography;
using System.Text;
using MistyBerry.AppSdk;
using static MistyBerry.Terminal.Server.Program;
using static MistyBerry.Terminal.Server.Sftp;

namespace MistyBerry.Terminal.Server;

/// <summary>
/// 每次请求绑定的本地根目录与可选远端
/// </summary>
/// <param name="Local">本地文件系统</param>
/// <param name="Remote">远程客户端</param>
/// <param name="Name">目标名称</param>
internal sealed record Target(Local Local, Sftp? Remote, string Name)
{
    /// <summary>
    /// 解析目标路径
    /// </summary>
    /// <param name="path">用户输入</param>
    /// <returns>校验后的目标路径</returns>
    internal string Resolve(string path) => Remote == null ? Local.Resolve(path) : Absolute(path);
}

/// <summary>
/// 文件面板和传输队列端点
/// </summary>
/// <param name="store">档案库</param>
/// <param name="ssh">远程认证</param>
/// <param name="directory">私有目录</param>
internal sealed class Files(ProfileStore store, Ssh ssh, string directory)
{
    /// <summary>
    /// 文本编辑上限
    /// </summary>
    private const int MaxText = 2 * 1024 * 1024;

    /// <summary>
    /// 有界传输历史
    /// </summary>
    private readonly TransferQueue queue = new();

    /// <summary>
    /// 保护同一应用实例内的版本检查与写入
    /// </summary>
    private readonly SemaphoreSlim writes = new(1, 1);

    /// <summary>
    /// 建立调用者的文件视图
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="hostId">主机标识</param>
    /// <returns>目标视图</returns>
    private Target Bind(HttpContext ctx, string hostId)
    {
        var caller = Caller(ctx);
        var local = new Local(caller, directory);
        if (hostId is "local" or "18446744073709551615")
        {
            return new(local, null, "MistyBerry");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(hostId);
        var profile = store.Get(caller.AccountId, hostId);
        return new(local, new(ssh, caller.AccountId, profile), profile.Name);
    }

    /// <summary>
    /// 注册本地和远程文件路由
    /// </summary>
    /// <param name="app">应用宿主</param>
    internal void Map(WebApplication app)
    {
        app.MapGet("/local/places", (HttpContext ctx) =>
        {
            var root = new Local(Caller(ctx), directory).Root;
            return new LocalPlaces(Environment.MachineName, "Linux", root, true, [], [],
                [new("home", English(ctx) ? "Home" : "主目录", root, "lucide:house")], []);
        });
        app.MapGet("/local/entries", (HttpContext ctx) => new Local(Caller(ctx), directory).Page(ctx.Request.Query));
        app.MapGet("/sftp/hosts", (HttpContext ctx) =>
        {
            var caller = Caller(ctx);
            var root = new Local(caller, directory).Root;
            var hosts = store.List(caller.AccountId).Select(h => new SftpHost(h.Id, h.Name, h.Host, h.Port,
                h.Username, h.AuthType, h.DefaultCwd, h.PinnedFingerprint, h.PinnedFingerprint != null));
            return new SftpHosts([new("local", "MistyBerry", "local", 0, caller.Username, "local", root, null, false), .. hosts], root);
        });
        var group = app.MapGroup("/sftp/hosts/{hostId}");
        group.MapGet("/entries", async (HttpContext ctx, string hostId, string? path, CancellationToken ct) =>
        {
            var target = Bind(ctx, hostId);
            return target.Remote == null ? target.Local.List(hostId, path) : await target.Remote.List(path, ct);
        });
        group.MapPost("/mkdir", async (HttpContext ctx, string hostId, FileInput input, CancellationToken ct) =>
        {
            var target = Bind(ctx, hostId);
            var path = target.Resolve(input.Path);
            if (target.Remote == null)
            {
                Directory.CreateDirectory(path);
            }
            else
            {
                await target.Remote.Run("mkdir " + Quote(path), ct);
            }
            return new FileResult(path);
        });
        group.MapPost("/rename", (HttpContext ctx, string hostId, RenameInput input, CancellationToken ct) =>
            Rename(Bind(ctx, hostId), input, ct));
        group.MapPost("/delete", (HttpContext ctx, string hostId, FileInput input, CancellationToken ct) =>
            Delete(Bind(ctx, hostId), input, ct));
        group.MapPost("/permissions", (HttpContext ctx, string hostId, FileInput input, CancellationToken ct) =>
            Permissions(Bind(ctx, hostId), input, ct));
        group.MapGet("/text", (HttpContext ctx, string hostId, string path, CancellationToken ct) =>
            ReadText(Bind(ctx, hostId), path, ct));
        group.MapPut("/text", (HttpContext ctx, string hostId, FileInput input, CancellationToken ct) =>
            WriteText(Bind(ctx, hostId), input, ct));
        group.MapGet("/download", async (HttpContext ctx, string hostId, string path, CancellationToken ct) =>
        {
            var target = Bind(ctx, hostId);
            var full = target.Resolve(path);
            var stream = await Open(target, full, ct);
            return Results.File(stream, "application/octet-stream", Path.GetFileName(full));
        });
        app.MapGet("/sftp/transfers", (HttpContext ctx) => queue.List(Caller(ctx).AccountId));
        app.MapPost("/sftp/transfers", (HttpContext ctx, TransferInput input) =>
            queue.Start(Caller(ctx).AccountId, Bind(ctx, input.HostId), input, English(ctx), app.Lifetime.ApplicationStopping));
        app.MapPost("/sftp/transfers/{id}/cancel", (HttpContext ctx, string id) => queue.Cancel(Caller(ctx).AccountId, id));
    }

    /// <summary>
    /// 重命名文件并遵守覆盖参数
    /// </summary>
    /// <param name="target">文件视图</param>
    /// <param name="input">改名请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新路径</returns>
    private static async Task<FileResult> Rename(Target target, RenameInput input, CancellationToken ct)
    {
        var from = target.Resolve(input.FromPath);
        var to = target.Resolve(input.ToPath);
        if (target.Remote != null)
        {
            if (!input.Overwrite && await target.Remote.Find(to, ct) != null)
            {
                throw new Fault(409, "sftp_file_conflict");
            }
            await target.Remote.Run($"rename {Quote(from)} {Quote(to)}", ct);
        }
        else if (!input.Overwrite && Path.Exists(to))
        {
            throw new Fault(409, "sftp_file_conflict");
        }
        else if (Directory.Exists(from))
        {
            Directory.Move(from, to);
        }
        else
        {
            File.Move(from, to, input.Overwrite);
        }
        return new(to);
    }

    /// <summary>
    /// 按递归标识删除文件或目录
    /// </summary>
    /// <param name="target">文件视图</param>
    /// <param name="input">删除请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>删除结果</returns>
    private static async Task<FileResult> Delete(Target target, FileInput input, CancellationToken ct)
    {
        var path = target.Resolve(input.Path);
        if (target.Remote != null)
        {
            var item = await target.Remote.Find(path, ct) ?? throw new FileNotFoundException();
            await target.Remote.Remove(item, input.Recursive, ct);
        }
        else if (Directory.Exists(path))
        {
            Directory.Delete(path, input.Recursive);
        }
        else
        {
            File.Delete(path);
        }
        return new(path, true);
    }

    /// <summary>
    /// 设置普通文件权限位
    /// </summary>
    /// <param name="target">文件视图</param>
    /// <param name="input">权限请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>更新后的权限</returns>
    private static async Task<FileResult> Permissions(Target target, FileInput input, CancellationToken ct)
    {
        var path = target.Resolve(input.Path);
        var mode = input.PermissionsOctal;
        if (mode == null || mode.Length is not (3 or 4) || target.Remote == null && mode.Length == 4 && mode[0] != '0' ||
            mode.Any(c => c is < '0' or > '7'))
        {
            throw new ArgumentException();
        }
        if (target.Remote == null)
        {
            File.SetUnixFileMode(path, (UnixFileMode)Convert.ToInt32(mode, 8));
        }
        else
        {
            await target.Remote.Run($"chmod {mode} {Quote(path)}", ct);
        }
        return new(path, PermissionsOctal: mode);
    }

    /// <summary>
    /// 在私有目录临时接收下载, 打开后立即解除文件名
    /// </summary>
    /// <param name="target">文件视图</param>
    /// <param name="path">已验证文件路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>可读取的文件流</returns>
    private async Task<FileStream> Open(Target target, string path, CancellationToken ct)
    {
        if (target.Remote == null)
        {
            return File.OpenRead(path);
        }
        var downloads = Directory.CreateDirectory(Path.Combine(directory, "downloads"),
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var temp = Path.Combine(downloads.FullName, Path.GetRandomFileName());
        try
        {
            await target.Remote.Run($"get {Quote(path)} {Quote(temp)}", ct);
            return File.OpenRead(temp);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>
    /// 识别大文件与无效编码并计算内容摘要
    /// </summary>
    /// <param name="target">文件视图</param>
    /// <param name="path">请求路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>文本和版本</returns>
    private async Task<TextFile> ReadText(Target target, string path, CancellationToken ct)
    {
        var full = target.Resolve(path);
        if (target.Remote != null && await target.Remote.Find(full, ct) is { SizeBytes: > MaxText } item)
        {
            return new(full, "", "", item.SizeBytes, IsTooLarge: true);
        }
        await using var stream = await Open(target, full, ct);
        var size = stream.Length;
        if (size > MaxText)
        {
            return new(full, "", "", size, IsTooLarge: true);
        }
        var bytes = new byte[size];
        await stream.ReadExactlyAsync(bytes, ct);
        var binary = bytes.Contains((byte)0) || !System.Text.Unicode.Utf8.IsValid(bytes);
        return new(full, binary ? "" : Encoding.UTF8.GetString(bytes), Convert.ToHexString(SHA256.HashData(bytes)), size, binary);
    }

    /// <summary>
    /// 校验版本后保存文本, 远端使用独立临时文件
    /// </summary>
    /// <param name="target">文件视图</param>
    /// <param name="input">编辑内容</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>写入结果</returns>
    private async Task<TextFile> WriteText(Target target, FileInput input, CancellationToken ct)
    {
        var full = target.Resolve(input.Path);
        ArgumentNullException.ThrowIfNull(input.Content);
        var bytes = Encoding.UTF8.GetBytes(input.Content);
        if (bytes.Length > MaxText)
        {
            throw new Fault(413, "text_too_large");
        }
        await writes.WaitAsync(ct);
        try
        {
            if (!string.IsNullOrEmpty(input.ExpectedEtag) && (await ReadText(target, full, ct)).Etag != input.ExpectedEtag)
            {
                throw new Fault(409, "sftp_file_conflict");
            }
            if (target.Remote == null)
            {
                await File.WriteAllBytesAsync(full, bytes, ct);
            }
            else
            {
                using var data = LinuxPty.MemoryFile("mistyberry_text", bytes.ToArray());
                await target.Remote.Run($"put {Quote(LinuxPty.PathOf(data))} {Quote(full)}", ct);
            }
            return new(full, "", Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length);
        }
        finally
        {
            writes.Release();
        }
    }
}
