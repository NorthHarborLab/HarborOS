using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MistyBerry.Backup.Server;

/// <summary>
/// 管理主机密钥并封装 HBK1 兼容与 HBK2 流式认证加密
/// </summary>
/// <param name="directory">受控应用数据目录</param>
internal sealed class Envelope(string directory)
{
    /// <summary>
    /// HBK1 版本标记, 随机数和认证标签的总长度
    /// </summary>
    internal const int HeaderSize = 4 + 12 + 16;

    /// <summary>
    /// HBK2 流式格式头部长度 (标记 + 基础随机数 + 分块大小)
    /// </summary>
    internal const int StreamHeaderSize = 4 + 12 + 4;

    /// <summary>
    /// HBK2 默认分块明文大小 (1 MiB)
    /// </summary>
    internal const int DefaultChunkSize = 1024 * 1024;

    /// <summary>
    /// HBK1 遗留单块格式允许的最大密文大小
    /// </summary>
    private const long MaxLegacyHbk1Bytes = 256L * 1024 * 1024;

    /// <summary>
    /// HBK1 附加认证数据
    /// </summary>
    private static ReadOnlySpan<byte> AadV1 => "mistyberry.os.backup.hbk.v1"u8;

    /// <summary>
    /// HBK2 分块附加认证数据前缀
    /// </summary>
    private static ReadOnlySpan<byte> AadV2Prefix => "mistyberry.os.backup.hbk.v2"u8;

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
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    UnixCreateMode = KeyMode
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
    /// <param name="info">HKDF 上下文信息</param>
    /// <returns>仅供当前操作使用的加密器</returns>
    private AesGcm Cipher(string id, string? password, bool create, ReadOnlySpan<byte> info)
    {
        var salt = Encoding.UTF8.GetBytes(id);
        var material = password == null
            ? MasterKey(create)
            : Rfc2898DeriveBytes.Pbkdf2(password, salt, 600000, HashAlgorithmName.SHA256, 32);
        Span<byte> key = stackalloc byte[32];
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, material, key, salt, info);
            return new AesGcm(key, 16);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(material);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// 由基础随机数与分块序号派生唯一 12 字节 GCM 随机数
    /// </summary>
    /// <param name="baseNonce">基础随机数</param>
    /// <param name="chunkIndex">分块序号</param>
    /// <param name="destination">输出缓冲区</param>
    private static void DeriveChunkNonce(ReadOnlySpan<byte> baseNonce, ulong chunkIndex, Span<byte> destination)
    {
        baseNonce.CopyTo(destination);
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(counter, chunkIndex);
        for (var i = 0; i < 8; i++)
        {
            destination[4 + i] ^= counter[i];
        }
    }

    /// <summary>
    /// 构造绑定分块序号和终止标记的附加认证数据
    /// </summary>
    /// <param name="chunkIndex">分块序号</param>
    /// <param name="isFinal">是否为终止帧</param>
    /// <param name="destination">输出缓冲区</param>
    private static void BuildChunkAad(ulong chunkIndex, bool isFinal, Span<byte> destination)
    {
        AadV2Prefix.CopyTo(destination);
        BinaryPrimitives.WriteUInt64LittleEndian(destination.Slice(AadV2Prefix.Length, 8), chunkIndex);
        destination[AadV2Prefix.Length + 8] = isFinal ? (byte)1 : (byte)0;
    }

