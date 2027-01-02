using System.Security.Cryptography;

namespace MistyBerry.HostBridge.Tpm2;

/// <summary>
/// 面向 HostAgent 的硬件 TPM 2.0 探测与 Seal/Unseal 服务
/// </summary>
public static class HostTpmService
{
    /// <summary>
    /// 优先探测的 Linux TPM 2.0 字符设备路径列表
    /// </summary>
    private static readonly string[] CandidateDevicePaths = ["/dev/tpmrm0", "/dev/tpm0"];

    /// <summary>
    /// 串行化硬件 TPM 会话访问的互斥门
    /// </summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>
    /// 解析当前主机上可用的 TPM 2.0 字符设备路径
    /// </summary>
    /// <returns>设备路径, 不存在时返回默认 /dev/tpmrm0</returns>
    private static string ResolveDevicePath()
    {
        foreach (var path in CandidateDevicePaths)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        return CandidateDevicePaths[0];
    }

    /// <summary>
    /// 探测本机硬件 TPM 2.0 可用状态, 厂商标识与主固件版本
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>TPM 2.0 状态快照</returns>
    public static async Task<HostTpmStatusPayload> GetStatusAsync(CancellationToken ct = default)
    {
        var devicePath = ResolveDevicePath();
        if (!File.Exists(devicePath))
        {
            return new HostTpmStatusPayload(false, devicePath, Error: "TPM 2.0 device node not found");
        }

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var channel = new Tpm2DeviceChannel(devicePath);
            var cmd = Tpm2CommandCodec.BuildGetCapabilityCommand(
                Tpm2CommandCodec.TpmCapTpmProperties,
                Tpm2CommandCodec.TpmPtManufacturer,
                16);
            var response = await channel.ExecuteCommandAsync(cmd, ct).ConfigureAwait(false);
            var props = Tpm2CommandCodec.ParseGetCapabilityPropertiesResponse(response);
            string? manufacturer = null;
            if (props.TryGetValue(Tpm2CommandCodec.TpmPtManufacturer, out var mfg))
            {
                manufacturer = Tpm2CommandCodec.DecodeManufacturerText(mfg);
            }

            string? firmware = null;
            if (props.TryGetValue(Tpm2CommandCodec.TpmPtFirmwareVersion1, out var fw))
            {
                firmware = $"{fw >> 16}.{fw & 0xFFFF}";
            }

            return new HostTpmStatusPayload(true, devicePath, manufacturer, firmware);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return new HostTpmStatusPayload(false, devicePath, Error: ex.Message);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// 使用 TPM 2.0 Owner 主存储密钥密封给定字节载荷
    /// </summary>
    /// <param name="request">待密封载荷请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>可持久化保存的私有与公有密封块</returns>
    public static async Task<HostTpmSealResult> SealAsync(HostTpmSealRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var plaintext = Convert.FromBase64String(request.PlaintextBase64);
        if (plaintext.Length is 0 or > 128)
        {
            throw new HostBridgeException(400, "validation_failed", "TPM 密封载荷长度必须在 1 到 128 字节之间");
        }

        var devicePath = ResolveDevicePath();
        if (!File.Exists(devicePath))
        {
            throw new HostBridgeException(409, "tpm_unavailable", "当前主机未检测到可用的 TPM 2.0 设备");
        }

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var channel = new Tpm2DeviceChannel(devicePath);
            using (var session = channel.OpenSession())
            {
                uint primaryHandle = 0;
                try
                {
                    var createPrimaryCmd = Tpm2CommandCodec.BuildCreatePrimaryStorageKeyCommand();
                    var primaryResp = await Tpm2DeviceChannel.ExchangeAsync(session, createPrimaryCmd, ct).ConfigureAwait(false);
                    (primaryHandle, _) = Tpm2CommandCodec.ParseCreatePrimaryResponse(primaryResp);

                    var createCmd = Tpm2CommandCodec.BuildCreateSealedDataCommand(primaryHandle, plaintext);
                    var createResp = await Tpm2DeviceChannel.ExchangeAsync(session, createCmd, ct).ConfigureAwait(false);
                    var (privBlob, pubBlob) = Tpm2CommandCodec.ParseCreateResponse(createResp);

                    return new HostTpmSealResult(
                        Convert.ToBase64String(privBlob),
                        Convert.ToBase64String(pubBlob),
                        devicePath);
                }
                finally
                {
                    await Tpm2DeviceChannel.TryFlushHandleAsync(session, primaryHandle).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new HostBridgeException(409, "tpm_seal_failed", ex.Message);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            Gate.Release();
        }
    }

    /// <summary>
    /// 使用 TPM 2.0 Owner 主存储密钥解封此前密封的字节载荷
    /// </summary>
    /// <param name="request">密封私有与公有块</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>解封后的明文字节 Base64 响应</returns>
    public static async Task<HostTpmUnsealResult> UnsealAsync(HostTpmUnsealRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var privBlob = Convert.FromBase64String(request.PrivateBlobBase64);
        var pubBlob = Convert.FromBase64String(request.PublicBlobBase64);
        if (privBlob.Length == 0 || pubBlob.Length == 0)
        {
            throw new HostBridgeException(400, "validation_failed", "TPM 密封块不能为空");
        }

        var devicePath = ResolveDevicePath();
        if (!File.Exists(devicePath))
        {
            throw new HostBridgeException(409, "tpm_unavailable", "当前主机未检测到可用的 TPM 2.0 设备");
        }

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var channel = new Tpm2DeviceChannel(devicePath);
            using (var session = channel.OpenSession())
            {
                uint primaryHandle = 0;
                uint sealedHandle = 0;
                try
                {
                    var createPrimaryCmd = Tpm2CommandCodec.BuildCreatePrimaryStorageKeyCommand();
                    var primaryResp = await Tpm2DeviceChannel.ExchangeAsync(session, createPrimaryCmd, ct).ConfigureAwait(false);
                    (primaryHandle, _) = Tpm2CommandCodec.ParseCreatePrimaryResponse(primaryResp);

                    var loadCmd = Tpm2CommandCodec.BuildLoadCommand(primaryHandle, privBlob, pubBlob);
                    var loadResp = await Tpm2DeviceChannel.ExchangeAsync(session, loadCmd, ct).ConfigureAwait(false);
                    sealedHandle = Tpm2CommandCodec.ParseLoadResponse(loadResp);

                    byte[] authBytes = [];
                    byte[] unsealCmd;
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(request.AuthorizationBase64))
                        {
                            authBytes = Convert.FromBase64String(request.AuthorizationBase64);
                        }

                        unsealCmd = Tpm2CommandCodec.BuildUnsealCommand(sealedHandle, authBytes);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(authBytes);
                    }

                    var unsealResp = await Tpm2DeviceChannel.ExchangeAsync(session, unsealCmd, ct).ConfigureAwait(false);
                    var unsealed = Tpm2CommandCodec.ParseUnsealResponse(unsealResp);
                    try
                    {
                        return new HostTpmUnsealResult(Convert.ToBase64String(unsealed));
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(unsealed);
                    }
                }
                finally
                {
                    await Tpm2DeviceChannel.TryFlushHandleAsync(session, sealedHandle).ConfigureAwait(false);
                    await Tpm2DeviceChannel.TryFlushHandleAsync(session, primaryHandle).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new HostBridgeException(409, "tpm_unseal_failed", ex.Message);
        }
        finally
        {
            Gate.Release();
        }
    }
}
