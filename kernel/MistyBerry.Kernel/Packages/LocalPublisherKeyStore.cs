using System.Text;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 管理本机默认 .mbpkg 开发者签名密钥对并在核心数据库中自动注册内置受信任发布者
/// </summary>
public sealed class LocalPublisherKeyStore
{
    /// <summary>
    /// 本机内置发布者显示名称
    /// </summary>
    public const string BuiltinPublisherName = "MistyBerry Local Publisher";

    /// <summary>
    /// 获取本机发布者公钥 16 位十六进制指纹
    /// </summary>
    public string KeyId { get; }

    /// <summary>
    /// 获取本机发布者 ECDSA P-256 公钥 PEM
    /// </summary>
    public string PublicKeyPem { get; }

    /// <summary>
    /// 获取本机发布者私钥文件路径
    /// </summary>
    public string PrivateKeyPath { get; }

    /// <summary>
    /// 获取本机发布者公钥文件路径
    /// </summary>
    public string PublicKeyPath { get; }

    /// <summary>
    /// 从系统数据库目录加载或原子生成本机 ECDSA P-256 开发者签名密钥对
    /// </summary>
    /// <param name="options">微内核配置</param>
    public LocalPublisherKeyStore(KernelOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Directory.CreateDirectory(options.SystemDatabaseDirectory);
        PrivateKeyPath = Path.Combine(options.SystemDatabaseDirectory, "local-publisher-private.pem");
        PublicKeyPath = Path.Combine(options.SystemDatabaseDirectory, "local-publisher-public.pem");

        if (!File.Exists(PrivateKeyPath) || !File.Exists(PublicKeyPath))
        {
            var (pubPem, privPem) = PackageSigner.GenerateKeyPair();
            WriteRestrictedFile(PrivateKeyPath, privPem);
            File.WriteAllText(PublicKeyPath, pubPem, Encoding.UTF8);
        }

        PublicKeyPem = File.ReadAllText(PublicKeyPath, Encoding.UTF8);
        KeyId = PackageSigner.ComputeKeyId(PublicKeyPem);
    }

    /// <summary>
    /// 确保本机开发者签名公钥已登记在核心数据库受信任发布者表中
    /// </summary>
    /// <param name="coreDb">核心数据库</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步初始化任务</returns>
    public Task EnsureSeededAsync(SqliteDatabase coreDb, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(coreDb);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return coreDb.ExecuteWriteAsync(
            """
            INSERT INTO trusted_publishers(key_id, name, public_key_pem, is_builtin, created_at_ms)
            VALUES($id, $name, $pem, 1, $now)
            ON CONFLICT(key_id) DO UPDATE SET
                name = CASE WHEN trusted_publishers.name = 'HarborOS Local Publisher' THEN excluded.name ELSE trusted_publishers.name END,
                public_key_pem = excluded.public_key_pem, is_builtin = 1
            """,
            p =>
            {
                p.AddWithValue("$id", KeyId);
                p.AddWithValue("$name", BuiltinPublisherName);
                p.AddWithValue("$pem", PublicKeyPem);
                p.AddWithValue("$now", now);
            },
            cancellationToken);
    }

    /// <summary>
    /// 以 0600 严格所有权模式将私钥 PEM 写入磁盘
    /// </summary>
    /// <param name="path">目标文件路径</param>
    /// <param name="pem">私钥文本</param>
    private static void WriteRestrictedFile(string path, string pem)
    {
        var bytes = Encoding.UTF8.GetBytes(pem);
        var opts = new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            opts.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var fs = new FileStream(path, opts))
        {
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }
    }
}
