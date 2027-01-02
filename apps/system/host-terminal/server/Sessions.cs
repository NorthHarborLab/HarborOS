using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Terminal.Server;

/// <summary>
/// 绑定账号且不包含凭据明文的启动快照
/// </summary>
/// <param name="Owner">账号标识</param>
/// <param name="Input">请求参数</param>
/// <param name="Host">档案快照</param>
/// <param name="Title">标题</param>
/// <param name="Expires">失效时间</param>
internal sealed record Launch(long Owner, LaunchInput Input, Profile? Host, string Title, DateTimeOffset Expires);

/// <summary>
/// 一次性票据和终端 WebSocket 转发
/// </summary>
/// <param name="store">档案库</param>
/// <param name="sdk">内核 SDK 客户端抽象</param>
/// <param name="ssh">远程认证服务</param>
/// <param name="directory">私有目录</param>
internal sealed class Sessions(ProfileStore store, IMistyBerryKernelSdkClient sdk, Ssh ssh, string directory)
{
    /// <summary>
    /// 等待消费的随机票据
    /// </summary>
    private readonly ConcurrentDictionary<string, Launch> pending = new();

    /// <summary>
    /// 校验目录与解释器, 禁止使用命令行作为解释器
    /// </summary>
    /// <param name="cwd">工作目录</param>
    /// <param name="shell">解释器路径</param>
    internal static void ValidatePaths(string? cwd, string? shell)
    {
        if (!string.IsNullOrEmpty(cwd) && (cwd.Length > 4096 || cwd.Any(char.IsControl) ||
                !(cwd.StartsWith('/') || cwd == "~" || cwd.StartsWith("~/", StringComparison.Ordinal))) ||
            !string.IsNullOrEmpty(shell) && (shell.Length > 256 || shell.StartsWith('-') ||
                shell.Any(c => !char.IsAsciiLetterOrDigit(c) && !"_/-.".Contains(c)) ||
                shell.Contains("..") || !shell.StartsWith('/') && shell.Contains('/')))
        {
            throw new ArgumentException();
        }
    }

    /// <summary>
    /// 验证目标与初始窗口
    /// </summary>
    /// <param name="caller">账号身份</param>
    /// <param name="input">会话请求</param>
    /// <returns>启动参数</returns>
    private Launch Validate(MistyBerryCallerIdentity caller, LaunchInput input)
    {
        if (input.Sudo == true && !caller.SudoActive)
        {
            throw new Fault(403, "sudo_elevation_required");
        }
        var remote = input.TargetKind == "remote";
        if (input.TargetKind is not ("local" or "remote") || remote == string.IsNullOrWhiteSpace(input.RemoteHostId) ||
            remote && input.Sudo == true || input.Cols is < 10 or > 1000 || input.Rows is < 2 or > 500 ||
            input.TrustFingerprint?.Length > 96)
        {
            throw new ArgumentException();
        }
        ValidatePaths(input.Cwd, input.Shell);
        var host = remote ? store.Get(caller.AccountId, input.RemoteHostId!) : null;
        var cwd = input.Cwd ?? host?.DefaultCwd;
        var shell = input.Shell ?? host?.DefaultShell;
        var title = host?.Name ?? $"{(input.Sudo == true ? "root" : caller.Username)}@localhost";
        if (!remote)
        {
            var home = input.Sudo == true ? "/root" : Local.Home(caller, directory);
            cwd = cwd is null or "" or "~" ? home : Path.GetFullPath(cwd.StartsWith("~/", StringComparison.Ordinal)
                ? Path.Join(home, cwd[2..]) : cwd);
            if (input.Sudo != true && !Local.Within(home, cwd))
            {
                throw new UnauthorizedAccessException();
            }
            if (input.Sudo != true && Directory.Exists(home) && !Directory.Exists(cwd))
            {
                throw new DirectoryNotFoundException();
            }
            shell = string.IsNullOrEmpty(shell) ? "/bin/bash" : shell;
            if (!shell.StartsWith('/'))
            {
                shell = "/bin/" + shell;
            }
            if (Path.GetDirectoryName(shell) is not ("/bin" or "/usr/bin") ||
                Path.GetFileName(shell) is not ("sh" or "bash" or "dash" or "zsh" or "fish" or "ksh" or "ash" or "tcsh"))
            {
                throw new ArgumentException();
            }
        }
        return new(caller.AccountId, input with { Cwd = cwd, Shell = shell, Cols = input.Cols ?? 100, Rows = input.Rows ?? 28 },
            host, title, DateTimeOffset.UtcNow.AddSeconds(60));
    }

