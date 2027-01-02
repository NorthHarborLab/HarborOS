using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 将已认证的票据上下文传给指定的静态处理器
/// </summary>
/// <param name="Name">目录中精确匹配的工具全名</param>
/// <param name="Account">核验后的归属账号, 应用级后台只读任务使用零</param>
/// <param name="TicketId">原票据编号, 不含签名</param>
/// <param name="BatchId">不可变任务批次</param>
/// <param name="Arguments">校验类型, 长度和摘要后的输入</param>
/// <param name="Scope">该次执行的资源与用途限制</param>
internal sealed record McpToolCall(string Name, long Account, string TicketId, string BatchId, JsonObject Arguments, McpTicketScopeConfig Scope);

/// <summary>
/// 按键排序对象后计算稳定摘要, 不记录用户输入和凭据
/// </summary>
internal static class McpArgumentDigest
{
    /// <summary>
    /// 保留数组次序和标量类型, 消除对象属性顺序对参数绑定的影响
    /// </summary>
    /// <param name="value">已通过大小限制的参数树</param>
    /// <returns>独立副本, 保留空值</returns>
    private static JsonNode? Sort(JsonNode? value) => value switch
    {
        JsonObject obj => new JsonObject(obj.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => KeyValuePair.Create(pair.Key, Sort(pair.Value)))),
        JsonArray array => new JsonArray([.. array.Select(Sort)]),
        _ => value?.DeepClone()
    };

    /// <summary>
    /// 计算单次工具调用与审批共同使用的规范参数摘要
    /// </summary>
    /// <param name="arguments">完整的工具参数对象</param>
    /// <returns>小写十六进制 SHA256</returns>
    internal static string Compute(JsonObject arguments) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Sort(arguments)!.ToJsonString())));
}

/// <summary>
/// 限定工具输入字段, 同一声明负责生成目录和执行时校验
/// </summary>
/// <param name="Name">大小写敏感的字段名</param>
/// <param name="Kind">JSON 基本类型</param>
/// <param name="Min">最小整数或最小字符数</param>
/// <param name="Max">最大整数或最大字符数</param>
/// <param name="Optional">是否允许缺省</param>
/// <param name="Hex">是否只接受小写十六进制</param>
internal sealed record McpField(string Name, string Kind = "string", long Min = 1, long Max = 128, bool Optional = false, bool Hex = false)
{
    /// <summary>
    /// 对动态 JSON 节点验证实际类型以及取值范围, 不做字符串到数字的隐式转换
    /// </summary>
    /// <param name="value">非空字段值</param>
    /// <returns>类型和取值均符合静态约束时返回真</returns>
    internal bool Accepts(JsonNode? value)
    {
        if (Kind == "object")
        {
            return value is JsonObject headers && headers.Count <= 32 && headers.All(pair =>
                pair.Key.Length is > 0 and <= 128 && !pair.Key.Any(char.IsControl) &&
                pair.Value is JsonValue scalar && scalar.TryGetValue<string>(out var text) && text.Length <= 4096 && !text.Any(char.IsControl));
        }
        if (Kind == "integer")
        {
            return value?.GetValueKind() == JsonValueKind.Number &&
                long.TryParse(value.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out var number) &&
                number >= Min && number <= Max;
        }
        return value is JsonValue item && item.TryGetValue<string>(out var str) && str.Length >= Min && str.Length <= Max &&
            (Name is "body" or "payloadJson" || (Name is "text" or "description" or "checklistLines" ? !str.Contains('\0') && !string.IsNullOrWhiteSpace(str) : !str.Any(char.IsControl) && !string.IsNullOrWhiteSpace(str))) &&
            (!Hex || str.All(char.IsAsciiHexDigitLower));
    }

    /// <summary>
    /// 生成与服务端校验对应的字段约束
    /// </summary>
    /// <returns>字段的 JSON Schema</returns>
    internal JsonObject Describe() => Kind switch
    {
        "object" => new() { ["type"] = Kind, ["maxProperties"] = 32, ["additionalProperties"] = new JsonObject { ["type"] = "string", ["maxLength"] = 4096 } },
        "integer" => new() { ["type"] = Kind, ["minimum"] = Min, ["maximum"] = Max },
        _ => new() { ["type"] = Kind, ["minLength"] = Min, ["maxLength"] = Max, ["pattern"] = Hex ? "^[0-9a-f]+$" : Name is "body" or "payloadJson" or "text" or "description" or "checklistLines" ? "^[\\s\\S]*$" : "\\S" }
    };
}

