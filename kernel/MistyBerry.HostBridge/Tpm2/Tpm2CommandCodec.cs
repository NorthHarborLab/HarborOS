using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace MistyBerry.HostBridge.Tpm2;

/// <summary>
/// 实现符合 TCG TPM 2.0 规范的无反射命令帧构造与响应解包编解码器
/// </summary>
internal static class Tpm2CommandCodec
{
    /// <summary>
    /// TPM 无会话命令帧头部标记
    /// </summary>
    public const ushort TpmStNoSessions = 0x8001;

    /// <summary>
    /// TPM 带授权会话命令帧头部标记
    /// </summary>
    public const ushort TpmStSessions = 0x8002;

    /// <summary>
    /// TPM 所有者持久化主层级句柄
    /// </summary>
    public const uint TpmRhOwner = 0x40000001;

    /// <summary>
    /// TPM 明文密码授权保留会话句柄
    /// </summary>
    public const uint TpmRsPw = 0x40000009;

    /// <summary>
    /// TPM2_CreatePrimary 命令码
    /// </summary>
    public const uint TpmCcCreatePrimary = 0x00000131;

    /// <summary>
    /// TPM2_Create 命令码
    /// </summary>
    public const uint TpmCcCreate = 0x00000153;

    /// <summary>
    /// TPM2_Load 命令码
    /// </summary>
    public const uint TpmCcLoad = 0x00000157;

    /// <summary>
    /// TPM2_Unseal 命令码
    /// </summary>
    public const uint TpmCcUnseal = 0x0000015E;

    /// <summary>
    /// TPM2_FlushContext 命令码
    /// </summary>
    public const uint TpmCcFlushContext = 0x00000165;

    /// <summary>
    /// TPM2_GetCapability 命令码
    /// </summary>
    public const uint TpmCcGetCapability = 0x0000017A;

    /// <summary>
    /// TPM2_GetRandom 命令码
    /// </summary>
    public const uint TpmCcGetRandom = 0x0000017B;

    /// <summary>
    /// TPM 设备静态属性能力类别
    /// </summary>
    public const uint TpmCapTpmProperties = 0x00000006;

    /// <summary>
    /// TPM 厂商四字节标识属性号
    /// </summary>
    public const uint TpmPtManufacturer = 0x00000105;

    /// <summary>
    /// TPM 主固件版本号属性号
    /// </summary>
    public const uint TpmPtFirmwareVersion1 = 0x0000010B;

    /// <summary>
    /// AES 对称算法标识
    /// </summary>
    public const ushort TpmAlgAes = 0x0006;

    /// <summary>
    /// KeyedHash 密封数据对象类型标识
    /// </summary>
    public const ushort TpmAlgKeyedHash = 0x0008;

    /// <summary>
    /// SHA-256 哈希算法标识
    /// </summary>
    public const ushort TpmAlgSha256 = 0x000B;

    /// <summary>
    /// TPM 空算法占位标识
    /// </summary>
    public const ushort TpmAlgNull = 0x0010;

    /// <summary>
    /// 椭圆曲线 ECC 非对称算法标识
    /// </summary>
    public const ushort TpmAlgEcc = 0x0023;

    /// <summary>
    /// AES-CFB 分组密码模式标识
    /// </summary>
    public const ushort TpmAlgCfb = 0x0043;

    /// <summary>
    /// NIST P-256 曲线编号
    /// </summary>
    public const ushort TpmEccNistP256 = 0x0003;

    /// <summary>
    /// 存储父密钥对象属性标志位掩码
    /// </summary>
    private const uint PrimaryStorageAttributes = 0x00030472;

    /// <summary>
    /// 密封主数据对象属性标志位掩码
    /// </summary>
    private const uint SealedKeyAttributes = 0x00000052;

