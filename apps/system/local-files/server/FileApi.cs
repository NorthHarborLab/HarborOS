namespace MistyBerry.Files.Server;

/// <summary>
/// 隔离单次请求的用户身份, 路径边界和传输参数
/// </summary>
internal sealed partial class FileApi
{
    /// <summary>
    /// 网关为当前文件请求确认的调用方身份
    /// </summary>
    private readonly MistyBerryCallerIdentity caller;

    /// <summary>
    /// 当前账号主目录
    /// </summary>
    private readonly string home;

    /// <summary>
    /// 当前请求的有效提权标记
    /// </summary>
    private readonly bool sudo;

    /// <summary>
    /// 当前文件操作解析后的 JSON 参数对象
    /// </summary>
    private readonly JsonObject body;

    /// <summary>
    /// 请求查询参数
    /// </summary>
    private readonly IQueryCollection query;

    /// <summary>
    /// 标识当前请求在文件接口中命中的路由
    /// </summary>
    private readonly string id;

    /// <summary>
    /// 定位分片传输中当前处理的数据块
    /// </summary>
    private readonly int partNumber;

    /// <summary>
    /// 是否为更新请求
    /// </summary>
    private readonly string method;

    /// <summary>
    /// 是否使用英文位置名称
    /// </summary>
    private readonly bool english;

    /// <summary>
    /// 将请求页码限制在允许的分页范围内
    /// </summary>
    internal int Page => Math.Clamp(Number("page", 1), 1, 2000000);

    /// <summary>
    /// 限制单次文件列表查询返回的条目数
    /// </summary>
    internal int Limit => Math.Clamp(Number("pageSize", 50), 1, 1000);

    /// <summary>
    /// 创建请求级操作对象
    /// </summary>
    /// <param name="identity">账号身份</param>
    /// <param name="req">网关请求</param>
    /// <param name="input">解析后的正文</param>
    /// <param name="useEnglish">是否使用英文</param>
    internal FileApi(MistyBerryCallerIdentity identity, HttpRequest req, JsonObject input, bool useEnglish)
    {
        caller = identity;
        home = LinuxAccounts.Home(caller);
        body = input;
        query = req.Query;
        method = req.Method;
        english = useEnglish;
        id = (req.RouteValues["id"] ?? req.RouteValues["ticket"])?.ToString() ?? "";
        partNumber = int.TryParse(req.RouteValues["partNumber"]?.ToString(), out var n) ? n : 0;
        sudo = Flag("sudo") && caller.SudoActive;
        if (Flag("sudo") && !sudo)
        {
            throw Elevation();
        }
    }

    /// <summary>
    /// 返回可触发桌面提权重试的错误
    /// </summary>
    /// <returns>提权错误</returns>
    private static FileFault Elevation() => new(403, "sudo_elevation_required", "需要 sudo 提权");

    /// <summary>
    /// 生成未找到错误
    /// </summary>
    /// <returns>查找错误</returns>
    private static FileFault Missing() => new(404, "not_found", "记录不存在");

    /// <summary>
    /// 读取正文或查询参数
    /// </summary>
    /// <param name="key">参数名</param>
    /// <returns>可空参数</returns>
    internal string? Value(string key) => body[key]?.ToString() ?? query[key].FirstOrDefault();

    /// <summary>
    /// 读取必需参数
    /// </summary>
    /// <param name="key">参数名</param>
    /// <returns>参数值</returns>
    internal string Require(string key) => Value(key) ?? throw new JsonException();

    /// <summary>
    /// 仅将参数值 true 或 1 解释为启用
    /// </summary>
    /// <param name="key">参数名</param>
    /// <returns>是否启用</returns>
    internal bool Flag(string key) => Value(key) is "true" or "1";

    /// <summary>
    /// 将指定参数解析为整数, 缺失时使用调用方默认值
    /// </summary>
    /// <param name="key">参数名</param>
    /// <param name="fallback">默认值</param>
    /// <returns>解析结果</returns>
    internal int Number(string key, int fallback) => Value(key) is { } v ? int.Parse(v) : fallback;

    /// <summary>
    /// 读取字符串数组
    /// </summary>
    /// <param name="key">参数名</param>
    /// <returns>数组内容</returns>
    internal string[] Strings(string key) => body[key]?.Deserialize(FilesJson.Default.StringArray) ?? [];

    /// <summary>
    /// 获取多选或单选路径
    /// </summary>
    /// <returns>文件路径列表</returns>
    private string[] Paths() => body.ContainsKey("sourcePaths") ? Strings("sourcePaths") :
        body.ContainsKey("paths") ? Strings("paths") : Value("path") is { } path ? [path] : [];

    /// <summary>
    /// 使用源生成类型信息生成响应
    /// </summary>
    /// <param name="data">响应对象</param>
    /// <returns>接口响应</returns>
    internal static IResult Json(JsonObject data) => Results.Json(data, FilesJson.Default.JsonObject);

