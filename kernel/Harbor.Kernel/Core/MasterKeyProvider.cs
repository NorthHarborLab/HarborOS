using System.Security.Cryptography;
using Harbor.Crypto;

namespace Harbor.Kernel.Core;

/// <summary>
/// 管理内核主密钥的加载与用途隔离
/// </summary>
internal sealed class MasterKeyProvider
{
    /// <summary>
    /// 密钥库专用加密子密钥
    /// </summary>
    internal byte[] Vault { get; }

    /// <summary>
    /// 个人存储密钥
    /// </summary>
    internal byte[] Storage { get; }

    /// <summary>
    /// 动态口令密钥
    /// </summary>
    internal byte[] Totp { get; }

    /// <summary>
    /// 一次性票据密钥
    /// </summary>
    internal byte[] Tickets { get; }

    /// <summary>
    /// 系统在线备份归档 AEAD 加密子密钥
    /// </summary>
    internal byte[] Backup { get; }

    /// <summary>
    /// 从环境或本机受限文件派生子密钥
    /// </summary>
    /// <param name="directory">系统数据库目录</param>
    internal MasterKeyProvider(string directory)
    {
        var value = Environment.GetEnvironmentVariable("HARBOR_MASTER_KEY");
        var key = value switch
        {
            null or "" => LoadFile(Path.Combine(directory, "master.key")),
            { Length: 64 } => Convert.FromHexString(value),
            _ => Base64UrlCodec.Decode(value)
        };
        try
        {
            if (key.Length != 32)
            {
                throw new CryptographicException("主密钥必须为 32 字节");
            }

            Vault = AesGcmEnvelope.DeriveSubkey(key, "harbor.secret-vault.v1");
            Storage = AesGcmEnvelope.DeriveSubkey(key, "harbor.desktop-storage.v1");
            Totp = AesGcmEnvelope.DeriveSubkey(key, "harbor.totp-secret.v1");
            Tickets = AesGcmEnvelope.DeriveSubkey(key, "harbor.tickets.v1");
            Backup = AesGcmEnvelope.DeriveSubkey(key, "harbor.system-backup.v1");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// 先同步临时文件再无覆盖发布, 并发启动时读取胜出文件
    /// </summary>
    /// <param name="path">密钥路径</param>
    /// <returns>主密钥字节</returns>
    private static byte[] LoadFile(string path)
    {
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        if (!File.Exists(path))
        {
            var temp = path + "." + Path.GetRandomFileName();
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = mode;
            }

            var bytes = RandomNumberGenerator.GetBytes(32);
            try
            {
                using (var file = new FileStream(temp, options))
                {
                    file.Write(bytes);
                    file.Flush(true);
                }

                try
                {
                    File.Move(temp, path);
                }
                catch (IOException) when (File.Exists(path))
                {
                    // 另一实例已完成发布
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
                File.Delete(temp);
            }
        }

        if (File.ResolveLinkTarget(path, false) != null)
        {
            throw new IOException("主密钥文件不能为符号链接");
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, mode);
        }

        return File.ReadAllBytes(path);
    }
}