    /// <summary>
    /// 构造 TPM2_GetCapability 查询属性命令报文
    /// </summary>
    /// <param name="capability">能力类别常量</param>
    /// <param name="property">起始属性标识</param>
    /// <param name="propertyCount">请求属性条目数量</param>
    /// <returns>完整 TPM 2.0 请求字节帧</returns>
    public static byte[] BuildGetCapabilityCommand(uint capability, uint property, uint propertyCount)
    {
        var buffer = new List<byte>(32);
        WriteUInt32BigEndian(buffer, capability);
        WriteUInt32BigEndian(buffer, property);
        WriteUInt32BigEndian(buffer, propertyCount);
        return WrapCommandFrame(TpmStNoSessions, TpmCcGetCapability, buffer);
    }

    /// <summary>
    /// 解析 TPM2_GetCapability 属性列表响应
    /// </summary>
    /// <param name="response">TPM 2.0 响应字节帧</param>
    /// <returns>属性键到整型值的只读字典</returns>
    public static IReadOnlyDictionary<uint, uint> ParseGetCapabilityPropertiesResponse(ReadOnlySpan<byte> response)
    {
        var offset = ValidateResponseHeaderAndAdvance(response, out _, out _);
        _ = response[offset++];
        _ = ReadUInt32BigEndian(response, ref offset);
        var count = ReadUInt32BigEndian(response, ref offset);
        var result = new Dictionary<uint, uint>((int)Math.Min(count, 64));
        for (uint i = 0; i < count; i++)
        {
            var prop = ReadUInt32BigEndian(response, ref offset);
            var val = ReadUInt32BigEndian(response, ref offset);
            result[prop] = val;
        }

        return result;
    }

    /// <summary>
    /// 构造 TPM2_GetRandom 硬件随机数命令报文
    /// </summary>
    /// <param name="bytesRequested">请求随机字节数</param>
    /// <returns>完整 TPM 2.0 请求字节帧</returns>
    public static byte[] BuildGetRandomCommand(ushort bytesRequested)
    {
        var buffer = new List<byte>(16);
        WriteUInt16BigEndian(buffer, bytesRequested);
        return WrapCommandFrame(TpmStNoSessions, TpmCcGetRandom, buffer);
    }

    /// <summary>
    /// 解析 TPM2_GetRandom 返回的硬件随机字节
    /// </summary>
    /// <param name="response">TPM 2.0 响应字节帧</param>
    /// <returns>随机字节数组</returns>
    public static byte[] ParseGetRandomResponse(ReadOnlySpan<byte> response)
    {
        var offset = ValidateResponseHeaderAndAdvance(response, out _, out _);
        return ReadTpm2bBytes(response, ref offset);
    }

    /// <summary>
    /// 构造 TPM2_FlushContext 句柄释放命令报文
    /// </summary>
    /// <param name="handle">待释放的 TPM 瞬态或会话句柄</param>
    /// <returns>完整 TPM 2.0 请求字节帧</returns>
    public static byte[] BuildFlushContextCommand(uint handle)
    {
        var buffer = new List<byte>(16);
        WriteUInt32BigEndian(buffer, handle);
        return WrapCommandFrame(TpmStNoSessions, TpmCcFlushContext, buffer);
    }

    /// <summary>
    /// 验证无参数载荷响应头状态
    /// </summary>
    /// <param name="response">TPM 2.0 响应字节帧</param>
    public static void ParseEmptySuccessResponse(ReadOnlySpan<byte> response)
    {
        _ = ValidateResponseHeaderAndAdvance(response, out _, out _);
    }