/// <summary>
/// 将受控工具输入, 附加能力和是否允许多次只读票放在同一静态目录
/// </summary>
/// <param name="Name">唯一工具名称</param>
/// <param name="Description">工具说明</param>
/// <param name="Capability">额外应用授权, 为空时使用基础票据和调用能力</param>
/// <param name="Fields">输入字段白名单</param>
/// <param name="Reusable">只允许已有基础只读工具使用可复用票据</param>
/// <param name="Provider">还须核对当前账号的目标应用访问权</param>
/// <param name="AllowBackgroundRead">是否允许经账号级后台只读委托免交互执行</param>
internal sealed record McpTool(string Name, string Description, string? Capability, McpField[] Fields, bool Reusable = false, string? Provider = null, bool AllowBackgroundRead = false)
{
    /// <summary>
    /// 从执行规则生成兼容现有 SDK 的静态描述符
    /// </summary>
    /// <returns>包含完整输入约束的工具条目</returns>
    internal MistyBerrySdkMcpToolDescriptor Describe()
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = new JsonObject(Fields.Select(f => KeyValuePair.Create(f.Name, (JsonNode?)f.Describe()))),
            ["required"] = new JsonArray([.. Fields.Where(f => !f.Optional).Select(f => JsonValue.Create(f.Name))])
        };
        return new(Name, Description, schema.ToJsonString());
    }

    /// <summary>
    /// 排除多余字段, 缺少必填字段以及不符合约定的类型或范围
    /// </summary>
    /// <param name="input">调用参数</param>
    /// <returns>所有字段合法且总长度受限时返回真</returns>
    internal bool Accepts(JsonObject input) =>
        input.Count <= Fields.Length && input.All(pair => Fields.Any(f => f.Name == pair.Key && f.Accepts(pair.Value))) &&
        Fields.All(field => field.Optional || input.ContainsKey(field.Name)) &&
        Encoding.UTF8.GetByteCount(input.ToJsonString()) <= 65536;
}

/// <summary>
/// 统一签发, 发现和执行使用的固定工具清单
/// </summary>
internal static class McpToolCatalog
{
    /// <summary>
    /// 按协议顺序公开的所有工具, 不从程序集或业务清单反射发现
    /// </summary>
    internal static readonly McpTool[] Entries = Build();

    /// <summary>
    /// 按精确名称查找注册条目, 未知工具不允许签发
    /// </summary>
    /// <param name="name">请求的工具名</param>
    /// <returns>静态描述或空值</returns>
    internal static McpTool? Find(string name) => Array.Find(Entries, item => item.Name == name);

