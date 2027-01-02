using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MistyBerry.AppSdk;

namespace MistyBerry.Gateway.Server;

/// <summary>
/// 在应用私有目录维护证书链和仅属主可读的私钥
/// </summary>
/// <param name="directory">应用私有目录</param>
/// <param name="store">网关数据库</param>
/// <param name="sdk">系统能力客户端</param>
internal sealed class Certificates(string directory, GatewayStore store, IMistyBerryKernelSdkClient sdk)
{
    /// <summary>
    /// 本地证书目录
    /// </summary>
    internal string Folder { get; } = Path.Combine(directory, "tls");

    /// <summary>
    /// 创建包含域名和地址扩展的开发证书
    /// </summary>
    /// <param name="input">申请参数</param>
    /// <param name="current">手动续期前的证书</param>
    /// <returns>证书摘要</returns>
    internal Certificate Generate(CertificateInput input, Certificate? current = null)
    {
        var names = input.Domains ?? (input.Domain == null ? [] : [input.Domain, .. input.Sans ?? []]);
        if (names.Length is < 1 or > 100 || input.ValidityDays is < 1 or > 3650)
        {
            throw GatewayError.Invalid();
        }
        var san = new SubjectAlternativeNameBuilder();
        foreach (var name in names.Distinct())
        {
            if (IPAddress.TryParse(name, out var address))
            {
                san.AddIpAddress(address);
            }
            else
            {
                san.AddDnsName(SiteRules.Domain(name));
            }
        }
        var subject = new X500DistinguishedNameBuilder();
        subject.AddCommonName(names[0]);
        using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            var request = new CertificateRequest(subject.Build(), key, HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(san.Build());
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection
            {
                new Oid("1.3.6.1.5.5.7.3.1")
            }, false));
            var now = DateTimeOffset.UtcNow;
            using (var cert = request.CreateSelfSigned(now.AddMinutes(-5), now.AddDays(input.ValidityDays)))
            {
                return Save(input, cert, cert.ExportCertificatePem(), key.ExportPkcs8PrivateKeyPem(), "self-signed", current);
            }
        }
    }

    /// <summary>
    /// 解析证书链并验证私钥是否匹配
    /// </summary>
    /// <param name="input">证书与私钥输入</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>证书摘要</returns>
    internal async Task<Certificate> ImportAsync(CertificateInput input, CancellationToken ct)
    {
        var pem = input.CertificatePem ?? input.CertPem;
        var key = input.PrivateKeyPem;
        if (key == null && !string.IsNullOrWhiteSpace(input.KeySecretRef))
        {
            key = (await sdk.GetSecretAsync(input.KeySecretRef, ct)).Plaintext;
        }
        if (string.IsNullOrWhiteSpace(pem) || string.IsNullOrWhiteSpace(key))
        {
            throw GatewayError.Invalid();
        }
        using (var cert = X509Certificate2.CreateFromPem(pem, key))
        {
            using (var rsa = cert.GetRSAPrivateKey())
            {
                using (var ec = cert.GetECDsaPrivateKey())
                {
                    var chain = new X509Certificate2Collection();
                    chain.ImportFromPem(pem);
                    try
                    {
                        var privateKey = rsa?.ExportPkcs8PrivateKeyPem() ?? ec?.ExportPkcs8PrivateKeyPem() ?? throw GatewayError.Invalid();
                        return Save(input, cert, chain.ExportCertificatePems(), privateKey, "imported", null);
                    }
                    finally
                    {
                        foreach (var entry in chain)
                        {
                            entry.Dispose();
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// 将新文件与数据库登记关联, 登记失败时清理新文件
    /// </summary>
    /// <param name="input">证书参数</param>
    /// <param name="cert">已验证证书</param>
    /// <param name="pem">公开证书链</param>
    /// <param name="key">私钥内容</param>
    /// <param name="provider">签发来源</param>
    /// <param name="current">旧证书摘要</param>
    /// <returns>新证书摘要</returns>
    private Certificate Save(CertificateInput input, X509Certificate2 cert, string pem, string key, string provider, Certificate? current)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.RenewBeforeDays is < 1 or > 90)
        {
            throw GatewayError.Invalid();
        }
        var san = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
        var domains = san == null ? [] : san.EnumerateDnsNames().Concat(san.EnumerateIPAddresses().Select(ip => ip.ToString())).ToArray();
        if (domains.Length == 0)
        {
            domains = [SiteRules.Domain(cert.GetNameInfo(X509NameType.DnsName, false))];
        }
        var id = current?.Id ?? Guid.NewGuid().ToString("N");
        var fingerprint = cert.GetCertHashString(HashAlgorithmName.SHA256);
        var prefix = Path.Combine(Folder, id + "-" + fingerprint);
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException();
        }
        Directory.CreateDirectory(Folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            using (var stream = new FileStream(prefix + ".key", new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            }))
            {
                using (var writer = new StreamWriter(stream))
                {
                    writer.WriteLine(key);
                }
            }
            File.WriteAllText(prefix + ".crt", pem);
            return store.Register(input, id, domains, provider, cert, pem, prefix + ".key", current);
        }
        catch
        {
            File.Delete(prefix + ".key");
            File.Delete(prefix + ".crt");
            throw;
        }
    }

    /// <summary>
    /// 重新签发自签名证书
    /// </summary>
    /// <param name="id">证书标识</param>
    /// <param name="input">版本约束</param>
    /// <returns>更新后的证书摘要</returns>
    internal Certificate Renew(string id, VersionInput input)
    {
        var cert = store.Certificates(id).SingleOrDefault() ?? throw GatewayError.Missing();
        GatewayError.CheckVersion(cert.Version, input.Version ?? cert.Version);
        if (cert.SourceKind != "self-signed")
        {
            throw new GatewayError(400, "gateway_reimport_required", "请重新导入已续期证书", "Import the renewed certificate");
        }
        var days = Math.Clamp((int)(cert.NotAfter - cert.NotBefore).TotalDays, 1, 3650);
        var next = Generate(new CertificateInput(cert.Name, cert.Domains, days, AutoRenew: cert.AutoRenew,
            RenewBeforeDays: cert.RenewBeforeDays), cert);
        RemoveFiles(cert);
        return next;
    }

    /// <summary>
    /// 清理不再引用的证书与私钥
    /// </summary>
    /// <param name="cert">原证书摘要</param>
    internal void RemoveFiles(Certificate cert)
    {
        var prefix = Path.Combine(Folder, cert.Id + "-" + cert.ThumbprintSha256);
        File.Delete(prefix + ".key");
        File.Delete(prefix + ".crt");
    }
}
