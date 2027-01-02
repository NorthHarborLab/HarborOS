using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 提供宿主机服务管理和系统运维接口
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 注册宿主机操作路由
    /// </summary>
    /// <param name="routes">路由组</param>
    /// <param name="invoke">请求处理器</param>
    internal static void MapHostOps(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/host/services", invoke(api =>
            api.WithAccess("mistyberry-services", () => api.HostResult(api.HostServices))));
        routes.MapGet("/system/host/services/favorites", invoke(api =>
            api.WithAccess("mistyberry-services", api.HostServiceFavorites)));
        routes.MapPut("/system/host/services/{unit}/favorite", invoke(api =>
            api.WithAccess("mistyberry-services", api.HostSetServiceFavorite)));
        routes.MapGet("/system/host/services/{unit}/detail", invoke(api =>
            api.WithAccess("mistyberry-services", () => api.HostResult(api.HostUnitDetail))));
        routes.MapGet("/system/host/services/{unit}/logs", invoke(api =>
            api.WithAccess("mistyberry-services", () => api.HostResult(api.HostUnitLogs))));
        routes.MapPost("/system/host/services/{unit}/action", invoke(api =>
            api.WithSudoAccess("mistyberry-services", () => api.HostResult(api.HostServiceAction), "host.service.action")));
        routes.MapPost("/system/host/services/daemon-reload", invoke(api =>
            api.WithSudoAccess("mistyberry-services", () => api.HostResult(api.HostServiceDaemonReload), "host.service.daemon-reload")));
        routes.MapGet("/system/host/apt/packages", invoke(api =>
            api.WithAccess("mistyberry-apt", () => api.HostResult(api.HostPackages))));
        routes.MapGet("/system/host/apt/sources", invoke(api =>
            api.WithAccess("mistyberry-apt", () => api.HostResult(api.HostSources))));
        routes.MapGet("/system/host/apt/history", invoke(api =>
            api.WithAccess("mistyberry-apt", api.HostAptHistory)));
        routes.MapPost("/system/host/apt/action", invoke(api =>
            api.WithSudoAccess("mistyberry-apt", () => api.HostResult(api.HostAptAction), "host.apt.action")));
        routes.MapGet("/system/host/logs", invoke(api =>
            api.WithAccess("system-logs", () => api.HostResult(api.HostJournal))));
        routes.MapGet("/system/host/toolchain", invoke(api =>
            api.WithAccess("system-logs", () => api.HostResult(api.HostTools))));
        routes.MapPost("/system/host/logs/vacuum", invoke(api =>
            api.WithSudoAccess("system-logs", () => api.HostResult(api.HostVacuum), "host.logs.vacuum")));
    }

    /// <summary>
    /// 转换宿主机桥接和命令错误
    /// </summary>
    /// <param name="handler">已授权处理器</param>
    /// <returns>本地化接口响应</returns>
    private async Task<IResult> HostResult(Func<Task<IResult>> handler)
    {
        try
        {
            return await handler();
        }
        catch (HostBridgeException ex)
        {
            return ex switch
            {
                { ErrorCode: "protected_pid" } => Error(403, "protected_pid"),
                { StatusCode: >= 400 and < 500 } => Error(ex.StatusCode, ex.ErrorCode),
                { StatusCode: 503 } => Error(503, "host_bridge_unavailable"),
                _ => Error(502, "host_command_failed")
            };
        }
        catch (System.Net.Sockets.SocketException)
        {
            return Error(503, "host_bridge_unavailable");
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            return Error(502, "host_command_failed");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return Error(502, "host_command_failed");
        }
    }

    /// <summary>
    /// 读取查询数量并使用默认值
    /// </summary>
    /// <param name="key">查询键名</param>
    /// <param name="fallback">默认数量</param>
    /// <returns>查询数量</returns>
    private int HostCount(string key, int fallback) =>
        int.TryParse(context.Request.Query[key], out var count) ? count : fallback;

    /// <summary>
    /// 获取路由对应的服务名称
    /// </summary>
    private string HostUnit => context.Request.RouteValues["unit"] as string ?? "";

    /// <summary>
    /// 查询服务状态与汇总内存占用
    /// </summary>
    /// <returns>服务和连接状态</returns>
    private async Task<IResult> HostServices()
    {
        var q = context.Request.Query;
        var input = new HostServiceQueryPayload(q["search"], q.ContainsKey("state") ? q["state"] : q["activeState"]);
        var json = HostBridgeJsonContext.Default;
        var connected = HostBridge.IsSocketPresent;
        var items = connected ? await HostBridge.InvokeAsync("host.services.list",
            JsonSerializer.Serialize(input, json.HostServiceQueryPayload), json.HostServiceEntryArray, Ct) :
            await HostCommandRunner.ServicesAsync(input, Ct);
        var totalMemory = 0L;
        foreach (var item in items)
        {
            if (item.MemoryCurrentBytes is > 0)
            {
                totalMemory += item.MemoryCurrentBytes.Value;
            }
        }
        return Results.Json(new HostServiceListResponse(items, connected, totalMemory), KernelJsonContext.Default.HostServiceListResponse);
    }

    /// <summary>
    /// 获取已持久化的系统服务收藏单元名称列表
    /// </summary>
    /// <returns>收藏清单响应</returns>
    private async Task<IResult> HostServiceFavorites()
    {
        var units = await Ops.QueryListAsync(
            "SELECT unit_name FROM host_service_favorites WHERE is_favorite = 1 ORDER BY unit_name ASC",
            r => r.GetString(0),
            cancellationToken: Ct);
        return Results.Json(new HostServiceFavoritesResponse(units.ToArray()),
            KernelJsonContext.Default.HostServiceFavoritesResponse);
    }

    /// <summary>
    /// 设置并持久化单个系统服务的收藏状态
    /// </summary>
    /// <returns>更新后的收藏状态响应</returns>
    private async Task<IResult> HostSetServiceFavorite()
    {
        var unit = HostUnit;
        if (!HostCommandRunner.ValidUnit(unit))
        {
            return Error();
        }
        var input = await Read(KernelJsonContext.Default.HostServiceFavoriteInput);
        var nowMs = Now;
        await Ops.ExecuteWriteAsync(
            """
            INSERT INTO host_service_favorites(unit_name, is_favorite, updated_at_ms)
            VALUES($unit, $fav, $now)
            ON CONFLICT(unit_name) DO UPDATE SET
                is_favorite = excluded.is_favorite,
                updated_at_ms = excluded.updated_at_ms
            """,
            p =>
            {
                p.AddWithValue("$unit", unit);
                p.AddWithValue("$fav", input.Favorite ? 1 : 0);
                p.AddWithValue("$now", nowMs);
            },
            Ct);
        return Results.Json(new HostServiceFavoriteResultDto(unit, input.Favorite),
            KernelJsonContext.Default.HostServiceFavoriteResultDto);
    }

    /// <summary>
    /// 查询单个服务的实时指标与 Unit 配置文件正文
    /// </summary>
    /// <returns>服务详情响应</returns>
    private async Task<IResult> HostUnitDetail()
    {
        var unit = HostUnit;
        if (!HostCommandRunner.ValidUnit(unit))
        {
            return Error();
        }
        var json = HostBridgeJsonContext.Default;
        var detail = HostBridge.IsSocketPresent
            ? await HostBridge.InvokeAsync("host.services.detail",
                JsonSerializer.Serialize(new HostServiceDetailPayload(unit), json.HostServiceDetailPayload),
                json.HostServiceDetailEntry, Ct)
            : await HostSystemdInspector.Shared.GetDetailAsync(unit, Ct);
        return detail == null
            ? Error(404, "not_found")
            : Results.Json(detail, KernelJsonContext.Default.HostServiceDetailEntry);
    }

    /// <summary>
    /// 查询服务尾部日志
    /// </summary>
    /// <returns>日志行响应</returns>
    private async Task<IResult> HostUnitLogs()
    {
        var input = new HostServiceLogsPayload(HostUnit, Math.Clamp(HostCount("lines", 120), 10, 500));
        if (!HostCommandRunner.ValidUnit(input.Unit))
        {
            return Error();
        }
        var json = HostBridgeJsonContext.Default;
        var lines = HostBridge.IsSocketPresent ? await HostBridge.InvokeAsync("host.services.logs",
            JsonSerializer.Serialize(input, json.HostServiceLogsPayload), json.StringArray, Ct) :
            await HostCommandRunner.LogsAsync(input, Ct);
        return Results.Json(new HostUnitLogsResponse(input.Unit, lines, Now), KernelJsonContext.Default.HostUnitLogsResponse);
    }

    /// <summary>
    /// 控制目标服务
    /// </summary>
    /// <returns>命令执行响应</returns>
    private async Task<IResult> HostServiceAction()
    {
        var input = await Read(KernelJsonContext.Default.HostServiceActionInput);
        var unit = AuditTarget = HostUnit;
        if (!HostCommandRunner.ValidUnit(unit) || input.Action is not ("start" or "stop" or "restart" or "reload" or "enable" or "disable"))
        {
            return Error();
        }
        if (!HostBridge.IsSocketPresent)
        {
            return Error(503, "host_bridge_unavailable");
        }
        var json = HostBridgeJsonContext.Default;
        var result = await HostBridge.InvokeAsync("host.services.action",
            JsonSerializer.Serialize(new HostServiceActionPayload(unit, input.Action), json.HostServiceActionPayload),
            json.HostActionResultPayload, Ct);
        return Results.Json(result, KernelJsonContext.Default.HostActionResultPayload);
    }

    /// <summary>
    /// 重载宿主机 systemd 守护进程单元配置
    /// </summary>
    /// <returns>命令执行响应</returns>
    private async Task<IResult> HostServiceDaemonReload()
    {
        AuditTarget = "systemd";
        if (!HostBridge.IsSocketPresent)
        {
            return Error(503, "host_bridge_unavailable");
        }
        var json = HostBridgeJsonContext.Default;
        var result = await HostBridge.InvokeAsync("host.services.daemon-reload", null,
            json.HostActionResultPayload, Ct);
        return Results.Json(result, KernelJsonContext.Default.HostActionResultPayload);
    }

    /// <summary>
    /// 查询系统软件包
    /// </summary>
    /// <returns>软件包列表响应</returns>
    private async Task<IResult> HostPackages()
    {
        var q = context.Request.Query;
        var input = new HostAptQueryPayload(q["filter"] == "upgradable" ? "upgradable" : "installed",
            q["search"], Math.Clamp(HostCount("limit", 200), 1, 500));
        var json = HostBridgeJsonContext.Default;
        var items = HostBridge.IsSocketPresent ? await HostBridge.InvokeAsync("host.apt.packages",
            JsonSerializer.Serialize(input, json.HostAptQueryPayload), json.HostAptPackageEntryArray, Ct) :
            await HostCommandRunner.PackagesAsync(input, Ct);
        return Results.Json(new AptPackageListResponse(items), KernelJsonContext.Default.AptPackageListResponse);
    }

    /// <summary>
    /// 枚举启用的软件源
    /// </summary>
    /// <returns>软件源列表响应</returns>
    private async Task<IResult> HostSources()
    {
        var items = HostBridge.IsSocketPresent ? await HostBridge.InvokeAsync("host.apt.sources", null,
            HostBridgeJsonContext.Default.HostAptSourceEntryArray, Ct) : HostCommandRunner.Sources();
        return Results.Json(new AptSourceListResponse(items), KernelJsonContext.Default.AptSourceListResponse);
    }

    /// <summary>
    /// 列出最近一百次软件包操作
    /// </summary>
    /// <returns>操作历史响应</returns>
    private async Task<IResult> HostAptHistory()
    {
        var items = await Ops.QueryListAsync("""
            SELECT id,action,package_name,actor_username,exit_code,status,output_text,duration_ms,created_at_ms
            FROM apt_operation_logs ORDER BY created_at_ms DESC LIMIT 100
            """, r => new AptOperationLogDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetInt32(4), r.GetString(5), r.GetString(6), r.GetInt64(7), r.GetInt64(8)), cancellationToken: Ct);
        return Results.Json(new AptOperationLogListResponse(items.ToArray()), KernelJsonContext.Default.AptOperationLogListResponse);
    }

    /// <summary>
    /// 执行软件包操作并保存执行结果
    /// </summary>
    /// <returns>执行结果响应</returns>
    private async Task<IResult> HostAptAction()
    {
        var input = await Read(KernelJsonContext.Default.HostAptActionPayload);
        if (!HostCommandRunner.ValidApt(input))
        {
            return Error();
        }
        if (input.Action is "update" or "upgrade")
        {
            input = input with { PackageName = null };
        }
        AuditTarget = input.PackageName ?? input.Action;
        if (!HostBridge.IsSocketPresent)
        {
            return Error(503, "host_bridge_unavailable");
        }

        var json = HostBridgeJsonContext.Default;
        var bridge = HostBridge is UnixSocketHostClient client
            ? new UnixSocketHostClient(client.SocketPath, TimeSpan.FromSeconds(130), client.AuthToken) : HostBridge;
        Ct.ThrowIfCancellationRequested();
        // 已提交的包操作在浏览器断开后仍需记录执行结果
        var result = await bridge.InvokeAsync("host.apt.action", JsonSerializer.Serialize(input, json.HostAptActionPayload),
            json.HostActionResultPayload, CancellationToken.None);
        await Ops.ExecuteWriteAsync("""
            INSERT INTO apt_operation_logs(id,action,package_name,actor_username,exit_code,status,output_text,duration_ms,created_at_ms)
            VALUES($id,$action,$package,$actor,$exit,$status,$output,$duration,$now)
            """, p =>
        {
            p.AddWithValue("$id", SnowflakeId.NewId());
            p.AddWithValue("$action", input.Action);
            p.AddWithValue("$package", input.PackageName ?? "");
            p.AddWithValue("$actor", User.Profile.Username);
            p.AddWithValue("$exit", result.ExitCode);
            p.AddWithValue("$status", result.Ok ? "success" : "failed");
            p.AddWithValue("$output", result.Output);
            p.AddWithValue("$duration", result.DurationMs);
            p.AddWithValue("$now", Now);
        }, CancellationToken.None);
        return Results.Json(result, KernelJsonContext.Default.HostActionResultPayload);
    }

    /// <summary>
    /// 按条件查询系统日志
    /// </summary>
    /// <returns>日志条目响应</returns>
    private async Task<IResult> HostJournal()
    {
        var q = context.Request.Query;
        var input = new HostJournalQueryPayload(q["unit"], q["priority"], q["search"],
            Math.Clamp(HostCount("lines", 200), 10, 500));
        if (!HostCommandRunner.ValidJournal(input))
        {
            return Error();
        }
        var json = HostBridgeJsonContext.Default;
        var entries = HostBridge.IsSocketPresent ? await HostBridge.InvokeAsync("host.logs.query",
            JsonSerializer.Serialize(input, json.HostJournalQueryPayload), json.HostJournalEntryArray, Ct) :
            await HostCommandRunner.JournalAsync(input, Ct);
        return Results.Json(new SystemJournalResponse(entries, Now), KernelJsonContext.Default.SystemJournalResponse);
    }

    /// <summary>
    /// 检查运维工具的安装状态
    /// </summary>
    /// <returns>工具巡检响应</returns>
    private async Task<IResult> HostTools()
    {
        var items = HostBridge.IsSocketPresent ? await HostBridge.InvokeAsync("host.toolchain.inspect", null,
            HostBridgeJsonContext.Default.HostToolchainEntryArray, Ct) : await HostCommandRunner.InspectAsync(Ct);
        return Results.Json(new ToolchainInspectionResponse(items,
            File.Exists("/etc/os-release") ? File.ReadLines("/etc/os-release").FirstOrDefault(line =>
                line.StartsWith("PRETTY_NAME=", StringComparison.Ordinal))?[12..].Trim('"') ?? "" : "",
            File.Exists("/proc/sys/kernel/osrelease") ? File.ReadAllText("/proc/sys/kernel/osrelease").Trim() : "",
            System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(), HostCommandRunner.Sources()), KernelJsonContext.Default.ToolchainInspectionResponse);
    }

    /// <summary>
    /// 按容量限制回收系统日志
    /// </summary>
    /// <returns>执行结果响应</returns>
    private async Task<IResult> HostVacuum()
    {
        var input = await Read(KernelJsonContext.Default.HostJournalVacuumPayload);
        if (input.MaxSizeMb is < 16 or > 10240)
        {
            return Error();
        }
        AuditTarget = input.MaxSizeMb.ToString(CultureInfo.InvariantCulture);
        if (!HostBridge.IsSocketPresent)
        {
            return Error(503, "host_bridge_unavailable");
        }
        var json = HostBridgeJsonContext.Default;
        var result = await HostBridge.InvokeAsync("host.logs.vacuum",
            JsonSerializer.Serialize(input, json.HostJournalVacuumPayload), json.HostActionResultPayload, Ct);
        return Results.Json(result, KernelJsonContext.Default.HostActionResultPayload);
    }
}

