using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.Crypto;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 在服务端按 Native AOT 安全方式生成密钥材料 JSON 载荷
/// </summary>
internal static class SecretMaterialGenerator
{
    /// <summary>
    /// 按指定密钥类别生成加密保存前的 JSON 载荷及可选到期时间戳
    /// </summary>
    /// <param name="category">密钥类别</param>
    /// <param name="hosts">自签证书域名或 IP 列表</param>
    /// <param name="days">自签证书有效天数</param>
    /// <param name="now">生成基准时间</param>
    /// <param name="plaintext">输出的 JSON 载荷</param>
    /// <param name="expiresAtMs">可选到期 Unix 毫秒时间戳</param>
    /// <param name="errorCode">失败时的稳定错误码</param>
    /// <returns>生成成功时返回 true</returns>
    internal static bool TryGenerate(
        string category,
        string? hosts,
        int? days,
        DateTimeOffset now,
        out string plaintext,
        out long? expiresAtMs,
        out string errorCode)
    {
        plaintext = string.Empty;
        expiresAtMs = null;
        errorCode = string.Empty;

        switch (category)
        {
            case "apiKey":
            case "token":
            case "signing":
            {
                var field = category == "signing" ? "signingKey" : category;
                var value = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
                var obj = new JsonObject
                {
                    [field] = value,
                };
                plaintext = obj.ToJsonString();
                return true;
            }
            case "sshPassword":
            {
                var value = Base64UrlCodec.Encode(RandomNumberGenerator.GetBytes(24));
                var obj = new JsonObject
                {
                    ["password"] = value,
                };
                plaintext = obj.ToJsonString();
                return true;
            }
            case "ssh":
            {
                using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var obj = new JsonObject
                {
                    ["privateKey"] = key.ExportPkcs8PrivateKeyPem(),
                    ["publicKey"] = ExportOpenSshEcdsaPublicKey(key, "mistyberry"),
                };
                plaintext = obj.ToJsonString();
                return true;
            }
            case "tls":
            {
                var validDays = days ?? 365;
                if (string.IsNullOrWhiteSpace(hosts) || validDays is < 1 or > 3650)
                {
                    errorCode = "invalid_secret_material";
                    return false;
                }

                var hostItems = hosts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (hostItems.Length == 0)
                {
                    errorCode = "invalid_secret_material";
                    return false;
                }

                var san = new SubjectAlternativeNameBuilder();
                foreach (var host in hostItems)
                {
                    if (IPAddress.TryParse(host, out var address))
                    {
                        san.AddIpAddress(address);
                    }
                    else if (Uri.CheckHostName(host) == UriHostNameType.Dns)
                    {
                        san.AddDnsName(host);
                    }
                    else
                    {
                        errorCode = "invalid_secret_material";
                        return false;
                    }
                }

                using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var subject = new X500DistinguishedNameBuilder();
                subject.AddCommonName(hostItems[0]);
                var request = new CertificateRequest(subject.Build(), key, HashAlgorithmName.SHA256);
                request.CertificateExtensions.Add(san.Build());
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
                request.CertificateExtensions.Add(
                    new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
                using var cert = request.CreateSelfSigned(now.AddMinutes(-1), now.AddDays(validDays));
                var obj = new JsonObject
                {
                    ["certificate"] = cert.ExportCertificatePem(),
                    ["privateKey"] = key.ExportPkcs8PrivateKeyPem(),
                };
                plaintext = obj.ToJsonString();
                expiresAtMs = new DateTimeOffset(cert.NotAfter.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeMilliseconds();
                return true;
            }
            default:
            {
                errorCode = "invalid_secret_material";
                return false;
            }
        }
    }

    /// <summary>
    /// 按 RFC 4253 / RFC 5656 编码 ECDSA P-256 OpenSSH 公钥行
    /// </summary>
    /// <param name="key">ECDSA P-256 密钥实例</param>
    /// <param name="comment">公钥末尾注释</param>
    /// <returns>OpenSSH 公钥单行文本</returns>
    private static string ExportOpenSshEcdsaPublicKey(ECDsa key, string comment)
    {
        var parameters = key.ExportParameters(includePrivateParameters: false);
        var qx = PadCoordinate(parameters.Q.X!);
        var qy = PadCoordinate(parameters.Q.Y!);
        var point = new byte[1 + qx.Length + qy.Length];
        point[0] = 0x04;
        qx.CopyTo(point, 1);
        qy.CopyTo(point, 1 + qx.Length);

        using var buffer = new MemoryStream();
        WriteSshString(buffer, Encoding.ASCII.GetBytes("ecdsa-sha2-nistp256"));
        WriteSshString(buffer, Encoding.ASCII.GetBytes("nistp256"));
        WriteSshString(buffer, point);
        var encoded = Convert.ToBase64String(buffer.ToArray());
        return string.IsNullOrWhiteSpace(comment)
            ? $"ecdsa-sha2-nistp256 {encoded}"
            : $"ecdsa-sha2-nistp256 {encoded} {comment}";
    }

    /// <summary>
    /// 将椭圆曲线坐标补齐至固定 32 字节大端格式
    /// </summary>
    /// <param name="raw">原始坐标字节</param>
    /// <returns>固定 32 字节坐标</returns>
    private static byte[] PadCoordinate(byte[] raw)
    {
        if (raw.Length == 32)
        {
            return raw;
        }

        var padded = new byte[32];
        if (raw.Length < 32)
        {
            Buffer.BlockCopy(raw, 0, padded, 32 - raw.Length, raw.Length);
        }
        else
        {
            Buffer.BlockCopy(raw, raw.Length - 32, padded, 0, 32);
        }

        return padded;
    }

    /// <summary>
    /// 按 SSH 线协议大端长度前缀写入字节段
    /// </summary>
    /// <param name="stream">目标输出流</param>
    /// <param name="data">待写入字节</param>
    private static void WriteSshString(Stream stream, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        stream.Write(len);
        stream.Write(data);
    }
}