    /// <summary>
    /// 声明基础, 跨应用, 运维及审批工具的最小字段和权限
    /// </summary>
    /// <returns>只在初始化时创建的静态目录</returns>
    private static McpTool[] Build()
    {
        var operation = new McpField("operationId", Min: 32, Max: 32, Hex: true);
        var reference = new McpField("reference", Min: 32, Max: 32, Hex: true);
        var task = new McpField("taskId");
        var expected = new McpField("expectedUpdatedAtMs", "integer", 1, long.MaxValue);
        var query = new McpField("query", Max: 120);
        var provider = new McpField("provider", Max: 80);
        var app = new McpField("appId", Max: 100);
        var photos = "service.mistyberry-photos.media-search";
        var files = "service.local-files.discovery";
        var agentTasks = "service.mistyberry-agent.tasks";
        var browserMcp = "service.mistyberry-browser.browser-mcp";
        var boardMcp = "service.mistyberry-board.board-mcp";
        return
        [
            new("host.pulse", "读取宿主机资源与磁盘健康摘要", "host.pulse", [], true, AllowBackgroundRead: true),
            new("events.publish", "按操作号发布应用事件", "events.bus", [new("topic"), new("payloadJson", Max: 32768), operation]),
            new("events.poll", "读取指定主题的有序事件", "events.bus", [new("topic"), new("afterId", "integer", 0, long.MaxValue, true), new("limit", "integer", 1, 100, true)], true, AllowBackgroundRead: true),
            new("tasks.list", "列出本账号和应用的后台任务", "tasks.write", [], true, AllowBackgroundRead: true),
            new("workspace.list", "列出受控工作区的相对目录", "workspace.read", [new("path", Max: 1024, Optional: true)], true),
            new("workspace.read", "读取受控工作区内的文本文件", "workspace.read", [new("path", Max: 1024)], true),
            new("media.search", "在相册中查看匹配的照片", photos, [provider, query], Provider: "mistyberry-photos"),
            new("secrets.proxy", "经受控代理访问已授权目标", "secrets.proxy", [new("method", Max: 6), new("url", Max: 4096), new("headers", "object", Optional: true), new("body", Min: 0, Max: 32768, Optional: true), new("contentType", Max: 128, Optional: true), operation with { Optional = true }]),
            new("files.search", "在授权目录内查找文件", files, [new("grantToken", Min: 64, Max: 64, Hex: true), query, new("limit", "integer", 1, 20, true)], Provider: "local-files"),
            new("files.stat", "查询文件版本的基础元数据", files, [reference], Provider: "local-files"),
            new("files.locate", "在文件管理中定位授权版本", files, [reference], Provider: "local-files"),
            new("media.timeline", "在相册中查看时间范围内的照片", photos, [provider, new("from", "integer", 0, long.MaxValue), new("to", "integer", 1, long.MaxValue)], Provider: "mistyberry-photos"),
            new("media.albums", "在相册中查看相册列表", photos, [provider], Provider: "mistyberry-photos"),
            new("media.locate", "在相册中定位所选相册", photos, [provider, new("album", Min: 32, Max: 32, Hex: true)], Provider: "mistyberry-photos"),
            new("tasks.get", "读取指定任务的进度与状态", "tasks.write", [task], AllowBackgroundRead: true),
            new("tasks.cancel", "申请取消运行中的任务", "tasks.write", [task, expected, operation]),
            new("tasks.retry", "请求执行方以新编号重试任务", "tasks.write", [task, expected, operation]),
            new("packages.list", "列出当前账号可见的已安装软件", "packages.read", [new("after", Max: 100, Optional: true)], AllowBackgroundRead: true),
            new("packages.inspect", "查看已安装软件的公开声明", "packages.read", [app], AllowBackgroundRead: true),
            new("packages.checkUpdates", "核对受信缓存中的可用更新", "packages.read", [app], Provider: "mistyberry-store", AllowBackgroundRead: true),
            new("host.storage", "读取存储容量和磁盘健康概况", "host.storage", [], Provider: "host-disks", AllowBackgroundRead: true),
            new("host.services", "查询指定系统服务的运行状态", "host.services", [new("unit", Max: 128)], Provider: "host-services", AllowBackgroundRead: true),
            new("host.pressure", "查看当前资源调度压力", "host.pulse", [], AllowBackgroundRead: true),
            new("models.list", "查询本地模型目录", photos, [provider], Provider: "mistyberry-photos", AllowBackgroundRead: true),
            new("models.status", "检查指定本地模型的状态", photos, [provider, new("model", Max: 64)], Provider: "mistyberry-photos", AllowBackgroundRead: true),
            new("models.capabilities", "查看提供方公开的模型用途", photos, [provider], Provider: "mistyberry-photos", AllowBackgroundRead: true),
            new("approvals.request", "提交待人工决定的操作申请", null, [operation, new("operationKind", Max: 80), new("targetVersion", Max: 2048), new("inputDigest", Min: 64, Max: 64, Hex: true), new("costMicros", "integer", 0, 1000000000), new("ttlSeconds", "integer", 30, 3600)]),
            new("approvals.status", "查询当前应用的申请状态", null, [operation], AllowBackgroundRead: true),
            new("audit.query", "查询本次操作的脱敏审计", null, [operation], AllowBackgroundRead: true),
            new("operations.receipt", "查询本次操作的执行回执", null, [operation], AllowBackgroundRead: true),
            new("agent.tasks.create", "向 MistyBerry Agent 派发受控分析或独立工作树任务", agentTasks, [new("workspaceId", Max: 128), new("mode", Max: 32), new("prompt", Max: 32768), new("engine", Max: 32, Optional: true), operation], Provider: "mistyberry-agent"),
            new("agent.tasks.status", "查询 MistyBerry Agent 受控派工任务状态", agentTasks, [task], Provider: "mistyberry-agent", AllowBackgroundRead: true),
            new("agent.tasks.cancel", "取消 MistyBerry Agent 受控派工任务", agentTasks, [task, operation], Provider: "mistyberry-agent"),
            new("ai.quota", "读取当前账号和应用的 AI 预算与本机 CLI 配额只读摘要", "ai.invoke", [], true, AllowBackgroundRead: true),
            new("browser.observe", "在受控隔离沙箱会话仓中导航网页或采集脱敏语义快照与截图", browserMcp, [new("profileKind", Min: 1, Max: 32), new("profileId", Min: 1, Max: 64), new("action", Min: 1, Max: 32), new("url", Min: 1, Max: 2048, Optional: true), new("sessionId", Min: 1, Max: 64, Optional: true)], Reusable: false, Provider: "mistyberry-browser", AllowBackgroundRead: false),
            new("browser.interact", "在前台受控浏览器会话中执行带快照指纹校验的页面交互或经人工批准的敏感提交", browserMcp, [operation, new("sessionId", Min: 1, Max: 64), new("action", Min: 1, Max: 32), new("refId", Min: 1, Max: 32, Optional: true), new("expectedNodeDigest", Min: 64, Max: 64, Optional: true, Hex: true), new("text", Min: 1, Max: 4096, Optional: true), new("sensitivity", Min: 1, Max: 16, Optional: true), new("consentId", Min: 1, Max: 64, Optional: true)], Reusable: false, Provider: "mistyberry-browser", AllowBackgroundRead: false),
            new("browser.takeover", "请求将指定受控浏览器会话切换为人工同屏接管并启用隐私幕布", browserMcp, [new("sessionId", Min: 1, Max: 64), new("reason", Min: 1, Max: 240)], Reusable: false, Provider: "mistyberry-browser", AllowBackgroundRead: false),
            new("board.workspaces.match", "按任务关键词与语义元数据匹配候选个人白板工作空间及状态泳道", boardMcp, [new("query", Min: 1, Max: 200, Optional: true), new("includeArchived", "integer", 0, 1, Optional: true), new("limit", "integer", 1, 20, Optional: true)], Reusable: false, Provider: "mistyberry-board", AllowBackgroundRead: true),
            new("board.workspaces.inspect", "读取指定个人白板工作空间的状态泳道, 统计计数, 便签与近期任务快照", boardMcp, [new("workspaceId", Min: 1, Max: 64)], Reusable: false, Provider: "mistyberry-board", AllowBackgroundRead: true),
            new("board.tasks.search", "在个人白板中按工作空间, 关键词, 状态或优先级检索任务项及图片时间摘要", boardMcp, [new("workspaceId", Min: 1, Max: 64, Optional: true), new("query", Min: 1, Max: 200, Optional: true), new("status", Min: 1, Max: 24, Optional: true), new("priority", Min: 1, Max: 16, Optional: true), new("limit", "integer", 1, 50, Optional: true)], Reusable: false, Provider: "mistyberry-board", AllowBackgroundRead: true),
            new("board.workspaces.create", "按幂等操作号创建带默认状态泳道的个人白板工作空间", boardMcp, [operation, new("name", Min: 1, Max: 80), new("description", Min: 1, Max: 1000, Optional: true), new("tagsCsv", Min: 1, Max: 240, Optional: true), new("linkedPath", Min: 1, Max: 512, Optional: true), new("linkedUrl", Min: 1, Max: 1024, Optional: true)], Reusable: false, Provider: "mistyberry-board", AllowBackgroundRead: false),
            new("board.tasks.create", "在目标白板工作空间或状态泳道内幂等创建任务卡片并自动排布坐标", boardMcp, [operation, new("workspaceId", Min: 1, Max: 64), new("title", Min: 1, Max: 200), new("description", Min: 1, Max: 6000, Optional: true), new("sectionId", Min: 1, Max: 64, Optional: true), new("status", Min: 1, Max: 24, Optional: true), new("priority", Min: 1, Max: 16, Optional: true), new("tagsCsv", Min: 1, Max: 240, Optional: true), new("checklistLines", Min: 1, Max: 4000, Optional: true), new("startAtMs", "integer", 0, long.MaxValue, Optional: true), new("dueAtMs", "integer", 0, long.MaxValue, Optional: true), new("remindAtMs", "integer", 0, long.MaxValue, Optional: true), new("estimatedMinutes", "integer", 1, 100000, Optional: true), new("dependsOnTaskId", Min: 1, Max: 64, Optional: true), new("linkedPath", Min: 1, Max: 512, Optional: true), new("linkedUrl", Min: 1, Max: 1024, Optional: true)], Reusable: false, Provider: "mistyberry-board", AllowBackgroundRead: false),
            new("board.tasks.update", "基于乐观锁版本号幂等更新白板任务内容, 时间或状态泳道归属", boardMcp, [operation, new("taskId", Min: 1, Max: 64), new("expectedRevision", "integer", 1, long.MaxValue), new("title", Min: 1, Max: 200, Optional: true), new("description", Min: 1, Max: 6000, Optional: true), new("sectionId", Min: 1, Max: 64, Optional: true), new("status", Min: 1, Max: 24, Optional: true), new("priority", Min: 1, Max: 16, Optional: true), new("tagsCsv", Min: 1, Max: 240, Optional: true), new("checklistLines", Min: 1, Max: 4000, Optional: true), new("startAtMs", "integer", 0, long.MaxValue, Optional: true), new("dueAtMs", "integer", 0, long.MaxValue, Optional: true), new("remindAtMs", "integer", 0, long.MaxValue, Optional: true), new("estimatedMinutes", "integer", 0, 100000, Optional: true)], Reusable: false, Provider: "mistyberry-board", AllowBackgroundRead: false),
            new("board.tasks.link", "在同一白板工作空间的任务卡片间建立或解除依赖与关联连线", boardMcp, [operation, new("workspaceId", Min: 1, Max: 64), new("fromTaskId", Min: 1, Max: 64), new("toTaskId", Min: 1, Max: 64), new("kind", Min: 1, Max: 24), new("action", Min: 1, Max: 16, Optional: true)], Reusable: false, Provider: "mistyberry-board", AllowBackgroundRead: false)
        ];
    }
}
