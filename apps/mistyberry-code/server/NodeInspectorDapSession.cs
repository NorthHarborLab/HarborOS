using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace MistyBerry.Code.Server;

/// <summary>
/// 在单线程 DAP 调试视图与 Node 的 V8 Inspector 之间转换请求和事件
/// </summary>
internal sealed partial class NodeInspectorDapSession
{
    /// <summary>
    /// 描述暂停期间的作用域或对象以及求值时所需的调用帧
    /// </summary>
    /// <param name="Kind">引用类型</param>
    /// <param name="ObjectId">远程对象标识</param>
    /// <param name="CallFrameId">所属调用帧标识</param>
    /// <param name="ScopeNumber">作用域序号</param>
    private sealed record VariableReference(string Kind, string ObjectId, string CallFrameId, int ScopeNumber = -1);

    /// <summary>
    /// 调试前端连接
    /// </summary>
    private readonly WebSocket dap;

    /// <summary>
    /// 工作区绝对路径
    /// </summary>
    private readonly string root;

    /// <summary>
    /// 会话取消令牌
    /// </summary>
    private readonly CancellationToken token;

    /// <summary>
    /// 目标进程的调试连接
    /// </summary>
    private readonly ClientWebSocket cdp = new();

    /// <summary>
    /// 保护调试前端消息序号和写入
    /// </summary>
    private readonly SemaphoreSlim dapGate = new(1, 1);

    /// <summary>
    /// 保护调试引擎命令与关闭帧写入
    /// </summary>
    private readonly SemaphoreSlim cdpGate = new(1, 1);

    /// <summary>
    /// 串行调度前端请求和引擎事件以隔离暂停状态
    /// </summary>
    private readonly Channel<(bool Request, JsonObject Data)> inbox =
        Channel.CreateBounded<(bool, JsonObject)>(new BoundedChannelOptions(128) { SingleReader = true });

    /// <summary>
    /// 按命令序号关联引擎响应
    /// </summary>
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> pending = new();

    /// <summary>
    /// 初次连接时等待目标进程公布监听地址
    /// </summary>
    private readonly TaskCompletionSource<Uri> endpoint = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 需要在退出时回收的后台任务
    /// </summary>
    private readonly List<Task> workers = [];

    /// <summary>
    /// 已解析脚本与文件地址的映射
    /// </summary>
    private readonly ConcurrentDictionary<string, string> scripts = new();

    /// <summary>
    /// 按本地路径保存的引擎断点标识
    /// </summary>
    private readonly Dictionary<string, HashSet<string>> breakpoints = new();

    /// <summary>
    /// 按栈顺序保存当前暂停的调用帧
    /// </summary>
    private readonly Dictionary<int, JsonObject> frames = new();

    /// <summary>
    /// 当前暂停有效的可展开变量引用
    /// </summary>
    private readonly Dictionary<int, VariableReference> variables = new();

    /// <summary>
    /// 保存本次暂停中作用域快照尚未反映的写入结果
    /// </summary>
    private readonly Dictionary<(string ObjectId, string Name), JsonNode> scopeChanges = new();

    /// <summary>
    /// 目标进程或包管理器父进程
    /// </summary>
    private Process? process;

    /// <summary>
    /// 递增的调试前端消息序号
    /// </summary>
    private int dapSequence;

    /// <summary>
    /// 递增的引擎请求序号
    /// </summary>
    private int cdpSequence;

    /// <summary>
    /// 不跨暂停周期复用的引用编号
    /// </summary>
    private int nextHandle;

    /// <summary>
    /// 是否自动跳过未命中断点的入口暂停
    /// </summary>
    private bool skipEntry;

    /// <summary>
    /// 用于区分单步和主动暂停的原因
    /// </summary>
    private string pauseReason = "pause";

    /// <summary>
    /// 初始化会话并限定工作区范围
    /// </summary>
    /// <param name="dapWebSocket">调试客户端连接</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    private NodeInspectorDapSession(WebSocket dapWebSocket, string rootPath, CancellationToken ct)
    {
        dap = dapWebSocket;
        root = Path.GetFullPath(rootPath);
        token = ct;
        cdp.Options.Proxy = null;
        cdp.Options.KeepAliveInterval = Timeout.InfiniteTimeSpan;
    }

