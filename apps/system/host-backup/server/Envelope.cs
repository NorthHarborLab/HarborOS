using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Harbor.Backup.Server;

/// <summary>
/// 管理主机密钥并封装 HBK1 认证加密
/// </summary>
/// <param name="directory">受控应用数据目录</param>
internal sealed class Envelope(string directory)
{
    /// <summary>
    /// 版本标记, 随机数和认证标签的总长度
    /// </summary>
    internal const int HeaderSize = 4 + 12 + 16;

    /// <summary>
    /// 绑定应用与版本的附加认证数据
    /// </summary>
    private static ReadOnlySpan<byte> Aad => "harbor.os.backup.hbk.v1"u8;

    /// <summary>
    /// 主密钥文件仅允许属主读写
    /// </summary>
    private const UnixFileMode KeyMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// 原子创建或加载仅属主可读写的随机主密钥
    /// </summary>
    /// <param name="create">首次创建备份时允许生成密钥</param>
    /// <returns>主密钥副本</returns>
    private byte[] MasterKey(bool create)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException();
        }
        var path = Path.Combine(directory, "backup-master.key");
        if (new FileInfo(path).LinkTarget != null)
        {
            throw new UnauthorizedAccessException();
        }
        if (create && !File.Exists(path))
        {
            var temp = path + "." + Guid.NewGuid().ToString("N");
            Span<byte> master = stackalloc byte[32];
            try
            {
                RandomNumberGenerator.Fill(master);
                using (var file = new FileStream(temp, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = KeyMode
                }))
                {
                    file.Write(master);
                    file.Flush(true);
                }
                File.Move(temp, path);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(master);
                File.Delete(temp);
            }
        }
        if (new FileInfo(path).Length != 32)
        {
            throw new CryptographicException();
        }
        File.SetUnixFileMode(path, KeyMode);
        return File.ReadAllBytes(path);
    }

    /// <summary>
    /// 以随机备份标识为盐派生独立密钥, 对口令先执行高成本拉伸
    /// </summary>
    /// <param name="id">随机备份标识</param>
    /// <param name="password">可选口令</param>
    /// <param name="create">是否用于创建归档</param>
    /// <returns>仅供当前操作使用的加密器</returns>
    private AesGcm Cipher(string id, string? password, bool create)
    {
        var salt = Encoding.UTF8.GetBytes(id);
        var material = password == null ? MasterKey(create) :
            Rfc2898DeriveBytes.Pbkdf2(password, salt, 600000, HashAlgorithmName.SHA256, 32);
        Span<byte> key = stackalloc byte[32];
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, material, key, salt, Aad);
            return new AesGcm(key, 16);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(material);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// 就地加密预留信封头的压缩包
    /// </summary>
    /// <param name="data">包含预留头的缓冲区</param>
    /// <param name="id">备份标识</param>
    /// <param name="password">可选口令</param>
    /// <returns>完整密文的摘要</returns>
    internal string Seal(Span<byte> data, string id, string? password)
    {
        "HBK1"u8.CopyTo(data);
        var nonce = data.Slice(4, 12);
        RandomNumberGenerator.Fill(nonce);
        using var cipher = Cipher(id, password, true);
        cipher.Encrypt(nonce, data[HeaderSize..], data[HeaderSize..], data.Slice(16, 16), Aad);
        return Convert.ToHexStringLower(SHA256.HashData(data));
    }

    /// <summary>
    /// 先核对磁盘摘要, 再解密认证并逐项读取 ZIP 和恢复清单
    /// </summary>
    /// <param name="path">归档路径</param>
    /// <param name="item">数据库记录</param>
    /// <param name="password">用户提供的口令</param>
    /// <param name="english">使用英文说明</param>
    /// <returns>核验结果及已验证条目</returns>
    internal Verification Verify(string path, BackupItem item, string? password, bool english)
    {
        var actual = "";
        byte[]? data = null;
        try
        {
            using var file = File.OpenRead(path);
            actual = Convert.ToHexStringLower(SHA256.HashData(file));
            if (actual != item.Sha256 || file.Length != item.SizeBytes || file.Length < HeaderSize ||
                file.Length > Archives.MaxSourceBytes + 16 * 1024 * 1024)
            {
                throw new InvalidDataException();
            }
            file.Position = 0;
            data = new byte[file.Length];
            file.ReadExactly(data);
            if (!data.AsSpan(0, 4).SequenceEqual("HBK1"u8) ||
                (item.EncryptionMode == "password" && string.IsNullOrEmpty(password)))
            {
                throw new CryptographicException();
            }
            using var cipher = Cipher(item.Id, item.EncryptionMode == "password" ? password : null, false);
            var payload = data.AsSpan(HeaderSize);
            cipher.Decrypt(data.AsSpan(4, 12), payload, data.AsSpan(16, 16), payload, Aad);
            using var stream = new MemoryStream(data, HeaderSize, payload.Length, false);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            if (zip.Entries.Count != item.EntryCount || zip.GetEntry("backup-meta.json") is not { } metadata)
            {
                throw new InvalidDataException();
            }
            using (var meta = metadata.Open())
            {
                if (JsonSerializer.Deserialize(meta, BackupJson.Default.Metadata)?.Id != item.Id)
                {
                    throw new InvalidDataException();
                }
            }
            foreach (var entry in zip.Entries)
            {
                using var content = entry.Open();
                content.CopyTo(Stream.Null);
            }
            var entries = zip.Entries.Select(e => e.FullName).ToArray();
            return new Verification(item.Id, true, actual, item.Sha256, entries.Length, entries,
                english ? "Backup verified" : "备份校验通过");
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or IOException or JsonException)
        {
            return new Verification(item.Id, false, actual, item.Sha256, 0, [],
                english ? "Check the archive and passphrase" : "备份校验失败, 请检查归档与口令");
        }
        finally
        {
            if (data != null)
            {
                CryptographicOperations.ZeroMemory(data);
            }
        }
    }
}
