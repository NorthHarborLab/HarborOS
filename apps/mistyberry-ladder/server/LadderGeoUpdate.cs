using System.Text.Json;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 描述管理员部署的每日更新服务和最近一次结果
/// </summary>
/// <param name="Installed">宿主是否已启用更新定时器</param>
/// <param name="Enabled">是否允许更新</param>
/// <param name="Last">最近的执行时间</param>
/// <param name="Result">不包含敏感信息的结果码</param>
internal sealed record LadderGeoSchedule(bool Installed, bool Enabled, string Last = "", string Result = "");

/// <summary>
/// 更改地理库更新开关
/// </summary>
/// <param name="Enabled">是否允许每天检查并激活</param>
internal sealed record LadderGeoSwitch(bool Enabled);

/// <summary>
/// 只在普通应用账号下读取私库和下载地理数据, 宿主仅接收已验证的版本和两个摘要
/// </summary>
internal static class LadderGeoUpdate
{
    /// <summary>
    /// 判断宿主是否为这台机器显式安装并启用了独立定时器
    /// </summary>
    private const string Timer = "/etc/systemd/system/timers.target.wants/mistyberry-ladder-geo-update.timer";

    /// <summary>
    /// 应用私有的禁用标记文件名
    /// </summary>
    private const string Disabled = "geo-update.disabled";

    /// <summary>
    /// 保留宿主的最近结果, 更新开关始终从当前文件读取
    /// </summary>
    /// <param name="dir">应用私有目录</param>
    /// <returns>当前更新设置和最近结果</returns>
    public static LadderGeoSchedule Read(string dir)
    {
        var installed = File.Exists(Timer);
        var enabled = installed && !File.Exists(Path.Combine(dir, Disabled));
        const string report = "/var/lib/mistyberry-ladder/geo-update.json";
        if (File.Exists(report))
        {
            var last = JsonSerializer.Deserialize(File.ReadAllText(report), LadderJsonContext.Default.LadderGeoSchedule);
            if (last != null)
            {
                return last with { Installed = installed, Enabled = enabled };
            }
        }

        return new LadderGeoSchedule(installed, enabled);
    }

    /// <summary>
    /// 保存更新开关, 只允许在宿主已安装定时器时启用
    /// </summary>
    /// <param name="dir">应用私有目录</param>
    /// <param name="enabled">请求的开关状态</param>
    public static void Set(string dir, bool enabled)
    {
        var path = Path.Combine(dir, Disabled);
        if (enabled)
        {
            if (!File.Exists(Timer))
            {
                throw new ArgumentException("宿主未安装更新定时器");
            }

            File.Delete(path);
        }
        else if (!File.Exists(path))
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        }
    }

    /// <summary>
    /// 复用受限的下载, 校验和原子安装逻辑, 独立工作进程不共享交互会话的任务
    /// </summary>
    /// <param name="geo">当前进程独占的版本库</param>
    /// <param name="tag">空值为检查, 否则下载已检查的版本</param>
    /// <param name="ct">超时信号</param>
    /// <returns>检查或下载结果</returns>
    private static async Task<LadderGeoStatus> FetchAsync(LadderGeoCatalog geo, string? tag, CancellationToken ct)
    {
        geo.Start(tag);
        LadderGeoStatus status;
        do
        {
            await Task.Delay(250, ct);
            status = geo.Status(null);
        }
        while (status.Job.Length != 0);

        if (status.Error.Length != 0)
        {
            throw new InvalidDataException(status.Error);
        }

        return status;
    }

    /// <summary>
    /// 核对运行配置与草稿的地理数据一致, 仅在新数据启动成功后更新私库的地理版本
    /// </summary>
    /// <param name="dir">应用私有目录</param>
    /// <param name="args">动作, 已发布版本及已确认数据, 提交时追加新版本号与摘要</param>
    /// <param name="ct">进程超时令牌</param>
    /// <returns>固定状态或一行发布编号和两个摘要</returns>
    public static async Task<string> RunAsync(string dir, string[] args, CancellationToken ct)
    {
        if (File.Exists(Path.Combine(dir, Disabled)))
        {
            return "disabled";
        }

        using var store = new LadderStore(dir);
        var profile = await store.ReadProfileAsync(ct);
        if (args.Length is not (5 or 8) || !int.TryParse(args[1], out var version) ||
            profile.Version < version || (args[0] == "--geo-commit" && profile.Version != version) || profile.Policy.Engine != "mihomo" ||
            profile.Geo != new LadderGeoRelease(args[2], args[3], args[4]))
        {
            return "deferred";
        }

        using var geo = new LadderGeoCatalog(dir, ct);
        var commit = args.Length == 8 && args[0] == "--geo-commit";
        LadderGeoRelease next;
        if (commit)
        {
            next = new LadderGeoRelease(args[5], args[6], args[7]);
        }
        else if (args.Length == 5 && args[0] == "--geo-prepare")
        {
            var status = await FetchAsync(geo, null, ct);
            next = status.Remote.MaxBy(r => r.Tag, StringComparer.Ordinal)!;
            if (string.CompareOrdinal(next.Tag, profile.Geo.Tag) <= 0)
            {
                return "current";
            }

            if (!status.Local.Any(r => r.Tag == next.Tag))
            {
                await FetchAsync(geo, next.Tag, ct);
            }
        }
        else
        {
            throw new ArgumentException("无效的更新请求");
        }

        if (string.CompareOrdinal(next.Tag, profile.Geo.Tag) <= 0 || geo.Resolve(next.Tag) != next)
        {
            throw new InvalidDataException();
        }

        geo.Validate(profile.Policy, next);
        if (File.Exists(Path.Combine(dir, Disabled)) || (await store.ReadProfileAsync(ct)).Version != profile.Version)
        {
            return "deferred";
        }

        if (commit)
        {
            await store.ActivateGeoAsync(version, profile.Geo, next, ct);
            return "updated";
        }

        return FormattableString.Invariant($"{profile.Version} {next.Tag} {next.Ip} {next.Site}");
    }
}
