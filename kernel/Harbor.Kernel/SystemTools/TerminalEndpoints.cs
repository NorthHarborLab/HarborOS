using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Harbor.HostBridge;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.SystemTools;

namespace Harbor.Kernel.Core;

/// <summary>
/// 承载 Harbor Terminal 远端 SSH 档案管理, 60 秒单次会话票据签发与双向 WebSocket 交互式 Shell 管道
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 终端 WebSocket 升级单次票据用途标识
    /// </summary>
    internal const string TerminalTicketPurpose = "harbor.terminal.ws.v1";

    /// <summary>
    /// 注册 SSH 档案管理, 终端票据与 WebSocket 交互式会话端点
    /// </summary>
    /// <param name="routes">API 路由组</param>
    /// <param name="invoke">请求处理器包装委托</param>
    internal static void MapTerminal(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/terminal/profiles", invoke(api =>
            api.WithAccess("harbor-terminal", () => api.ListSshProfiles())));
        routes.MapPost("/system/terminal/profiles", invoke(api =>
            api.WithAccess("harbor-terminal", async () => await api.SaveSshProfile(await api.Read(KernelJsonContext.Default.SshProfileInput)), "terminal.profile.created")));
        routes.MapPut("/system/terminal/profiles/{id}", invoke(api =>
            api.WithAccess("harbor-terminal", async () => await api.SaveSshProfile(await api.Read(KernelJsonContext.Default.SshProfileInput)), "terminal.profile.updated")));
        routes.MapDelete("/system/terminal/profiles/{id}", invoke(api =>
            api.WithAccess("harbor-terminal", () => api.DeleteRecord(api.Ops, "DELETE FROM ssh_profiles WHERE id=$id"), "terminal.profile.deleted")));
        routes.MapPost("/system/terminal/profiles/{id}/probe", invoke(api => api.WithAccess("harbor-terminal", api.ProbeSsh)));
        routes.MapPost("/system/terminal/ticket", invoke(api =>
            api.WithAccess("harbor-terminal", async () => await api.IssueTerminalTicket(await api.Read(KernelJsonContext.Default.TerminalTicketInput)), "terminal.session.ticket")));

        routes.Map("/system/terminal/ws", HandleTerminalWebSocketAsync);
    }

    /// <summary>
    /// 列出已保存的 SSH 连接档案
    /// </summary>
    /// <returns>SSH 档案列表响应</returns>
    private async Task<IResult> ListSshProfiles()
    {
        var items = await Ops.QueryListAsync(
            """
            SELECT id,name,host,port,username,auth_kind,secret_key_ref,default_directory,updated_at_ms
            FROM ssh_profiles ORDER BY updated_at_ms DESC, id DESC
            """,
            r => new SshProfileDto(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                (int)r.GetInt64(3),
                r.GetString(4),
                r.GetString(5),
                r.GetNullableString(6),
                r.GetString(7),
                r.GetInt64(8)),
            cancellationToken: Ct);
        return Results.Json(new SshProfileListResponse(items.ToArray()), KernelJsonContext.Default.SshProfileListResponse);
    }

    /// <summary>
    /// 新增或更新 SSH 远端连接配置档案
    /// </summary>
    /// <param name="input">SSH 档案表单参数</param>
    /// <returns>保存后的档案 DTO</returns>
    private Task<IResult> SaveSshProfile(SshProfileInput input) =>
        Ops.ExecuteInWriteTransactionAsync<IResult>(async (tx, _) =>
        {
            var isCreate = HttpMethods.IsPost(context.Request.Method);
            var host = (input.Host ?? string.Empty).Trim();
            var user = (input.Username ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(input.Name) ||
                host.Length == 0 ||
                host.StartsWith('-') ||
                host.Any(char.IsWhiteSpace) ||
                user.Length == 0 ||
                user.StartsWith('-') ||
                user.Any(char.IsWhiteSpace) ||
                input.Port is < 1 or > 65535 ||
                input.AuthKind is not ("key" or "password"))
            {
                return Error();
            }

            var id = AuditTarget = isCreate ? NewId() : TargetId;
            if (!isCreate && string.IsNullOrEmpty(id))
            {
                return Error(404, "not_found");
            }

            var now = Now;
            var secretRef = string.IsNullOrWhiteSpace(input.SecretKeyRef) ? null : input.SecretKeyRef.Trim();
            var defDir = string.IsNullOrWhiteSpace(input.DefaultDirectory) ? "~" : input.DefaultDirectory.Trim();

            var affected = await tx.ExecuteAsync(
                isCreate
                    ? """
                      INSERT INTO ssh_profiles(id,name,host,port,username,auth_kind,secret_key_ref,default_directory,created_at_ms,updated_at_ms)
                      VALUES($id,$name,$host,$port,$user,$auth,$secret,$dir,$now,$now)
                      """
                    : """
                      UPDATE ssh_profiles
                      SET name=$name,host=$host,port=$port,username=$user,auth_kind=$auth,secret_key_ref=$secret,default_directory=$dir,updated_at_ms=$now
                      WHERE id=$id
                      """,
                p =>
                {
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$name", input.Name.Trim());
                    p.AddWithValue("$host", host);
                    p.AddWithValue("$port", input.Port);
                    p.AddWithValue("$user", user);
                    p.AddWithValue("$auth", input.AuthKind);
                    p.AddWithValue("$secret", (object?)secretRef ?? DBNull.Value);
                    p.AddWithValue("$dir", defDir);
                    p.AddWithValue("$now", now);
                },
                Ct);

            if (!isCreate && affected == 0)
            {
                return Error(404, "not_found");
            }

            var dto = new SshProfileDto(id, input.Name.Trim(), host, input.Port, user, input.AuthKind, secretRef, defDir, now);
            return Results.Json(
                dto,
                KernelJsonContext.Default.SshProfileDto,
                statusCode: isCreate ? StatusCodes.Status201Created : StatusCodes.Status200OK);
        }, Ct);

    /// <summary>
    /// 签发绑定目标主机或本机工作区的 60 秒单次终端 WebSocket 升级票据
    /// </summary>
    /// <param name="input">终端票据请求</param>
    /// <returns>票据与相对 WebSocket 地址</returns>
    private async Task<IResult> IssueTerminalTicket(TerminalTicketInput input)
    {
        var sudo = input.Sudo == true;
        if (sudo && !Elevated)
        {
            return Error(403, "sudo_elevation_required");
        }
        var cwd = sudo ? "/root" : AccountHome;
        if (string.IsNullOrWhiteSpace(input.ProfileId) && !sudo && !string.IsNullOrWhiteSpace(input.Cwd))
        {
            if (!Path.IsPathFullyQualified(input.Cwd) || input.Cwd.Contains('\0'))
            {
                return Error();
            }
            cwd = Path.GetFullPath(input.Cwd);
            if (!Within(AccountHome, cwd) || !Directory.Exists(cwd))
            {
                return Error(403, "path_forbidden");
            }
        }
        var shell = !sudo && Path.IsPathFullyQualified(User.Profile.LoginShell ?? "") ? User.Profile.LoginShell : "/bin/bash";
        var title = $"{(sudo ? "root" : User.Profile.Username)}@{Environment.MachineName}";
        string[]? arguments = null;
        string? sshPrivateKeyPem = null;
        string? oneTimePromptSecret = null;
        if (!string.IsNullOrWhiteSpace(input.ProfileId))
        {
            var profile = await Ops.QuerySingleOrDefaultAsync(
                "SELECT host, port, username, auth_kind, secret_key_ref FROM ssh_profiles WHERE id=$id",
                r => new
                {
                    Host = r.GetString(0),
                    Port = r.GetString(1),
                    User = r.GetString(2),
                    AuthKind = r.GetString(3),
                    SecretKeyRef = r.GetNullableString(4),
                },
                p => p.AddWithValue("$id", input.ProfileId), Ct);
            if (profile == null)
            {
                return Error(404, "not_found");
            }

            shell = "/usr/bin/ssh";
            title = $"{profile.User}@{profile.Host}:{profile.Port}";
            if (!string.IsNullOrWhiteSpace(profile.SecretKeyRef))
            {
                var rawSecret = await Vault.ResolveTerminalSecretRawAsync(
                    profile.SecretKeyRef,
                    PersonalSecretScope,
                    Ct);
                if (string.Equals(profile.AuthKind, "key", StringComparison.OrdinalIgnoreCase))
                {
                    sshPrivateKeyPem = SecretVaultService.ExtractCredentialField(
                        rawSecret,
                        "privateKey",
                        "privateKeyPem",
                        "sshPrivateKey",
                        "identityKey",
                        "key",
                        "pem",
                        "value");
                    if (string.IsNullOrWhiteSpace(sshPrivateKeyPem))
                    {
                        return Error(422, "ssh_secret_invalid");
                    }

                    oneTimePromptSecret = SecretVaultService.ExtractOptionalField(
                        rawSecret,
                        "passphrase",
                        "keyPassphrase");
                    arguments =
                    [
                        "-tt",
                        "-i",
                        HostPtyWorkerRunner.SshKeyMemFdPlaceholder,
                        "-o",
                        "IdentitiesOnly=yes",
                        "-o",
                        "StrictHostKeyChecking=accept-new",
                        "-o",
                        "ConnectTimeout=10",
                        "-p",
                        profile.Port,
                        "--",
                        $"{profile.User}@{profile.Host}",
                    ];
                }
                else
                {
                    oneTimePromptSecret = SecretVaultService.ExtractCredentialField(
                        rawSecret,
                        "password",
                        "sshPassword",
                        "secret",
                        "passphrase",
                        "value");
                    if (string.IsNullOrWhiteSpace(oneTimePromptSecret))
                    {
                        return Error(422, "ssh_secret_invalid");
                    }

                    arguments =
                    [
                        "-tt",
                        "-o",
                        "PreferredAuthentications=keyboard-interactive,password",
                        "-o",
                        "PubkeyAuthentication=no",
                        "-o",
                        "StrictHostKeyChecking=accept-new",
                        "-o",
                        "ConnectTimeout=10",
                        "-p",
                        profile.Port,
                        "--",
                        $"{profile.User}@{profile.Host}",
                    ];
                }
            }
            else
            {
                arguments = ["-tt", "-o", "ConnectTimeout=8", "-p", profile.Port, "--", $"{profile.User}@{profile.Host}"];
            }
        }
        var start = new HostPtyStartPayload(sudo ? 0 : ActorUid, cwd, shell, Math.Clamp(input.Cols ?? 100, 2, 1000),
            Math.Clamp(input.Rows ?? 28, 2, 1000), arguments, sudo, sshPrivateKeyPem, oneTimePromptSecret);
        AuditTarget = title;
        var payload = JsonSerializer.Serialize(new TerminalLaunch(start, title, sudo ? User.Until : null), KernelJsonContext.Default.TerminalLaunch);
        var ticket = Tickets.IssueTicket(TerminalTicketPurpose, payload, TimeSpan.FromSeconds(60));
        var wsPath = $"/api/system/terminal/ws?ticket={Uri.EscapeDataString(ticket)}";
        return Results.Json(new TerminalTicketDto(ticket, wsPath, title), KernelJsonContext.Default.TerminalTicketDto);
    }

    /// <summary>
    /// 校验工作目录位于指定根目录下
    /// </summary>
    /// <param name="root">工作区根目录</param>
    /// <param name="path">目标路径</param>
    /// <returns>处理结果</returns>
    internal static bool Within(string root, string path) =>
        path == root || path.StartsWith(root == "/" ? "/" : root + "/", StringComparison.Ordinal);

    /// <summary>
    /// 探测远程服务的协议标识与响应时间
    /// </summary>
    /// <returns>接口响应</returns>
    private async Task<IResult> ProbeSsh()
    {
        var profile = await Ops.QuerySingleOrDefaultAsync("SELECT host,port FROM ssh_profiles WHERE id=$id",
            r => new { Host = r.GetString(0), Port = r.GetInt32(1) }, p => p.AddWithValue("$id", TargetId), Ct);
        if (profile == null)
        {
            return Error(404, "not_found");
        }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        using var tcp = new System.Net.Sockets.TcpClient();
        var timer = Stopwatch.StartNew();
        var banner = "";
        try
        {
            await tcp.ConnectAsync(profile.Host, profile.Port, limit.Token);
            var buffer = new byte[256];
            var stream = tcp.GetStream();
            for (var i = 0; i < buffer.Length; i++)
            {
                if (await stream.ReadAsync(buffer.AsMemory(i, 1), limit.Token) == 0 || buffer[i] == 10)
                {
                    banner = Encoding.ASCII.GetString(buffer, 0, i).TrimEnd();
                    break;
                }
            }
        }
        catch (Exception ex) when (!Ct.IsCancellationRequested && ex is IOException or System.Net.Sockets.SocketException or OperationCanceledException)
        {
            banner = "";
        }
        return Json(new() { ["ok"] = banner.StartsWith("SSH-", StringComparison.Ordinal), ["banner"] = banner,
            ["latencyMs"] = timer.ElapsedMilliseconds, ["host"] = profile.Host, ["port"] = profile.Port });
    }

    /// <summary>
    /// 启动同身份本地终端或通过主机代理切换身份
    /// </summary>
    /// <param name="socket">主机代理套接字路径</param>
    /// <param name="start">经过身份核验的终端启动参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>处理结果</returns>
    internal static Task<HostPtySession> StartPty(string socket, HostPtyStartPayload start, CancellationToken ct)
    {
        var binary = Path.Combine(AppContext.BaseDirectory, "harbor-host-agent");
        if (!File.Exists(binary))
        {
            var output = new DirectoryInfo(AppContext.BaseDirectory);
            var project = output.Parent?.Parent?.Parent;
            if (project?.Name == "Harbor.Kernel" && output.Parent?.Parent?.Name == "bin")
            {
                binary = Path.GetFullPath(Path.Combine(project.FullName, "..", "Harbor.HostAgent", "bin",
                    output.Parent.Name, output.Name, "harbor-host-agent"));
            }
        }
        if (!File.Exists(binary) && File.Exists(socket))
        {
            return HostPtySession.StartViaHostAgentAsync(socket, start, ct);
        }
        return HostPtySession.StartAsync(socket, start, ct, File.Exists(binary) ? new HostAgentWorkerCommand(binary, []) : null);
    }

    /// <summary>
    /// 消费一次性票据并双向转发终端消息
    /// </summary>
    /// <param name="http">当前 HTTP 上下文</param>
    /// <returns>异步任务</returns>
    private static async Task HandleTerminalWebSocketAsync(HttpContext http)
    {
        var store = http.RequestServices.GetRequiredService<Harbor.Crypto.OneTimeTicketStore>();
        if (!http.WebSockets.IsWebSocketRequest || !store.TryConsumeTicket(http.Request.Query["ticket"].ToString(),
            TerminalTicketPurpose, out var payload) ||
            JsonSerializer.Deserialize(payload, KernelJsonContext.Default.TerminalLaunch) is not { } launch ||
            launch.Start.Sudo && !(launch.Until > Now))
        {
            await KernelLocalizer.Error(http, 401, "terminal_ticket_invalid").ExecuteAsync(http);
            return;
        }
        var config = http.RequestServices.GetRequiredService<Configuration.KernelOptions>();
        using var ws = await http.WebSockets.AcceptWebSocketAsync();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        using var gate = new SemaphoreSlim(1, 1);
        var ct = stop.Token;
        try
        {
            await using var pty = await StartPty(config.HostAgentSocketPath, launch.Start, ct);
            await SendTerminalFrameAsync(ws, gate, new("ready", Cols: pty.Handshake.Cols, Rows: pty.Handshake.Rows,
                Shell: launch.Start.Shell, Title: launch.Title), ct);
            var output = PumpPty(pty, frame => SendTerminalFrameAsync(ws, gate, frame, ct), ct);
            var input = TerminalInput(ws, pty, gate, ct);
            var completed = await Task.WhenAny(input, output);
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closed", ct);
            }
            if (completed == output)
            {
                await Task.WhenAny(input, Task.Delay(500, ct));
            }
            await stop.CancelAsync();
            await Task.WhenAll(input, output);
        }
        catch (Exception ex) when (ex is IOException or WebSocketException or OperationCanceledException or HostBridgeException
            or System.ComponentModel.Win32Exception or JsonException or System.Net.Sockets.SocketException)
        {
            if (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                await SendTerminalFrameAsync(ws, gate, new("error", "terminal_unavailable"), ct);
            }
        }
        finally
        {
            await stop.CancelAsync();
        }
    }

    /// <summary>
    /// 跨帧保留未完成的多字节字符并报告退出状态
    /// </summary>
    /// <param name="pty">主机伪终端会话</param>
    /// <param name="send">终端帧发送委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    internal static async Task PumpPty(HostPtySession pty, Func<TerminalWsFrame, Task> send, CancellationToken ct)
    {
        var decoder = Encoding.UTF8.GetDecoder();
        var code = -1;
        while (await pty.ReadOutputAsync(ct) is { } frame)
        {
            if (frame.FrameType == HostPtyWireProtocol.FrameExited)
            {
                code = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(frame.Payload);
                break;
            }
            var chars = new char[frame.Payload.Length + 2];
            var count = decoder.GetChars(frame.Payload, chars, false);
            if (count > 0)
            {
                await send(new(frame.FrameType == HostPtyWireProtocol.FrameError ? "error" : "output", new string(chars, 0, count)));
            }
        }
        await send(new("exit", ExitCode: code));
    }

    /// <summary>
    /// 重组客户端分片并转发输入和窗口调整
    /// </summary>
    /// <param name="ws">目标 WebSocket</param>
    /// <param name="pty">主机伪终端会话</param>
    /// <param name="gate">终端发送互斥信号量</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    private static async Task TerminalInput(WebSocket ws, HostPtySession pty, SemaphoreSlim gate, CancellationToken ct)
    {
        var buffer = new byte[HostPtyWireProtocol.MaxFramePayloadBytes];
        var used = 0;
        while (ws.State == WebSocketState.Open && used < buffer.Length)
        {
            var received = await ws.ReceiveAsync(buffer.AsMemory(used), ct);
            if (received.MessageType == WebSocketMessageType.Close)
            {
                break;
            }
            used += received.Count;
            if (!received.EndOfMessage)
            {
                continue;
            }
            var frame = JsonSerializer.Deserialize(buffer.AsSpan(0, used), KernelJsonContext.Default.TerminalWsFrame);
            used = 0;
            switch (frame?.Type)
            {
                case "input" when frame.Data != null:
                    await pty.WriteInputAsync(Encoding.UTF8.GetBytes(frame.Data), ct);
                    break;
                case "resize" when frame.Cols is > 0 and <= 1000 && frame.Rows is > 0 and <= 1000:
                    await pty.ResizeAsync(frame.Cols.Value, frame.Rows.Value, ct);
                    break;
                case "ping":
                    await SendTerminalFrameAsync(ws, gate, new("pong", Timestamp: frame.Timestamp ?? Now), ct);
                    break;
            }
        }
    }

    /// <summary>
    /// 线程安全地向终端 WebSocket 发送单条源生成序列化帧
    /// </summary>
    /// <param name="ws">目标 WebSocket</param>
    /// <param name="sendGate">发送互斥信号量</param>
    /// <param name="frame">终端帧对象</param>
    /// <param name="ct">取消信号</param>
    /// <returns>异步发送任务</returns>
    private static async Task SendTerminalFrameAsync(
        WebSocket ws,
        SemaphoreSlim sendGate,
        TerminalWsFrame frame,
        CancellationToken ct)
    {
        if (ws.State != WebSocketState.Open)
        {
            return;
        }

        var payload = JsonSerializer.SerializeToUtf8Bytes(frame, KernelJsonContext.Default.TerminalWsFrame);
        await sendGate.WaitAsync(ct);
        try
        {
            if (ws.State == WebSocketState.Open)
            {
                await ws.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, ct);
            }
        }
        finally
        {
            sendGate.Release();
        }
    }
}
