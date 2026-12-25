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
                new(360, 520), new(320, 460), true, null, "", [], [], true),
            new("calendar", en ? "Calendar" : "日历", "builtin", "utilities", "lucide:calendar",
                new(780, 580), new(620, 460), true, null, "",
                [new("month-agenda", en ? "Month Agenda" : "月度日程", "lucide:calendar", new(2, 2), new(2, 2), new(3, 3))], [], true),
            new("memos", en ? "Memos" : "备忘列表", "builtin", "utilities", "lucide:sticky-note",
                new(760, 560), new(560, 420), true, null, "",
                [new("quick-notes", en ? "Quick Notes" : "快捷便签", "lucide:sticky-note", new(2, 2), new(2, 2), new(3, 4))], [], true),
            new("system-settings", en ? "System Settings" : "系统配置", "builtin", "utilities", "lucide:settings",
                new(920, 680), new(640, 480), true, null, "", [], [], false),
            new("my-profile", en ? "My Profile" : "我的资料", "builtin", "utilities", "lucide:user-round",
                new(820, 600), new(640, 480), true, null, "", [], [], false),
            new("harbor-info", en ? "System Info" : "关于系统", "builtin", "utilities", "lucide:info",
                new(640, 480), new(520, 400), true, null, "", [], [], false),
            new("app-store", en ? "Harbor Store" : "软件中心", "builtin", "apps", "lucide:package-plus",
                new(980, 680), new(640, 480), false, null, "",
                [], [new("sideload-hpkg", en ? "Install Package" : "安装软件包", "lucide:package-plus", [".hpkg"])], true),
            new("user-admin", en ? "User Management" : "用户管理", "system", "security", "lucide:users",
                new(1040, 680), new(640, 480), false, null, "", [], [], true),
            new("secret-vault", en ? "Secret Vault" : "密钥库", "system", "security", "lucide:key-round",
                new(1020, 680), new(640, 480), false, null, "", [], [], true),
            new("system-audit", en ? "System Audit" : "系统审计", "system", "security", "lucide:shield-check",
                new(1080, 700), new(640, 480), false, null, "", [], [], true),
            new("task-scheduler", en ? "Task Scheduler" : "任务管理", "system", "security", "lucide:clock",
                new(1020, 660), new(640, 480), false, null, "", [], [], true),
            new("notification-channels", en ? "Notification Channels" : "通知渠道", "system", "security", "lucide:bell-ring",
                new(960, 640), new(640, 480), false, null, "", [], [], true),
            new("ai-settings", en ? "AI Settings" : "AI 配置", "system", "ai", "lucide:brain-circuit",
                new(1040, 680), new(640, 480), false, null, "", [], [], true),
            new("ai-playground", en ? "AI Playground" : "AI 调试", "system", "ai", "lucide:sparkles",
                new(1100, 740), new(640, 480), false, null, "",
                [], [new("explain-file-with-ai", en ? "Explain File with AI" : "用 AI 解读文件", "lucide:sparkles",
                    [".md", ".txt", ".json", ".yaml", ".yml", ".sh", ".py", ".cs", ".ts", ".js", ".sql", ".log"])], true),
            new("harbor-file", "Harbor File", "system", "storage", "lucide:folder-open",
                new(1120, 720), new(640, 480), false, null, "", [], [], true),
            new("harbor-resources", "Harbor Resources", "system", "host", "lucide:activity",
                new(1100, 720), new(640, 480), false, null, "",
                [new("system-vitals", en ? "System Vitals" : "系统负载", "lucide:activity", new(2, 2), new(2, 1), new(4, 3))], [], true),
            new("harbor-disks", "Harbor Disks", "system", "host", "lucide:hard-drive",
                new(1140, 740), new(640, 480), false, null, "",
                [new("storage-overview", en ? "Storage Overview" : "存储概览", "lucide:hard-drive", new(2, 1), new(2, 1), new(3, 2))], [], true),
            new("harbor-services", "Harbor Services", "system", "host", "lucide:server-cog",
                new(1040, 680), new(640, 480), false, null, "", [], [], true),
            new("harbor-apt", "Harbor Apt", "system", "host", "lucide:package",
                new(1040, 680), new(640, 480), false, null, "",
                [], [new("inspect-deb-info", en ? "Inspect Package" : "查看软件包信息", "lucide:package", [".deb", ".list"])], true),
            new("system-logs", en ? "System Logs" : "系统日志", "system", "host", "lucide:scroll-text",
                new(1080, 700), new(640, 480), false, null, "", [], [], true),
            new("harbor-terminal", "Harbor Terminal", "system", "host", "lucide:terminal",
                new(1060, 680), new(640, 480), false, null, "",
                [], [new("open-terminal-here", en ? "Open Terminal Here" : "在此打开终端", "lucide:terminal", SupportsDirectories: true)], true),
            new("harbor-fw", "Harbor FW", "system", "host", "lucide:flame",
                new(1020, 660), new(640, 480), false, null, "", [], [], true),
            new("harbor-net", "Harbor Net", "system", "host", "lucide:network",
                new(1020, 660), new(640, 480), false, null, "", [], [], true),
            new("harbor-gateway", "Harbor Gateway", "system", "host", "lucide:globe-lock",
                new(1080, 700), new(640, 480), false, null, "", [], [], true),
            new("harbor-backup", "Harbor Backup", "system", "host", "lucide:archive-restore",
                new(1060, 700), new(640, 480), false, null, "", [], [], true),
        ];
    }
}
