using System.Diagnostics;
using System.Text.Json.Nodes;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 在独占管道内按已授权步骤验证开发页面, 不向主世界注入脚本
/// </summary>
internal sealed partial class CdpPipeClient
{
    /// <summary>
    /// 只有单次验证专用的管道才安装拦截器
    /// </summary>
    private volatile Verification? _verification;

    /// <summary>
    /// 限制使用同一管道执行多次计划, 包括失败后的重试
    /// </summary>
    /// <param name="channel">固定预览端口的资源读取器</param>
    /// <param name="plan">经服务端复核的计划</param>
    /// <param name="ct">执行截止与撤销令牌</param>
    /// <returns>有序步骤结果和用户要求的证据</returns>
    internal Task<JsonObject> VerifyAsync(PreviewChannel channel, VerificationPlan plan, CancellationToken ct)
    {
        plan.Validate();
        var run = new Verification(this, GetActiveCdpSessionId(), channel, ct);
        if (Interlocked.CompareExchange(ref _verification, run, null) is not null)
        {
            throw new InvalidOperationException();
        }
        return run.ExecuteAsync(plan);
    }

    /// <summary>
    /// 关联开发页面的资源拦截, 固定检查脚本与截图时序
    /// </summary>
    /// <param name="pipe">本轮独占的浏览器管道</param>
    /// <param name="session">唯一允许的页面会话</param>
    /// <param name="channel">预览资源通道</param>
    /// <param name="ct">执行时限</param>
    private sealed class Verification(CdpPipeClient pipe, string session, PreviewChannel channel, CancellationToken ct)
    {
        /// <summary>
        /// 当前绑定的调试会话
        /// </summary>
        internal string Session { get; } = session;

        /// <summary>
        /// 未捕获异常和控制台错误计数
        /// </summary>
        private int _errors;

        /// <summary>
        /// 控制台警告计数
        /// </summary>
        private int _warnings;

        /// <summary>
        /// 只统计错误类别, 请求处理不得阻塞管道接收循环
        /// </summary>
        /// <param name="method">来自浏览器的事件名</param>
        /// <param name="data">事件参数</param>
        internal void Observe(string method, JsonObject data)
        {
            switch (method)
            {
                case "Fetch.requestPaused":
                    _ = FulfillAsync(data);
                    break;
                case "Runtime.exceptionThrown":
                case "Runtime.consoleAPICalled" when data["type"]?.ToString() == "error":
                    Interlocked.Increment(ref _errors);
                    break;
                case "Runtime.consoleAPICalled" when data["type"]?.ToString() == "warning":
                    Interlocked.Increment(ref _warnings);
                    break;
            }
        }

        /// <summary>
        /// 每个挂起请求只能被合成响应或拒绝, 不转回普通网络
        /// </summary>
        /// <param name="request">被拦截的请求</param>
        /// <returns>处理响应的任务</returns>
        private async Task FulfillAsync(JsonObject request)
        {
            try
            {
                var data = await channel.ReadAsync(request, ct);
                var reply = data ?? new JsonObject { ["errorReason"] = "BlockedByClient" };
                reply["requestId"] = request["requestId"]?.ToString();
                await Call(data is null ? "Fetch.failRequest" : "Fetch.fulfillRequest", reply);
            }
            catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or IOException)
            {
                // 导航销毁旧请求或用户已取消本轮, 不重放。
            }
        }

        /// <summary>
        /// 使用同一个目标与验证时限
        /// </summary>
        /// <param name="method">固定调试命令</param>
        /// <param name="args">命令参数</param>
        /// <returns>调试响应</returns>
        private Task<JsonObject> Call(string method, JsonObject? args = null) =>
            pipe.SendCommandAsync(method, args ?? new JsonObject(), Session, ct);

