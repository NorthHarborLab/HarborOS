using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.HostBridge;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 提供只读资源和受信软件查询, 不开放宿主命令或安装入口
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 使用共享压力探针及固定的主机桥接只读操作, 排除设备路径, 序列号和服务命令
    /// </summary>
    /// <param name="call">核验身份及系统工具授权后的调用</param>
    /// <param name="ct">调用截止信号</param>
    /// <returns>资源压力, 存储容量或单个服务状态</returns>
    private async Task<string> McpHostAsync(McpToolCall call, CancellationToken ct)
    {
        if (call.Name == "host.pressure")
        {
            var sample = tidalGate.SampleNow();
            return new JsonObject
            {
                ["paused"] = sample.Inhibited, ["reason"] = sample.Reason,
                ["cpuPercent"] = sample.CpuUtilizationPercent, ["temperatureC"] = sample.MaxTemperatureCelsius,
                ["memoryPressurePercent"] = sample.MemoryPressurePercent, ["ioPressurePercent"] = sample.IoPressurePercent,
                ["sampledAtMs"] = sample.SampledAtUtc.ToUnixTimeMilliseconds()
            }.ToJsonString();
        }
        if (agent is not { IsSocketPresent: true })
        {
            throw new IOException();
        }
        var json = HostBridgeJsonContext.Default;
        if (call.Name == "host.storage")
        {
            var snapshot = await agent.InvokeAsync("host.disks.topology", null, json.HostStorageTopologySnapshot, ct);
            return new JsonObject
            {
                ["complete"] = snapshot.TopologyComplete, ["disks"] = snapshot.Disks.Length,
                ["capacityBytes"] = snapshot.Disks.Sum(d => d.CapacityBytes),
                ["allocatedBytes"] = snapshot.Disks.Sum(d => d.AllocatedBytes)
            }.ToJsonString();
        }
        var unit = call.Arguments["unit"]!.GetValue<string>();
        if (!unit.EndsWith(".service", StringComparison.Ordinal) ||
            unit.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_' or '@')))
        {
            throw new ArgumentException();
        }
        var query = JsonSerializer.Serialize(new HostServiceQueryPayload(unit, null), json.HostServiceQueryPayload);
        var items = await agent.InvokeAsync("host.services.list", query, json.HostServiceEntryArray, ct);
        var service = Array.Find(items, item => item.Unit == unit) ?? throw new KeyNotFoundException();
        return new JsonObject
        {
            ["unit"] = service.Unit, ["state"] = service.ActiveState,
            ["subState"] = service.SubState, ["enabled"] = service.EnabledState
        }.ToJsonString();
    }

    /// <summary>
    /// 从已启用软件中按账号授权分页投影, 禁止把全量清单或下载地址交给应用
    /// </summary>
    /// <param name="call">工具名, 在途账号和受限参数</param>
    /// <param name="ct">调用取消信号</param>
    /// <returns>软件列表, 单项详情或已核验来源的版本建议</returns>
    private async Task<string> McpPackagesAsync(McpToolCall call, CancellationToken ct)
    {
        var target = call.Arguments["appId"]?.GetValue<string>();
        var after = call.Arguments["after"]?.GetValue<string>() ?? "";
        var rows = await coreDb.QueryListAsync("""
            SELECT i.app_id,i.name,i.active_version,i.has_backend,i.updated_at_ms
            FROM installed_apps i JOIN accounts a ON a.id=$account AND a.status='active'
            WHERE i.enabled=1 AND i.app_id>$after AND ($id IS NULL OR i.app_id=$id)
              AND (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants u WHERE u.account_id=a.id AND u.app_id=i.app_id))
            ORDER BY i.app_id LIMIT 51
            """, row => new JsonObject
        {
            ["appId"] = row.GetString(0), ["name"] = row.GetString(1), ["version"] = row.GetString(2),
            ["hasBackend"] = row.GetBoolean(3), ["updatedAtMs"] = row.GetInt64(4)
        }, p =>
        {
            p.AddWithValue("$account", call.Account);
            p.AddWithValue("$id", (object?)target ?? DBNull.Value);
            p.AddWithValue("$after", after);
        }, ct);
        if (call.Name == "packages.list")
        {
            return new JsonObject
            {
                ["items"] = new JsonArray([.. rows.Take(50)]),
                ["next"] = rows.Count > 50 ? rows[49]["appId"]!.GetValue<string>() : null
            }.ToJsonString();
        }
        var entry = rows.SingleOrDefault() ?? throw new KeyNotFoundException();
        if (call.Name == "packages.checkUpdates")
        {
            var version = entry["version"]!.GetValue<string>();
            var candidates = await coreDb.QueryListAsync("""
                SELECT DISTINCT p.value->>'version'
                FROM package_sources s JOIN trusted_publishers pin ON pin.key_id=s.index_key_id,
                    json_each(s.cached_index_json,'$.packages') p
                JOIN trusted_publishers publisher ON publisher.key_id=p.value->>'publisherKeyId'
                WHERE s.enabled=1 AND s.cached_index_json->>'indexDigest' IS NOT NULL
                    AND s.cached_index_json->>'expiresAtMs'>unixepoch('subsec')*1000
                    AND p.value->>'appId'=$id AND length(p.value->>'sha256')=64
                """, row => row.GetString(0), p => p.AddWithValue("$id", target!), ct);
            var latest = version;
            foreach (var item in candidates)
            {
                if (MbpkgPackageInstaller.IsOlderPackage(latest, item) && !MbpkgPackageInstaller.IsOlderPackage(item, latest))
                {
                    latest = item;
                }
            }
            entry["verifiedCandidates"] = candidates.Count;
            entry["availableVersion"] = latest == version ? null : latest;
        }
        return entry.ToJsonString();
    }
}