    /// <summary>
    /// 使用源生成类型信息生成集合响应
    /// </summary>
    /// <param name="data">响应数组</param>
    /// <returns>接口响应</returns>
    private static IResult ArrayResult(JsonArray data) => Results.Json(data, FilesJson.Default.JsonArray);

    /// <summary>
    /// 按已认证身份构造执行器
    /// </summary>
    /// <param name="root">可选桶根目录</param>
    /// <param name="elevated">可选会话提权状态</param>
    /// <returns>路径受限的文件执行器</returns>
    private HostLocalFileExecutor Executor(string? root = null, bool? elevated = null)
    {
        if (elevated == true && !caller.SudoActive)
        {
            throw Elevation();
        }
        return new(new() { HomeDirectory = root ?? home, Operation = List, ShowHidden = true,
            Sudo = root == null && (elevated ?? sudo) });
    }

    /// <summary>
    /// 分派文件服务请求
    /// </summary>
    /// <param name="action">路由名称</param>
    /// <param name="raw">二进制分片流</param>
    /// <param name="ct">取消信号</param>
    /// <returns>接口响应</returns>
    internal async Task<IResult> Dispatch(string action, Stream? raw, CancellationToken ct)
    {
        if (action.StartsWith("buckets"))
        {
            return await Bucket(action, ct);
        }
        if (action.StartsWith("uploads"))
        {
            return await Upload(action, raw, ct);
        }
        if (action is "media-tickets" or "download-tickets")
        {
            return Ticket(action == "media-tickets", Paths());
        }
        if (action is "media/{ticket}" or "download/{ticket}")
        {
            return StreamTicket(action == "media/{ticket}", ct);
        }
        if (action.StartsWith("archives/"))
        {
            return await Archive(action, ct);
        }
        if (action.StartsWith("trash") || action.StartsWith("delete"))
        {
            return Trash(action, ct);
        }
        using var index = action.StartsWith("index/") || action is "search" or "entries" or "properties"
            ? new FileIndex(caller.AccountId, home, Executor(), sudo) : null;
        if (method == "GET" || action == "index/sizes")
        {
            index?.Refresh(ct);
        }
        if (action.StartsWith("index/") || action == "search")
        {
            return Json(index!.Run(this, action, ct));
        }
        var op = action switch
        {
            "places" => Places, "entries" => List, "tree" => Tree, "properties" => Properties,
            "calculate-size" => CalculateSize, "content" => method == "PUT" ? WriteContent : ReadContent,
            "directories" => CreateDirectory, "rename" => Rename, "copy" => Copy, "move" => Move,
            "permissions" => SetPermissions, _ => throw new JsonException()
        };
        var path = Value("path") ?? Value("parentPath");
        var request = new HostFileOperationRequest
        {
            Operation = op, Path = op is List or Tree && string.IsNullOrEmpty(path) ? home : path,
            Paths = Paths(), Sudo = sudo, HomeDirectory = home, Page = Page, PageSize = Limit,
            ShowHidden = Flag("showHidden"), Search = Value("search"), SortBy = Value("sortBy"), SortOrder = Value("sortOrder"),
            Name = Value("name") ?? Value("newName"), TargetDirectory = Value("targetDirectory") ?? Value("destinationDirectory"),
            ConflictPolicy = Value("conflictPolicy"), Content = Value("content"), ExpectedSha256 = Value("expectedSha256"),
            PreserveUtf8Bom = Flag("preserveUtf8Bom"), UnixMode = Value("unixMode") == null ? null : Number("unixMode", -1),
            ReadOnly = body["readOnly"]?.GetValue<bool>(),
            Recursive = Flag("recursive"), MaxPreviewBytes = Number("maxPreviewBytes", 524288)
        };
        var result = new HostLocalFileExecutor(request, index, english).Execute(ct);
        if (result.Properties is { } properties)
        {
            HostFileEntryItem[] entries = [properties.Entry];
            index!.Enrich(entries);
            result = result with { Properties = properties with { Entry = entries[0] } };
        }
        var envelope = JsonSerializer.SerializeToNode(result, FilesJson.Default.HostFileOperationResponse)!.AsObject();
        var data = envelope.First(pair => pair.Key != "operation" && pair.Value != null).Value!;
        if (data is JsonArray array)
        {
            return ArrayResult(array);
        }
        var node = data.AsObject();
        if (op == Places)
        {
            node["currentUser"] = caller.Username;
            node["currentUid"] = caller.LinuxUid;
            node["allowSudo"] = caller.IsAdmin || caller.SudoActive;
            node["sudoElevated"] = caller.SudoActive;
            node["hostAgentConnected"] = false;
        }
        if (op == ReadContent)
        {
            node["content"] ??= "";
            node["canSudoWrite"] = caller.IsAdmin || caller.SudoActive;
        }
        if (result.List != null)
        {
            node["indexed"] = index!.Indexed(result.List.CurrentPath);
        }
        return Json(node);
    }
}