    /// <summary>
    /// 构造 TPM2_CreatePrimary 命令在 Owner 层级生成 ECC P-256 主存储密钥
    /// </summary>
    /// <param name="primaryHierarchyHandle">主层级句柄</param>
    /// <returns>完整 TPM 2.0 请求字节帧</returns>
    public static byte[] BuildCreatePrimaryStorageKeyCommand(uint primaryHierarchyHandle = TpmRhOwner)
    {
        var buffer = new List<byte>(192);
        WriteUInt32BigEndian(buffer, primaryHierarchyHandle);
        WriteEmptyPasswordAuthArea(buffer);
        WriteTpm2bSensitiveCreate(buffer, ReadOnlySpan<byte>.Empty);

        var publicArea = BuildEccPublicArea(
            PrimaryStorageAttributes,
            TpmAlgAes,
            128,
            TpmAlgCfb,
            TpmAlgNull,
            TpmAlgNull,
            TpmEccNistP256);
        WriteTpm2bBytes(buffer, publicArea);
        WriteUInt16BigEndian(buffer, 0);
        WriteUInt32BigEndian(buffer, 0);

        return WrapCommandFrame(TpmStSessions, TpmCcCreatePrimary, buffer);
    }

    /// <summary>
    /// 解析 TPM2_CreatePrimary 返回句柄与公钥结构
    /// </summary>
    /// <param name="response">TPM 2.0 响应字节帧</param>
    /// <returns>瞬态主句柄与原始 TPM2B_PUBLIC 字节</returns>
    public static (uint ObjectHandle, byte[] OutPublicBytes) ParseCreatePrimaryResponse(ReadOnlySpan<byte> response)
    {
        var offset = ValidateResponseHeaderAndAdvance(response, out var tag, out _);
        var handle = ReadUInt32BigEndian(response, ref offset);
        if (tag == TpmStSessions)
        {
            _ = ReadUInt32BigEndian(response, ref offset);
        }

        var outPublic = ReadTpm2bBytes(response, ref offset);
        return (handle, outPublic);
    }

    /// <summary>
    /// 构造 TPM2_Create 命令将秘密字节密封至主存储父密钥下
    /// </summary>
    /// <param name="parentHandle">父存储密钥句柄</param>
    /// <param name="secretBytes">待密封的秘密字节</param>
    /// <param name="authorization">可选的密封对象授权值</param>
    /// <returns>完整 TPM 2.0 请求字节帧</returns>
    public static byte[] BuildCreateSealedDataCommand(
        uint parentHandle,
        ReadOnlySpan<byte> secretBytes,
        ReadOnlySpan<byte> authorization = default)
    {
        var buffer = new List<byte>(192);
        WriteUInt32BigEndian(buffer, parentHandle);
        WriteEmptyPasswordAuthArea(buffer);
        WriteTpm2bSensitiveCreate(buffer, secretBytes, authorization);

        var publicArea = new List<byte>(32);
        WriteUInt16BigEndian(publicArea, TpmAlgKeyedHash);
        WriteUInt16BigEndian(publicArea, TpmAlgSha256);
        WriteUInt32BigEndian(publicArea, authorization.IsEmpty ? SealedKeyAttributes : SealedKeyAttributes | 0x400u);
        WriteUInt16BigEndian(publicArea, 0);
        WriteUInt16BigEndian(publicArea, TpmAlgNull);
        WriteUInt16BigEndian(publicArea, 0);

        WriteTpm2bBytes(buffer, publicArea.ToArray());
        WriteUInt16BigEndian(buffer, 0);
        WriteUInt32BigEndian(buffer, 0);

        return WrapCommandFrame(TpmStSessions, TpmCcCreate, buffer);
    }

    /// <summary>
    /// 解析 TPM2_Create 输出的私有与公有 TPM2B 块
    /// </summary>
    /// <param name="response">TPM 2.0 响应字节帧</param>
    /// <returns>可持久化保存的 TPM2B_PRIVATE 与 TPM2B_PUBLIC 原始主体</returns>
    public static (byte[] PrivateBlob, byte[] PublicBlob) ParseCreateResponse(ReadOnlySpan<byte> response)
    {
        var offset = ValidateResponseHeaderAndAdvance(response, out var tag, out _);
        if (tag == TpmStSessions)
        {
            _ = ReadUInt32BigEndian(response, ref offset);
        }

        var outPrivate = ReadTpm2bBytes(response, ref offset);
        var outPublic = ReadTpm2bBytes(response, ref offset);
        return (outPrivate, outPublic);
    }

