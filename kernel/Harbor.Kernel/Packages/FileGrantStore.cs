using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 保存文件选择器签发的一小时授权
/// </summary>
public sealed class FileGrantStore
{
    /// <summary>
    /// 绑定应用与账号的受控路径
    /// </summary>
    /// <param name="AppId">软件标识</param>
    /// <param name="AccountId">授权账号编号</param>
    /// <param name="LinuxUid">宿主用户编号</param>
    /// <param name="Home">授权账号主目录</param>
    /// <param name="TargetPath">授权目标绝对路径</param>
    /// <param name="IsDirectory">是否为目录</param>
    /// <param name="Writable">是否授予写权限</param>
    /// <param name="ExpiresAtMs">过期时间</param>
    public sealed record Grant(string AppId, string AccountId, int LinuxUid, string Home, string TargetPath,
        bool IsDirectory, bool Writable, long ExpiresAtMs);

    /// <summary>
    /// 按随机令牌隔离授权记录
    /// </summary>
    private readonly ConcurrentDictionary<string, Grant> grants = new();

    /// <summary>
    /// 清理过期授权并生成不可预测的令牌
    /// </summary>
    /// <param name="grant">文件授权信息</param>
    /// <returns>处理结果</returns>
    internal string Issue(Grant grant)
    {
        foreach (var pair in grants.Where(p => p.Value.ExpiresAtMs <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))
        {
            grants.TryRemove(pair.Key, out _);
        }
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        grants[token] = grant;
        return token;
    }

    /// <summary>
    /// 校验授权范围和有效时间
    /// </summary>
    /// <param name="token">原始令牌</param>
    /// <param name="appId">软件标识</param>
    /// <returns>处理结果</returns>
    internal Grant? Resolve(string token, string appId) =>
        grants.TryGetValue(token, out var grant) && grant.AppId == appId &&
        grant.ExpiresAtMs > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() ? grant : null;
}