    /// <summary>
    /// 签发短时单次票据
    /// </summary>
    /// <param name="caller">请求身份</param>
    /// <param name="input">终端参数</param>
    /// <returns>票据描述</returns>
    internal TerminalTicket Issue(MistyBerryCallerIdentity caller, LaunchInput input)
    {
        var launch = Validate(caller, input);
        foreach (var pair in pending)
        {
            if (pair.Value.Expires <= DateTimeOffset.UtcNow)
            {
                pending.TryRemove(pair.Key, out _);
            }
        }
        if (pending.Values.Count(x => x.Owner == caller.AccountId) >= 128)
        {
            throw new Fault(429, "too_many_tickets");
        }
        var ticket = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        pending[ticket] = launch;
        return new(ticket, "/ws?ticket=" + ticket, launch.Title, input.TargetKind, launch.Expires);
    }

    /// <summary>
    /// 解析直连参数或原子消费票据
    /// </summary>
    /// <param name="ctx">升级请求</param>
    /// <returns>会话快照</returns>
    private Launch Take(HttpContext ctx)
    {
        var caller = Program.Caller(ctx);
        var q = ctx.Request.Query;
        if (q.TryGetValue("ticket", out var ticket))
        {
            if (!pending.TryGetValue(ticket.ToString(), out var launch) || launch.Owner != caller.AccountId ||
                !pending.TryRemove(new KeyValuePair<string, Launch>(ticket.ToString(), launch)) ||
                launch.Expires <= DateTimeOffset.UtcNow)
            {
                throw new Fault(401, "terminal_ticket_invalid");
            }
            if (launch.Input.Sudo == true && !caller.SudoActive)
            {
                throw new Fault(403, "sudo_elevation_required");
            }
            if (launch.Host is { } host && store.Get(launch.Owner, host.Id).Version != host.Version)
            {
                throw new Fault(409, "remote_host_version_conflict");
            }
            return launch;
        }
        var sudo = q["sudo"].ToString().ToLowerInvariant() switch
        {
            "1" or "true" => true,
            "0" or "false" or "" => false,
            _ => throw new ArgumentException()
        };
        return Validate(caller, new(q["targetKind"].FirstOrDefault() ?? "local", q["remoteHostId"], sudo,
            q["cwd"], q["shell"], q.ContainsKey("cols") ? int.Parse(q["cols"].ToString()) : null,
            q.ContainsKey("rows") ? int.Parse(q["rows"].ToString()) : null, q["trustFingerprint"]));
    }

