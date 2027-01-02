using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;
using Microsoft.Win32.SafeHandles;

namespace MistyBerry.Terminal.Server;

/// <summary>
/// 扫描得到的主机公钥
/// </summary>
/// <param name="Algorithm">算法</param>
/// <param name="Blob">公钥编码</param>
/// <param name="Fingerprint">指纹</param>
internal sealed record HostKey(string Algorithm, string Blob, string Fingerprint);

/// <summary>
/// 主机密钥复核与凭据借用
/// </summary>
/// <param name="store">档案库</param>
/// <param name="sdk">内核 SDK 客户端抽象</param>
internal sealed class Ssh(ProfileStore store, IMistyBerryKernelSdkClient sdk)
{
    /// <summary>
    /// 缓存公钥供严格校验使用, 避免每次文件操作都触发匿名握手
    /// </summary>
    private readonly ConcurrentDictionary<string, HostKey> keys = new();

    /// <summary>
    /// 选择已绑定密钥或稳定排序的首个密钥
    /// </summary>
    /// <param name="host">目标档案</param>
    /// <param name="trust">确认的指纹</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>扫描结果</returns>
    private async Task<HostKey?> Scan(Profile host, string? trust, CancellationToken ct)
    {
        if (!File.Exists("/usr/bin/ssh-keyscan"))
        {
            return null;
        }
        var info = LinuxPty.Clean("/usr/bin/ssh-keyscan");
        info.RedirectStandardOutput = info.RedirectStandardError = true;
        foreach (var arg in new[] { "-T", "4", "-t", "ed25519,ecdsa,rsa", "-p", host.Port.ToString(), host.Host })
        {
            info.ArgumentList.Add(arg);
        }
        using var process = Process.Start(info) ?? throw new IOException();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(7));
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(limit.Token);
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
            await Task.WhenAll(process.WaitForExitAsync(limit.Token), stdout, stderr);
            var scanned = new List<HostKey>();
            foreach (var line in (await stdout).Split('\n'))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 3 && !line.StartsWith('#'))
                {
                    var digest = SHA256.HashData(Convert.FromBase64String(parts[2]));
                    scanned.Add(new(parts[1], parts[2], "SHA256:" + Convert.ToBase64String(digest).TrimEnd('=')));
                }
            }
            var selected = scanned.OrderByDescending(k => k.Fingerprint == (host.PinnedFingerprint ?? trust))
                .ThenByDescending(k => k.Algorithm == "ssh-ed25519").ThenBy(k => k.Algorithm).FirstOrDefault();
            if (selected != null)
            {
                if (keys.Count >= 1024)
                {
                    keys.Clear();
                }
                keys[host.Id] = selected;
            }
            return selected;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }

    /// <summary>
    /// 校验首次信任和已绑定的公钥
    /// </summary>
    /// <param name="host">档案快照</param>
    /// <param name="key">服务公钥</param>
    /// <param name="trust">用户核验的指纹</param>
    /// <returns>错误码或空</returns>
    private static string? Check(Profile host, HostKey? key, string? trust)
    {
        if (key == null)
        {
            return "ssh_host_key_unavailable";
        }
        if (host.PinnedFingerprint == null && string.IsNullOrEmpty(trust))
        {
            return "ssh_host_key_untrusted";
        }
        return key.Fingerprint == (host.PinnedFingerprint ?? trust) ? null : "ssh_host_key_mismatch";
    }

    /// <summary>
    /// 探测服务标识和公钥, 不借用登录凭据
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">主机标识</param>
    /// <param name="trust">确认指纹</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>探测快照</returns>
    internal async Task<ProbeResult> Probe(long owner, string id, string? trust, CancellationToken ct)
    {
        var host = store.Get(owner, id);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var timer = Stopwatch.StartNew();
        var banner = "";
        HostKey? key = null;
        try
        {
            using (var tcp = new TcpClient())
            {
                await tcp.ConnectAsync(host.Host, host.Port, timeout.Token);
                var buffer = new byte[1024];
                var count = 0;
                while (count < buffer.Length)
                {
                    var n = await tcp.GetStream().ReadAsync(buffer.AsMemory(count), timeout.Token);
                    count += n;
                    banner = Encoding.ASCII.GetString(buffer, 0, count).Split('\n').SkipLast(1)
                        .FirstOrDefault(l => l.StartsWith("SSH-", StringComparison.Ordinal))?.Trim() ?? "";
                    if (n == 0 || banner.Length > 0)
                    {
                        break;
                    }
                }
            }
            timer.Stop();
            if (banner.Length > 0)
            {
                key = await Scan(host, trust, ct);
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is IOException or SocketException or OperationCanceledException)
        {
            timer.Stop();
        }
        var error = banner.Length == 0 ? "unreachable" : Check(host, key, trust);
        var pin = error == null && host.PinnedFingerprint == null ? key!.Fingerprint : null;
        store.Observe(owner, host, pin, error ?? "healthy", banner);
        return new(banner.Length > 0, error == null, key?.Fingerprint, host.PinnedFingerprint ?? pin,
            key?.Algorithm, timer.ElapsedMilliseconds, error, banner);
    }

    /// <summary>
    /// 提取原始凭据或结构化密钥字段
    /// </summary>
    /// <param name="raw">内核返回内容</param>
    /// <param name="fields">可接受的字段名</param>
    /// <returns>凭据值</returns>
    private static string? Field(string raw, params string[] fields)
    {
        if (!raw.TrimStart().StartsWith('{'))
        {
            return raw;
        }
        using var document = JsonDocument.Parse(raw);
        foreach (var field in fields)
        {
            if (document.RootElement.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
        }
        return null;
    }

    /// <summary>
    /// 将私钥编码为带末尾换行的临时字节
    /// </summary>
    /// <param name="key">私钥文本</param>
    /// <returns>私钥字节</returns>
    private static byte[] KeyBytes(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || !key.Contains("PRIVATE KEY-----"))
        {
            throw new Fault(422, "ssh_secret_invalid");
        }
        var bytes = new byte[Encoding.UTF8.GetByteCount(key) + (key.EndsWith('\n') ? 0 : 1)];
        Encoding.UTF8.GetBytes(key, bytes);
        bytes[^1] = 10;
        return bytes;
    }

    /// <summary>
    /// 创建仅用于当前连接的认证材料
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="host">目标主机</param>
    /// <param name="trust">首次确认指纹</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>认证资源</returns>
    internal async Task<Credentials> Prepare(long owner, Profile host, string? trust, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        ct = timeout.Token;
        var key = keys.TryGetValue(host.Id, out var cached) && cached.Fingerprint == (host.PinnedFingerprint ?? trust)
            ? cached : await Scan(host, trust, ct);
        if (Check(host, key, trust) is { } error)
        {
            throw new Fault(409, error, key == null ? null : $" ({key.Algorithm}) {key.Fingerprint}");
        }
        if (host.PinnedFingerprint == null)
        {
            store.Observe(owner, host, key!.Fingerprint, "healthy", null);
        }
        var name = host.Port == 22 ? host.Host : $"[{host.Host}]:{host.Port}";
        var credentials = new Credentials(LinuxPty.MemoryFile("mistyberry_known_hosts",
            Encoding.UTF8.GetBytes($"{name} {key!.Algorithm} {key.Blob}\n")));
        try
        {
            if (!string.IsNullOrEmpty(host.SecretReference))
            {
                var raw = (await sdk.GetSecretAsync(host.SecretReference, ct)).Plaintext;
                string? prompt;
                if (host.AuthType == "private-key")
                {
                    credentials.Key = LinuxPty.MemoryFile("mistyberry_ssh_key", KeyBytes(Field(raw,
                        "privateKey", "privateKeyPem", "sshPrivateKey", "identityKey", "key", "pem", "value")));
                    prompt = string.IsNullOrEmpty(host.PassphraseSecretReference)
                        ? raw.TrimStart().StartsWith('{') ? Field(raw, "passphrase", "keyPassphrase") : null
                        : Field((await sdk.GetSecretAsync(host.PassphraseSecretReference, ct)).Plaintext,
                            "passphrase", "keyPassphrase", "password", "value");
                }
                else
                {
                    prompt = Field(raw, "password", "sshPassword", "secret", "passphrase", "value");
                    if (string.IsNullOrEmpty(prompt))
                    {
                        throw new Fault(422, "ssh_secret_invalid");
                    }
                }
                if (!string.IsNullOrEmpty(prompt))
                {
                    if (prompt.Any(char.IsControl) || Encoding.UTF8.GetByteCount(prompt) > 1023)
                    {
                        throw new Fault(422, "ssh_secret_invalid");
                    }
                    credentials.Prompt = new byte[Encoding.UTF8.GetByteCount(prompt) + 1];
                    Encoding.UTF8.GetBytes(prompt, credentials.Prompt);
                    credentials.Prompt[^1] = 10;
                }
            }
            return credentials;
        }
        catch
        {
            credentials.Dispose();
            throw;
        }
    }
}

