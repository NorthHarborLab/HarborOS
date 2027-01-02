using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 用账号独立的本地私钥保护预测与选择, 密钥不进数据库或接口, 不可核验时禁止学习
/// </summary>
internal sealed class MindCompanionShadow : IDisposable
{
    /// <summary>
    /// 单次请求持有的本地密钥, 请求结束后清零
    /// </summary>
    private readonly byte[] _key;

    /// <summary>
    /// 打开私库旁的账号密钥, 仅初次授权且没有存量密文时允许创建
    /// </summary>
    /// <param name="path">来自服务端账号标识的私有路径</param>
    /// <param name="create">首用授权标记</param>
    internal MindCompanionShadow(string path, bool create)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw Unavailable();
        }
        try
        {
            const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            if (create && !File.Exists(path))
            {
                using var file = new FileStream(path, new FileStreamOptions
                {
                    Access = FileAccess.Write, Mode = FileMode.CreateNew, UnixCreateMode = mode
                });
                _key = RandomNumberGenerator.GetBytes(32);
                file.Write(_key);
                file.Flush(true);
                return;
            }
            if (File.GetUnixFileMode(path) != mode || new FileInfo(path) is { LinkTarget: not null } or { Length: not 32 })
            {
                throw Unavailable();
            }
            _key = File.ReadAllBytes(path);
            if (_key.Length != 32)
            {
                throw Unavailable();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw Unavailable();
        }
    }

    /// <summary>
    /// 使用随机数和区分来源的附加数据加密单次二元选择
    /// </summary>
    /// <param name="context">包含账号, 项目, 代次, 历史标识与用途的绑定串</param>
    /// <param name="alternative">是否选择替代方案</param>
    /// <returns>仅可在相同上下文打开的密文</returns>
    internal string Seal(string context, bool alternative)
    {
        Span<byte> data = stackalloc byte[29];
        RandomNumberGenerator.Fill(data[..12]);
        using var cipher = new AesGcm(_key, 16);
        cipher.Encrypt(data[..12], [(byte)(alternative ? 1 : 0)], data[12..13], data[13..], Encoding.UTF8.GetBytes(context));
        return Convert.ToBase64String(data);
    }

    /// <summary>
    /// 验证密文及其绑定的来源, 丢失或篡改时不返回任何猜测
    /// </summary>
    /// <param name="context">加密时的附加数据</param>
    /// <param name="value">预测或实际选择密文</param>
    /// <returns>是否选用替代方案</returns>
    internal bool Open(string context, string value)
    {
        Span<byte> data = stackalloc byte[29];
        if (!Convert.TryFromBase64String(value, data, out var written) || written != 29)
        {
            throw Unavailable();
        }
        try
        {
            Span<byte> plain = stackalloc byte[1];
            using var cipher = new AesGcm(_key, 16);
            cipher.Decrypt(data[..12], data[12..13], data[13..], plain, Encoding.UTF8.GetBytes(context));
            return plain[0] == 1;
        }
        catch (CryptographicException)
        {
            throw Unavailable();
        }
    }

    /// <summary>
    /// 在离开事务后立即清除当前请求的密钥副本
    /// </summary>
    public void Dispose() => CryptographicOperations.ZeroMemory(_key);

    /// <summary>
    /// 密钥不可用或关联数据异常时要求显式恢复或清除
    /// </summary>
    /// <returns>不暴露本地路径的统一错误</returns>
    internal static MindApiException Unavailable() => new(409, "shadow_unavailable",
        "无法核验预测记录，请恢复原密钥或清除预测记录", "Cannot verify predictions. Restore the original key or clear predictions.");
}
