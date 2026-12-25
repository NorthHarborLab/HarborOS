using Harbor.Kernel.Contracts;

namespace Harbor.Kernel.Core;

/// <summary>
/// 维护同源工具的本地化元数据
/// </summary>
internal static class SystemAppCatalog
{
    /// <summary>
    /// 构建指定语言的桌面入口
    /// </summary>
    /// <param name="locale">有效语言</param>
    /// <returns>完整内置目录</returns>
    internal static List<DesktopCatalogItemDto> Items(string locale)
    {
        var en = locale == "en-US";
        return
        [
            new("calculator", en ? "Calculator" : "计算器", "builtin", "utilities", "lucide:calculator",
                new(360, 520), new(320, 460), true, null, ""),
            new("calendar", en ? "Calendar" : "日历", "builtin", "utilities", "lucide:calendar",
                new(780, 580), new(620, 460), true, null, ""),
            new("memos", en ? "Memos" : "备忘列表", "builtin", "utilities", "lucide:sticky-note",
                new(760, 560), new(560, 420), true, null, ""),
            new("personal-settings", en ? "Personal Settings" : "个人设置", "builtin", "utilities", "lucide:user-cog",
                new(820, 600), new(640, 480), true, null, ""),
            new("harbor-info", en ? "System Info" : "关于系统", "builtin", "utilities", "lucide:info",
                new(640, 480), new(520, 400), true, null, ""),
            new("app-store", en ? "Harbor Store" : "软件中心", "builtin", "apps", "lucide:package-plus",
                new(980, 680), new(640, 480), false, null, ""),
            new("user-admin", en ? "User Management" : "用户管理", "system", "security", "lucide:users",
                new(1040, 680), new(640, 480), false, null, ""),
            new("secret-vault", en ? "Secret Vault" : "密钥库", "system", "security", "lucide:key-round",
                new(1020, 680), new(640, 480), false, null, ""),
            new("system-audit", en ? "System Audit" : "系统审计", "system", "security", "lucide:shield-check",
                new(1080, 700), new(640, 480), false, null, ""),
            new("task-scheduler", en ? "Task Scheduler" : "任务管理", "system", "security", "lucide:clock",
                new(1020, 660), new(640, 480), false, null, ""),
            new("notification-channels", en ? "Notification Channels" : "通知渠道", "system", "security", "lucide:bell-ring",
                new(960, 640), new(640, 480), false, null, ""),
            new("ai-settings", en ? "AI Settings" : "AI 配置", "system", "ai", "lucide:brain-circuit",
                new(1040, 680), new(640, 480), false, null, ""),
            new("ai-playground", en ? "AI Playground" : "AI 调试", "system", "ai", "lucide:sparkles",
                new(1100, 740), new(640, 480), false, null, ""),
            new("harbor-file", "Harbor File", "system", "storage", "lucide:folder-open",
                new(1120, 720), new(640, 480), false, null, ""),
            new("harbor-resources", "Harbor Resources", "system", "host", "lucide:activity",
                new(1100, 720), new(640, 480), false, null, ""),
            new("harbor-disks", "Harbor Disks", "system", "host", "lucide:hard-drive",
                new(1140, 740), new(640, 480), false, null, ""),
            new("harbor-services", "Harbor Services", "system", "host", "lucide:server-cog",
                new(1040, 680), new(640, 480), false, null, ""),
            new("harbor-apt", "Harbor Apt", "system", "host", "lucide:package",
                new(1040, 680), new(640, 480), false, null, ""),
            new("system-logs", en ? "System Logs" : "系统日志", "system", "host", "lucide:scroll-text",
                new(1080, 700), new(640, 480), false, null, ""),
            new("harbor-terminal", "Harbor Terminal", "system", "host", "lucide:terminal",
                new(1060, 680), new(640, 480), false, null, ""),
            new("harbor-fw", "Harbor FW", "system", "host", "lucide:flame",
                new(1020, 660), new(640, 480), false, null, ""),
            new("harbor-net", "Harbor Net", "system", "host", "lucide:network",
                new(1020, 660), new(640, 480), false, null, ""),
            new("harbor-gateway", "Harbor Gateway", "system", "host", "lucide:globe-lock",
                new(1080, 700), new(640, 480), false, null, ""),
            new("harbor-backup", "Harbor Backup", "system", "host", "lucide:archive-restore",
                new(1060, 700), new(640, 480), false, null, ""),
        ];
    }
}