        /// <summary>
        /// 在隔离世界读取可见状态, 只以参数传递外部输入, 拒绝不唯一及敏感控件
        /// </summary>
        private const string Probe = """
            function (kind, target, value, phase) {
              if (location.origin !== 'http://workspace.invalid' || document.readyState === 'loading') return {code:'loading'};
              if (!target) return {code:'ok'};
              const all = document.querySelectorAll(target);
              if (all.length !== 1) return {code:all.length ? 'ambiguous' : 'missing'};
              const e = all[0];
              if (!(e instanceof HTMLElement) || !e.checkVisibility({checkOpacity:true,checkVisibilityCSS:true})) return {code:'hidden'};
              if (phase === 'locate') {
                globalThis.mistyberryTarget = e;
                e.scrollIntoView({block:'center',inline:'nearest',behavior:'instant'});
              } else if (globalThis.mistyberryTarget !== e) return {code:'changed'};
              const rect = e.getBoundingClientRect();
              const x = (Math.max(0,rect.left)+Math.min(innerWidth,rect.right))/2;
              const y = (Math.max(0,rect.top)+Math.min(innerHeight,rect.bottom))/2;
              if (!rect.width || !rect.height || !e.contains(document.elementFromPoint(x,y))) return {code:'covered'};
              if (kind === 'expect') return {code:e.innerText.includes(value)?'ok':'mismatch'};
              if (kind === 'visible') return {code:'ok'};
              if (e.matches(':disabled,[aria-disabled="true"]') || e.closest('a[download],label,input[type=password],input[type=file],input[type=submit],button[type=submit]')) return {code:'restricted'};
              if (kind === 'fill') {
                if (!(e.matches('textarea') || (e.matches('input') && ['text','search'].includes(e.type))) ||
                    e.readOnly || /password|one-time-code|username|cc-|secret|token|passwd/i.test(e.autocomplete+' '+e.name+' '+e.id)) return {code:'restricted'};
                if (phase === 'fill') {
                  e.focus();
                  if (document.activeElement !== e || !e.isConnected) return {code:'changed'};
                  e.select();
                  if (document.activeElement !== e || !e.isConnected || e.readOnly ||
                      (e.matches('input') && !['text','search'].includes(e.type))) return {code:'changed'};
                }
                if (phase === 'check' && e.value !== value) return {code:'mismatch'};
              }
              return {code:'ok',x,y};
            }
            """;

        /// <summary>
        /// 在当前主文档的新隔离世界核对元素或页面就绪状态
        /// </summary>
        /// <param name="step">单个操作, 空值只检查页面</param>
        /// <param name="phase">定位, 二次核对或输入阶段</param>
        /// <returns>不含网页文本的判断结果与命中坐标</returns>
        private async Task<JsonObject> ProbeAsync(VerificationStep? step, string phase)
        {
            var frame = (await Call("Page.getFrameTree"))["frameTree"]!["frame"]!;
            if (!channel.Loaded || !frame["url"]!.ToString().StartsWith(PreviewChannel.Origin + "/", StringComparison.Ordinal))
            {
                return new JsonObject { ["code"] = "loading" };
            }
            var world = await Call("Page.createIsolatedWorld", new JsonObject
            {
                ["frameId"] = frame["id"]!.ToString(), ["worldName"] = "mistyberry-development-check"
            });
            var args = new JsonArray();
            foreach (var value in new[] { step?.Kind, step?.Target, step?.Value, phase })
            {
                args.Add((JsonNode)new JsonObject { ["value"] = value ?? "" });
            }
            var result = await Call("Runtime.callFunctionOn", new JsonObject
            {
                ["functionDeclaration"] = Probe, ["executionContextId"] = world["executionContextId"]!.GetValue<int>(),
                ["arguments"] = args, ["returnByValue"] = true
            });
            return result["result"]?["value"] as JsonObject ?? throw new InvalidDataException();
        }

