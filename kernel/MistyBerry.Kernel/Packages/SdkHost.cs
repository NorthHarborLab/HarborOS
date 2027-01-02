using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 实现受应用能力约束的宿主机调用
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 按应用和随机会话标识隔离终端
    /// </summary>
    private readonly ConcurrentDictionary<(string App, string Id), Terminal> terminals = new();

    /// <summary>
    /// 保存有界终端输出和绝对字符游标
    /// </summary>
    /// <param name="session">伪终端会话</param>
    private sealed class Terminal(HostPtySession session)
    {
        /// <summary>
        /// 底层伪终端会话
        /// </summary>
        internal HostPtySession Session => session;

        /// <summary>
        /// 最近的终端输出
        /// </summary>
        private readonly StringBuilder output = new();

        /// <summary>
        /// 已淘汰字符数量
        /// </summary>
        private long offset;

        /// <summary>
        /// 向调用方报告进程结束时的退出状态
        /// </summary>
        private int? exit;

        /// <summary>
        /// 保留最新输出并发布终端退出状态
        /// </summary>
        /// <param name="frame">终端帧对象</param>
        /// <returns>异步任务</returns>
        internal Task Append(TerminalWsFrame frame)
        {
            lock (output)
            {
                if (frame.ExitCode != null)
                {
                    exit = frame.ExitCode;
                }
                output.Append(frame.Data);
                if (output.Length > 1048576)
                {
                    var drop = output.Length - 1048576;
                    if (char.IsLowSurrogate(output[drop]))
                    {
                        drop++;
                    }
                    output.Remove(0, drop);
                    offset += drop;
                }
            }
            return Task.CompletedTask;
        }

        /// <summary>
        /// 按绝对偏移读取可用输出
        /// </summary>
        /// <param name="after">已读取的字符偏移</param>
        /// <returns>处理结果</returns>
        internal MistyBerrySdkHostPtyOutputResponse Read(long after)
        {
            lock (output)
            {
                var index = (int)Math.Clamp(after - offset, 0, output.Length);
                return new(output.ToString(index, output.Length - index), offset + output.Length, exit.HasValue, exit);
            }
        }

        /// <summary>
        /// 独占终端读取循环直至进程结束
        /// </summary>
        /// <returns>异步任务</returns>
        internal async Task Pump()
        {
            try
            {
                await PumpPtyAsync(session, Append, CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
            {
                await Append(new("exit", ExitCode: -1));
            }
            finally
            {
                await session.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// 从受信调用上下文推导执行身份并禁止隐式使用代理特权
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="app">软件标识</param>
    /// <param name="asCaller">是否使用调用账号身份</param>
    /// <returns>处理结果</returns>
    private int ExecutionUid(HttpContext ctx, string app, bool? asCaller)
    {
        var caller = supervisor.ResolveCaller(app, ctx.Request.Headers);
        if (asCaller == true && caller == null)
        {
            throw new UnauthorizedAccessException();
        }
        var uid = asCaller != false && caller?.LinuxUid is { } actor ? actor : LinuxPeerCredentials.GetCurrentEffectiveUid();
        if (uid == 0 && caller?.SudoActive != true)
        {
            throw new UnauthorizedAccessException();
        }
        return checked((int)uid);
    }

    /// <summary>
    /// 将裸可执行程序名按受控路径列表解析为绝对路径
    /// </summary>
    /// <param name="executable">原始可执行程序名或绝对路径</param>
    /// <param name="caller">可选调用者身份用于探测个人工具目录</param>
    /// <returns>解析后的绝对路径或原始输入</returns>
    private static string ResolveExecutablePath(string executable, MistyBerryCallerIdentity? caller)
    {
        if (string.IsNullOrWhiteSpace(executable) || Path.IsPathFullyQualified(executable))
        {
            return executable;
        }

        if (executable.Contains('/') || executable.Contains('\\') || executable.Contains('\0'))
        {
            return executable;
        }

        var searchDirs = new List<string>();
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            searchDirs.Add(dir);
        }

        if (caller?.LinuxUid is { } callerUid)
        {
            var home = new LinuxPasswdReader(shadowPath: null).FindByUid(checked((int)callerUid))?.HomeDirectory;
            if (!string.IsNullOrWhiteSpace(home))
            {
                searchDirs.Add(Path.Combine(home, ".local", "bin"));
            }
        }

        searchDirs.Add("/usr/local/bin");
        searchDirs.Add("/usr/bin");
        searchDirs.Add("/bin");

        foreach (var dir in searchDirs)
        {
            var candidate = Path.Combine(dir, executable);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return executable;
    }

    /// <summary>
    /// 将命令参数与服务端确定的身份发送至代理
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> ExecuteHost(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var input = await Input(ctx, Sdk.MistyBerrySdkHostExecRequest);
        var timeout = Math.Clamp(input.TimeoutSeconds ?? 30, 1, 300);
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        var executable = ResolveExecutablePath(input.Executable, caller);
        var payload = new HostSdkExecPayload(executable, input.Arguments.ToArray(), input.WorkingDirectory ?? identity.DataDirectory,
            timeout, ExecutionUid(ctx, identity.AppId, input.RunAsCallerUid));
        var json = HostBridgeJsonContext.Default;
        var authToken = (agent as UnixSocketHostClient)?.AuthToken;
        var client = agent is UnixSocketHostClient or null
            ? new UnixSocketHostClient(options.HostAgentSocketPath, TimeSpan.FromSeconds(timeout + 5), authToken)
            : agent;
        var result = await client.InvokeAsync("host.sdk.exec", JsonSerializer.Serialize(payload, json.HostSdkExecPayload),
            json.HostSdkExecResult, ctx.RequestAborted);
        return Results.Json(new MistyBerrySdkHostExecResponse(result.ExitCode, result.Stdout, result.Stderr, result.TimedOut), Sdk.MistyBerrySdkHostExecResponse);
    }

    /// <summary>
    /// 转发受控容器引擎请求
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> Docker(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var input = await Input(ctx, Sdk.MistyBerrySdkDockerProxyRequest);
        var json = HostBridgeJsonContext.Default;
        var payload = new HostDockerProxyPayload(input.Method, input.Path, input.BodyJson);
        var result = await (agent ?? new UnixSocketHostClient(options.HostAgentSocketPath)).InvokeAsync("host.docker.proxy",
            JsonSerializer.Serialize(payload, json.HostDockerProxyPayload), json.HostDockerProxyResult, ctx.RequestAborted);
        return Results.Json(new MistyBerrySdkDockerProxyResponse(result.StatusCode, result.Body, result.ContentType), Sdk.MistyBerrySdkDockerProxyResponse);
    }

    /// <summary>
    /// 创建, 操作或关闭当前应用的伪终端
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> Pty(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var app = identity.AppId;
        if (ctx.Request.RouteValues["sessionId"] is not string id)
        {
            var input = await Input(ctx, Sdk.MistyBerrySdkHostPtyOpenRequest);
            var caller = supervisor.Caller(app, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
            var executable = ResolveExecutablePath(input.Executable, caller);
            var uid = ExecutionUid(ctx, app, input.RunAsCallerUid);
            var start = new HostPtyStartPayload(uid, input.WorkingDirectory ?? identity.DataDirectory, executable,
                input.Cols, input.Rows, input.Arguments?.ToArray(), uid == 0);
            var created = new Terminal(await StartPtyAsync(options.HostAgentSocketPath, start, ct));
            var token = Guid.NewGuid().ToString("N");
            terminals[(app, token)] = created;
            _ = created.Pump();
            return Results.Json(new MistyBerrySdkHostPtyOpenResponse(token), Sdk.MistyBerrySdkHostPtyOpenResponse);
        }
        if (!terminals.TryGetValue((app, id), out var terminal))
        {
            return Error(ctx, 404, "not_found");
        }
        switch (ctx.Request.Path.Value!.Split('/')[^1])
        {
            case "read":
                long.TryParse(ctx.Request.Query["afterOffset"], out var after);
                return Results.Json(terminal.Read(Math.Max(0, after)), Sdk.MistyBerrySdkHostPtyOutputResponse);
            case "resize":
                var size = await Input(ctx, Sdk.MistyBerrySdkHostPtyResizeRequest);
                await terminal.Session.ResizeAsync(size.Cols, size.Rows, ct);
                break;
            case "input":
                var input = await Input(ctx, Sdk.MistyBerrySdkHostPtyInputRequest);
                await terminal.Session.WriteInputAsync(Encoding.UTF8.GetBytes(input.Data), ct);
                break;
            default:
                if (terminals.TryRemove((app, id), out var removed))
                {
                    await removed.Session.DisposeAsync();
                }
                break;
        }
        return Results.NoContent();
    }

    /// <summary>
    /// 启动同身份本地伪终端或通过主机代理切换身份
    /// </summary>
    /// <param name="socket">主机代理套接字路径</param>
    /// <param name="start">经过身份核验的终端启动参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>活跃伪终端会话</returns>
    private static Task<HostPtySession> StartPtyAsync(string socket, HostPtyStartPayload start, CancellationToken ct)
    {
        var binary = Path.Combine(AppContext.BaseDirectory, "mistyberry-host-agent");
        if (!File.Exists(binary))
        {
            var output = new DirectoryInfo(AppContext.BaseDirectory);
            var project = output.Parent?.Parent?.Parent;
            if (project?.Name == "MistyBerry.Kernel" && output.Parent?.Parent?.Name == "bin")
            {
                binary = Path.GetFullPath(Path.Combine(project.FullName, "..", "MistyBerry.HostAgent", "bin",
                    output.Parent.Name, output.Name, "mistyberry-host-agent"));
            }
        }

        if (!File.Exists(binary) && File.Exists(socket))
        {
            return HostPtySession.StartViaHostAgentAsync(socket, start, ct, SystemTools.AiCliRpcClient.DefaultHostAgentAuthToken);
        }

        return HostPtySession.StartAsync(
            socket,
            start,
            ct,
            File.Exists(binary) ? new HostAgentWorkerCommand(binary, []) : null,
            SystemTools.AiCliRpcClient.DefaultHostAgentAuthToken);
    }

    /// <summary>
    /// 跨帧保留未完成的多字节 UTF-8 字符并向回调转发终端输出与退出帧
    /// </summary>
    /// <param name="pty">主机伪终端会话</param>
    /// <param name="send">终端帧发送委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步泵送任务</returns>
    private static async Task PumpPtyAsync(HostPtySession pty, Func<TerminalWsFrame, Task> send, CancellationToken ct)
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
}