    /// <summary>
    /// 启动独立的调试桥并在连接结束时回收全部资源
    /// </summary>
    /// <param name="dapWebSocket">调试客户端连接</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    internal static async Task RunAsync(WebSocket dapWebSocket, string rootPath, CancellationToken ct)
    {
        using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            using (var reader = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var session = new NodeInspectorDapSession(dapWebSocket, rootPath, lifetime.Token);
                var receive = session.ReadClientAsync(lifetime, reader.Token);
                try
                {
                    await session.DispatchAsync();
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
                {
                }
                finally
                {
                    if (session.process is { } process)
                    {
                        HostProcessRunner.TerminateProcessTree(process);
                    }
                    await session.CloseInspectorAsync();
                    lifetime.Cancel();
                    await Task.WhenAll(session.workers).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    session.cdp.Dispose();
                    session.process?.Dispose();
                    if (dapWebSocket.State == WebSocketState.Open && !ct.IsCancellationRequested)
                    {
                        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
                        {
                            await session.EventAsync("terminated", new(), timeout.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                            if (dapWebSocket.State == WebSocketState.Open)
                            {
                                await dapWebSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token)
                                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                            }
                        }
                    }
                    reader.Cancel();
                    await receive.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    session.dapGate.Dispose();
                    session.cdpGate.Dispose();
                }
            }
        }
    }

    /// <summary>
    /// 从客户端接收完整请求并在断开时取消阻塞中的引擎调用
    /// </summary>
    /// <param name="lifetime">会话生命周期</param>
    /// <param name="ct">连接取消令牌</param>
    /// <returns>异步操作任务</returns>
    private async Task ReadClientAsync(CancellationTokenSource lifetime, CancellationToken ct)
    {
        try
        {
            while (await StdioJsonRpcRelay.ReceiveAsync(dap, ct) is { } data)
            {
                if (JsonNode.Parse(data.Span) is JsonObject request && Text(request, "type") == "request")
                {
                    await inbox.Writer.WriteAsync((true, request), token);
                }
            }
        }
        finally
        {
            lifetime.Cancel();
        }
    }

    /// <summary>
    /// 提取字符串字段并为缺失字段提供空值
    /// </summary>
    /// <param name="node">协议节点</param>
    /// <param name="key">字段名称</param>
    /// <returns>字段文本</returns>
    private static string Text(JsonNode? node, string key) => node?[key]?.GetValue<string>() ?? "";

