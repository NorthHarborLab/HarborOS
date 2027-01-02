using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.Crypto;

/// <summary>
/// 表示节点公开身份信息 (签名公钥与密钥协商公钥)
/// </summary>
/// <param name="NodeId">由两把公钥 DER 字节派生的节点标识</param>
/// <param name="SigningPublicKeyPem">ECDSA P-256 签名公钥 PEM</param>
/// <param name="AgreementPublicKeyPem">ECDH P-256 密钥协商公钥 PEM</param>
public sealed record NodePublicIdentity(
    string NodeId,
    string SigningPublicKeyPem,
    string AgreementPublicKeyPem);

/// <summary>
/// 表示节点完整身份密钥对 (ECDSA P-256 + ECDH P-256)
/// </summary>
/// <param name="NodeId">由两把公钥 DER 字节派生的节点标识</param>
/// <param name="SigningPublicKeyPem">ECDSA P-256 签名公钥 PEM</param>
/// <param name="SigningPrivateKeyPem">ECDSA P-256 签名私钥 PKCS#8 PEM</param>
/// <param name="AgreementPublicKeyPem">ECDH P-256 密钥协商公钥 PEM</param>
/// <param name="AgreementPrivateKeyPem">ECDH P-256 密钥协商私钥 PKCS#8 PEM</param>
public sealed record NodeIdentityKeyPair(
    string NodeId,
    string SigningPublicKeyPem,
    string SigningPrivateKeyPem,
    string AgreementPublicKeyPem,
    string AgreementPrivateKeyPem)
{
    /// <summary>
    /// 提取可安全分发给对端节点的公开身份信息
    /// </summary>
    /// <returns>仅包含公钥的节点身份记录</returns>
    public NodePublicIdentity ToPublicIdentity() =>
        new(NodeId, SigningPublicKeyPem, AgreementPublicKeyPem);
}

/// <summary>
/// 表示经发送方签名并采用临时 ECDH 密钥封装的端到端加密信封
/// </summary>
/// <param name="SenderNodeId">发送方节点标识</param>
/// <param name="RecipientNodeId">接收方节点标识</param>
/// <param name="EphemeralPublicKeyPem">发送方本次会话临时 ECDH P-256 公钥 PEM</param>
/// <param name="CiphertextBase64Url">AES-256-GCM 信封密文的 Base64Url 编码</param>
/// <param name="SignatureBase64Url">发送方对完整信封摘要的 ECDSA P-256 签名</param>
public sealed record NodeSealedEnvelope(
    string SenderNodeId,
    string RecipientNodeId,
    string EphemeralPublicKeyPem,
    string CiphertextBase64Url,
    string SignatureBase64Url);

/// <summary>
/// 提供基于 ECDSA P-256 与 ECDH P-256 的节点身份签名与认证端到端加密原语
/// </summary>
public static class NodeIdentityCrypto
{
    /// <summary>
    /// 端到端信封协议版本域分隔标签
    /// </summary>
    private const string ProtocolDomain = "mistyberry.node-e2ee.v1";

    /// <summary>
    /// 生成包含 ECDSA P-256 签名与 ECDH P-256 协商密钥的节点身份密钥对
    /// </summary>
    /// <returns>新生成的节点身份密钥对</returns>
    public static NodeIdentityKeyPair Generate()
    {
        using var signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var agreement = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);

        var signingPubDer = signing.ExportSubjectPublicKeyInfo();
        var agreementPubDer = agreement.ExportSubjectPublicKeyInfo();
        var nodeId = ComputeNodeId(signingPubDer, agreementPubDer);

