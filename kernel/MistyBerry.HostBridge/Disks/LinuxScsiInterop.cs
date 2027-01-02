using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 通过 Linux SG_IO 执行受限的 SAT 命令
/// </summary>
internal static class LinuxScsiInterop
{
    /// <summary>
    /// 与内核对齐的Scsi命令头
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct SgIoHdrNative
    {
        /// <summary>
        /// 通用接口标识
        /// </summary>
        public int InterfaceId;

        /// <summary>
        /// 数据传输方向
        /// </summary>
        public int DxferDirection;

        /// <summary>
        /// 本次 SCSI 命令描述块的字节长度
        /// </summary>
        public byte CmdLen;

        /// <summary>
        /// 接收 SCSI 错误详情的感测缓冲区字节上限
        /// </summary>
        public byte MxSbLen;

        /// <summary>
        /// 分散缓冲区数量
        /// </summary>
        public ushort IovecCount;

        /// <summary>
        /// 本次 SCSI 数据传输的缓冲区长度
        /// </summary>
        public uint DxferLen;

        /// <summary>
        /// 指向请求期间有效的数据传输缓冲区
        /// </summary>
        public nint Dxferp;

        /// <summary>
        /// 指向请求期间有效的 SCSI 命令描述块
        /// </summary>
        public nint Cmdp;

        /// <summary>
        /// 指向内核回填设备错误详情的缓冲区
        /// </summary>
        public nint Sbp;

        /// <summary>
        /// 内核毫秒时限
        /// </summary>
        public uint Timeout;

        /// <summary>
        /// 传递给 SCSI 通用驱动的请求控制标志
        /// </summary>
        public uint Flags;

        /// <summary>
        /// 用于关联 SCSI 请求与完成结果的序号
        /// </summary>
        public int PackId;

        /// <summary>
        /// 调用方上下文
        /// </summary>
        public nint UsrPtr;

        /// <summary>
        /// 设备完成本次 SCSI 命令后返回的状态
        /// </summary>
        public byte Status;

        /// <summary>
        /// 屏蔽后的状态
        /// </summary>
        public byte MaskedStatus;

        /// <summary>
        /// 驱动返回的 SCSI 消息状态字节
        /// </summary>
        public byte MsgStatus;

        /// <summary>
        /// 实际感测长度
        /// </summary>
        public byte SbLenWr;

        /// <summary>
        /// 主机适配器状态
        /// </summary>
        public ushort HostStatus;

        /// <summary>
        /// 驱动完成状态
        /// </summary>
        public ushort DriverStatus;

        /// <summary>
        /// 未传输字节数
        /// </summary>
        public int Resid;

        /// <summary>
        /// 驱动记录的本次命令执行时长, 单位为毫秒
        /// </summary>
        public uint Duration;

        /// <summary>
        /// 传输结果标志
        /// </summary>
        public uint Info;
    }

    /// <summary>
    /// 通用 SCSI 请求号
    /// </summary>
    private const ulong SG_IO = 0x2285UL;

    /// <summary>
    /// 当前进程的原生命令头字节数
    /// </summary>
    internal static int StructSize => Marshal.SizeOf<SgIoHdrNative>();

    /// <summary>
    /// 无唤醒查询设备电源模式
    /// </summary>
    /// <param name="fd">块设备句柄</param>
    /// <param name="activeOrIdle">活跃或空闲时为真</param>
    /// <returns>成功取得寄存器时为真</returns>
    internal static bool TryCheckAtaPowerActiveOrIdle(SafeFileHandle fd, out bool activeOrIdle)
    {
        var ok = Execute(fd, 0xe5, 0, 0, [], out var registers);
        activeOrIdle = ok && registers.Count is not (0 or 0x40 or 0x41);
        return ok;
    }

    /// <summary>
    /// 读取 ATA 身份页
    /// </summary>
    /// <param name="fd">块设备句柄</param>
    /// <param name="buffer512">单扇区目标区</param>
    /// <returns>完整读取时为真</returns>
    internal static bool TryAtaIdentify(SafeFileHandle fd, Span<byte> buffer512) =>
        buffer512.Length == 512 && Execute(fd, 0xec, 0, 0, buffer512, out _);

    /// <summary>
    /// 读取 ATA 健康属性页
    /// </summary>
    /// <param name="fd">块设备句柄</param>
    /// <param name="buffer512">单扇区目标区</param>
    /// <returns>完整读取时为真</returns>
    internal static bool TryAtaSmartReadData(SafeFileHandle fd, Span<byte> buffer512) =>
        buffer512.Length == 512 && Execute(fd, 0xb0, 0xd0, 0, buffer512, out _);

    /// <summary>
    /// 读取 ATA 属性阈值页
    /// </summary>
    /// <param name="fd">块设备句柄</param>
    /// <param name="buffer512">单扇区目标区</param>
    /// <returns>完整读取时为真</returns>
    internal static bool TryAtaSmartReadThresholds(SafeFileHandle fd, Span<byte> buffer512) =>
        buffer512.Length == 512 && Execute(fd, 0xb0, 0xd1, 0, buffer512, out _);