    /// <summary>
    /// 构造 TPM2_Load 命令加载持久化私有与公有密文块至瞬态句柄
    /// </summary>
    /// <param name="parentHandle">父存储密钥句柄</param>
    /// <param name="privateBlob">TPM2B_PRIVATE 内容字节</param>
    /// <param name="publicBlob">TPM2B_PUBLIC 内容字节</param>
    /// <returns>完整 TPM 2.0 请求字节帧</returns>
    public static byte[] BuildLoadCommand(
        uint parentHandle,
        ReadOnlySpan<byte> privateBlob,
        ReadOnlySpan<byte> publicBlob)
    {
        var buffer = new List<byte>(64 + privateBlob.Length + publicBlob.Length);
        WriteUInt32BigEndian(buffer, parentHandle);
        WriteEmptyPasswordAuthArea(buffer);
        WriteTpm2bBytes(buffer, privateBlob);
        WriteTpm2bBytes(buffer, publicBlob);
        return WrapCommandFrame(TpmStSessions, TpmCcLoad, buffer);
    }

    /// <summary>
    /// 解析 TPM2_Load 返回的对象瞬态句柄
    /// </summary>
    /// <param name="response">TPM 2.0 响应字节帧</param>
    /// <returns>已加载对象的 TPM 句柄</returns>
    public static uint ParseLoadResponse(ReadOnlySpan<byte> response)
    {
        var offset = ValidateResponseHeaderAndAdvance(response, out _, out _);
        return ReadUInt32BigEndian(response, ref offset);
    }

    /// <summary>
    /// 构造 TPM2_Unseal 命令解封已加载的密封数据对象
    /// </summary>
    /// <param name="itemHandle">密封对象句柄</param>
    /// <param name="authorization">可选的密封对象授权值</param>
    /// <returns>完整 TPM 2.0 请求字节帧</returns>
    public static byte[] BuildUnsealCommand(uint itemHandle, ReadOnlySpan<byte> authorization = default)
    {
        var buffer = new List<byte>(17 + authorization.Length);
        WriteUInt32BigEndian(buffer, itemHandle);
        WriteUInt32BigEndian(buffer, checked((uint)(9 + authorization.Length)));
        WriteUInt32BigEndian(buffer, TpmRsPw);
        WriteUInt16BigEndian(buffer, 0);
        buffer.Add(0);
        WriteTpm2bBytes(buffer, authorization);
        return WrapCommandFrame(TpmStSessions, TpmCcUnseal, buffer);
    }

    /// <summary>
    /// 解析 TPM2_Unseal 返回的明文密钥字节
    /// </summary>
    /// <param name="response">TPM 2.0 响应字节帧</param>
    /// <returns>解封后的明文字节</returns>
    public static byte[] ParseUnsealResponse(ReadOnlySpan<byte> response)
    {
        var offset = ValidateResponseHeaderAndAdvance(response, out var tag, out _);
        if (tag == TpmStSessions)
        {
            _ = ReadUInt32BigEndian(response, ref offset);
        }

        return ReadTpm2bBytes(response, ref offset);
    }

