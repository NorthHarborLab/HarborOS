using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AiRuntime;
using MistyBerry.AppSdk;

namespace MistyBerry.AiSettings;

/// <summary>
/// 串行管理账号私有清单和一次性同步确认, 不接收用户指定的主目录
/// </summary>
/// <param name="directory">内核分配的应用数据目录</param>
/// <param name="clock">确认有效期使用的时间源</param>
internal sealed class Workspace(string directory, TimeProvider clock)
{
    /// <summary>
    /// 绑定账号, 清单和原生文件的短期预览
    /// </summary>
    /// <param name="Id">一次性令牌</param>
    /// <param name="Version">已保存清单版本</param>
    /// <param name="Revision">同步目标文件的复核摘要</param>
    /// <param name="Expires">失效时间</param>
    private sealed record Review(string Id, string Version, string Revision, DateTimeOffset Expires);

    /// <summary>
    /// 每个账号只允许最近一次确认
    /// </summary>
    private readonly Dictionary<string, Review> reviews = new(StringComparer.Ordinal);

    /// <summary>
    /// 避免同一进程内并发提交时错用清单版本
    /// </summary>
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>
    /// 约束输入和持久化文本的字节数
    /// </summary>
    internal const int MaxBytes = 1024 * 1024;

    /// <summary>
    /// 复核当前应用授权, 禁止失效身份与跨用户管理
    /// </summary>
    /// <param name="caller">受信在途账号</param>
    /// <param name="identity">实时授权</param>
    /// <param name="uid">后端有效身份</param>
    /// <param name="write">是否为写操作</param>
    internal static void Authorize(MistyBerryCallerIdentity caller, MistyBerrySdkContextResponse identity, uint uid, bool write)
    {
        if (identity.AppId != "ai-settings" || caller.AccountId <= 0 || !caller.IsAdmin ||
            string.IsNullOrWhiteSpace(caller.TraceId) || !identity.GrantedCapabilities.Contains("ai.settings/read"))
        {
            throw new UnauthorizedAccessException("management_denied");
        }
        if (uid == 0 || caller.LinuxUid != uid)
        {
            throw new UnauthorizedAccessException("uid_mismatch");
        }
        if (write && (!identity.GrantedCapabilities.Contains("ai.settings/edit") ||
            !identity.GrantedCapabilities.Contains("audit.write") || !caller.SudoActive))
        {
            throw new UnauthorizedAccessException("elevation_required");
        }
    }

    /// <summary>
    /// 根据规范化文本计算并发版本
    /// </summary>
    /// <param name="content">清单的 JSON 文本</param>
    /// <returns>清单摘要</returns>
    private static string Version(string content) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    /// <summary>
    /// 私有文件采用同目录替换且仅允许本人读写
    /// </summary>
    /// <param name="path">账号私有文件</param>
    /// <param name="content">已校验的清单</param>
    private static void Save(string path, string content)
    {
        if (!OperatingSystem.IsLinux() || Encoding.UTF8.GetByteCount(content) > MaxBytes)
        {
            throw new ArgumentException("profile_too_large");
        }
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var output = new FileStream(temp, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            }))
            {
                output.Write(Encoding.UTF8.GetBytes(content));
                output.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>
    /// 复核实时授权后读取, 修改清单或按预览提交同步
    /// </summary>
    /// <param name="caller">已通过网关核验的当前账号</param>
    /// <param name="sdk">绑定本次请求的内核客户端</param>
    /// <param name="uid">进程有效用户</param>
    /// <param name="home">本机账号的固定主目录</param>
    /// <param name="operation">固定的路由操作</param>
    /// <param name="input">受限请求</param>
    /// <param name="ct">取消信号</param>
    /// <returns>当前清单或无敏感正文的同步结果</returns>
    internal async Task<JsonObject> ExecuteAsync(MistyBerryCallerIdentity caller, IMistyBerryKernelSdkClient sdk,
        uint uid, string home, string operation, JsonObject input, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var identity = await sdk.GetContextAsync(ct);
            Authorize(caller, identity, uid, operation is "save" or "apply");
            var folder = Path.Combine(directory, "profiles");
            var key = $"{caller.AccountId}-{uid}";
            var path = Path.Combine(folder, key + ".json");
            if (!OperatingSystem.IsLinux() || !Path.IsPathFullyQualified(home) || home == "/" ||
                !Directory.Exists(home) || new DirectoryInfo(folder).LinkTarget != null || new FileInfo(path).LinkTarget != null)
            {
                throw new UnauthorizedAccessException("unsafe_path");
            }
            var raw = File.Exists(path) ? File.ReadAllText(path) : """{"schema":1,"skills":[],"mcp":[]}""";
            var version = Version(raw);
            if (operation != "read" && input["version"]?.GetValue<string>() != version)
            {
                throw new InvalidOperationException("stale_profile");
            }
            var profile = operation == "save"
                ? input["profile"]?.DeepClone().AsObject() ?? throw new ArgumentException()
                : JsonNode.Parse(raw)!.AsObject();
            var local = LocalProfile.Parse(profile);
            if (operation == "save")
            {
                raw = profile.ToJsonString();
                await sdk.WriteAuditAsync(new("ai.settings", "profile.save.requested", key), ct);
                Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                Save(path, raw);
                reviews.Remove(key);
                version = Version(raw);
            }
            if (operation is "save" or "read")
            {
                return new JsonObject
                {
                    ["profile"] = profile, ["version"] = version, ["engines"] = LocalProfile.Engines(),
                    ["canWrite"] = identity.GrantedCapabilities.Contains("ai.settings/edit") &&
                        identity.GrantedCapabilities.Contains("audit.write")
                };
            }
            if (operation == "plan")
            {
                reviews.Remove(key);
                var plan = local.Review(home);
                plan["inventory"] = LocalProfile.Inventory(home);
                if (plan["blocked"]!.GetValue<bool>())
                {
                    plan.Remove("revision");
                    return plan;
                }
                var review = new Review(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24)),
                    version, plan["revision"]!.GetValue<string>(), clock.GetUtcNow().AddMinutes(5));
                reviews[key] = review;
                plan.Remove("revision");
                plan["reviewId"] = review.Id;
                return plan;
            }
            if (operation != "apply" || !reviews.Remove(key, out var ticket) ||
                ticket.Id != input["reviewId"]?.GetValue<string>() || ticket.Version != version || ticket.Expires <= clock.GetUtcNow())
            {
                throw new InvalidOperationException("review_expired");
            }
            await sdk.WriteAuditAsync(new("ai.settings", "sync.requested", key), ct);
            ct.ThrowIfCancellationRequested();
            local.Apply(home, ticket.Revision);
            var confirmed = local.Review(home);
            if (confirmed["blocked"]!.GetValue<bool>() || confirmed["changes"]!.AsArray().Count != 0)
            {
                throw new InvalidOperationException("concurrent_edit");
            }
            await sdk.WriteAuditAsync(new("ai.settings", "sync.applied", key), ct);
            return new JsonObject { ["applied"] = true, ["resources"] = confirmed["resources"]!.DeepClone() };
        }
        finally
        {
            gate.Release();
        }
    }
}
