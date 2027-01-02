using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static MistyBerry.HostBridge.HostPtyWireProtocol;

namespace MistyBerry.HostBridge;

/// <summary>
/// 在独立工作进程中完成降权, 终端分配, memfd 凭据注入与双向帧传输
/// </summary>
public static class HostPtyWorkerRunner
{
    /// <summary>
    /// 命令行参数中引用匿名内存私钥描述符路径的占位符
    /// </summary>
    public const string SshKeyMemFdPlaceholder = "__MISTYBERRY_SSH_KEY_MEMFD__";

    /// <summary>
    /// 解析工作模式并将生命周期限制在单次终端会话内
    /// </summary>
    /// <param name="args">代理命令行参数</param>
    /// <returns>工作进程退出码</returns>
    public static async Task<int> RunAsync(string[] args)
    {
        if (args is ["--pty-worker", "--exec", var slave, _, ..])
        {
            try
            {
                LinuxPtyInterop.AttachCurrentProcessToSlaveControllingTty(slave);
                LinuxPtyInterop.Execute(args[3..]);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
            }
            return 127;
        }

        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        try
        {
            var first = await ReadFrameAsync(input);
            if (first is not { FrameType: FrameBootstrap } ||
                JsonSerializer.Deserialize(first.Value.Payload, HostBridgeJsonContext.Default.HostPtyStartPayload) is not { } start)
            {
                throw new InvalidDataException("终端启动参数缺失");
            }

            CryptographicOperations.ZeroMemory(first.Value.Payload);

            var user = new LinuxPasswdReader(shadowPath: null).FindByUid(start.Uid)
                ?? throw new InvalidDataException("终端用户不存在");
            var current = LinuxPeerCredentials.GetCurrentEffectiveUid();
            if (current == 0)
            {
                LinuxPtyInterop.DropPrivileges(user);
            }
            else if (current != user.Uid)
            {
                throw new UnauthorizedAccessException("终端用户不匹配");
            }

            var shell = start.Shell ?? user.Shell;
            if (!Path.IsPathFullyQualified(shell) || !File.Exists(shell) || shell.Contains('\0') ||
                LinuxFileNode.Access(shell, 1) != 0 || start.WorkingDirectory?.Contains('\0') == true ||
                start.Arguments?.Any(arg => arg == null || arg.Contains('\0')) == true)
            {
                throw new InvalidDataException("终端程序或参数无效");
            }
            var pty = LinuxPtyInterop.OpenMasterPty(start.Cols, start.Rows);
            try
            {
                await RunTerminalAsync(input, output, pty, start, user, shell);
            }
            finally
            {
                LinuxPtyInterop.SafeCloseFd(pty.MasterFd);
            }
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                await WriteFrameAsync(output, FrameError, Encoding.UTF8.GetBytes(ex.Message));
            }
            catch (IOException)
            {
            }
            return 1;
        }
    }

    /// <summary>
    /// 启动会话首进程, 注入匿名 memfd 私钥并在无回显提示时单次写入凭据
    /// </summary>
    /// <param name="input">控制输入</param>
    /// <param name="output">控制输出</param>
    /// <param name="pty">已分配终端</param>
    /// <param name="start">启动参数</param>
    /// <param name="user">目标账户</param>
    /// <param name="shell">交互程序路径</param>
    /// <returns>终端生命周期任务</returns>
    private static async Task RunTerminalAsync(Stream input, Stream output, AllocatedLinuxPty pty,
        HostPtyStartPayload start, HostLinuxUserRecord user, string shell)
    {
        var keyMemFd = -1;
        byte[]? oneTimeSecretBytes = null;
        try
        {
            if (!string.IsNullOrEmpty(start.SshPrivateKeyPem))
            {
                var normalizedPem = start.SshPrivateKeyPem.EndsWith('\n')
                    ? start.SshPrivateKeyPem
                    : start.SshPrivateKeyPem + "\n";
                var pemBytes = Encoding.UTF8.GetBytes(normalizedPem);
                try
                {
                    keyMemFd = LinuxPtyInterop.CreateSecretMemFd("mistyberry_ssh_key", pemBytes);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(pemBytes);
                }
            }

            if (!string.IsNullOrEmpty(start.OneTimePromptSecret))
            {
                oneTimeSecretBytes = Encoding.UTF8.GetBytes(start.OneTimePromptSecret);
            }

            var info = HostPtySession.WorkerInfo();
            info.WorkingDirectory = start.WorkingDirectory ?? user.HomeDirectory;
            info.RedirectStandardError = true;
            info.ArgumentList.Add("--exec");
            info.ArgumentList.Add(pty.SlavePath);
            info.ArgumentList.Add(shell);
            var selfPid = Environment.ProcessId;
            foreach (var arg in start.Arguments ?? [])
            {
                if (arg == SshKeyMemFdPlaceholder && keyMemFd >= 0)
                {
                    info.ArgumentList.Add($"/proc/{selfPid}/fd/{keyMemFd}");
                }
                else
                {
                    info.ArgumentList.Add(arg);
                }
            }

            info.Environment["HOME"] = user.HomeDirectory;
            info.Environment["SHELL"] = shell;
            info.Environment["USER"] = info.Environment["LOGNAME"] = user.Username;
            info.Environment["TERM"] = "xterm-256color";
            using var child = Process.Start(info) ?? throw new IOException("无法启动终端");
            try
            {
                // 从端绑定会关闭原错误管道, 绑定前的失败仍可传回
                var error = await child.StandardError.ReadToEndAsync();
                if (error.Length != 0 || !LinuxPtyInterop.TryGetWindowSize(pty.MasterFd, out var cols, out var rows))
                {
                    throw new IOException(error.Length == 0 ? "终端窗口不可用" : error);
                }
                await WriteFrameAsync(output, FrameReady, EncodeReadyPayload(child.Id, cols, rows, pty.SlavePath));
                var controls = Task.Run(() => ReceiveAsync(input, pty.MasterFd));
                var pump = Task.Run(async () =>
                {
                    var buffer = new byte[16384];
                    var promptTail = new StringBuilder(256);
                    var secretConsumed = oneTimeSecretBytes is null;
                    int count;
                    while ((count = LinuxPtyInterop.ReadFd(pty.MasterFd, buffer)) > 0)
                    {
                        if (!secretConsumed && oneTimeSecretBytes is not null)
                        {
                            var snippet = Encoding.UTF8.GetString(buffer, 0, count);
                            promptTail.Append(snippet);
                            if (promptTail.Length > 256)
                            {
                                promptTail.Remove(0, promptTail.Length - 256);
                            }

                            var tailText = promptTail.ToString();
                            if (LooksLikePasswordOrPassphrasePrompt(tailText) &&
                                LinuxPtyInterop.IsEchoDisabled(pty.MasterFd))
                            {
                                secretConsumed = true;
                                try
                                {
                                    LinuxPtyInterop.WriteAllFd(pty.MasterFd, oneTimeSecretBytes);
                                    LinuxPtyInterop.WriteAllFd(pty.MasterFd, "\n"u8);
                                }
                                finally
                                {
                                    CryptographicOperations.ZeroMemory(oneTimeSecretBytes);
                                    oneTimeSecretBytes = null;
                                    promptTail.Clear();
                                }
                            }
                        }

                        await WriteFrameAsync(output, FrameOutputData, buffer.AsMemory(0, count));
                    }
                });
                var exited = child.WaitForExitAsync();
                var completed = await Task.WhenAny(controls, pump, exited);
                await completed;
                if (completed == controls || completed == pump && !child.WaitForExit(300))
                {
                    Stop(child);
                }
                await exited;
                await pump.WaitAsync(TimeSpan.FromSeconds(2));
                var code = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(code, child.ExitCode);
                await WriteFrameAsync(output, FrameExited, code);
            }
            finally
            {
                Stop(child);
            }
        }
        finally
        {
            if (oneTimeSecretBytes is not null)
            {
                CryptographicOperations.ZeroMemory(oneTimeSecretBytes);
            }

            LinuxPtyInterop.SafeCloseFd(keyMemFd);
        }
    }

    /// <summary>
    /// 识别 OpenSSH 无回显密码或私钥口令提示文本
    /// </summary>
    /// <param name="tailText">近期终端输出尾段</param>
    /// <returns>匹配提示模式时返回 true</returns>
    private static bool LooksLikePasswordOrPassphrasePrompt(string tailText) =>
        tailText.Contains("password:", StringComparison.OrdinalIgnoreCase) ||
        tailText.Contains("passphrase", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 断开控制连接时挂断终端并回收未响应的进程
    /// </summary>
    /// <param name="child">终端会话首进程</param>
    private static void Stop(Process child)
    {
        if (!child.HasExited)
        {
            LinuxPtyInterop.SendSignalToProcessGroup(child.Id, 1);
            if (!child.WaitForExit(500))
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit();
            }
        }
    }

    /// <summary>
    /// 将输入和窗口帧写入主端, 在终止或断开时返回
    /// </summary>
    /// <param name="input">控制输入</param>
    /// <param name="fd">终端主端描述符</param>
    /// <returns>接收任务</returns>
    private static async Task ReceiveAsync(Stream input, int fd)
    {
        while (await ReadFrameAsync(input) is { } frame)
        {
            switch (frame.FrameType)
            {
                case FrameInputData:
                    LinuxPtyInterop.WriteAllFd(fd, frame.Payload);
                    break;
                case FrameResize when frame.Payload.Length == 4:
                    var (cols, rows) = DecodeResizePayload(frame.Payload);
                    LinuxPtyInterop.SetWindowSize(fd, cols, rows);
                    break;
                case FrameTerminate:
                    return;
                default:
                    throw new InvalidDataException("无效的终端控制帧");
            }
        }
    }
}
