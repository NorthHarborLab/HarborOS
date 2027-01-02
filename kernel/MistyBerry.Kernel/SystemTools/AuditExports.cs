using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 管理按账号隔离的审计导出任务
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 查询导出任务或更新发布状态
    /// </summary>
    /// <param name="action">路由操作</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> AuditExport(string action)
    {
        var account = User.Profile.Id;
        var kind = Query("kind") ?? "person";
        var records = Files.Records;
        var now = DateTimeOffset.UtcNow;
        foreach (var pair in records.Where(p => p.Key.Kind == "audit" && p.Value["job"]!["expiresAt"]!.GetValue<DateTimeOffset>() <= now))
        {
            records.TryRemove(pair.Key, out _);
        }
        if (action == "" && HttpMethods.IsGet(context.Request.Method))
        {
            var jobs = records.Where(pair => pair.Key.Account == account && pair.Key.Kind == "audit" &&
                pair.Value["kind"]!.ToString() == kind).OrderByDescending(pair => pair.Key.Id, StringComparer.Ordinal)
                .Select(pair => pair.Value["job"]!).Where(job => Query("view") switch
                {
                    "active" => job["status"]!.ToString() == "running",
                    "history" => job["status"]!.ToString() != "running",
                    _ => true
                }).ToArray();
            int.TryParse(Query("offset"), out var offset);
            return Json(new() { ["total"] = jobs.Length, ["items"] = new JsonArray(jobs.Skip(offset)
                .Take(Number("limit", 20, 500)).Select(job => job.DeepClone()).ToArray()) });
        }
        if (action == "")
        {
            var input = await Read(KernelJsonContext.Default.JsonObject);
            kind = input["kind"]?.ToString() ?? kind;
            var month = input["month"]?.ToString();
            if (kind is not ("system" or "person") || month != null && !RollingAuditStore.Valid(month))
            {
                return Error();
            }
            var id = NewId();
            var job = new JsonObject { ["id"] = id, ["status"] = "running", ["createdAt"] = now, ["completedAt"] = null,
                ["expiresAt"] = now.AddHours(1), ["rowCount"] = 0, ["progress"] = 0, ["attemptCount"] = 1,
                ["cancellationRequested"] = false, ["errorCode"] = null, ["errorMessage"] = null };
            var envelope = new JsonObject { ["job"] = job, ["kind"] = kind };
            records[(account, "audit", id)] = envelope;
            _ = GenerateExport(Files, Audit, account, id, envelope, input, month);
            return Json(job);
        }
        var key = (account, "audit", TargetId);
        if (!records.TryGetValue(key, out var item))
        {
            return Error(404, "not_found");
        }
        var current = item["job"]!.AsObject();
        var status = current["status"]!.ToString();
        if (action == "/{id}")
        {
            return Json(current);
        }
        if (action.EndsWith("download", StringComparison.Ordinal))
        {
            return status == "published" ? Results.File(Encoding.UTF8.GetBytes(item["csv"]!.ToString()), "text/csv", $"audit-{TargetId}.csv")
                : Error(409, "export_not_ready");
        }
        var updated = item.DeepClone().AsObject();
        var next = updated["job"]!.AsObject();
        if (action.EndsWith("cancel", StringComparison.Ordinal) && status != "published")
        {
            next["status"] = "cancelled";
            next["cancellationRequested"] = true;
            next["completedAt"] = now;
            updated.Remove("csv");
            return records.TryUpdate(key, updated, item) ? Json(next) : Error(409, "export_not_ready");
        }
        if (action.EndsWith("publish", StringComparison.Ordinal) && status is "succeeded" or "published")
        {
            next["status"] = "published";
            return records.TryUpdate(key, updated, item) ? Json(new() { ["id"] = TargetId, ["status"] = "published",
                ["downloadUrl"] = $"/api/audit/exports/{TargetId}/download" }) : Error(409, "export_not_ready");
        }
        return Error(409, "export_not_ready");
    }

    /// <summary>
    /// 转义单元格并避免电子表格执行公式
    /// </summary>
    /// <param name="field">待转义的单元格</param>
    /// <returns>处理结果</returns>
    private static string CsvField(string field)
    {
        var prefix = field.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' ? "'" : "";
        return "\"" + prefix + field.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>
    /// 从按月滚动的审计库读取记录并按请求列生成文件
    /// </summary>
    /// <param name="files">任务状态存储</param>
    /// <param name="audit">审计服务</param>
    /// <param name="account">目标账号</param>
    /// <param name="id">导出任务编号</param>
    /// <param name="envelope">任务状态与导出内容</param>
    /// <param name="input">请求内容</param>
    /// <param name="month">月份键</param>
    /// <returns>异步任务</returns>
    private static async Task GenerateExport(FileOperations files, RollingAuditStore audit, string account, string id,
        JsonObject envelope, JsonObject input, string? month)
    {
        await Task.Yield();
        var key = (account, "audit", id);
        var result = envelope.DeepClone().AsObject();
        var job = result["job"]!.AsObject();
        try
        {
            var fields = input["fields"]?.Deserialize(KernelJsonContext.Default.StringArray);
            if (fields is not { Length: > 0 })
            {
                fields = ["eventId", "occurredAtUtc", "category", "operation", "actorName", "targetId", "outcome", "reason", "clientIp"];
            }
            var csv = new StringBuilder().AppendLine(string.Join(',', fields.Select(CsvField)));
            var filters = input["filters"];
            var count = 0;
            foreach (var name in month == null ? audit.Months() : [month])
            {
                var page = await audit.Query(name, filters?["category"]?.ToString() ?? "", input["search"]?.ToString() ?? "", -1,
                    CancellationToken.None, envelope["kind"]!.ToString());
                foreach (var row in page.Items)
                {
                    if (files.Records.GetValueOrDefault(key) != envelope)
                    {
                        return;
                    }
                    var time = DateTimeOffset.FromUnixTimeMilliseconds(row.CreatedAtMs);
                    if (DateTimeOffset.TryParse(filters?["from"]?.ToString(), out var start) && time < start ||
                        DateTimeOffset.TryParse(filters?["to"]?.ToString(), out var end) && time > end ||
                        filters?["operation"] is { } op && op.ToString() != row.Action ||
                        filters?["targetId"] is { } target && target.ToString() != row.Target)
                    {
                        continue;
                    }
                    csv.AppendLine(string.Join(',', fields.Select(field => CsvField(field switch
                    {
                        "eventId" => row.Id, "category" or "sourceService" => row.Category, "operation" => row.Action,
                        "actorName" or "initiator" => row.ActorUsername, "outcome" => row.Outcome, "reason" => row.Detail,
                        "targetId" or "targetResource" => row.Target, "occurredAtUtc" or "receivedAtUtc" => time.ToString("O"),
                        "clientIp" => row.ClientIp, _ => ""
                    }))));
                    count++;
                }
            }
            result["csv"] = csv.ToString();
            job["rowCount"] = count;
            job["progress"] = 100;
            job["status"] = "succeeded";
        }
        catch (Exception)
        {
            job["status"] = "failed";
            job["errorCode"] = "export_failed";
        }
        job["completedAt"] = DateTimeOffset.UtcNow;
        files.Records.TryUpdate(key, result, envelope);
    }
}
