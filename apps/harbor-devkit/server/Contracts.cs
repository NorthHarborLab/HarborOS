using System.Text.Json.Serialization;

namespace MistyBerry.DevKit.Server;

/// <summary>
/// 表示当前调用账号与应用进程运行状态快照
/// </summary>
/// <param name="Username">已认证调用账号名称</param>
/// <param name="IsAdmin">当前账号是否为管理员</param>
/// <param name="SudoActive">当前短时提权是否有效</param>
/// <param name="Pid">后端进程标识</param>
/// <param name="UptimeSeconds">进程已运行秒数</param>
/// <param name="DataDir">应用私有数据目录</param>
/// <param name="IsKernelHosted">是否由内核受控托管运行</param>
/// <param name="GrantedCapabilities">已获批的系统能力列表</param>
internal sealed record RuntimeStatus(
    string Username,
    bool IsAdmin,
    bool SudoActive,
    int Pid,
    long UptimeSeconds,
    string DataDir,
    bool IsKernelHosted,
    string[] GrantedCapabilities);

/// <summary>
/// 表示用户提交的代码或接口草稿
/// </summary>
/// <param name="Title">草稿标题</param>
/// <param name="Kind">片段类型, 取值为 code 或 api</param>
/// <param name="Content">片段正文内容</param>
internal sealed record Draft(string Title, string Kind, string Content);

/// <summary>
/// 表示已持久化到应用私有目录的代码或接口片段
/// </summary>
/// <param name="Id">片段唯一标识</param>
/// <param name="Title">片段标题</param>
/// <param name="Kind">片段类型</param>
/// <param name="Content">片段正文</param>
/// <param name="CreatedAt">创建时间戳</param>
internal sealed record Snippet(Guid Id, string Title, string Kind, string Content, DateTimeOffset CreatedAt);

/// <summary>
/// 为应用私有契约提供零反射编译期 JSON 序列化上下文
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RuntimeStatus))]
[JsonSerializable(typeof(Draft))]
[JsonSerializable(typeof(Snippet))]
[JsonSerializable(typeof(List<Snippet>))]
internal sealed partial class DevKitJson : JsonSerializerContext
{
}
