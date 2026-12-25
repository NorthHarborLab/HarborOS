using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Harbor.HostBridge;
using Harbor.Kernel.Contracts;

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
        routes.MapPost("/system/terminal/ticket", invoke(api =>
            api.WithSudoAccess("harbor-terminal", async () => await api.IssueTerminalTicket(await api.Read(KernelJsonContext.Default.TerminalTicketInput)), "terminal.session.ticket")));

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
        var label = $"local@{Environment.MachineName}";
        var payload = "local";

        if (!string.IsNullOrWhiteSpace(input.ProfileId))
        {
            var profile = await Ops.QuerySingleOrDefaultAsync(
                "SELECT id, host, port, username FROM ssh_profiles WHERE id=$id",
                r => new { Id = r.GetString(0), Host = r.GetString(1), Port = (int)r.GetInt64(2), User = r.GetString(3) },
                p => p.AddWithValue("$id", input.ProfileId.Trim()),
                Ct);
            if (profile is null)
            {
                return Error(404, "not_found");
            }

            label = $"{profile.User}@{profile.Host}:{profile.Port}";
            payload = $"ssh|{profile.Host}|{profile.Port.ToString(CultureInfo.InvariantCulture)}|{profile.User}";
        }

        AuditTarget = label;
        var ticket = Tickets.IssueTicket(TerminalTicketPurpose, payload, TimeSpan.FromSeconds(60));
        var wsPath = $"/api/system/terminal/ws?ticket={Uri.EscapeDataString(ticket)}";
        return Results.Json(new TerminalTicketDto(ticket, wsPath, label), KernelJsonContext.Default.TerminalTicketDto);
    }

    /// <summary>
    /// 核销单次终端票据并将连接升级为双向环境净化 Shell 或 SSH WebSocket 会话
    /// </summary>
    /// <param name="http">当前 HTTP 上下文</param>
    /// <returns>会话执行任务</returns>
    private static async Task HandleTerminalWebSocketAsync(HttpContext http)
    {
        var ticketStore = http.RequestServices.GetRequiredService<Harbor.Crypto.OneTimeTicketStore>();
        var ticket = http.Request.Query["ticket"].ToString();
        if (string.IsNullOrWhiteSpace(ticket) ||
            !ticketStore.TryConsumeTicket(ticket, TerminalTicketPurpose, out var payload))
        {
            await KernelLocalizer.Error(http, StatusCodes.Status401Unauthorized, "terminal_ticket_invalid")
                .ExecuteAsync(http);
            return;
        }

        if (!http.WebSockets.IsWebSocketRequest)
        {
            await KernelLocalizer.Error(http, StatusCodes.Status400BadRequest, "validation_failed")
                .ExecuteAsync(http);
            return;
        }

        var kernelOptions = http.RequestServices.GetRequiredService<Configuration.KernelOptions>();
        using var ws = await http.WebSockets.AcceptWebSocketAsync();
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        using var sendGate = new SemaphoreSlim(1, 1);

        var psi = BuildTerminalProcessStartInfo(payload, kernelOptions.WorkspaceDirectory);
        using var process = Process.Start(psi);
        if (process is null)
        {
            await SendTerminalFrameAsync(ws, sendGate, new TerminalWsFrame("error", "Failed to start shell process"), sessionCts.Token);
            return;
        }

        try
        {
            await SendTerminalFrameAsync(ws, sendGate, new TerminalWsFrame("ready", $"Connected ({payload})\n"), sessionCts.Token);
            var stdoutPump = PumpStreamToWebSocketAsync(process.StandardOutput.BaseStream, ws, sendGate, sessionCts.Token);
            var stderrPump = PumpStreamToWebSocketAsync(process.StandardError.BaseStream, ws, sendGate, sessionCts.Token);
            var inputPump = PumpWebSocketToProcessAsync(ws, process, sessionCts);

            var exitTask = process.WaitForExitAsync(sessionCts.Token);
            await Task.WhenAny(inputPump, exitTask);
            await Task.WhenAny(Task.WhenAll(stdoutPump, stderrPump), Task.Delay(350));

            if (ws.State == WebSocketState.Open)
            {
                var code = process.HasExited ? process.ExitCode : 0;
                await SendTerminalFrameAsync(ws, sendGate, new TerminalWsFrame("exit", string.Empty, code), CancellationToken.None);
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "closed", CancellationToken.None);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (WebSocketException)
        {
        }
        finally
        {
            await sessionCts.CancelAsync();
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
            }
        }
    }

    /// <summary>
    /// 按票据载荷构造经过环境变量白名单净化的本机 Bash 或远端 SSH 启动参数
    /// </summary>
    /// <param name="payload">已核验的票据载荷</param>
    /// <param name="workspaceDir">默认工作区根目录</param>
    /// <returns>安全的 ProcessStartInfo 实例</returns>
    private static ProcessStartInfo BuildTerminalProcessStartInfo(string payload, string workspaceDir)
    {
        ProcessStartInfo psi;
        if (payload.StartsWith("ssh|", StringComparison.Ordinal))
        {
            var parts = payload.Split('|', 4);
            var sshBinary = File.Exists("/usr/bin/ssh") ? "/usr/bin/ssh" : "ssh";
            psi = new ProcessStartInfo(sshBinary)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = workspaceDir,
            };
            psi.ArgumentList.Add("-tt");
            psi.ArgumentList.Add("-o");
            psi.ArgumentList.Add("BatchMode=yes");
            psi.ArgumentList.Add("-o");
            psi.ArgumentList.Add("ConnectTimeout=8");
            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add(parts[2]);
            psi.ArgumentList.Add($"{parts[3]}@{parts[1]}");
        }
        else
        {
            var shell = File.Exists("/bin/bash") ? "/bin/bash" : "/bin/sh";
            psi = new ProcessStartInfo(shell)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Directory.Exists(workspaceDir) ? workspaceDir : Environment.CurrentDirectory,
            };
            if (shell.EndsWith("bash", StringComparison.Ordinal))
            {
                psi.ArgumentList.Add("--noprofile");
                psi.ArgumentList.Add("--norc");
            }
        }

        HostEnvironmentSanitizer.Sanitize(psi, new Dictionary<string, string>
        {
            ["TERM"] = "xterm-256color",
            ["LC_ALL"] = "C.UTF-8",
        });
        return psi;
    }

    /// <summary>
    /// 持续读取子进程输出流并封装为 JSON 文本帧推送至 WebSocket
    /// </summary>
    /// <param name="stream">标准输出或错误流</param>
    /// <param name="ws">活跃 WebSocket</param>
    /// <param name="sendGate">发送互斥信号量</param>
    /// <param name="ct">取消信号</param>
    /// <returns>流转发任务</returns>
    private static async Task PumpStreamToWebSocketAsync(
        Stream stream,
        WebSocket ws,
        SemaphoreSlim sendGate,
        CancellationToken ct)
    {
        var buffer = new byte[4096];
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            var read = await stream.ReadAsync(buffer, ct);
            if (read <= 0)
            {
                break;
            }

            var chunk = Encoding.UTF8.GetString(buffer, 0, read);
            await SendTerminalFrameAsync(ws, sendGate, new TerminalWsFrame("output", chunk), ct);
        }
    }

    /// <summary>
    /// 持续接收前端 WebSocket 指令帧并写入子进程标准输入
    /// </summary>
    /// <param name="ws">活跃 WebSocket</param>
    /// <param name="process">目标 Shell 子进程</param>
    /// <param name="sessionCts">会话取消源</param>
    /// <returns>接收转发任务</returns>
    private static async Task PumpWebSocketToProcessAsync(
        WebSocket ws,
        Process process,
        CancellationTokenSource sessionCts)
    {
        var buffer = new byte[8192];
        while (!sessionCts.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            var result = await ws.ReceiveAsync(buffer, sessionCts.Token);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                break;
            }

            var rawText = Encoding.UTF8.GetString(buffer, 0, result.Count);
            TerminalWsFrame? frame = null;
            try
            {
                frame = JsonSerializer.Deserialize(rawText, KernelJsonContext.Default.TerminalWsFrame);
            }
            catch (JsonException)
            {
            }

            var inputData = frame?.Type == "input" ? frame.Data : rawText;
            if (!string.IsNullOrEmpty(inputData) && !process.HasExited)
            {
                await process.StandardInput.WriteAsync(inputData.AsMemory(), sessionCts.Token);
                await process.StandardInput.FlushAsync(sessionCts.Token);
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