    /// <summary>
    /// 解析 4 字节 TPM 厂商标识为可读 ASCII 字符
    /// </summary>
    /// <param name="manufacturerCode">TPM_PT_MANUFACTURER 原始无符号整型</param>
    /// <returns>厂商文本标识</returns>
    public static string DecodeManufacturerText(uint manufacturerCode)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, manufacturerCode);
        Span<char> chars = stackalloc char[4];
        for (var i = 0; i < 4; i++)
        {
            var b = bytes[i];
            chars[i] = b is >= 0x20 and <= 0x7E ? (char)b : '.';
        }

        return new string(chars).TrimEnd();
    }

    /// <summary>
    /// 构建 TPMT_PUBLIC 中的 ECC 公钥模板字节
    /// </summary>
    /// <param name="attributes">对象属性标志掩码</param>
    /// <param name="symmetricAlg">对称父加密算法标识</param>
    /// <param name="symmetricBits">对称密钥比特位宽</param>
    /// <param name="symmetricMode">对称分块模式</param>
    /// <param name="schemeAlg">默认签名方案算法</param>
    /// <param name="schemeHashAlg">签名方案摘要哈希算法</param>
    /// <param name="curveId">椭圆曲线编号</param>
    /// <returns>编码后的 TPMT_PUBLIC 公钥结构字节数组</returns>
    private static byte[] BuildEccPublicArea(
        uint attributes,
        ushort symmetricAlg,
        ushort symmetricBits,
        ushort symmetricMode,
        ushort schemeAlg,
        ushort schemeHashAlg,
        ushort curveId)
    {
        var list = new List<byte>(64);
        WriteUInt16BigEndian(list, TpmAlgEcc);
        WriteUInt16BigEndian(list, TpmAlgSha256);
        WriteUInt32BigEndian(list, attributes);
        WriteUInt16BigEndian(list, 0);

        WriteUInt16BigEndian(list, symmetricAlg);
        if (symmetricAlg != TpmAlgNull)
        {
            WriteUInt16BigEndian(list, symmetricBits);
            WriteUInt16BigEndian(list, symmetricMode);
        }

        WriteUInt16BigEndian(list, schemeAlg);
        if (schemeAlg != TpmAlgNull)
        {
            WriteUInt16BigEndian(list, schemeHashAlg);
        }

        WriteUInt16BigEndian(list, curveId);
        WriteUInt16BigEndian(list, TpmAlgNull);
        WriteUInt16BigEndian(list, 0);
        WriteUInt16BigEndian(list, 0);
        return list.ToArray();
    }

    /// <summary>
    /// 写入完整 commandSize 并封装 TPM 命令头
    /// </summary>
    /// <param name="tag">TPM 会话标头</param>
    /// <param name="commandCode">命令编码</param>
    /// <param name="body">命令参数与句柄体</param>
    /// <returns>完整可发送字节帧</returns>
    private static byte[] WrapCommandFrame(ushort tag, uint commandCode, List<byte> body)
    {
        var totalLength = 10 + body.Count;
        var frame = new byte[totalLength];
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(0, 2), tag);
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(2, 4), (uint)totalLength);
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(6, 4), commandCode);
        body.CopyTo(frame, 10);
        CryptographicOperations.ZeroMemory(CollectionsMarshal.AsSpan(body));
        return frame;
    }

    /// <summary>
    /// 写入标准 TPM2_RS_PW 空口令授权会话区
    /// </summary>
    /// <param name="buffer">命令字节缓冲列表</param>
    private static void WriteEmptyPasswordAuthArea(List<byte> buffer)
    {
        WriteUInt32BigEndian(buffer, 9);
        WriteUInt32BigEndian(buffer, TpmRsPw);
        WriteUInt16BigEndian(buffer, 0);
        buffer.Add(0x01);
        WriteUInt16BigEndian(buffer, 0);
    }

    /// <summary>
    /// 写入 TPM2B_SENSITIVE_CREATE 结构
    /// </summary>
    /// <param name="buffer">命令字节缓冲列表</param>
    /// <param name="sensitiveData">可选密封秘密载荷</param>
    /// <param name="authorization">可选密封对象授权值</param>
    private static void WriteTpm2bSensitiveCreate(
        List<byte> buffer,
        ReadOnlySpan<byte> sensitiveData,
        ReadOnlySpan<byte> authorization = default)
    {
        var innerLength = 2 + authorization.Length + 2 + sensitiveData.Length;
        WriteUInt16BigEndian(buffer, (ushort)innerLength);
        WriteTpm2bBytes(buffer, authorization);
        WriteTpm2bBytes(buffer, sensitiveData);
    }

    /// <summary>
    /// 校验 TPM 响应头部长度与错误码并返回主体起始偏移量
    /// </summary>
    /// <param name="response">原始 TPM 响应帧</param>
    /// <param name="tag">输出的响应标头</param>
    /// <param name="responseSize">输出的声明长度</param>
    /// <returns>正文载荷起始字节偏移</returns>
    private static int ValidateResponseHeaderAndAdvance(
        ReadOnlySpan<byte> response,
        out ushort tag,
        out uint responseSize)
    {
        if (response.Length < 10)
        {
            throw new CryptographicException($"TPM 2.0 响应帧长度不足: {response.Length} 字节");
        }

        tag = BinaryPrimitives.ReadUInt16BigEndian(response.Slice(0, 2));
        responseSize = BinaryPrimitives.ReadUInt32BigEndian(response.Slice(2, 4));
        var responseCode = BinaryPrimitives.ReadUInt32BigEndian(response.Slice(6, 4));

        if (response.Length < responseSize)
        {
            throw new CryptographicException($"TPM 2.0 响应帧截断, 期望 {responseSize} 字节, 实际 {response.Length} 字节");
        }

        if (responseCode != 0)
        {
            throw new CryptographicException($"TPM 2.0 命令执行失败, TPM_RC = 0x{responseCode:X8}");
        }

        return 10;
    }

    /// <summary>
    /// 写入大端序无符号 16 位整数
    /// </summary>
    /// <param name="buffer">字节缓冲列表</param>
    /// <param name="value">整型数值</param>
    private static void WriteUInt16BigEndian(List<byte> buffer, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        buffer.Add(bytes[0]);
        buffer.Add(bytes[1]);
    }

    /// <summary>
    /// 写入大端序无符号 32 位整数
    /// </summary>
    /// <param name="buffer">字节缓冲列表</param>
    /// <param name="value">整型数值</param>
    private static void WriteUInt32BigEndian(List<byte> buffer, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        buffer.Add(bytes[0]);
        buffer.Add(bytes[1]);
        buffer.Add(bytes[2]);
        buffer.Add(bytes[3]);
    }

    /// <summary>
    /// 写入两字节长度前缀的 TPM2B 缓冲块
    /// </summary>
    /// <param name="buffer">目标列表</param>
    /// <param name="data">待写入数据</param>
    private static void WriteTpm2bBytes(List<byte> buffer, ReadOnlySpan<byte> data)
    {
        WriteUInt16BigEndian(buffer, (ushort)data.Length);
        for (var i = 0; i < data.Length; i++)
        {
            buffer.Add(data[i]);
        }
    }

    /// <summary>
    /// 读取大端序 16 位无符号整数并前移偏移
    /// </summary>
    /// <param name="span">源数据切片</param>
    /// <param name="offset">当前读取位置</param>
    /// <returns>读取结果</returns>
    private static ushort ReadUInt16BigEndian(ReadOnlySpan<byte> span, ref int offset)
    {
        var value = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(offset, 2));
        offset += 2;
        return value;
    }

    /// <summary>
    /// 读取大端序 32 位无符号整数并前移偏移
    /// </summary>
    /// <param name="span">源数据切片</param>
    /// <param name="offset">当前读取位置</param>
    /// <returns>读取结果</returns>
    private static uint ReadUInt32BigEndian(ReadOnlySpan<byte> span, ref int offset)
    {
        var value = BinaryPrimitives.ReadUInt32BigEndian(span.Slice(offset, 4));
        offset += 4;
        return value;
    }

    /// <summary>
    /// 读取 TPM2B 两字节长度前缀块并前移偏移
    /// </summary>
    /// <param name="span">源数据切片</param>
    /// <param name="offset">当前读取位置</param>
    /// <returns>提取的原始字节数组</returns>
    private static byte[] ReadTpm2bBytes(ReadOnlySpan<byte> span, ref int offset)
    {
        var size = ReadUInt16BigEndian(span, ref offset);
        var slice = span.Slice(offset, size).ToArray();
        offset += size;
        return slice;
    }
}