    /// <summary>
    /// 就地加密预留信封头的遗留 HBK1 压缩包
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
        using var cipher = Cipher(id, password, true, AadV1);
        cipher.Encrypt(nonce, data[HeaderSize..], data[HeaderSize..], data.Slice(16, 16), AadV1);
        return Convert.ToHexStringLower(SHA256.HashData(data));
    }

    /// <summary>
    /// 使用 HBK2 分块认证加密流式封装磁盘上的 ZIP 临时文件
    /// </summary>
    /// <param name="inputZipPath">待加密的临时 ZIP 文件路径</param>
    /// <param name="outputHbkPath">目标 HBK 归档文件路径</param>
    /// <param name="id">备份标识</param>
    /// <param name="password">可选口令</param>
    /// <returns>完整密文文件的大小与 SHA-256 摘要</returns>
    internal (long SizeBytes, string Sha256) SealFile(
        string inputZipPath,
        string outputHbkPath,
        string id,
        string? password)
    {
        var chunkSize = DefaultChunkSize;
        var baseNonce = new byte[12];
        RandomNumberGenerator.Fill(baseNonce);
        var header = new byte[StreamHeaderSize];
        "HBK2"u8.CopyTo(header);
        baseNonce.CopyTo(header.AsSpan(4, 12));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16, 4), chunkSize);

        var plainBuffer = new byte[chunkSize];
        var cipherBuffer = new byte[chunkSize];
        var frameHeader = new byte[4 + 16];
        Span<byte> nonce = stackalloc byte[12];
        Span<byte> aad = stackalloc byte[AadV2Prefix.Length + 9];

        using var cipher = Cipher(id, password, true, AadV2Prefix);
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var input = new FileStream(inputZipPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
        using var output = new FileStream(outputHbkPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536);
        long totalBytes = 0;

        try
        {
            output.Write(header);
            hasher.AppendData(header);
            totalBytes += header.Length;

            ulong chunkIndex = 0;
            while (true)
            {
                var read = ReadChunk(input, plainBuffer);
                if (read == 0)
                {
                    break;
                }

                DeriveChunkNonce(baseNonce, chunkIndex, nonce);
                BuildChunkAad(chunkIndex, false, aad);
                cipher.Encrypt(
                    nonce,
                    plainBuffer.AsSpan(0, read),
                    cipherBuffer.AsSpan(0, read),
                    frameHeader.AsSpan(4, 16),
                    aad);
                BinaryPrimitives.WriteInt32LittleEndian(frameHeader.AsSpan(0, 4), read);
                output.Write(frameHeader);
                output.Write(cipherBuffer, 0, read);
                hasher.AppendData(frameHeader);
                hasher.AppendData(cipherBuffer.AsSpan(0, read));
                totalBytes += frameHeader.Length + read;
                chunkIndex++;
            }

            // 写入零长度终止帧以防止尾部截断攻击
            DeriveChunkNonce(baseNonce, chunkIndex, nonce);
            BuildChunkAad(chunkIndex, true, aad);
            cipher.Encrypt(nonce, ReadOnlySpan<byte>.Empty, Span<byte>.Empty, frameHeader.AsSpan(4, 16), aad);
            BinaryPrimitives.WriteInt32LittleEndian(frameHeader.AsSpan(0, 4), 0);
            output.Write(frameHeader);
            hasher.AppendData(frameHeader);
            totalBytes += frameHeader.Length;
            output.Flush(true);

            return (totalBytes, Convert.ToHexStringLower(hasher.GetHashAndReset()));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBuffer);
            CryptographicOperations.ZeroMemory(cipherBuffer);
            CryptographicOperations.ZeroMemory(baseNonce);
        }
    }

    /// <summary>
    /// 从流中尽量填满单个分块缓冲区
    /// </summary>
    /// <param name="input">输入流</param>
    /// <param name="buffer">目标缓冲区</param>
    /// <returns>实际读取字节数</returns>
    private static int ReadChunk(Stream input, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = input.Read(buffer, total, buffer.Length - total);
            if (read == 0)
            {
                break;
            }
            total += read;
        }
        return total;
    }

    /// <summary>
    /// 流式校验归档摘要并解密到指定临时 ZIP 文件 (自动兼容 HBK1 与 HBK2)
    /// </summary>
    /// <param name="path">归档路径</param>
    /// <param name="item">数据库记录</param>
    /// <param name="password">用户口令</param>
    /// <param name="outputZipPath">解密输出 ZIP 文件路径</param>
    /// <returns>实际磁盘摘要</returns>
    internal string DecryptToFile(string path, BackupItem item, string? password, string outputZipPath)
    {
        var maxEnvelopeBytes = Archives.MaxSourceBytes + Math.Max(64L * 1024 * 1024, Archives.MaxSourceBytes / 16);
        string actual;
        using (var hashStream = File.OpenRead(path))
        {
            actual = Convert.ToHexStringLower(SHA256.HashData(hashStream));
            if (actual != item.Sha256 || hashStream.Length != item.SizeBytes ||
                hashStream.Length < 4 || hashStream.Length > maxEnvelopeBytes)
            {
                throw new InvalidDataException();
            }
        }

        if (item.EncryptionMode == "password" && string.IsNullOrEmpty(password))
        {
            throw new CryptographicException();
        }

        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
        Span<byte> magic = stackalloc byte[4];
        input.ReadExactly(magic);
        input.Position = 0;

        if (magic.SequenceEqual("HBK1"u8))
        {
            if (input.Length < HeaderSize || input.Length > MaxLegacyHbk1Bytes)
            {
                throw new InvalidDataException();
            }

            var data = new byte[input.Length];
            try
            {
                input.ReadExactly(data);
                using var cipher = Cipher(item.Id, item.EncryptionMode == "password" ? password : null, false, AadV1);
                var payload = data.AsSpan(HeaderSize);
                cipher.Decrypt(data.AsSpan(4, 12), payload, data.AsSpan(16, 16), payload, AadV1);
                using var output = new FileStream(outputZipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536);
                output.Write(payload);
                output.Flush(true);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(data);
            }
            return actual;
        }

        if (magic.SequenceEqual("HBK2"u8))
        {
            DecryptHbk2(input, item, password, outputZipPath);
            return actual;
        }

        throw new CryptographicException();
    }

    /// <summary>
    /// 分块解密 HBK2 流并强制核验终止帧以拦截截断与篡改
    /// </summary>
    /// <param name="input">已定位至文件头的输入流</param>
    /// <param name="item">归档记录</param>
    /// <param name="password">用户口令</param>
    /// <param name="outputZipPath">解密目标 ZIP 路径</param>
    private void DecryptHbk2(Stream input, BackupItem item, string? password, string outputZipPath)
    {
        if (input.Length < StreamHeaderSize + 20)
        {
            throw new InvalidDataException();
        }

        var header = new byte[StreamHeaderSize];
        input.ReadExactly(header);
        var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(16, 4));
        if (chunkSize <= 0 || chunkSize > 16 * 1024 * 1024)
        {
            throw new InvalidDataException();
        }

        var baseNonce = header.AsSpan(4, 12);
        var frameHeader = new byte[4 + 16];
        var cipherBuffer = new byte[chunkSize];
        var plainBuffer = new byte[chunkSize];
        Span<byte> nonce = stackalloc byte[12];
        Span<byte> aad = stackalloc byte[AadV2Prefix.Length + 9];

        using var cipher = Cipher(item.Id, item.EncryptionMode == "password" ? password : null, false, AadV2Prefix);
        using var output = new FileStream(outputZipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536);

        try
        {
            ulong chunkIndex = 0;
            var sawFinal = false;
            while (true)
            {
                var headerRead = ReadChunk(input, frameHeader);
                if (headerRead == 0)
                {
                    break;
                }
                if (headerRead != frameHeader.Length)
                {
                    throw new InvalidDataException();
                }

                var plainLen = BinaryPrimitives.ReadInt32LittleEndian(frameHeader.AsSpan(0, 4));
                if (plainLen < 0 || plainLen > chunkSize)
                {
                    throw new InvalidDataException();
                }

                DeriveChunkNonce(baseNonce, chunkIndex, nonce);
                if (plainLen == 0)
                {
                    BuildChunkAad(chunkIndex, true, aad);
                    cipher.Decrypt(nonce, ReadOnlySpan<byte>.Empty, frameHeader.AsSpan(4, 16), Span<byte>.Empty, aad);
                    sawFinal = true;
                    break;
                }

                input.ReadExactly(cipherBuffer.AsSpan(0, plainLen));
                BuildChunkAad(chunkIndex, false, aad);
                cipher.Decrypt(
                    nonce,
                    cipherBuffer.AsSpan(0, plainLen),
                    frameHeader.AsSpan(4, 16),
                    plainBuffer.AsSpan(0, plainLen),
                    aad);
                output.Write(plainBuffer, 0, plainLen);
                chunkIndex++;
            }

            if (!sawFinal || input.Position != input.Length)
            {
                throw new CryptographicException();
            }

            output.Flush(true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(cipherBuffer);
            CryptographicOperations.ZeroMemory(plainBuffer);
        }
    }

    /// <summary>
    /// 先核对磁盘摘要, 再流式解密认证并逐项读取 ZIP 和恢复清单
    /// </summary>
    /// <param name="path">归档路径</param>
    /// <param name="item">数据库记录</param>
    /// <param name="password">用户提供的口令</param>
    /// <param name="english">使用英文说明</param>
    /// <returns>核验结果及已验证条目</returns>
    internal Verification Verify(string path, BackupItem item, string? password, bool english)
    {
        var actual = "";
        var tempZip = Path.Combine(directory, "archives", $".verify-{Guid.NewGuid():N}.zip.tmp");
        try
        {
            actual = DecryptToFile(path, item, password, tempZip);
            using var stream = new FileStream(tempZip, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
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
            try
            {
                if (File.Exists(tempZip))
                {
                    File.Delete(tempZip);
                }
            }
            catch (IOException)
            {
            }
        }
    }
}