/// <summary>
/// 限制子进程生命周期和输出容量并解析宿主机查询结果
/// </summary>
internal static class HostCommandRunner
{
    /// <summary>
    /// 合并输出字节上限
    /// </summary>
    private const int Capacity = 64 * 1024;

    /// <summary>
    /// 直接启动程序并并发排空两条管道
    /// </summary>
    /// <param name="file">程序名或路径</param>
    /// <param name="args">独立参数列表</param>
    /// <param name="ct">取消信号</param>
    /// <param name="seconds">超时秒数</param>
    /// <param name="accept">标准输出行筛选器</param>
    /// <returns>退出码和合并输出</returns>
    internal static async Task<HostActionResultPayload> RunAsync(string file, string[] args,
        CancellationToken ct, int seconds = 15, Func<string, bool>? accept = null)
    {
        ct.ThrowIfCancellationRequested();
        var watch = Stopwatch.StartNew();
        var info = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };
        info.Environment["LC_ALL"] = "C";
        info.Environment["DEBIAN_FRONTEND"] = "noninteractive";
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var process = new Process { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            return new(false, file, args[0], 127, "", watch.ElapsedMilliseconds);
        }

        process.StandardInput.Close();
        var capture = new Capture(timeout.Token);
        try
        {
            await Task.WhenAll(
                capture.DrainAsync(process.StandardOutput.BaseStream, accept, false),
                capture.DrainAsync(process.StandardError.BaseStream, null, accept != null),
                process.WaitForExitAsync(timeout.Token));
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
            ct.ThrowIfCancellationRequested();
            return new(false, file, args[0], 124, capture.Output.ToString(), watch.ElapsedMilliseconds);
        }