    /// <summary>
    /// 升级连接后发送可识别的错误与退出消息
    /// </summary>
    /// <param name="ctx">升级请求</param>
    /// <returns>会话任务</returns>
    internal async Task Connect(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            throw new ArgumentException();
        }
        var launch = Take(ctx);
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        var ct = stop.Token;
        try
        {
            if (launch.Host is { } host)
            {
                await Remote(ws, launch, host, ct);
            }
            else
            {
                await RelayLocal(ws, launch, ct);
            }
        }
        catch (Exception e) when (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var error = Fault.Describe(e, Program.English(ctx)).Body;
            await Send(ws, new("error", error.Message, Code: error.Code, Message: error.Message), ct);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closed", CancellationToken.None);
            }
            await stop.CancelAsync();
        }
    }

    /// <summary>
    /// 通过单一写端发送消息
    /// </summary>
    /// <param name="ws">连接</param>
    /// <param name="frame">输出帧</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>发送任务</returns>
    private static Task Send(WebSocket ws, TerminalWsFrame frame, CancellationToken ct) =>
        ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(frame, TerminalJson.Default.TerminalWsFrame),
            WebSocketMessageType.Text, true, ct);

    /// <summary>
    /// 合并分片并约束单条消息大小
    /// </summary>
    /// <param name="ws">连接</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>输入帧或关闭标志</returns>
    private static async Task<TerminalWsFrame?> Receive(WebSocket ws, CancellationToken ct)
    {
        using var message = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var result = await ws.ReceiveAsync(buffer.AsMemory(), ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }
            if (result.MessageType != WebSocketMessageType.Text || message.Length + result.Count > 1024 * 1024)
            {
                throw new ArgumentException();
            }
            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return JsonSerializer.Deserialize(message.GetBuffer().AsSpan(0, (int)message.Length),
                    TerminalJson.Default.TerminalWsFrame) ?? throw new ArgumentException();
            }
        }
    }

    /// <summary>
    /// 串行处理客户端控制消息
    /// </summary>
    /// <param name="ws">连接</param>
    /// <param name="frame">输入消息</param>
    /// <param name="input">输入回调</param>
    /// <param name="resize">窗口回调</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>处理任务</returns>
    private static async Task Dispatch(WebSocket ws, TerminalWsFrame frame, Func<string, Task> input,
        Func<int, int, Task> resize, CancellationToken ct)
    {
        switch (frame.Type)
        {
            case "input" when frame.Data != null:
                await input(frame.Data);
                break;
            case "resize" when frame.Cols is >= 10 and <= 1000 && frame.Rows is >= 2 and <= 500:
                await resize(frame.Cols.Value, frame.Rows.Value);
                break;
            case "ping":
                await Send(ws, new("pong", Timestamp: frame.Timestamp), ct);
                break;
            default:
                throw new ArgumentException();
        }
    }

    /// <summary>
    /// 转发内核托管的终端会话
    /// </summary>
    /// <param name="ws">连接</param>
    /// <param name="launch">启动快照</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>会话任务</returns>
    private async Task RelayLocal(WebSocket ws, Launch launch, CancellationToken ct)
    {
        var p = launch.Input;
        var opened = await sdk.OpenHostPtyAsync(new(p.Shell!, null, p.Cwd, p.Cols!.Value, p.Rows!.Value, p.Sudo != true), ct);
        var id = opened.SessionId;
        try
        {
            await Send(ws, new("ready", Cols: p.Cols, Rows: p.Rows, Shell: p.Shell, Title: launch.Title), ct);
            var incoming = Receive(ws, ct);
            long offset = 0;
            while (!ct.IsCancellationRequested)
            {
                if (incoming.IsCompleted)
                {
                    if (await incoming is not { } frame)
                    {
                        return;
                    }
                    await Dispatch(ws, frame, text => sdk.WriteHostPtyInputAsync(id, text, ct),
                        (cols, rows) => sdk.ResizeHostPtyAsync(id, cols, rows, ct), ct);
                    incoming = Receive(ws, ct);
                }
                var output = await sdk.ReadHostPtyOutputAsync(id, offset, ct);
                offset = output.NextOffset;
                if (output.Data.Length > 0)
                {
                    await Send(ws, new("output", output.Data), ct);
                }
                if (output.Exited)
                {
                    await Send(ws, new("exit", ExitCode: output.ExitCode), ct);
                    return;
                }
                if (output.Data.Length == 0)
                {
                    await Task.WhenAny(incoming, Task.Delay(30, ct));
                }
            }
        }
        finally
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await sdk.CloseHostPtyAsync(id, timeout.Token);
        }
    }

    /// <summary>
    /// 引用远程解释器参数
    /// </summary>
    /// <param name="value">单个参数</param>
    /// <returns>转义文本</returns>
    private static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    /// <summary>
    /// 在独立伪终端执行远程会话
    /// </summary>
    /// <param name="ws">连接</param>
    /// <param name="launch">启动快照</param>
    /// <param name="host">主机档案</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>会话任务</returns>
    private async Task Remote(WebSocket ws, Launch launch, Profile host, CancellationToken ct)
    {
        var p = launch.Input;
        using var credentials = await ssh.Prepare(launch.Owner, host, p.TrustFingerprint, ct);
        var args = credentials.Arguments(host, false);
        if (p.Cwd is not (null or "" or "~") || !string.IsNullOrEmpty(p.Shell))
        {
            var dir = p.Cwd is null or "" or "~" ? "\"$HOME\"" : p.Cwd.StartsWith("~/", StringComparison.Ordinal)
                ? "\"$HOME\"/" + Quote(p.Cwd[2..]) : Quote(p.Cwd);
            args.Add("cd " + dir + " && exec " + (string.IsNullOrEmpty(p.Shell) ? "\"$SHELL\"" : Quote(p.Shell)) + " -l");
        }
        using var tty = new LinuxPty(p.Cols!.Value, p.Rows!.Value);
        using var child = tty.Start(false, args);
        try
        {
            await Send(ws, new("ready", Cols: p.Cols, Rows: p.Rows, Shell: p.Shell ?? "/usr/bin/ssh", Title: launch.Title), ct);
            var incoming = Receive(ws, ct);
            var bytes = new byte[16384];
            var chars = new char[bytes.Length + 2];
            var decoder = Encoding.UTF8.GetDecoder();
            while (!ct.IsCancellationRequested)
            {
                var exited = child.HasExited;
                var count = tty.Read(bytes);
                if (count > 0)
                {
                    var n = decoder.GetChars(bytes, 0, count, chars, 0);
                    var text = new string(chars, 0, n);
                    await credentials.Respond(tty, text, ct);
                    await Send(ws, new("output", text), ct);
                }
                else if (exited)
                {
                    await Send(ws, new("exit", ExitCode: child.ExitCode), ct);
                    return;
                }
                if (incoming.IsCompleted)
                {
                    if (await incoming is not { } frame)
                    {
                        return;
                    }
                    await Dispatch(ws, frame, text => tty.Write(Encoding.UTF8.GetBytes(text), ct), (cols, rows) =>
                    {
                        tty.Resize(cols, rows);
                        return Task.CompletedTask;
                    }, ct);
                    incoming = Receive(ws, ct);
                }
                else if (count == 0)
                {
                    await Task.WhenAny(incoming, Task.Delay(15, ct));
                }
            }
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(true);
                await child.WaitForExitAsync();
            }
        }
    }
}
