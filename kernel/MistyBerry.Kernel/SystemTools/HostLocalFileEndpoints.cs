using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using static MistyBerry.HostBridge.HostFileOperationKind;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 按账号保存异步导出与受控文件任务状态
/// </summary>
internal sealed class FileOperations
{
    /// <summary>
    /// 分类存放各账号的任务记录
    /// </summary>
    internal readonly ConcurrentDictionary<(string Account, string Kind, string Id), JsonObject> Records = new();
}

/// <summary>
/// 提供供桌面文件选择对话框与文件授权使用的最小受控宿主机文件原语
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 任务状态存储
    /// </summary>
    private FileOperations Files => context.RequestServices.GetRequiredService<FileOperations>();

    /// <summary>
    /// 注册供桌面外壳文件选择对话框使用的最小只读文件浏览路由
    /// </summary>
    /// <param name="routes">接口组</param>
    /// <param name="invoke">请求处理器工厂</param>
    private static void MapHostLocalFiles(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        var group = routes.MapGroup("/storage/local-files");
        group.MapGet("/places", invoke(api => api.WithAccess(null, () => api.HostResult(() => api.LocalFileDialog("places")))));
        group.MapGet("/entries", invoke(api => api.WithAccess(null, () => api.HostResult(() => api.LocalFileDialog("entries")))));
        group.MapGet("/delete-jobs", invoke(api => api.WithAccess(null, () => Task.FromResult(Json(new JsonObject
        {
            ["items"] = new JsonArray(),
            ["total"] = 0,
            ["page"] = 1,
            ["pageSize"] = 50,
        })))));
    }

    /// <summary>
    /// 校验路径边界并只在确实跨越主目录时启用提权
    /// </summary>
    /// <param name="requested">客户端是否显式申请提权</param>
    /// <param name="paths">目标路径列表</param>
    /// <returns>是否跨主目录提权访问</returns>
    private bool FileSudo(bool requested, IEnumerable<string?> paths)
    {
        var outside = false;
        foreach (var path in paths.OfType<string>())
        {
            if (!Path.IsPathFullyQualified(path) || path.Contains('\0'))
            {
                throw new JsonException();
            }

            outside |= !Within(AccountHome, Path.GetFullPath(path));
        }

        if (outside && (!requested || !Elevated))
        {
            throw new HostBridgeException(403, requested ? "sudo_elevation_required" : "path_forbidden", "访问超出主目录");
        }

        return outside;
    }

    /// <summary>
    /// 判断规范化目标路径是否位于指定根目录之内
    /// </summary>
    /// <param name="root">根目录绝对路径</param>
    /// <param name="target">待检目标绝对路径</param>
    /// <returns>目标位于根目录或其内部时返回真</returns>
    private static bool Within(string root, string target)
    {
        var normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var normalizedTarget = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        return string.Equals(normalizedTarget, normalizedRoot, StringComparison.Ordinal) ||
               normalizedTarget.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>
    /// 禁止覆盖现有数据库及其预写日志
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <returns>指向受保护数据库文件时返回真</returns>
    internal static bool ProtectedDatabase(string path)
    {
        var name = Path.GetFileName(path);
        if (name.EndsWith("-wal", StringComparison.Ordinal) || name.EndsWith("-shm", StringComparison.Ordinal))
        {
            path = path[..^4];
        }

        return Path.GetExtension(path).ToLowerInvariant() is ".db" or ".sqlite" or ".sqlite3" && File.Exists(path);
    }

    /// <summary>
    /// 统一主机代理和本地执行器的路径边界策略
    /// </summary>
    /// <param name="request">受控操作请求</param>
    /// <returns>文件操作结果</returns>
    private Task<HostFileOperationResponse> FileOp(HostFileOperationRequest request)
    {
        var paths = (request.Paths ?? []).Append(request.Path).Append(request.TargetDirectory);
        var sudo = FileSudo(request.Sudo, paths);
        var sourcePaths = (request.Paths ?? []).Append(request.Path).OfType<string>();
        var index = Path.Combine(AccountHome, ".mistyberry", "local-file-index.db");
        if ((request.Operation is WriteContent or WriteRange or Rename or Move or Delete or SetPermissions) &&
            sourcePaths.Any(path => ProtectedDatabase(path) ||
                (request.Operation is Rename or Delete or Move) && File.Exists(index) &&
                Within(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), index)))
        {
            throw new HostBridgeException(403, "path_forbidden", "数据库文件受保护");
        }

        if (request is { Operation: Copy or Move, ConflictPolicy: "overwrite", TargetDirectory: { } target } &&
            sourcePaths.Any(path => ProtectedDatabase(Path.Combine(target, Path.GetFileName(path)))))
        {
            throw new HostBridgeException(403, "path_forbidden", "数据库文件受保护");
        }

        request = request with { HomeDirectory = AccountHome, Sudo = sudo };
        var json = HostBridgeJsonContext.Default;
        return HostBridge.IsSocketPresent
            ? Bridge("host.files.exec", request, json.HostFileOperationRequest, json.HostFileOperationResponse)
            : Task.FromResult(new HostLocalFileExecutor(request).Execute(Ct));
    }

    /// <summary>
    /// 响应桌面文件选择对话框的只读目录与位置列表请求
    /// </summary>
    /// <param name="action">只读操作类型 (places 或 entries)</param>
    /// <returns>JSON 响应结果</returns>
    private async Task<IResult> LocalFileDialog(string action)
    {
        var op = action == "places" ? Places : List;
        var request = new HostFileOperationRequest
        {
            Operation = op,
            Path = Query("path"),
            Sudo = Flag("sudo"),
            Page = Number("page"),
            PageSize = Number("pageSize", 50, 1000),
            ShowHidden = Flag("showHidden"),
            Search = Query("search"),
            SortBy = Query("sortBy"),
            SortOrder = Query("sortOrder"),
        };
        var result = await FileOp(request);
        var envelope = JsonSerializer.SerializeToNode(result, HostBridgeJsonContext.Default.HostFileOperationResponse)!.AsObject();
        var data = envelope.First(pair => pair.Key != "operation" && pair.Value != null).Value!;
        return Results.Json(data.AsObject(), KernelJsonContext.Default.JsonObject);
    }
}