/// <summary>
/// 单会话内存凭据和受信任主机表
/// </summary>
/// <param name="known">内存主机公钥文件</param>
internal sealed class Credentials(SafeFileHandle known) : IDisposable
{
    /// <summary>
    /// 私钥内存句柄
    /// </summary>
    internal SafeFileHandle? Key { get; set; }

    /// <summary>
    /// 待注入的一次性口令
    /// </summary>
    internal byte[]? Prompt { get; set; }

    /// <summary>
    /// 跨读取边界的提示末尾
    /// </summary>
    private string tail = "";

    /// <summary>
    /// 为两种客户端生成共用参数, 禁用继承的代理和用户配置
    /// </summary>
    /// <param name="host">主机档案</param>
    /// <param name="batch">使用批处理</param>
    /// <returns>参数列表</returns>
    internal List<string> Arguments(Profile host, bool batch)
    {
        List<string> args = ["-F", "/dev/null", "-o", "StrictHostKeyChecking=yes", "-o",
            "UserKnownHostsFile=" + LinuxPty.PathOf(known), "-o", "GlobalKnownHostsFile=/dev/null",
            "-o", "UpdateHostKeys=no", "-o", "ConnectTimeout=10", "-o", "NumberOfPasswordPrompts=1",
            "-o", "IdentityAgent=none", "-o", "IdentitiesOnly=yes", "-o", $"Port={host.Port}",
            "-o", "User=" + host.Username];
        if (Key != null)
        {
            args.AddRange(["-i", LinuxPty.PathOf(Key), "-o", "PreferredAuthentications=publickey"]);
        }
        else
        {
            args.AddRange(["-o", "PubkeyAuthentication=no", "-o", "PreferredAuthentications=password,keyboard-interactive"]);
        }
        if (batch)
        {
            args.AddRange(["-o", Prompt == null ? "BatchMode=yes" : "BatchMode=no", "-b", "-"]);
        }
        else
        {
            args.AddRange(["-tt", "-e", "none"]);
        }
        args.Add("--");
        args.Add(batch && host.Host.Contains(':') ? $"[{host.Host}]" : host.Host);
        return args;
    }

    /// <summary>
    /// 核对提示类型和终端状态后仅提交一次
    /// </summary>
    /// <param name="pty">主设备</param>
    /// <param name="text">本次输出</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>注入任务</returns>
    internal async Task Respond(LinuxPty pty, string text, CancellationToken ct)
    {
        if (Prompt == null)
        {
            return;
        }
        tail += text;
        tail = tail[Math.Max(0, tail.Length - 512)..];
        var last = tail[(tail.LastIndexOf('\n') + 1)..].Trim();
        if ((Key == null ? last.EndsWith("password:", StringComparison.OrdinalIgnoreCase)
                : last.StartsWith("Enter passphrase for key ", StringComparison.Ordinal) && last.EndsWith(':')) &&
            pty.PromptMode())
        {
            var bytes = Prompt;
            Prompt = null;
            try
            {
                await pty.Write(bytes, ct);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
    }

    /// <summary>
    /// 清除未消费口令并释放内存文件
    /// </summary>
    public void Dispose()
    {
        if (Prompt != null)
        {
            CryptographicOperations.ZeroMemory(Prompt);
        }
        Key?.Dispose();
        known.Dispose();
    }
}
