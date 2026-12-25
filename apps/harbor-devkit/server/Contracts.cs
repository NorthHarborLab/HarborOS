using System.Text.Json.Serialization;

namespace Harbor.DevKit.Server;

/// <summary>
/// 表示当前调用账号和应用进程状态
/// </summary>
/// <param name="Username">账号名称</param>
/// <param name="IsAdmin">是否为管理员</param>
/// <param name="SudoActive">提权是否有效</param>
/// <param name="Pid">进程标识</param>
/// <param name="UptimeSeconds">运行秒数</param>
/// <param name="DataDirectory">应用私有目录</param>
/// <param name="GrantedCapabilities">已授权的能力列表</param>
internal sealed record RuntimeStatus(string Username, bool IsAdmin, bool SudoActive, int Pid,
    long UptimeSeconds, string DataDirectory, string[] GrantedCapabilities);

/// <summary>
/// 表示用户提交的代码或接口草稿
/// </summary>
/// <param name="Title">标题</param>
/// <param name="Kind">片段类型</param>
/// <param name="Content">片段正文</param>
internal sealed record Draft(string Title, string Kind, string Content);

/// <summary>
/// 表示已持久化的片段
/// </summary>
/// <param name="Id">唯一标识</param>
/// <param name="Title">标题</param>
/// <param name="Kind">片段类型</param>
/// <param name="Content">片段正文</param>
/// <param name="CreatedAt">创建时间</param>
internal sealed record Snippet(Guid Id, string Title, string Kind, string Content, DateTimeOffset CreatedAt);

/// <summary>
/// 为应用私有契约生成序列化元数据
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RuntimeStatus))]
[JsonSerializable(typeof(Draft))]
[JsonSerializable(typeof(List<Snippet>))]
internal sealed partial class DevKitJson : JsonSerializerContext
{
}
