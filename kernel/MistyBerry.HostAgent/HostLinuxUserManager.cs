using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MistyBerry.HostBridge;

namespace MistyBerry.HostAgent;

/// <summary>
/// 在 root 特权下通过无 Shell 参数列表安全执行 Linux 账户创建, 属性更新, 密码设置与锁定操作
/// </summary>
internal static class HostLinuxUserManager
{
    /// <summary>
    /// 校验绝对路径不含控制字符与冒号分隔符
    /// </summary>
    /// <param name="value">待校验路径</param>
    /// <returns>安全返回 true</returns>
    private static bool IsSafePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512 || !value.StartsWith('/'))
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (ch < 0x20 || ch == 0x7f || ch == ':')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 校验 GECOS 备注字段不含冒号与控制字符
    /// </summary>
    /// <param name="value">备注文本</param>
    /// <returns>安全返回 true</returns>
    private static bool IsSafeGecos(string? value)
    {
        if (value is null)
        {
            return true;
        }

        if (value.Length > 256)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (ch < 0x20 || ch == 0x7f || ch == ':')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 创建真实宿主机 Linux 用户并可选写入初始密码
    /// </summary>
    /// <param name="request">创建请求参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>结构化执行结果</returns>
    internal static async Task<HostOperationResult> CreateUserAsync(CreateLinuxUserRequest request, CancellationToken ct)
    {
        if (!LinuxPasswdReader.IsValidLinuxUsername(request.Username))
        {
            return HostOperationResult.Fail("invalid_linux_username", "Linux 用户名不符合 POSIX 安全规范");
        }

        if (LinuxPeerCredentials.GetCurrentEffectiveUid() != 0)
        {
            return HostOperationResult.Fail("host_agent_required", "创建宿主机 Linux 用户需要 root 特权守护进程 MistyBerry.HostAgent");
        }

        var username = request.Username.Trim();
        var home = string.IsNullOrWhiteSpace(request.HomeDirectory) ? $"/home/{username}" : request.HomeDirectory.Trim();
        if (!IsSafePath(home) || home is "/" or "/proc" or "/sys" or "/dev")
        {
            return HostOperationResult.Fail("invalid_home_directory", "用户主目录路径无效或处于禁止范围");
        }

        var shell = string.IsNullOrWhiteSpace(request.Shell) ? "/bin/bash" : request.Shell.Trim();
        if (!IsSafePath(shell))
        {
            return HostOperationResult.Fail("invalid_login_shell", "登录 Shell 路径格式无效");
        }

        if (!IsSafeGecos(request.Gecos))
        {
            return HostOperationResult.Fail("invalid_gecos", "备注字段不能包含冒号或换行控制字符");
        }

        var args = new List<string> { request.CreateHome ? "-m" : "-M", "-d", home, "-s", shell };
        if (!string.IsNullOrWhiteSpace(request.Gecos))
        {
            args.Add("-c");
            args.Add(request.Gecos.Trim());
        }

        if (request.SupplementaryGroups is { Length: > 0 })
        {
            var groups = new List<string>();
            foreach (var group in request.SupplementaryGroups)
            {
                if (!LinuxPasswdReader.IsValidLinuxUsername(group))
                {
                    return HostOperationResult.Fail("invalid_linux_group", $"附加用户组名称非法: {group}");
                }

                groups.Add(group.Trim());
            }

            args.Add("-G");
            args.Add(string.Join(',', groups));
        }

        args.Add(username);
        var result = await HostCommandRunner.RunAsync("useradd", args.ToArray(), ct).ConfigureAwait(false);
        if (!result.Ok)
        {
            return HostOperationResult.Fail("linux_user_create_failed", string.IsNullOrWhiteSpace(result.Output) ? $"useradd exited with code {result.ExitCode}" : result.Output.Trim());
        }

        if (!string.IsNullOrEmpty(request.Password))
        {
            return await SetPasswordAsync(username, request.Password, ct).ConfigureAwait(false);
        }

        return HostOperationResult.Ok();
    }

    /// <summary>
    /// 更新既有宿主机 Linux 用户的 Shell, 主目录或备注信息
    /// </summary>
    /// <param name="request">更新请求参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>结构化执行结果</returns>
    internal static async Task<HostOperationResult> UpdateUserAsync(UpdateLinuxUserRequest request, CancellationToken ct)
    {
        if (!LinuxPasswdReader.IsValidLinuxUsername(request.Username))
        {
            return HostOperationResult.Fail("invalid_linux_username", "Linux 用户名不符合 POSIX 安全规范");
        }

        if (LinuxPeerCredentials.GetCurrentEffectiveUid() != 0)
        {
            return HostOperationResult.Fail("host_agent_required", "修改宿主机 Linux 用户属性需要 root 特权守护进程 MistyBerry.HostAgent");
        }

        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.Shell))
        {
            var shell = request.Shell.Trim();
            if (!IsSafePath(shell))
            {
                return HostOperationResult.Fail("invalid_login_shell", "登录 Shell 路径格式无效");
            }

            args.Add("-s");
            args.Add(shell);
        }

        if (!string.IsNullOrWhiteSpace(request.HomeDirectory))
        {
            var home = request.HomeDirectory.Trim();
            if (!IsSafePath(home) || home is "/" or "/proc" or "/sys" or "/dev")
            {
                return HostOperationResult.Fail("invalid_home_directory", "主目录路径无效或处于禁止范围");
            }

            args.Add("-d");
            args.Add(home);
            if (request.MoveHome)
            {
                args.Add("-m");
            }
        }

        if (request.Gecos is not null)
        {
            if (!IsSafeGecos(request.Gecos))
            {
                return HostOperationResult.Fail("invalid_gecos", "备注字段不能包含冒号或换行控制字符");
            }

            args.Add("-c");
            args.Add(request.Gecos.Trim());
        }

        if (args.Count == 0)
        {
            return HostOperationResult.Ok();
        }

        args.Add(request.Username.Trim());
        var result = await HostCommandRunner.RunAsync("usermod", args.ToArray(), ct).ConfigureAwait(false);
        if (!result.Ok)
        {
            return HostOperationResult.Fail("linux_user_update_failed", string.IsNullOrWhiteSpace(result.Output) ? $"usermod exited with code {result.ExitCode}" : result.Output.Trim());
        }

        return HostOperationResult.Ok();
    }

    /// <summary>
    /// 通过 chpasswd 标准输入管道重置宿主机 Linux 用户密码并立即清零内存缓冲
    /// </summary>
    /// <param name="username">目标 Linux 用户名</param>
    /// <param name="newPassword">新密码明文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>结构化执行结果</returns>
    internal static async Task<HostOperationResult> SetPasswordAsync(string username, string newPassword, CancellationToken ct)
    {
        if (!LinuxPasswdReader.IsValidLinuxUsername(username))
        {
            return HostOperationResult.Fail("invalid_linux_username", "Linux 用户名不符合 POSIX 安全规范");
        }

        if (string.IsNullOrEmpty(newPassword)
            || newPassword.Contains('\0', StringComparison.Ordinal)
            || newPassword.Contains('\n', StringComparison.Ordinal)
            || newPassword.Contains('\r', StringComparison.Ordinal))
        {
            return HostOperationResult.Fail("invalid_linux_password", "密码不能为空且不能包含换行或空字节");
        }

        if (LinuxPeerCredentials.GetCurrentEffectiveUid() != 0)
        {
            return HostOperationResult.Fail("host_agent_required", "重置宿主机 Linux 用户密码需要 root 特权守护进程 MistyBerry.HostAgent");
        }

        var trimmed = username.Trim();
        var userLen = Encoding.UTF8.GetByteCount(trimmed);
        var pwdLen = Encoding.UTF8.GetByteCount(newPassword);
        var stdin = new byte[userLen + 1 + pwdLen + 1];
        try
        {
            var written = Encoding.UTF8.GetBytes(trimmed, stdin.AsSpan(0, userLen));
            stdin[written] = (byte)':';
            var pwdWritten = Encoding.UTF8.GetBytes(newPassword, stdin.AsSpan(written + 1, pwdLen));
            stdin[written + 1 + pwdWritten] = (byte)'\n';

            var info = new ProcessStartInfo("chpasswd")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            info.Environment["LC_ALL"] = "C.UTF-8";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var process = new Process { StartInfo = info };
            try
            {
                process.Start();
            }
            catch (Win32Exception)
            {
                return HostOperationResult.Fail("linux_password_set_failed", "系统缺少 chpasswd 命令");
            }

            await process.StandardInput.BaseStream.WriteAsync(stdin, timeout.Token).ConfigureAwait(false);
            await process.StandardInput.BaseStream.FlushAsync(timeout.Token).ConfigureAwait(false);
            process.StandardInput.Close();
            var outTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var err = (await errTask.ConfigureAwait(false)).Trim();
            var std = (await outTask.ConfigureAwait(false)).Trim();
            if (process.ExitCode != 0)
            {
                return HostOperationResult.Fail("linux_password_set_failed", !string.IsNullOrEmpty(err) ? err : !string.IsNullOrEmpty(std) ? std : $"chpasswd exited with code {process.ExitCode}");
            }

            return HostOperationResult.Ok();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(stdin);
        }
    }

    /// <summary>
    /// 通过 usermod -L 或 -U 锁定或解锁宿主机 Linux 账户
    /// </summary>
    /// <param name="username">目标 Linux 用户名</param>
    /// <param name="locked">是否锁定账户</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>结构化执行结果</returns>
    internal static async Task<HostOperationResult> SetUserLockAsync(string username, bool locked, CancellationToken ct)
    {
        if (!LinuxPasswdReader.IsValidLinuxUsername(username))
        {
            return HostOperationResult.Fail("invalid_linux_username", "Linux 用户名不符合 POSIX 安全规范");
        }

        if (LinuxPeerCredentials.GetCurrentEffectiveUid() != 0)
        {
            return HostOperationResult.Fail("host_agent_required", "锁定或解锁宿主机 Linux 账户需要 root 特权守护进程 MistyBerry.HostAgent");
        }

        var flag = locked ? "-L" : "-U";
        var result = await HostCommandRunner.RunAsync("usermod", [flag, username.Trim()], ct).ConfigureAwait(false);
        if (!result.Ok)
        {
            return HostOperationResult.Fail("linux_user_lock_failed", string.IsNullOrWhiteSpace(result.Output) ? $"usermod exited with code {result.ExitCode}" : result.Output.Trim());
        }

        return HostOperationResult.Ok();
    }
}
