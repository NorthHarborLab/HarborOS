using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 仅提交控制器识别, 健康日志和受限自检命令
/// </summary>
internal static class LinuxNvmeInterop
{
    /// <summary>
    /// 与内核对齐的Nvme命令头
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct NvmePassthruCmd
    {
        /// <summary>
        /// 管理命令操作码
        /// </summary>
        public byte Opcode;

        /// <summary>
        /// 传递给 NVMe 控制器的命令控制标志
        /// </summary>
        public byte Flags;

        /// <summary>
        /// 保留字段置零
        /// </summary>
        public ushort Rsvd1;

        /// <summary>
        /// 命名空间编号
        /// </summary>
        public uint Nsid;

        /// <summary>
        /// 原样传递给控制器的 NVMe 命令字 CDW2
        /// </summary>
        public uint Cdw2;

        /// <summary>
        /// 原样传递给控制器的 NVMe 命令字 CDW3
        /// </summary>
        public uint Cdw3;

        /// <summary>
        /// 指向本次 NVMe 请求元数据缓冲区的原生地址
        /// </summary>
        public ulong Metadata;

        /// <summary>
        /// 固定的数据缓冲区地址
        /// </summary>
        public ulong Addr;

        /// <summary>
        /// 元数据字节数
        /// </summary>
        public uint MetadataLen;

        /// <summary>
        /// 数据传输字节数
        /// </summary>
        public uint DataLen;

        /// <summary>
        /// 日志页或操作选择字
        /// </summary>
        public uint Cdw10;

        /// <summary>
        /// 第十一命令字
        /// </summary>
        public uint Cdw11;

        /// <summary>
        /// 第十二命令字
        /// </summary>
        public uint Cdw12;

        /// <summary>
        /// 第十三命令字
        /// </summary>
        public uint Cdw13;

        /// <summary>
        /// 第十四命令字
        /// </summary>
        public uint Cdw14;

        /// <summary>
        /// 第十五命令字
        /// </summary>
        public uint Cdw15;

        /// <summary>
        /// 内核命令超时毫秒数
        /// </summary>
        public uint TimeoutMs;

        /// <summary>
        /// 控制器返回的命令结果
        /// </summary>
        public uint Result;
    }

    /// <summary>
    /// 内核管理命令请求号
    /// </summary>
    private const ulong NVME_IOCTL_ADMIN_CMD = 0xC0484E41UL;

    /// <summary>
    /// 读取控制器身份页
    /// </summary>
    /// <param name="fd">块设备句柄</param>
    /// <param name="buffer4096">身份页目标区</param>
    /// <param name="nvmeStatus">负错误号或控制器状态</param>
    /// <param name="timeoutMs">毫秒时限</param>
    /// <returns>控制器成功完成时为真</returns>
    internal static bool TryIdentifyController(SafeFileHandle fd, Span<byte> buffer4096, out int nvmeStatus, int timeoutMs = 5000)
    {
        nvmeStatus = -22;
        return buffer4096.Length == 4096 &&
               Submit(fd, new() { Opcode = 0x06, Cdw10 = 1 }, buffer4096, timeoutMs, out nvmeStatus);
    }

    /// <summary>
    /// 读取指定命名空间或全控制器的健康日志
    /// </summary>
    /// <param name="fd">块设备句柄</param>
    /// <param name="nsid">命名空间编号或全一值</param>
    /// <param name="buffer512">日志目标区</param>
    /// <param name="nvmeStatus">负错误号或控制器状态</param>
    /// <param name="timeoutMs">毫秒时限</param>
    /// <returns>健康日志读取成功时为真</returns>
    internal static bool TryReadSmartHealthLog(
        SafeFileHandle fd, uint nsid, Span<byte> buffer512, out int nvmeStatus, int timeoutMs = 5000)
    {
        nvmeStatus = -22;
        return buffer512.Length == 512 && Submit(fd, new()
        {
            Opcode = 0x02,
            Nsid = nsid,
            Cdw10 = 0x02 | (((512 / 4) - 1) << 16),
        }, buffer512, timeoutMs, out nvmeStatus);
    }

    /// <summary>
    /// 请求全控制器短测, 长测或中止
    /// </summary>
    /// <param name="fd">块设备句柄</param>
    /// <param name="selfTestCode">自检动作白名单值</param>
    /// <param name="nvmeStatus">负错误号或控制器状态</param>
    /// <param name="timeoutMs">毫秒时限</param>
    /// <returns>自检命令被接受时为真</returns>
    internal static bool TryStartSelfTest(SafeFileHandle fd, uint selfTestCode, out int nvmeStatus, int timeoutMs = 5000)
    {
        nvmeStatus = -22;
        return selfTestCode is 1 or 2 or 15 &&
               Submit(fd, new() { Opcode = 0x14, Nsid = uint.MaxValue, Cdw10 = selfTestCode }, [], timeoutMs, out nvmeStatus);
    }

    /// <summary>
    /// 固定数据地址并区分系统错误和设备完成状态
    /// </summary>
    /// <param name="fd">块设备句柄</param>
    /// <param name="cmd">内部构造的命令</param>
    /// <param name="buffer">数据页</param>
    /// <param name="timeoutMs">毫秒时限</param>
    /// <param name="status">负错误号或控制器状态</param>
    /// <returns>仅零状态为真</returns>
    private static unsafe bool Submit(SafeFileHandle fd, NvmePassthruCmd cmd, Span<byte> buffer, int timeoutMs, out int status)
    {
        status = -22;
        if (!OperatingSystem.IsLinux() || !Environment.Is64BitProcess || fd.IsInvalid || fd.IsClosed || timeoutMs <= 0)
        {
            return false;
        }

        fixed (byte* data = buffer)
        {
            cmd.Addr = (ulong)data;
            cmd.DataLen = (uint)buffer.Length;
            cmd.TimeoutMs = (uint)timeoutMs;
            var rc = LinuxBlockDeviceInterop.NativeIoctlPointer(fd.DangerousGetHandle().ToInt32(), NVME_IOCTL_ADMIN_CMD, (nint)(&cmd));
            status = rc < 0 ? -Marshal.GetLastPInvokeError() : rc;
            GC.KeepAlive(fd);
            return rc == 0;
        }
    }
}
