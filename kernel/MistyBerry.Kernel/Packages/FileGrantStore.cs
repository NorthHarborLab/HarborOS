using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace MistyBerry.Kernel.Packages;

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
    /// <param name="NewFile">签发时目标不存在, 首次写入必须拒绝重名</param>
    public sealed record Grant(string AppId, string AccountId, int LinuxUid, string Home, string TargetPath,
        bool IsDirectory, bool Writable, long ExpiresAtMs, bool NewFile = false);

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
    /// 首次新建成功后允许编辑器继续保存该文件
    /// </summary>
    /// <param name="token">原始令牌</param>
    /// <param name="grant">本次写入所用授权</param>
    internal void Created(string token, Grant grant)
    {
        if (grant.NewFile)
        {
            grants.TryUpdate(token, grant with { NewFile = false }, grant);
        }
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

    /// <summary>
    /// 仅消费当前账号和应用对既有单个文件的独立写权限, 返回目录内的精确相对路径
    /// </summary>
    /// <param name="token">选择文件时签发的令牌</param>
    /// <param name="app">请求应用标识</param>
    /// <param name="account">前台账号编号</param>
    /// <param name="uid">目录授权的宿主身份</param>
    /// <param name="root">本次授权的目录根</param>
    /// <returns>核准的目标和有效期, 无效或已使用的令牌返回空</returns>
    internal (string Target, long Expires)? ConsumeWrite(string token, string app, long account, uint uid, string root)
    {
        if (account <= 0 || Resolve(token, app) is not { Writable: true, NewFile: false, IsDirectory: false } grant ||
            grant.AccountId != account.ToString(System.Globalization.CultureInfo.InvariantCulture) || grant.LinuxUid != uid)
        {
            return null;
        }
        var relative = Path.GetRelativePath(root, grant.TargetPath);
        return !Path.IsPathRooted(relative) && relative.Split('/').All(segment => segment is not ("." or ".." or "")) &&
            grants.TryRemove(new KeyValuePair<string, Grant>(token, grant)) ? (relative, grant.ExpiresAtMs) : null;
    }
}