        return new(process.ExitCode == 0, file, args[0], process.ExitCode, capture.Output.ToString(), watch.ElapsedMilliseconds);
    }

    /// <summary>
    /// 管理单次命令的共享输出预算
    /// </summary>
    /// <param name="token">限时取消信号</param>
    private sealed class Capture(CancellationToken token)
    {
        /// <summary>
        /// 剩余输出字节数
        /// </summary>
        private int budget = Capacity;

        /// <summary>
        /// 已保留的输出文本
        /// </summary>
        internal StringBuilder Output { get; } = new();

        /// <summary>
        /// 按固定缓冲区读取并在预算耗尽后继续丢弃剩余输出
        /// </summary>
        /// <param name="stream">命令输出管道</param>
        /// <param name="filter">可选逐行过滤器</param>
        /// <param name="discard">是否忽略该管道</param>
        /// <returns>排空任务</returns>
        internal async Task DrainAsync(Stream stream, Func<string, bool>? filter, bool discard)
        {
            var buffer = new byte[8192];
            var line = new byte[Capacity];
            var length = 0;
            int count;
            while ((count = await stream.ReadAsync(buffer, token)) > 0)
            {
                if (discard || Volatile.Read(ref budget) <= 0)
                {
                    continue;
                }
                for (var i = 0; i < count; i++)
                {
                    if (length < Capacity)
                    {
                        line[length++] = buffer[i];
                    }
                    if (buffer[i] == '\n')
                    {
                        AppendLine(line, length, filter);
                        length = 0;
                    }
                }
            }
            if (length > 0)
            {
                AppendLine(line, length, filter);
            }
        }

        /// <summary>
        /// 在共享字节预算内保留匹配行
        /// </summary>
        /// <param name="line">字节缓冲区</param>
        /// <param name="length">本行长度</param>
        /// <param name="filter">输出过滤器</param>
        private void AppendLine(byte[] line, int length, Func<string, bool>? filter)
        {
            lock (Output)
            {
                if (budget <= 0)
                {
                    return;
                }
                var value = Encoding.UTF8.GetString(line, 0, Math.Min(length, budget));
                if (filter == null || filter(value))
                {
                    var bytes = Encoding.UTF8.GetByteCount(value);
                    if (bytes > budget)
                    {
                        var buffer = new byte[budget];
                        Encoding.UTF8.GetEncoder().Convert(value, buffer, true, out var used, out _, out _);
                        Output.Append(value, 0, used);
                        budget = 0;
                    }
                    else
                    {
                        Output.Append(value);
                        budget -= bytes;
                    }
                }
            }
        }
    }

    /// <summary>
    /// 校验单元标识并防止参数被当作选项
    /// </summary>
    /// <param name="name">候选名称</param>
    /// <param name="suffix">是否要求单元后缀</param>
    /// <returns>名称是否安全</returns>
    internal static bool ValidUnit(string? name, bool suffix = true) =>
        name is { Length: > 0 and <= 255 } && name[0] != '-' &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '@' or '-') &&
        (!suffix || (name.LastIndexOf('.') > 0 && Path.GetExtension(name) is ".service" or ".timer" or ".socket" or ".target"));

    /// <summary>
    /// 校验软件包变更动作和包名
    /// </summary>
    /// <param name="input">变更载荷</param>
    /// <returns>是否允许执行</returns>
    internal static bool ValidApt(HostAptActionPayload input) =>
        input.Action is "update" or "upgrade" ||
        (input.Action is "install" or "remove" && input.PackageName is { Length: >= 2 and <= 64 } name &&
         (char.IsAsciiLetterLower(name[0]) || char.IsAsciiDigit(name[0])) &&
         name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '+' or '.' or '-'));

    /// <summary>
    /// 校验日志查询条件
    /// </summary>
    /// <param name="query">查询条件</param>
    /// <returns>条件是否合法</returns>
    internal static bool ValidJournal(HostJournalQueryPayload query) =>
        (string.IsNullOrEmpty(query.Unit) || ValidUnit(query.Unit, false)) &&
        query.Priority is null or "" or "emerg" or "alert" or "crit" or "err" or "warning" or "notice" or "info" or "debug";

    /// <summary>
    /// 获取有效输出行并忽略不可用程序的错误信息
    /// </summary>
    /// <param name="result">程序结果</param>
    /// <returns>非空行集合</returns>
    private static string[] Lines(HostActionResultPayload result) =>
        result.Ok ? result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries) : [];

    /// <summary>
    /// 查询服务状态, 自启设置与实时 PID, 内存, CPU 指标
    /// </summary>
    /// <param name="query">筛选条件</param>
    /// <param name="ct">取消信号</param>
    /// <returns>匹配的服务</returns>
    internal static Task<HostServiceEntry[]> ServicesAsync(HostServiceQueryPayload query, CancellationToken ct) =>
        HostSystemdInspector.Shared.ListServicesAsync(query, ct);

    /// <summary>
    /// 读取单元尾部日志
    /// </summary>
    /// <param name="query">单元与行数</param>
    /// <param name="ct">取消信号</param>
    /// <returns>日志行</returns>
    internal static async Task<string[]> LogsAsync(HostServiceLogsPayload query, CancellationToken ct) =>
        Lines(await RunAsync("journalctl", ["-u", query.Unit, "-n",
            Math.Clamp(query.Lines, 10, 500).ToString(CultureInfo.InvariantCulture), "--no-pager", "-o", "short-iso"],
            ct, accept: _ => true));

    /// <summary>
    /// 按包名或摘要筛选已安装包和可升级包
    /// </summary>
    /// <param name="query">软件包筛选条件</param>
    /// <param name="ct">取消信号</param>
    /// <returns>软件包列表</returns>
    internal static async Task<HostAptPackageEntry[]> PackagesAsync(HostAptQueryPayload query, CancellationToken ct)
    {
        var search = query.Search ?? "";
        var limit = Math.Clamp(query.Limit, 1, 500);
        var items = new List<HostAptPackageEntry>();
        if (query.Filter == "upgradable")
        {
            var upgrades = await RunAsync("apt", ["list", "--upgradable"], ct,
                accept: line => line.Contains(search, StringComparison.OrdinalIgnoreCase));
            foreach (var line in Lines(upgrades))
            {
                var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (f.Length == 0)
                {
                    continue;
                }
                var name = f[0].Split('/')[0];
                if (f.Length >= 6 && f[3] == "[upgradable" && name.Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    items.Add(new(name, f[5].TrimEnd(']'), f[1], f[2], "upgradable", "", true));
                }
            }
        }
        else
        {
            var installed = await RunAsync("dpkg-query",
                ["-W", "-f=${Package}\t${Version}\t${Architecture}\t${db:Status-Abbrev}\t${binary:Summary}\n"], ct,
                accept: line =>
                {
                    var fields = line.Split('\t', 5);
                    return fields.Length == 5 && fields[3].StartsWith("ii", StringComparison.Ordinal) &&
                        (fields[0].Contains(search, StringComparison.OrdinalIgnoreCase) ||
                         fields[4].Contains(search, StringComparison.OrdinalIgnoreCase));
                });
            foreach (var line in Lines(installed))
            {
                var f = line.Split('\t', 5);
                if (f.Length == 5)
                {
                    items.Add(new(f[0], f[1], "", f[2], "installed", f[4], false));
                }
            }
        }
        return items.Take(limit).ToArray();
    }

    /// <summary>
    /// 读取传统软件源与启用的多行源配置
    /// </summary>
    /// <returns>有效源配置</returns>
    internal static HostAptSourceEntry[] Sources()
    {
        const string directory = "/etc/apt/sources.list.d";
        var paths = new List<string> { "/etc/apt/sources.list" };
        if (Directory.Exists(directory))
        {
            paths.AddRange(Directory.EnumerateFiles(directory)
                .Where(path => Path.GetExtension(path) is ".list" or ".sources").Order());
        }
        var items = new List<HostAptSourceEntry>();
        foreach (var path in paths)
        {
            if (!File.Exists(path) || new FileInfo(path).LinkTarget != null)
            {
                continue;
            }
            var stanza = new List<string>();
            foreach (var raw in File.ReadLines(path).Append(""))
            {
                var line = raw.Split('#', 2)[0].Trim();
                if (path.EndsWith(".list", StringComparison.Ordinal))
                {
                    if (line.Length > 0)
                    {
                        items.Add(new(path, line));
                    }
                }
                else if (line.Length > 0)
                {
                    stanza.Add(line);
                }
                else if (string.IsNullOrWhiteSpace(raw) && stanza.Count > 0)
                {
                    if (!stanza.Any(s => s.StartsWith("Enabled:", StringComparison.OrdinalIgnoreCase) &&
                        s[8..].Trim().Equals("no", StringComparison.OrdinalIgnoreCase)))
                    {
                        items.Add(new(path, string.Join('\n', stanza)));
                    }
                    stanza.Clear();
                }
            }
        }
        return items.ToArray();
    }

    /// <summary>
    /// 解析短格式日志的毫秒时间戳和进程标识
    /// </summary>
    /// <param name="query">查询条件</param>
    /// <param name="ct">取消信号</param>
    /// <returns>匹配的日志</returns>
    internal static async Task<HostJournalEntry[]> JournalAsync(HostJournalQueryPayload query, CancellationToken ct)
    {
        var args = new List<string> { "--no-pager", "-o", "short-unix", "-n",
            Math.Clamp(query.Lines, 10, 500).ToString(CultureInfo.InvariantCulture) };
        if (!string.IsNullOrEmpty(query.Unit))
        {
            args.AddRange(["-u", query.Unit]);
        }
        if (!string.IsNullOrEmpty(query.Priority))
        {
            args.AddRange(["-p", query.Priority]);
        }
        var result = await RunAsync("journalctl", args.ToArray(), ct,
            accept: line => line.Contains(query.Search ?? "", StringComparison.OrdinalIgnoreCase));
        var items = new List<HostJournalEntry>();
        foreach (var line in Lines(result))
        {
            var fields = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 3 || !decimal.TryParse(fields[0], NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var time) || time > long.MaxValue / 1000)
            {
                continue;
            }
            var split = fields[2].IndexOf(':');
            if (split <= 0)
            {
                continue;
            }
            var tag = fields[2][..split];
            var pid = 0;
            var bracket = tag.LastIndexOf('[');
            if (bracket > 0 && tag.EndsWith(']') && int.TryParse(tag.AsSpan(bracket + 1, tag.Length - bracket - 2), out pid))
            {
                tag = tag[..bracket];
            }
            items.Add(new((long)(time * 1000), tag, "", pid, fields[2][(split + 1)..].TrimStart()));
        }
        return items.ToArray();
    }

    /// <summary>
    /// 并发探测固定运维工具的路径与版本首行
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>按工具清单排列的结果</returns>
    internal static Task<HostToolchainEntry[]> InspectAsync(CancellationToken ct)
    {
        (string Name, string Category, string Flag)[] tools =
        [
            ("git", "vcs", "--version"), ("curl", "network", "--version"), ("openssl", "crypto", "version"),
            ("sqlite3", "database", "--version"), ("systemctl", "systemd", "--version"),
            ("journalctl", "systemd", "--version"), ("apt-get", "package", "--version"),
            ("dpkg-query", "package", "--version"), ("ip", "network", "-V"), ("ss", "network", "-V"),
            ("iptables", "security", "--version"), ("tar", "archive", "--version"),
            ("smartctl", "storage", "--version"), ("cryptsetup", "storage", "--version"),
            ("mdadm", "storage", "--version")
        ];
        var paths = ((Environment.GetEnvironmentVariable("PATH") ?? "") + ":/usr/sbin:/sbin:/usr/bin:/bin")
            .Split(':').Where(Path.IsPathFullyQualified).Distinct().ToArray();
        return Task.WhenAll(tools.Select(async tool =>
        {
            var path = paths.Select(dir => Path.Combine(dir, tool.Name)).FirstOrDefault(File.Exists);
            if (path == null)
            {
                return new HostToolchainEntry(tool.Name, tool.Category, false, "", "");
            }
            var version = await RunAsync(path, [tool.Flag], ct, 2);
            var first = version.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault() ?? "";
            return new HostToolchainEntry(tool.Name, tool.Category, version.ExitCode != 127, path, first);
        }));
    }
}