        /// <summary>
        /// 有界等待目标出现, 仅重试读取, 从不重放交互
        /// </summary>
        /// <param name="step">待验证操作, 空值表示首屏</param>
        /// <returns>稳定状态码</returns>
        private async Task<string> StepAsync(VerificationStep? step)
        {
            var began = Stopwatch.StartNew();
            while (true)
            {
                var box = await ProbeAsync(step, "locate");
                var code = box["code"]!.ToString();
                if (code != "ok")
                {
                    if (code is "ambiguous" or "restricted" || began.ElapsedMilliseconds > 3500)
                    {
                        return code;
                    }
                    await Task.Delay(120, ct);
                    continue;
                }
                if (step is null || step.Kind is "expect" or "visible")
                {
                    return code;
                }
                var x = box["x"]!.GetValue<double>();
                var y = box["y"]!.GetValue<double>();
                await pipe.DispatchMouseAsync("mouseMoved", x, y, "none", 0, 0, 0, 0, ct);
                if (!JsonNode.DeepEquals(box, await ProbeAsync(step, "recheck")))
                {
                    return "changed";
                }
                if (step.Kind == "fill")
                {
                    if (!JsonNode.DeepEquals(box, await ProbeAsync(step, "fill")))
                    {
                        return "changed";
                    }
                    await pipe.InsertTextAsync(step.Value!, ct);
                    return (await ProbeAsync(step, "check"))["code"]!.ToString();
                }
                await pipe.DispatchMouseAsync("mousePressed", x, y, "left", 1, 0, 0, 0, ct);
                await pipe.DispatchMouseAsync("mouseReleased", x, y, "left", 1, 0, 0, 0, ct);
                return "ok";
            }
        }

        /// <summary>
        /// 检查截图大小并只在同源有效文档上捕获
        /// </summary>
        /// <returns>有界 JPEG 图像或空值</returns>
        private async Task<string?> EvidenceAsync()
        {
            if ((await ProbeAsync(null, "check"))["code"]?.ToString() != "ok")
            {
                return null;
            }
            var capture = await pipe.CaptureScreenshotAsync(ct);
            return capture.ImageBytes.Length is > 0 and <= 524288 ? Convert.ToBase64String(capture.ImageBytes) : null;
        }

        /// <summary>
        /// 在禁止下载和普通出站的页面依次执行, 首次失败后不再触发剩余步骤
        /// </summary>
        /// <param name="plan">本次核对的步骤</param>
        /// <returns>执行结果, 诊断计数和可选截图</returns>
        internal async Task<JsonObject> ExecuteAsync(VerificationPlan plan)
        {
            await pipe.SendCommandAsync("Browser.setDownloadBehavior", new JsonObject { ["behavior"] = "deny" }, null, ct);
            await Call("Page.stopScreencast");
            await Call("Runtime.enable");
            await Call("Fetch.enable", new JsonObject { ["patterns"] = new JsonArray(new JsonObject { ["urlPattern"] = "*" }) });
            var start = Stopwatch.StartNew();
            var nav = await Call("Page.navigate", new JsonObject { ["url"] = PreviewChannel.Origin + plan.Path });
            var status = nav["errorText"] is null ? await StepAsync(null) : "navigation";
            var results = new JsonArray();
            var before = plan.Screenshot && status == "ok" && plan.Steps.Length > 0 ? await EvidenceAsync() : null;
            if (status == "ok")
            {
                foreach (var step in plan.Steps)
                {
                    var clock = Stopwatch.StartNew();
                    status = await StepAsync(step);
                    results.Add((JsonNode)new JsonObject { ["code"] = status, ["elapsedMs"] = clock.ElapsedMilliseconds });
                    if (status != "ok")
                    {
                        break;
                    }
                }
            }
            if (status == "ok" && await StepAsync(null) != "ok")
            {
                status = "navigation";
            }
            var after = plan.Screenshot ? await EvidenceAsync() : null;
            if (status == "ok" && plan.Screenshot && after is null)
            {
                status = "capture";
            }
            return new JsonObject
            {
                ["runId"] = plan.RunId, ["workspaceId"] = plan.WorkspaceId, ["code"] = status,
                ["elapsedMs"] = start.ElapsedMilliseconds, ["results"] = results, ["network"] = channel.Metrics,
                ["console"] = new JsonObject { ["warnings"] = _warnings, ["errors"] = _errors },
                ["before"] = before, ["after"] = after
            };
        }
    }
}