        return new NodeIdentityKeyPair(
            nodeId,
            signing.ExportSubjectPublicKeyInfoPem(),
            signing.ExportPkcs8PrivateKeyPem(),
            agreement.ExportSubjectPublicKeyInfoPem(),
            agreement.ExportPkcs8PrivateKeyPem());
    }

    /// <summary>
    /// 使用节点 ECDSA P-256 私钥对数据生成分离签名
    /// </summary>
    /// <param name="data">待签名字节</param>
    /// <param name="signingPrivateKeyPem">ECDSA P-256 私钥 PEM</param>
    /// <returns>Base64Url 编码的定长 IEEE P1363 签名</returns>
    public static string Sign(ReadOnlySpan<byte> data, string signingPrivateKeyPem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signingPrivateKeyPem);
        using var key = ECDsa.Create();
        key.ImportFromPem(signingPrivateKeyPem);
        var signature = key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return Base64UrlCodec.Encode(signature);
    }

    /// <summary>
    /// 使用节点 ECDSA P-256 公钥校验分离签名
    /// </summary>
    /// <param name="data">已签名字节</param>
    /// <param name="signatureBase64Url">Base64Url 编码的签名</param>
    /// <param name="signingPublicKeyPem">ECDSA P-256 公钥 PEM</param>
    /// <returns>签名有效时返回 true, 否则返回 false</returns>
    public static bool Verify(ReadOnlySpan<byte> data, string signatureBase64Url, string signingPublicKeyPem)
    {
        if (string.IsNullOrWhiteSpace(signatureBase64Url) || string.IsNullOrWhiteSpace(signingPublicKeyPem))
        {
            return false;
        }

        try
        {
            var signature = Base64UrlCodec.Decode(signatureBase64Url);
            using var key = ECDsa.Create();
            key.ImportFromPem(signingPublicKeyPem);
            return key.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// 通过 ECDH P-256 与 HKDF-SHA256 派生 32 字节共享会话密钥
    /// </summary>
    /// <param name="localAgreementPrivateKeyPem">本地 ECDH P-256 私钥 PEM</param>
    /// <param name="peerAgreementPublicKeyPem">对端 ECDH P-256 公钥 PEM</param>
    /// <param name="contextInfo">用于域分隔的上下文信息</param>
    /// <returns>32 字节共享对称密钥</returns>
    public static byte[] DeriveSharedKey(
        string localAgreementPrivateKeyPem,
        string peerAgreementPublicKeyPem,
        ReadOnlySpan<byte> contextInfo = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localAgreementPrivateKeyPem);
        ArgumentException.ThrowIfNullOrWhiteSpace(peerAgreementPublicKeyPem);

        using var local = ECDiffieHellman.Create();
        local.ImportFromPem(localAgreementPrivateKeyPem);
        using var peer = ECDiffieHellman.Create();
        peer.ImportFromPem(peerAgreementPublicKeyPem);

        var sharedSecret = local.DeriveRawSecretAgreement(peer.PublicKey);
        try
        {
            var info = BuildKdfInfo(contextInfo);
            var derived = new byte[32];
            HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedSecret, derived, salt: default, info: info);
            return derived;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sharedSecret);
        }
    }

    /// <summary>
    /// 为目标节点生成临时 ECDH 前向保密并由发送方签名的端到端加密信封
    /// </summary>
    /// <param name="plaintext">待封装的明文字节</param>
    /// <param name="sender">发送方完整身份密钥对</param>
    /// <param name="recipient">接收方公开身份信息</param>
    /// <param name="associatedData">可选的附加认证上下文</param>
    /// <returns>包含临时公钥, 密文与签名的加密信封</returns>
    public static NodeSealedEnvelope SealForPeer(
        ReadOnlySpan<byte> plaintext,
        NodeIdentityKeyPair sender,
        NodePublicIdentity recipient,
        ReadOnlySpan<byte> associatedData = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(recipient);

        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var ephemeralPrivatePem = ephemeral.ExportPkcs8PrivateKeyPem();
        var ephemeralPublicPem = ephemeral.ExportSubjectPublicKeyInfoPem();
        var contextInfo = Encoding.UTF8.GetBytes($"{sender.NodeId}|{recipient.NodeId}");
        var sharedKey = DeriveSharedKey(ephemeralPrivatePem, recipient.AgreementPublicKeyPem, contextInfo);
        try
        {
            var aad = BuildEnvelopeAad(sender.NodeId, recipient.NodeId, ephemeralPublicPem, associatedData);
            var ciphertext = AesGcmEnvelope.Encrypt(sharedKey, plaintext, aad);
            var ciphertextEncoded = Base64UrlCodec.Encode(ciphertext);
            var transcript = BuildSignatureTranscript(sender.NodeId, recipient.NodeId, ephemeralPublicPem, ciphertext, associatedData);
            var signature = Sign(transcript, sender.SigningPrivateKeyPem);
            return new NodeSealedEnvelope(
                sender.NodeId,
                recipient.NodeId,
                ephemeralPublicPem,
                ciphertextEncoded,
                signature);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sharedKey);
        }
    }

    /// <summary>
    /// 先验证发送方身份签名再解密端到端加密信封
    /// </summary>
    /// <param name="envelope">收到的端到端加密信封</param>
    /// <param name="recipient">接收方完整身份密钥对</param>
    /// <param name="sender">预期发送方公开身份信息</param>
    /// <param name="associatedData">可选的附加认证上下文</param>
    /// <returns>通过签名与 AEAD 校验的明文字节</returns>
    public static byte[] OpenFromPeer(
        NodeSealedEnvelope envelope,
        NodeIdentityKeyPair recipient,
        NodePublicIdentity sender,
        ReadOnlySpan<byte> associatedData = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(recipient);
        ArgumentNullException.ThrowIfNull(sender);

        if (!string.Equals(envelope.SenderNodeId, sender.NodeId, StringComparison.Ordinal) ||
            !string.Equals(envelope.RecipientNodeId, recipient.NodeId, StringComparison.Ordinal))
        {
            throw new CryptographicException("Envelope node identifiers do not match expected peers.");
        }

        byte[] ciphertext;
        try
        {
            ciphertext = Base64UrlCodec.Decode(envelope.CiphertextBase64Url);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("Envelope ciphertext encoding is invalid.", ex);
        }

        var transcript = BuildSignatureTranscript(
            envelope.SenderNodeId,
            envelope.RecipientNodeId,
            envelope.EphemeralPublicKeyPem,
            ciphertext,
            associatedData);
        if (!Verify(transcript, envelope.SignatureBase64Url, sender.SigningPublicKeyPem))
        {
            throw new CryptographicException("Envelope sender signature verification failed.");
        }

        var contextInfo = Encoding.UTF8.GetBytes($"{sender.NodeId}|{recipient.NodeId}");
        var sharedKey = DeriveSharedKey(recipient.AgreementPrivateKeyPem, envelope.EphemeralPublicKeyPem, contextInfo);
        try
        {
            var aad = BuildEnvelopeAad(sender.NodeId, recipient.NodeId, envelope.EphemeralPublicKeyPem, associatedData);
            return AesGcmEnvelope.Decrypt(sharedKey, ciphertext, aad);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sharedKey);
        }
    }

    /// <summary>
    /// 由签名公钥与协商公钥的 DER 字节计算节点短指纹
    /// </summary>
    /// <param name="signingPublicKeyDer">签名公钥 DER 字节</param>
    /// <param name="agreementPublicKeyDer">密钥协商公钥 DER 字节</param>
    /// <returns>16 位小写十六进制节点标识</returns>
    private static string ComputeNodeId(ReadOnlySpan<byte> signingPublicKeyDer, ReadOnlySpan<byte> agreementPublicKeyDer)
    {
        var buffer = new byte[signingPublicKeyDer.Length + 1 + agreementPublicKeyDer.Length];
        signingPublicKeyDer.CopyTo(buffer);
        buffer[signingPublicKeyDer.Length] = 0x00;
        agreementPublicKeyDer.CopyTo(buffer.AsSpan(signingPublicKeyDer.Length + 1));
        return Convert.ToHexStringLower(SHA256.HashData(buffer))[..16];
    }

    /// <summary>
    /// 构造 HKDF 密钥派生上下文标签
    /// </summary>
    /// <param name="contextInfo">附加业务上下文</param>
    /// <returns>完整 HKDF info 字节</returns>
    private static byte[] BuildKdfInfo(ReadOnlySpan<byte> contextInfo)
    {
        var domain = Encoding.UTF8.GetBytes(ProtocolDomain + "|");
        var info = new byte[domain.Length + contextInfo.Length];
        domain.CopyTo(info);
        contextInfo.CopyTo(info.AsSpan(domain.Length));
        return info;
    }

    /// <summary>
    /// 构造 AES-GCM 附加认证数据
    /// </summary>
    /// <param name="senderNodeId">发送方节点标识</param>
    /// <param name="recipientNodeId">接收方节点标识</param>
    /// <param name="ephemeralPublicKeyPem">临时公钥 PEM</param>
    /// <param name="associatedData">调用方提供的附加认证数据</param>
    /// <returns>组合后的附加认证字节</returns>
    private static byte[] BuildEnvelopeAad(
        string senderNodeId,
        string recipientNodeId,
        string ephemeralPublicKeyPem,
        ReadOnlySpan<byte> associatedData)
    {
        using var stream = new MemoryStream();
        WriteLengthPrefixed(stream, Encoding.UTF8.GetBytes(ProtocolDomain));
        WriteLengthPrefixed(stream, Encoding.UTF8.GetBytes(senderNodeId));
        WriteLengthPrefixed(stream, Encoding.UTF8.GetBytes(recipientNodeId));
        WriteLengthPrefixed(stream, Encoding.UTF8.GetBytes(ephemeralPublicKeyPem));
        WriteLengthPrefixed(stream, associatedData);
        return stream.ToArray();
    }

    /// <summary>
    /// 构造发送方签名覆盖的完整信封规范字节串
    /// </summary>
    /// <param name="senderNodeId">发送方节点标识</param>
    /// <param name="recipientNodeId">接收方节点标识</param>
    /// <param name="ephemeralPublicKeyPem">临时公钥 PEM</param>
    /// <param name="ciphertext">密文字节</param>
    /// <param name="associatedData">附加认证上下文</param>
    /// <returns>待签名规范摘要输入</returns>
    private static byte[] BuildSignatureTranscript(
        string senderNodeId,
        string recipientNodeId,
        string ephemeralPublicKeyPem,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> associatedData)
    {
        using var stream = new MemoryStream();
        WriteLengthPrefixed(stream, Encoding.UTF8.GetBytes(ProtocolDomain + "|sig"));
        WriteLengthPrefixed(stream, Encoding.UTF8.GetBytes(senderNodeId));
        WriteLengthPrefixed(stream, Encoding.UTF8.GetBytes(recipientNodeId));
        WriteLengthPrefixed(stream, Encoding.UTF8.GetBytes(ephemeralPublicKeyPem));
        WriteLengthPrefixed(stream, ciphertext);
        WriteLengthPrefixed(stream, associatedData);
        return stream.ToArray();
    }

    /// <summary>
    /// 按四字节大端长度前缀写入字段, 防止字段边界拼接碰撞
    /// </summary>
    /// <param name="stream">目标内存流</param>
    /// <param name="data">待写入字节</param>
    private static void WriteLengthPrefixed(MemoryStream stream, ReadOnlySpan<byte> data)
    {
        Span<byte> lengthPrefix = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lengthPrefix, data.Length);
        stream.Write(lengthPrefix);
        stream.Write(data);
    }
}