    /// <summary>
    /// 校验返回的健康状态签名
    /// </summary>
    /// <param name="fd">块设备句柄</param>
    /// <param name="passed">设备未报告故障时为真</param>
    /// <returns>识别出有效签名时为真</returns>
    internal static bool TryAtaSmartReturnStatus(SafeFileHandle fd, out bool passed)
    {
        passed = false;
        if (!Execute(fd, 0xb0, 0xda, 0, [], out var registers))
        {
            return false;
        }

        passed = registers is { Mid: 0x4f, High: 0xc2 };
        return passed || registers is { Mid: 0xf4, High: 0x2c };
    }

    /// <summary>
    /// 仅允许非离线阻塞的短测, 长测或中止
    /// </summary>
    /// <param name="fd">块设备句柄</param>
    /// <param name="code">自检动作编号</param>
    /// <returns>设备接受命令时为真</returns>
    internal static bool TryAtaSmartSelfTest(SafeFileHandle fd, byte code) =>
        code is 1 or 2 or 127 && Execute(fd, 0xb0, 0xd4, code, [], out _);

    /// <summary>
    /// 构建十六字节透传命令并验证传输结果
    /// </summary>
    /// <param name="fd">块设备句柄</param>
    /// <param name="command">内部命令码</param>
    /// <param name="feature">功能寄存器</param>
    /// <param name="low">自检动作</param>
    /// <param name="data">单扇区或空缓冲区</param>
    /// <param name="registers">设备返回的低位寄存器</param>
    /// <returns>传输完整且无设备错误时为真</returns>
    private static unsafe bool Execute(
        SafeFileHandle fd, byte command, byte feature, byte low, Span<byte> data,
        out (byte Count, byte Mid, byte High) registers)
    {
        registers = default;
        if (!OperatingSystem.IsLinux() || StructSize != 88 || fd.IsInvalid || fd.IsClosed)
        {
            return false;
        }

        var needRegisters = command == 0xe5 || feature == 0xda;
        byte* cdb = stackalloc byte[16];
        byte* sense = stackalloc byte[64];
        new Span<byte>(cdb, 16).Clear();
        new Span<byte>(sense, 64).Clear();
        cdb[0] = 0x85;
        cdb[1] = data.IsEmpty ? (byte)6 : (byte)8;
        cdb[2] = needRegisters ? (byte)0x20 : data.IsEmpty ? (byte)0 : (byte)0x0e;
        cdb[4] = feature;
        cdb[6] = data.IsEmpty ? (byte)0 : (byte)1;
        cdb[8] = low;
        if (command == 0xb0)
        {
            cdb[10] = 0x4f;
            cdb[12] = 0xc2;
        }

        cdb[14] = command;
        fixed (byte* buffer = data)
        {
            var header = new SgIoHdrNative
            {
                InterfaceId = 'S',
                DxferDirection = data.IsEmpty ? -1 : -3,
                CmdLen = 16,
                MxSbLen = 64,
                DxferLen = (uint)data.Length,
                Dxferp = (nint)buffer,
                Cmdp = (nint)cdb,
                Sbp = (nint)sense,
                Timeout = 5000,
            };
            var rc = LinuxBlockDeviceInterop.NativeIoctlPointer(fd.DangerousGetHandle().ToInt32(), SG_IO, (nint)(&header));
            GC.KeepAlive(fd);
            if (rc < 0 && Marshal.GetLastPInvokeError() == 110 || header.HostStatus == 3 || header.DriverStatus == 6)
            {
                throw new TimeoutException();
            }

            if (rc != 0 || header.HostStatus != 0 || header.DriverStatus is not (0 or 8) ||
                header.Status is not (0 or 2) || header.Resid != 0 || header.MsgStatus != 0)
            {
                return false;
            }

            if (header.SbLenWr == 0)
            {
                return !needRegisters && header.Status == 0 && header.DriverStatus == 0 && (header.Info & 1) == 0;
            }

            return TryDecodeRegisters(new ReadOnlySpan<byte>(sense, Math.Min((int)header.SbLenWr, 64)), out registers);
        }
    }

    /// <summary>
    /// 遍历有界感测描述符并排除忙碌, 设备故障及命令错误
    /// </summary>
    /// <param name="sense">实际写入的感测数据</param>
    /// <param name="registers">扇区计数与地址签名</param>
    /// <returns>存在有效的当前命令返回描述符时为真</returns>
    internal static bool TryDecodeRegisters(ReadOnlySpan<byte> sense, out (byte Count, byte Mid, byte High) registers)
    {
        registers = default;
        if (sense.Length < 8 || sense[0] != 0x72 || (sense[1] & 15) > 1 || sense[2] != 0 || sense[3] is not (0 or 0x1d))
        {
            return false;
        }

        var end = Math.Min(sense.Length, 8 + sense[7]);
        for (var i = 8; i + 2 <= end; i += 2 + sense[i + 1])
        {
            if (sense[i] == 9 && sense[i + 1] >= 12 && i + 2 + sense[i + 1] <= end)
            {
                registers = (sense[i + 5], sense[i + 9], sense[i + 11]);
                return (sense[i + 13] & 0xa9) == 0;
            }
        }

        return false;
    }
}
