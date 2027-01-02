using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.HostBridge;

/// <summary>
/// 封装 Native AOT 兼容的 Linux libpam.so.0 系统密码认证与改密调用
/// </summary>
public static unsafe partial class LinuxPamInterop
{
    /// <summary>
    /// PAM 成功返回码
    /// </summary>
    private const int PamSuccess = 0;

    /// <summary>
    /// PAM 缓冲区分配失败返回码
    /// </summary>
    private const int PamBufErr = 5;

    /// <summary>
    /// PAM 会话回调错误返回码
    /// </summary>
    private const int PamConvErr = 19;

    /// <summary>
    /// PAM 关闭回显密码提示类型
    /// </summary>
    private const int PamPromptEchoOff = 1;

    /// <summary>
    /// PAM 开启回显输入提示类型
    /// </summary>
    private const int PamPromptEchoOn = 2;

    /// <summary>
    /// 拒绝空口令的 PAM 认证标志
    /// </summary>
    private const int PamDisallowNullAuthtok = 0x0001;

    /// <summary>
    /// 串行化进程内 PAM 会话的互斥锁
    /// </summary>
    private static readonly Lock PamGate = new();

    /// <summary>
    /// 检测当前运行环境是否可加载 Linux libpam.so.0
    /// </summary>
    /// <returns>支持时返回 true, 否则返回 false</returns>
    public static bool IsSupported()
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        if (NativeLibrary.TryLoad("libpam.so.0", out var handle))
        {
            NativeLibrary.Free(handle);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 通过 Linux PAM 验证指定宿主机用户的真实登录密码与账户有效性
    /// </summary>
    /// <param name="username">宿主机 Linux 用户名</param>
    /// <param name="password">用户输入的明文密码</param>
    /// <param name="serviceName">PAM 服务配置名, 默认 login</param>
    /// <returns>结构化认证结果</returns>
    public static HostOperationResult Authenticate(string username, string password, string serviceName = "login")
    {
        if (!LinuxPasswdReader.IsValidLinuxUsername(username))
        {
            return HostOperationResult.Fail("invalid_linux_username", "Linux 用户名格式无效");
        }

        if (string.IsNullOrEmpty(password) || password.Contains('\0', StringComparison.Ordinal))
        {
            return HostOperationResult.Fail("pam_auth_failed", "Linux 登录密码不能为空或包含非法字符");
        }

        if (!OperatingSystem.IsLinux())
        {
            return HostOperationResult.Fail("pam_unavailable", "当前操作系统不支持 Linux PAM 认证");
        }

        var effectiveService = string.IsNullOrWhiteSpace(serviceName) ? "login" : serviceName.Trim();
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        try
        {
            lock (PamGate)
            {
                fixed (byte* primaryPtr = passwordBytes)
                {
                    var secretCtx = new PamSecretContext
                    {
                        PrimaryPtr = primaryPtr,
                        PrimaryLen = passwordBytes.Length,
                        SecondaryPtr = null,
                        SecondaryLen = 0,
                    };
                    var conv = new PamConvNative
                    {
                        Conv = &OnPamConversation,
                        AppdataPtr = (IntPtr)(&secretCtx),
                    };

                    var pamHandle = IntPtr.Zero;
                    var lastStatus = PamSuccess;
                    try
                    {
                        lastStatus = NativePamStart(effectiveService, username, &conv, &pamHandle);
                        if (lastStatus != PamSuccess || pamHandle == IntPtr.Zero)
                        {
                            return HostOperationResult.Fail("pam_start_failed", DescribePamError(pamHandle, lastStatus));
                        }

                        lastStatus = NativePamAuthenticate(pamHandle, PamDisallowNullAuthtok);
                        if (lastStatus != PamSuccess)
                        {
                            return HostOperationResult.Fail("pam_auth_failed", DescribePamError(pamHandle, lastStatus));
                        }

                        lastStatus = NativePamAcctMgmt(pamHandle, 0);
                        if (lastStatus != PamSuccess)
                        {
                            return HostOperationResult.Fail("pam_account_denied", DescribePamError(pamHandle, lastStatus));
                        }

                        return HostOperationResult.Ok();
                    }
                    catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
                    {
                        return HostOperationResult.Fail("pam_unavailable", "未找到宿主机 libpam.so.0 动态库");
                    }
                    finally
                    {
                        if (pamHandle != IntPtr.Zero)
                        {
                            try
                            {
                                _ = NativePamEnd(pamHandle, lastStatus);
                            }
                            catch (DllNotFoundException)
                            {
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    /// <summary>
    /// 先校验用户当前真实 Linux 密码再通过 PAM 修改为新密码
    /// </summary>
    /// <param name="username">宿主机 Linux 用户名</param>
    /// <param name="currentPassword">当前登录密码</param>
    /// <param name="newPassword">待设置的新密码</param>
    /// <param name="serviceName">PAM 服务配置名, 默认 login</param>
    /// <returns>结构化改密结果</returns>
    public static HostOperationResult ChangePassword(
        string username,
        string currentPassword,
        string newPassword,
        string serviceName = "login")
    {
        if (!LinuxPasswdReader.IsValidLinuxUsername(username))
        {
            return HostOperationResult.Fail("invalid_linux_username", "Linux 用户名格式无效");
        }

        if (string.IsNullOrEmpty(currentPassword) || currentPassword.Contains('\0', StringComparison.Ordinal))
        {
            return HostOperationResult.Fail("pam_auth_failed", "当前密码不能为空或包含非法字符");
        }

        if (string.IsNullOrEmpty(newPassword) || newPassword.Contains('\0', StringComparison.Ordinal))
        {
            return HostOperationResult.Fail("pam_password_invalid", "新密码不能为空或包含非法字符");
        }

        if (!OperatingSystem.IsLinux())
        {
            return HostOperationResult.Fail("pam_unavailable", "当前操作系统不支持 Linux PAM 改密");
        }

        var verify = Authenticate(username, currentPassword, serviceName);
        if (!verify.Success)
        {
            return verify;
        }

        var effectiveService = string.IsNullOrWhiteSpace(serviceName) ? "login" : serviceName.Trim();
        var currentBytes = Encoding.UTF8.GetBytes(currentPassword);
        var newBytes = Encoding.UTF8.GetBytes(newPassword);
        try
        {
            lock (PamGate)
            {
                fixed (byte* primaryPtr = currentBytes)
                {
                    fixed (byte* secondaryPtr = newBytes)
                    {
                        var secretCtx = new PamSecretContext
                        {
                            PrimaryPtr = primaryPtr,
                            PrimaryLen = currentBytes.Length,
                            SecondaryPtr = secondaryPtr,
                            SecondaryLen = newBytes.Length,
                        };
                        var conv = new PamConvNative
                        {
                            Conv = &OnPamConversation,
                            AppdataPtr = (IntPtr)(&secretCtx),
                        };

                        var pamHandle = IntPtr.Zero;
                        var lastStatus = PamSuccess;
                        try
                        {
                            lastStatus = NativePamStart(effectiveService, username, &conv, &pamHandle);
                            if (lastStatus != PamSuccess || pamHandle == IntPtr.Zero)
                            {
                                return HostOperationResult.Fail("pam_start_failed", DescribePamError(pamHandle, lastStatus));
                            }

                            lastStatus = NativePamChAuthTok(pamHandle, 0);
                            if (lastStatus != PamSuccess)
                            {
                                return HostOperationResult.Fail("pam_chauthtok_failed", DescribePamError(pamHandle, lastStatus));
                            }

                            return HostOperationResult.Ok();
                        }
                        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
                        {
                            return HostOperationResult.Fail("pam_unavailable", "未找到宿主机 libpam.so.0 动态库");
                        }
                        finally
                        {
                            if (pamHandle != IntPtr.Zero)
                            {
                                try
                                {
                                    _ = NativePamEnd(pamHandle, lastStatus);
                                }
                                catch (DllNotFoundException)
                                {
                                }
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(currentBytes);
            CryptographicOperations.ZeroMemory(newBytes);
        }
    }

    /// <summary>
    /// 供 libpam 回调的 Native AOT 非托管会话函数
    /// </summary>
    /// <param name="numMsg">询问消息数量</param>
    /// <param name="msgArrayPtr">pam_message 指针数组地址</param>
    /// <param name="respArrayPtr">输出 pam_response 数组地址</param>
    /// <param name="appdataPtr">指向 PamSecretContext 的指针</param>
    /// <returns>PAM 会话状态码</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnPamConversation(int numMsg, IntPtr msgArrayPtr, IntPtr* respArrayPtr, IntPtr appdataPtr)
    {
        if (respArrayPtr == null)
        {
            return PamConvErr;
        }

        *respArrayPtr = IntPtr.Zero;
        if (numMsg <= 0 || numMsg > 64 || msgArrayPtr == IntPtr.Zero || appdataPtr == IntPtr.Zero)
        {
            return PamConvErr;
        }

        var context = (PamSecretContext*)appdataPtr;
        var messages = (PamMessageNative**)msgArrayPtr;
        var responseBytes = (nuint)sizeof(PamResponseNative);
        var responses = (PamResponseNative*)NativeCalloc((nuint)numMsg, responseBytes);
        if (responses == null)
        {
            return PamBufErr;
        }

        for (var i = 0; i < numMsg; i++)
        {
            var message = messages[i];
            if (message == null)
            {
                FreeResponses(responses, i);
                return PamConvErr;
            }

            if (message->MsgStyle is PamPromptEchoOff or PamPromptEchoOn)
            {
                var useSecondary = context->SecondaryPtr != null && !IsCurrentPasswordPrompt(message->Msg);
                var srcPtr = useSecondary ? context->SecondaryPtr : context->PrimaryPtr;
                var srcLen = useSecondary ? context->SecondaryLen : context->PrimaryLen;
                var buffer = (byte*)NativeCalloc((nuint)(srcLen + 1), 1);
                if (buffer == null)
                {
                    FreeResponses(responses, i);
                    return PamBufErr;
                }

                Buffer.MemoryCopy(srcPtr, buffer, srcLen, srcLen);
                responses[i].Resp = (IntPtr)buffer;
                responses[i].RespRetcode = 0;
            }
        }

        *respArrayPtr = (IntPtr)responses;
        return PamSuccess;
    }

    /// <summary>
    /// 根据 PAM 提示语判断是否为旧密码询问
    /// </summary>
    /// <param name="promptPtr">提示文本指针</param>
    /// <returns>旧密码提示返回 true</returns>
    private static bool IsCurrentPasswordPrompt(IntPtr promptPtr)
    {
        if (promptPtr == IntPtr.Zero)
        {
            return false;
        }

        var prompt = Marshal.PtrToStringUTF8(promptPtr) ?? string.Empty;
        return prompt.Contains("current", StringComparison.OrdinalIgnoreCase)
            || prompt.Contains("old", StringComparison.OrdinalIgnoreCase)
            || prompt.Contains("existing", StringComparison.OrdinalIgnoreCase)
            || prompt.Contains("当前", StringComparison.Ordinal)
            || prompt.Contains("旧", StringComparison.Ordinal);
    }

    /// <summary>
    /// 出错时清零并释放已分配的非托管响应缓冲区
    /// </summary>
    /// <param name="responses">响应数组指针</param>
    /// <param name="count">已初始化的元素数量</param>
    private static void FreeResponses(PamResponseNative* responses, int count)
    {
        for (var i = 0; i < count; i++)
        {
            if (responses[i].Resp != IntPtr.Zero)
            {
                var cursor = (byte*)responses[i].Resp;
                while (*cursor != 0)
                {
                    *cursor = 0;
                    cursor++;
                }

                NativeFree(responses[i].Resp);
            }
        }

        NativeFree((IntPtr)responses);
    }

    /// <summary>
    /// 读取 libpam 错误码对应的可读错误文本
    /// </summary>
    /// <param name="pamHandle">当前 PAM 会话句柄</param>
    /// <param name="status">PAM 错误码</param>
    /// <returns>可读错误说明</returns>
    private static string DescribePamError(IntPtr pamHandle, int status)
    {
        try
        {
            var ptr = NativePamStrError(pamHandle, status);
            var text = ptr != IntPtr.Zero ? Marshal.PtrToStringUTF8(ptr) : null;
            return string.IsNullOrWhiteSpace(text) ? $"PAM status {status}" : text.Trim();
        }
        catch (DllNotFoundException)
        {
            return $"PAM status {status}";
        }
    }

    /// <summary>
    /// 调用 libpam pam_start 初始化事务会话
    /// </summary>
    /// <param name="serviceName">PAM 服务名</param>
    /// <param name="user">目标用户名</param>
    /// <param name="pamConversation">对话回调结构指针</param>
    /// <param name="pamHandle">输出 PAM 事务句柄指针</param>
    /// <returns>PAM 状态码</returns>
    [DllImport("libpam.so.0", EntryPoint = "pam_start", ExactSpelling = true)]
    private static extern int NativePamStart(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string serviceName,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string user,
        PamConvNative* pamConversation,
        IntPtr* pamHandle);

    /// <summary>
    /// 调用 libpam pam_authenticate 执行口令认证
    /// </summary>
    /// <param name="pamHandle">PAM 事务句柄</param>
    /// <param name="flags">认证标志</param>
    /// <returns>PAM 状态码</returns>
    [DllImport("libpam.so.0", EntryPoint = "pam_authenticate", ExactSpelling = true)]
    private static extern int NativePamAuthenticate(IntPtr pamHandle, int flags);

    /// <summary>
    /// 调用 libpam pam_acct_mgmt 检查账户过期或访问限制状态
    /// </summary>
    /// <param name="pamHandle">PAM 事务句柄</param>
    /// <param name="flags">检查标志</param>
    /// <returns>PAM 状态码</returns>
    [DllImport("libpam.so.0", EntryPoint = "pam_acct_mgmt", ExactSpelling = true)]
    private static extern int NativePamAcctMgmt(IntPtr pamHandle, int flags);

    /// <summary>
    /// 调用 libpam pam_chauthtok 更新用户系统口令
    /// </summary>
    /// <param name="pamHandle">PAM 事务句柄</param>
    /// <param name="flags">改密标志</param>
    /// <returns>PAM 状态码</returns>
    [DllImport("libpam.so.0", EntryPoint = "pam_chauthtok", ExactSpelling = true)]
    private static extern int NativePamChAuthTok(IntPtr pamHandle, int flags);

    /// <summary>
    /// 调用 libpam pam_end 关闭并清理 PAM 会话
    /// </summary>
    /// <param name="pamHandle">PAM 事务句柄</param>
    /// <param name="pamStatus">最近一次状态码</param>
    /// <returns>PAM 状态码</returns>
    [DllImport("libpam.so.0", EntryPoint = "pam_end", ExactSpelling = true)]
    private static extern int NativePamEnd(IntPtr pamHandle, int pamStatus);

    /// <summary>
    /// 调用 libpam pam_strerror 获取状态码说明指针
    /// </summary>
    /// <param name="pamHandle">PAM 事务句柄</param>
    /// <param name="errnum">错误编号</param>
    /// <returns>静态错误文本指针</returns>
    [DllImport("libpam.so.0", EntryPoint = "pam_strerror", ExactSpelling = true)]
    private static extern IntPtr NativePamStrError(IntPtr pamHandle, int errnum);

    /// <summary>
    /// 调用 libc calloc 分配供 libpam 释放的清零缓冲区
    /// </summary>
    /// <param name="nmemb">元素个数</param>
    /// <param name="size">单个元素字节数</param>
    /// <returns>分配的指针</returns>
    [DllImport("libc.so.6", EntryPoint = "calloc", ExactSpelling = true)]
    private static extern IntPtr NativeCalloc(nuint nmemb, nuint size);

    /// <summary>
    /// 调用 libc free 释放由 calloc 分配的内存块
    /// </summary>
    /// <param name="ptr">待释放指针</param>
    [DllImport("libc.so.6", EntryPoint = "free", ExactSpelling = true)]
    private static extern void NativeFree(IntPtr ptr);

    /// <summary>
    /// 保存传入非托管回调的固定口令指针上下文
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PamSecretContext
    {
        /// <summary>
        /// 主密码或当前密码字节指针
        /// </summary>
        public byte* PrimaryPtr;

        /// <summary>
        /// 主密码或当前密码字节长度
        /// </summary>
        public int PrimaryLen;

        /// <summary>
        /// 改密新密码字节指针
        /// </summary>
        public byte* SecondaryPtr;

        /// <summary>
        /// 改密新密码字节长度
        /// </summary>
        public int SecondaryLen;
    }

    /// <summary>
    /// 传入 pam_start 的原生会话回调描述结构
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PamConvNative
    {
        /// <summary>
        /// 非托管会话回调函数指针
        /// </summary>
        public delegate* unmanaged[Cdecl]<int, IntPtr, IntPtr*, IntPtr, int> Conv;

        /// <summary>
        /// 应用附加数据指针
        /// </summary>
        public IntPtr AppdataPtr;
    }

    /// <summary>
    /// libpam 传入回调的单条提示消息原生结构
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PamMessageNative
    {
        /// <summary>
        /// 提示交互样式枚举值
        /// </summary>
        public int MsgStyle;

        /// <summary>
        /// UTF-8 提示字符串指针
        /// </summary>
        public IntPtr Msg;
    }

    /// <summary>
    /// 回填给 libpam 的单条应答原生结构
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PamResponseNative
    {
        /// <summary>
        /// 由 calloc 分配的以零结尾响应字符串指针
        /// </summary>
        public IntPtr Resp;

        /// <summary>
        /// PAM 保留返回码字段
        /// </summary>
        public int RespRetcode;
    }
}