    /// <summary>
    /// 将消息写入源生成的 JSON 协议流
    /// </summary>
    /// <param name="socket">通信连接</param>
    /// <param name="message">消息内容</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    private static async Task WriteAsync(WebSocket socket, JsonObject message, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, CodeJsonContext.Default.JsonObject);
        await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, ct);
    }

    /// <summary>
    /// 串行发送带递增序号的调试消息
    /// </summary>
    /// <param name="message">消息内容</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    private async Task SendAsync(JsonObject message, CancellationToken ct)
    {
        await dapGate.WaitAsync(ct);
        try
        {
            message["seq"] = ++dapSequence;
            await WriteAsync(dap, message, ct);
        }
        finally
        {
            dapGate.Release();
        }
    }

    /// <summary>
    /// 推送调试事件
    /// </summary>
    /// <param name="name">名称</param>
    /// <param name="body">消息正文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    private Task EventAsync(string name, JsonObject body, CancellationToken ct) =>
        SendAsync(new() { ["type"] = "event", ["event"] = name, ["body"] = body }, ct);

    /// <summary>
    /// 推送一行进程或控制台输出
    /// </summary>
    /// <param name="category">输出类别</param>
    /// <param name="text">输入文本</param>
    /// <returns>异步操作任务</returns>
    private Task OutputAsync(string category, string text) =>
        EventAsync("output", new() { ["category"] = category, ["output"] = text + "\n" }, token);

    /// <summary>
    /// 按请求顺序更新调试状态并为每个请求产生一次响应
    /// </summary>
    /// <returns>异步操作任务</returns>
    private async Task DispatchAsync()
    {
        await foreach (var (request, message) in inbox.Reader.ReadAllAsync(token))
        {
            if (!request)
            {
                await HandleEventAsync(Text(message, "method"), message["params"]!.AsObject());
                continue;
            }
            var command = Text(message, "command");
            var response = new JsonObject
            {
                ["type"] = "response", ["command"] = command, ["request_seq"] = message["seq"]?.DeepClone()
            };
            try
            {
                response["body"] = await HandleAsync(command, message["arguments"]?.AsObject() ?? new());
                response["success"] = true;
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                response["success"] = false;
                response["message"] = ex.Message;
            }
            await SendAsync(response, token);
            if (command == "launch" && response["success"]!.GetValue<bool>())
            {
                await EventAsync("initialized", new(), token);
            }
            if (command is "terminate" or "disconnect" || command == "launch" && !response["success"]!.GetValue<bool>())
            {
                return;
            }
        }
    }

    /// <summary>
    /// 将前端调试命令映射为引擎操作
    /// </summary>
    /// <param name="command">命令名称</param>
    /// <param name="args">请求参数</param>
    /// <returns>调试响应正文</returns>
    private async Task<JsonObject> HandleAsync(string command, JsonObject args)
    {
        switch (command)
        {
            case "initialize":
                return new()
                {
                    ["supportsConfigurationDoneRequest"] = true, ["supportsEvaluateForHovers"] = true,
                    ["supportsSetVariable"] = true, ["supportsSetExpression"] = true,
                    ["supportsConditionalBreakpoints"] = true, ["supportsTerminateRequest"] = true
                };
            case "launch":
                await LaunchAsync(args);
                break;
            case "setBreakpoints":
                return await SetBreakpointsAsync(args);
            case "configurationDone":
                await CallAsync("Runtime.runIfWaitingForDebugger");
                break;
            case "threads":
                return new() { ["threads"] = new JsonArray(new JsonObject { ["id"] = 1, ["name"] = "Node.js Main Thread" }) };
            case "stackTrace":
                return StackTrace(args);
            case "scopes":
                return Scopes(Frame(args));
            case "variables":
                return await VariablesAsync(Reference(args));
            case "setVariable":
                return await SetVariableAsync(Reference(args), Text(args, "name"), Text(args, "value"));
            case "evaluate":
            case "setExpression":
                var frame = Frame(args);
                var frameId = Text(frame, "callFrameId");
                var expression = Text(args, "expression");
                if (command == "setExpression")
                {
                    var assigned = await EvaluateAsync(frameId, $"({expression}) = ({Text(args, "value")})");
                    await RefreshBindingAsync(frame, expression.Trim(), assigned);
                    return Describe(assigned, frameId);
                }
                return Describe(await EvaluateAsync(frameId, expression), frameId, "result");
            case "continue":
            case "next":
            case "stepIn":
            case "stepOut":
            case "pause":
                pauseReason = command is "next" or "stepIn" or "stepOut" ? "step" : "pause";
                await CallAsync(command switch
                {
                    "continue" => "Debugger.resume",
                    "next" => "Debugger.stepOver",
                    "stepIn" => "Debugger.stepInto",
                    "stepOut" => "Debugger.stepOut",
                    _ => "Debugger.pause"
                });
                if (command != "pause")
                {
                    ClearPause();
                }
                if (command == "continue")
                {
                    return new() { ["allThreadsContinued"] = true };
                }
                break;
            case "disconnect":
            case "terminate":
                break;
            default:
                throw new InvalidOperationException("UNSUPPORTED_DAP_COMMAND");
        }
        return new();
    }

    /// <summary>
    /// 仅接受 Node 公布的本机回环调试端点
    /// </summary>
    /// <returns>监听地址匹配器</returns>
    [GeneratedRegex(@"Debugger listening on (ws://127\.0\.0\.1:\d+/\S+)", RegexOptions.CultureInvariant)]
    private static partial Regex InspectorAddress();

    /// <summary>
    /// 启动入口文件或脚本并在执行用户代码前启用调试域
    /// </summary>
    /// <param name="args">请求参数</param>
    /// <returns>异步操作任务</returns>
    private async Task LaunchAsync(JsonObject args)
    {
        if (process != null)
        {
            throw new InvalidOperationException("ALREADY_LAUNCHED");
        }
        var cwd = RunTargetService.WorkspacePath(root, Text(args, "cwd") is { Length: > 0 } dir ? dir : ".");
        var script = Text(args, "scriptName");
        var argv = args["args"]?.AsArray().Select(item => item!.GetValue<string>()).ToArray() ?? [];
        skipEntry = args["stopOnEntry"]?.GetValue<bool>() == false;
        ProcessStartInfo start;
        var bootstrap = false;
        if (script.Length != 0)
        {
            var manager = Text(args, "packageManager");
            start = RunTargetService.ScriptStart(manager.Length > 0 ? manager : RunTargetService.PackageManager(cwd, root),
                script, cwd, argv);
            start.Environment["NODE_OPTIONS"] = "--enable-source-maps --inspect-brk=127.0.0.1:0";
            // 由 Node 执行的包管理器也会继承入口暂停, 必须先放行其自身
            using (var file = File.OpenRead(start.FileName))
            {
                var header = new byte[256];
                var prefix = Encoding.ASCII.GetString(header, 0, file.Read(header));
                bootstrap = prefix.StartsWith("#!", StringComparison.Ordinal) && prefix.Split('\n')[0].Contains("node", StringComparison.Ordinal);
            }
        }
        else
        {
            var program = RunTargetService.WorkspacePath(root, Text(args, "program"));
            if (!File.Exists(program) && !Path.IsPathRooted(Text(args, "program")))
            {
                program = RunTargetService.WorkspacePath(root, Path.Combine(cwd, Text(args, "program")));
            }
            if (!File.Exists(program) || Path.GetExtension(program).ToLowerInvariant() is not (".js" or ".mjs" or ".cjs" or ".ts" or ".mts" or ".cts"))
            {
                throw new ArgumentException("INVALID_NODE_PROGRAM");
            }
            var node = HostProcessRunner.ResolveNodeBinary() ?? throw new InvalidOperationException("NODE_UNAVAILABLE");
            start = new ProcessStartInfo(node, ["--enable-source-maps", "--inspect-brk=127.0.0.1:0", program, .. argv]);
        }
        start.WorkingDirectory = cwd;
        start.UseShellExecute = false;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        HostProcessRunner.ApplyToolchainEnvironment(start);
        process = Process.Start(start) ?? throw new InvalidOperationException("NODE_START_FAILED");
        var stdout = ReadOutputAsync(process.StandardOutput, "stdout", false);
        var stderr = ReadOutputAsync(process.StandardError, "stderr", bootstrap);
        workers.Add(WatchProcessAsync(process, stdout, stderr));
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            var address = await endpoint.Task.WaitAsync(deadline.Token);
            await cdp.ConnectAsync(address, deadline.Token);
        }
        workers.Add(ReadInspectorAsync());
        await CallAsync("Runtime.enable");
        await CallAsync("Debugger.enable");
    }

    /// <summary>
    /// 等待输出全部送达后结束会话
    /// </summary>
    /// <param name="process">目标进程</param>
    /// <param name="stdout">标准输出任务</param>
    /// <param name="stderr">标准错误任务</param>
    /// <returns>异步操作任务</returns>
    private async Task WatchProcessAsync(Process process, Task stdout, Task stderr)
    {
        try
        {
            await Task.WhenAll(process.WaitForExitAsync(token), stdout, stderr);
        }
        finally
        {
            endpoint.TrySetException(new InvalidOperationException("NODE_EXITED_BEFORE_ATTACH"));
            inbox.Writer.TryComplete();
        }
    }

    /// <summary>
    /// 提取调试端点并将两路输出实时转发到前端
    /// </summary>
    /// <param name="input">输入流</param>
    /// <param name="category">输出类别</param>
    /// <param name="bootstrap">是否放行包管理器自身</param>
    /// <returns>异步操作任务</returns>
    private async Task ReadOutputAsync(StreamReader input, string category, bool bootstrap)
    {
        try
        {
            while (await input.ReadLineAsync(token) is { } line)
            {
                if (category == "stderr")
                {
                    var match = InspectorAddress().Match(line);
                    if (match.Success)
                    {
                        var uri = new Uri(match.Groups[1].Value);
                        if (bootstrap || !endpoint.TrySetResult(uri))
                        {
                            await ReleaseLauncherAsync(uri);
                            bootstrap = false;
                        }
                    }
                    else if (line.StartsWith("Waiting for the debugger to disconnect", StringComparison.Ordinal))
                    {
                        await CloseInspectorAsync();
                    }
                }
                await OutputAsync(category, line);
            }
        }
        catch (Exception ex)
        {
            endpoint.TrySetException(ex);
            inbox.Writer.TryComplete();
            throw;
        }
    }

    /// <summary>
    /// 放行包管理器或额外派生的 Node 进程以避免阻塞脚本
    /// </summary>
    /// <param name="url">脚本地址</param>
    /// <returns>异步操作任务</returns>
    private async Task ReleaseLauncherAsync(Uri url)
    {
        using (var socket = new ClientWebSocket())
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                socket.Options.Proxy = null;
                await socket.ConnectAsync(url, timeout.Token);
                await WriteAsync(socket, new() { ["id"] = 1, ["method"] = "Runtime.runIfWaitingForDebugger" }, timeout.Token);
                while (await StdioJsonRpcRelay.ReceiveAsync(socket, timeout.Token) is { } data)
                {
                    if (JsonNode.Parse(data.Span)?["id"]?.GetValue<int>() == 1)
                    {
                        break;
                    }
                }
            }
        }
    }

    /// <summary>
    /// 关闭调试连接以允许等待调试器断开的 Node 正常退出
    /// </summary>
    /// <returns>异步操作任务</returns>
    private async Task CloseInspectorAsync()
    {
        await cdpGate.WaitAsync();
        try
        {
            if (cdp.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
                {
                    await cdp.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            cdp.Abort();
        }
        finally
        {
            cdpGate.Release();
        }
    }

    /// <summary>
    /// 单独读取协议响应避免事件处理与命令等待互相阻塞
    /// </summary>
    /// <returns>异步操作任务</returns>
    private async Task ReadInspectorAsync()
    {
        try
        {
            while (await StdioJsonRpcRelay.ReceiveAsync(cdp, token) is { } data)
            {
                var message = JsonNode.Parse(data.Span)!.AsObject();
                if (message["id"] is { } id)
                {
                    if (pending.TryRemove(id.GetValue<int>(), out var completion))
                    {
                        completion.TrySetResult(message);
                    }
                }
                else if (Text(message, "method") == "Debugger.scriptParsed")
                {
                    var script = message["params"];
                    scripts[Text(script, "scriptId")] = Text(script, "url");
                }
                else if (Text(message, "method") == "Runtime.consoleAPICalled")
                {
                    var args = message["params"]!;
                    var category = Text(args, "type") is "error" or "warning" or "assert" ? "stderr" : "console";
                    await OutputAsync(category, string.Join(' ', args["args"]!.AsArray().Select(arg => Preview(arg!))));
                }
                else if (Text(message, "method") is "Debugger.paused" or "Debugger.resumed")
                {
                    if (!inbox.Writer.TryWrite((false, message)))
                    {
                        throw new IOException("DAP_QUEUE_FULL");
                    }
                }
            }
        }
        finally
        {
            foreach (var completion in pending.Values)
            {
                completion.TrySetException(new IOException("INSPECTOR_DISCONNECTED"));
            }
            if (cdp.State is not (WebSocketState.CloseSent or WebSocketState.Closed))
            {
                inbox.Writer.TryComplete();
            }
        }
    }

    /// <summary>
    /// 按唯一序号发送引擎命令并等待匹配的响应
    /// </summary>
    /// <param name="method">协议方法</param>
    /// <param name="args">请求参数</param>
    /// <returns>引擎结果对象</returns>
    private async Task<JsonObject> CallAsync(string method, JsonObject? args = null)
    {
        var id = Interlocked.Increment(ref cdpSequence);
        var completion = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = completion;
        try
        {
            await cdpGate.WaitAsync(token);
            try
            {
                if (cdp.State != WebSocketState.Open)
                {
                    throw new InvalidOperationException("INSPECTOR_NOT_CONNECTED");
                }
                await WriteAsync(cdp, new() { ["id"] = id, ["method"] = method, ["params"] = args ?? new() }, token);
            }
            finally
            {
                cdpGate.Release();
            }
            var message = await completion.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
            if (message["error"] is { } error)
            {
                throw new InvalidOperationException(Text(error, "message"));
            }
            var result = message["result"]!.AsObject();
            if (result["exceptionDetails"] is { } details)
            {
                throw new InvalidOperationException(details["exception"]?["description"]?.GetValue<string>() ?? Text(details, "text"));
            }
            return result;
        }
        finally
        {
            pending.TryRemove(id, out _);
        }
    }

    /// <summary>
    /// 以文件地址和转义路径两种形式替换指定文件的断点
    /// </summary>
    /// <param name="args">请求参数</param>
    /// <returns>断点校验结果</returns>
    private async Task<JsonObject> SetBreakpointsAsync(JsonObject args)
    {
        var path = RunTargetService.WorkspacePath(root, Text(args["source"], "path"));
        if (breakpoints.TryGetValue(path, out var old))
        {
            foreach (var id in old.ToArray())
            {
                await CallAsync("Debugger.removeBreakpoint", new() { ["breakpointId"] = id });
                old.Remove(id);
            }
        }
        var ids = breakpoints[path] = [];
        var results = new JsonArray();
        var url = new UriBuilder(Uri.UriSchemeFile, "") { Path = path }.Uri.AbsoluteUri;
        var pattern = "^(?:file://)?" + Regex.Escape(path) + "$";
        var requested = args["breakpoints"]?.AsArray() ?? args["lines"]?.AsArray() ?? [];
        foreach (var item in requested)
        {
            var line = (item is JsonObject ? item["line"] : item)?.GetValue<int>() ?? 0;
            var condition = item is JsonObject ? Text(item, "condition") : "";
            var result = new JsonObject { ["line"] = line, ["verified"] = false };
            results.Add((JsonNode)result);
            if (line < 1)
            {
                continue;
            }
            foreach (var key in new[] { "url", "urlRegex" })
            {
                var parameters = new JsonObject { ["lineNumber"] = line - 1, [key] = key == "url" ? url : pattern };
                if (condition.Length > 0)
                {
                    parameters["condition"] = condition;
                }
                try
                {
                    var installed = await CallAsync("Debugger.setBreakpointByUrl", parameters);
                    ids.Add(Text(installed, "breakpointId"));
                    result["verified"] = true;
                    result.Remove("message");
                    if (installed["locations"] is JsonArray { Count: > 0 } locations)
                    {
                        result["line"] = locations[0]!["lineNumber"]!.GetValue<int>() + 1;
                    }
                }
                catch (InvalidOperationException ex) when (cdp.State == WebSocketState.Open)
                {
                    if (!result["verified"]!.GetValue<bool>())
                    {
                        result["message"] = ex.Message;
                    }
                }
            }
        }
        return new() { ["breakpoints"] = results };
    }

    /// <summary>
    /// 清除上次暂停时分配的全部临时引用
    /// </summary>
    private void ClearPause()
    {
        frames.Clear();
        variables.Clear();
        scopeChanges.Clear();
    }

    /// <summary>
    /// 缓存暂停帧并转发执行状态
    /// </summary>
    /// <param name="method">协议方法</param>
    /// <param name="args">请求参数</param>
    /// <returns>异步操作任务</returns>
    private async Task HandleEventAsync(string method, JsonObject args)
    {
        switch (method)
        {
            case "Debugger.resumed":
                ClearPause();
                await EventAsync("continued", new() { ["threadId"] = 1, ["allThreadsContinued"] = true }, token);
                break;
            case "Debugger.paused":
                ClearPause();
                var reason = args["hitBreakpoints"] is JsonArray { Count: > 0 } ? "breakpoint" : Text(args, "reason") switch
                {
                    "Break on start" => "entry",
                    "exception" or "promiseRejection" => "exception",
                    "step" => "step",
                    "debugCommand" => "pause",
                    _ => pauseReason
                };
                pauseReason = "pause";
                if (reason == "entry" && skipEntry)
                {
                    skipEntry = false;
                    await CallAsync("Debugger.resume");
                    return;
                }
                foreach (var frame in args["callFrames"]!.AsArray())
                {
                    frames.Add(++nextHandle, frame!.AsObject());
                }
                await EventAsync("stopped", new() { ["threadId"] = 1, ["reason"] = reason, ["allThreadsStopped"] = true }, token);
                break;
        }
    }

    /// <summary>
    /// 按分页参数将引擎位置转换为本地文件和从一开始的行列
    /// </summary>
    /// <param name="args">请求参数</param>
    /// <returns>前端调用栈</returns>
    private JsonObject StackTrace(JsonObject args)
    {
        var start = args["startFrame"]?.GetValue<int>() ?? 0;
        var levels = args["levels"]?.GetValue<int>() ?? 0;
        var result = new JsonArray();
        foreach (var (id, frame) in frames.Skip(start).Take(levels > 0 ? levels : frames.Count))
        {
            var location = frame["location"]!;
            var url = Text(frame, "url");
            if (url.Length == 0)
            {
                url = scripts.GetValueOrDefault(Text(location, "scriptId"), "");
            }
            var path = Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile ? uri.LocalPath : url;
            result.Add((JsonNode)new JsonObject
            {
                ["id"] = id, ["name"] = Text(frame, "functionName") is { Length: > 0 } name ? name : "(anonymous)",
                ["source"] = new JsonObject { ["name"] = Path.GetFileName(path), ["path"] = path },
                ["line"] = location["lineNumber"]!.GetValue<int>() + 1,
                ["column"] = (location["columnNumber"]?.GetValue<int>() ?? 0) + 1
            });
        }
        return new() { ["stackFrames"] = result, ["totalFrames"] = frames.Count };
    }

    /// <summary>
    /// 查找指定帧或默认选取栈顶帧
    /// </summary>
    /// <param name="args">请求参数</param>
    /// <returns>有效调用帧</returns>
    private JsonObject Frame(JsonObject args)
    {
        var id = args["frameId"]?.GetValue<int>() ?? frames.Keys.FirstOrDefault();
        return frames.GetValueOrDefault(id) ?? throw new InvalidOperationException("INVALID_FRAME");
    }

    /// <summary>
    /// 查找当前暂停有效的变量引用
    /// </summary>
    /// <param name="args">请求参数</param>
    /// <returns>作用域或对象引用</returns>
    private VariableReference Reference(JsonObject args) =>
        variables.GetValueOrDefault(args["variablesReference"]?.GetValue<int>() ?? 0)
        ?? throw new InvalidOperationException("INVALID_VARIABLE_REFERENCE");

    /// <summary>
    /// 分配作用域或可展开对象的独立引用编号
    /// </summary>
    /// <param name="reference">变量引用</param>
    /// <returns>新编号</returns>
    private int Register(VariableReference reference)
    {
        variables.Add(++nextHandle, reference);
        return nextHandle;
    }

    /// <summary>
    /// 生成作用域列表并保留引擎作用域原始下标
    /// </summary>
    /// <param name="frame">调用帧</param>
    /// <returns>前端作用域集合</returns>
    private JsonObject Scopes(JsonObject frame)
    {
        var scopes = new JsonArray();
        var chain = frame["scopeChain"]!.AsArray();
        for (var i = 0; i < chain.Count; i++)
        {
            var scope = chain[i]!;
            var type = Text(scope, "type");
            var id = Text(scope["object"], "objectId");
            if (id.Length == 0)
            {
                continue;
            }
            var name = type switch
            {
                "local" => "局部变量 (Locals)",
                "closure" => "闭包 (Closure)",
                "block" => "块作用域 (Block)",
                "module" => "模块 (Module)",
                "global" => "全局 (Global)",
                _ => type
            };
            scopes.Add((JsonNode)new JsonObject
            {
                ["name"] = name, ["expensive"] = type == "global",
                ["variablesReference"] = Register(new("scope", id, Text(frame, "callFrameId"), i))
            });
        }
        return new() { ["scopes"] = scopes };
    }

    /// <summary>
    /// 格式化基础值, 特殊数值或对象的有限属性预览
    /// </summary>
    /// <param name="remote">远程对象</param>
    /// <returns>可读值文本</returns>
    private static string Preview(JsonNode remote)
    {
        if (remote.AsObject().ContainsKey("value"))
        {
            return remote["value"]?.ToString() ?? "null";
        }
        if (remote["unserializableValue"] is { } special)
        {
            return special.ToString();
        }
        var description = remote["description"]?.ToString() ?? Text(remote, "type");
        if (remote["preview"]?["properties"] is JsonArray { Count: > 0 } props)
        {
            var parts = props.Take(5).Select(p => $"{Text(p, "name")}: {p?["value"] ?? p?["type"]}");
            var more = props.Count > 5 || remote["preview"]?["overflow"]?.GetValue<bool>() == true ? ", …" : "";
            return description + " { " + string.Join(", ", parts) + more + " }";
        }
        return description;
    }

    /// <summary>
    /// 将远程对象转换为调试变量或表达式结果并保留所属帧
    /// </summary>
    /// <param name="remote">远程对象</param>
    /// <param name="callFrameId">远程调用帧标识</param>
    /// <param name="key">字段名称</param>
    /// <returns>携带类型及可展开引用的值</returns>
    private JsonObject Describe(JsonNode remote, string callFrameId, string key = "value")
    {
        var type = Text(remote, "type");
        var subtype = Text(remote, "subtype");
        var id = Text(remote, "objectId");
        var expandable = id.Length > 0 && subtype != "null" && type is "object" or "function";
        return new()
        {
            [key] = Preview(remote), ["type"] = subtype.Length > 0 ? subtype : type,
            ["variablesReference"] = expandable ? Register(new("object", id, callFrameId)) : 0
        };
    }

    /// <summary>
    /// 按需获取一层自有属性并为子对象分配可继续展开的引用
    /// </summary>
    /// <param name="reference">变量引用</param>
    /// <returns>变量列表</returns>
    private async Task<JsonObject> VariablesAsync(VariableReference reference)
    {
        var response = await CallAsync("Runtime.getProperties", new()
        {
            ["objectId"] = reference.ObjectId, ["ownProperties"] = true, ["generatePreview"] = true
        });
        var result = new JsonArray();
        foreach (var property in response["result"]!.AsArray())
        {
            var name = Text(property, "name");
            var value = scopeChanges.GetValueOrDefault((reference.ObjectId, name)) ?? property!["value"];
            var item = value != null ? Describe(value, reference.CallFrameId)
                : new JsonObject { ["value"] = "(accessor)", ["type"] = "accessor", ["variablesReference"] = 0 };
            item["name"] = name;
            result.Add((JsonNode)item);
        }
        return new() { ["variables"] = result };
    }

    /// <summary>
    /// 将简单标识符的赋值结果关联到词法链上最近的同名绑定
    /// </summary>
    /// <param name="frame">调用帧</param>
    /// <param name="name">赋值左侧标识符</param>
    /// <param name="remote">赋值后的远程值</param>
    /// <returns>异步操作任务</returns>
    private async Task RefreshBindingAsync(JsonObject frame, string name, JsonNode remote)
    {
        if (name.Any(c => !char.IsLetterOrDigit(c) && c is not ('_' or '$')))
        {
            return;
        }
        foreach (var scope in frame["scopeChain"]!.AsArray())
        {
            var id = Text(scope?["object"], "objectId");
            if (id.Length == 0 || Text(scope, "type") == "global")
            {
                continue;
            }
            var properties = await CallAsync("Runtime.getProperties", new() { ["objectId"] = id, ["ownProperties"] = true });
            if (properties["result"]!.AsArray().Any(item => Text(item, "name") == name))
            {
                scopeChanges[(id, name)] = remote;
                return;
            }
        }
    }

    /// <summary>
    /// 在所属调用帧中执行表达式并保留远程对象身份
    /// </summary>
    /// <param name="callFrameId">远程调用帧标识</param>
    /// <param name="expression">求值表达式</param>
    /// <returns>求值所得的远程对象</returns>
    private async Task<JsonNode> EvaluateAsync(string callFrameId, string expression)
    {
        var result = await CallAsync("Debugger.evaluateOnCallFrame", new()
        {
            ["callFrameId"] = callFrameId, ["expression"] = expression,
            ["generatePreview"] = true, ["returnByValue"] = false
        });
        return result["result"]!;
    }

    /// <summary>
    /// 保留引用, 特殊值和空值语义并将未定义值转为空参数
    /// </summary>
    /// <param name="remote">远程对象</param>
    /// <returns>引擎调用参数</returns>
    private static JsonObject CallArgument(JsonNode remote)
    {
        foreach (var key in new[] { "objectId", "unserializableValue", "value" })
        {
            if (remote.AsObject().TryGetPropertyValue(key, out var value))
            {
                return new() { [key] = value?.DeepClone() };
            }
        }
        return new();
    }

    /// <summary>
    /// 在所属帧求值后分别写入词法作用域或远程对象属性
    /// </summary>
    /// <param name="reference">变量引用</param>
    /// <param name="name">名称</param>
    /// <param name="expression">求值表达式</param>
    /// <returns>更新后的变量描述</returns>
    private async Task<JsonObject> SetVariableAsync(VariableReference reference, string name, string expression)
    {
        var remote = await EvaluateAsync(reference.CallFrameId, expression);
        var argument = CallArgument(remote);
        if (reference.Kind == "scope")
        {
            await CallAsync("Debugger.setVariableValue", new()
            {
                ["scopeNumber"] = reference.ScopeNumber, ["variableName"] = name,
                ["newValue"] = argument, ["callFrameId"] = reference.CallFrameId
            });
            scopeChanges[(reference.ObjectId, name)] = remote;
        }
        else
        {
            var response = await CallAsync("Runtime.callFunctionOn", new()
            {
                ["objectId"] = reference.ObjectId,
                ["functionDeclaration"] = "function(k, v) { this[k] = v; return this[k]; }",
                ["arguments"] = new JsonArray(new JsonObject { ["value"] = name }, argument),
                ["generatePreview"] = true
            });
            remote = response["result"]!;
        }
        return Describe(remote, reference.CallFrameId);
    }
}
