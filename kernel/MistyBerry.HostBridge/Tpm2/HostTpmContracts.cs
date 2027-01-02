namespace MistyBerry.HostBridge.Tpm2;

/// <summary>
/// 描述宿主机硬件 TPM 2.0 设备状态快照
/// </summary>
/// <param name="Available">硬件 TPM 2.0 是否可用</param>
/// <param name="DevicePath">探测到的字符设备路径</param>
/// <param name="Manufacturer">厂商四字符标识</param>
/// <param name="FirmwareVersion">主固件版本文本</param>
/// <param name="Error">不可用时的诊断原因</param>
public sealed record HostTpmStatusPayload(
    bool Available,
    string DevicePath,
    string? Manufacturer = null,
    string? FirmwareVersion = null,
    string? Error = null);

/// <summary>
/// 描述使用 TPM 2.0 密封秘密字节的请求
/// </summary>
/// <param name="PlaintextBase64">待密封的 Base64 编码秘密字节</param>
public sealed record HostTpmSealRequest(
    string PlaintextBase64);

/// <summary>
/// 描述 TPM 2.0 密封输出的可持久化密文块
/// </summary>
/// <param name="PrivateBlobBase64">Base64 编码的 TPM2B_PRIVATE 主体</param>
/// <param name="PublicBlobBase64">Base64 编码的 TPM2B_PUBLIC 主体</param>
/// <param name="DevicePath">执行密封的设备路径</param>
public sealed record HostTpmSealResult(
    string PrivateBlobBase64,
    string PublicBlobBase64,
    string DevicePath);

/// <summary>
/// 描述使用 TPM 2.0 解封秘密字节的请求
/// </summary>
/// <param name="PrivateBlobBase64">Base64 编码的 TPM2B_PRIVATE 主体</param>
/// <param name="PublicBlobBase64">Base64 编码的 TPM2B_PUBLIC 主体</param>
/// <param name="AuthorizationBase64">可选的 Base64 编码密封对象授权值</param>
public sealed record HostTpmUnsealRequest(
    string PrivateBlobBase64,
    string PublicBlobBase64,
    string? AuthorizationBase64 = null);

/// <summary>
/// 描述 TPM 2.0 解封输出的秘密字节
/// </summary>
/// <param name="PlaintextBase64">Base64 编码的解封后明文字节</param>
public sealed record HostTpmUnsealResult(
    string PlaintextBase64);
