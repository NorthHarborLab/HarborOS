using MistyBerry.AppSdk;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 维护受操作系统保护的系统 .mbpkg 白名单, 桌面分类呈现元信息及无预置 .mbpkg 时的最小回退目录
/// </summary>
public static class SystemPackageWhitelist
{
    /// <summary>
    /// 受保护的系统软件包稳定标识白名单集合
    /// </summary>
    private static readonly HashSet<string> ProtectedIds = new(StringComparer.Ordinal)
    {
        "notification-center",
        "notification-channels",
        "user-management",
        "secret-management",
        "system-audit",
        "task-management",
        "ai-settings",
        "ai-runtime",
        "ai-playground",
        "ai-invocations",
        "local-files",
        "object-storage",
        "host-monitor",
        "host-disks",
        "host-services",
        "host-packages",
        "host-logs",
        "host-terminal",
        "host-firewall",
        "host-ports",
        "host-network",
        "host-gateway",
        "host-backup",
        "mistyberry-store",
    };

    /// <summary>
    /// 获取受保护的系统软件包白名单集合
    /// </summary>
    public static IReadOnlySet<string> AllowedIds => ProtectedIds;

    /// <summary>
    /// 判断指定应用标识是否属于受保护的系统软件包白名单
    /// </summary>
    /// <param name="appId">应用唯一标识</param>
    /// <returns>属于白名单时返回真</returns>
    public static bool IsSystemPackage(string? appId) =>
        !string.IsNullOrWhiteSpace(appId) && ProtectedIds.Contains(appId);

    /// <summary>
    /// 判断指定系统软件包是否属于不可停用的核心桌面组件
    /// </summary>
    /// <param name="appId">应用唯一标识</param>
    /// <returns>为核心必选组件时返回真</returns>
    public static bool IsCoreRequired(string? appId) =>
        string.Equals(appId, "notification-center", StringComparison.Ordinal);

    /// <summary>
    /// 检查系统软件包目录中是否存在至少一个预置 .mbpkg 归档文件
    /// </summary>
    /// <param name="systemPackagesDirectory">系统软件包目录路径</param>
    /// <returns>存在预置 .mbpkg 归档时返回真</returns>
    public static bool HasBundledSystemMbpkgs(string? systemPackagesDirectory)
    {
        if (string.IsNullOrWhiteSpace(systemPackagesDirectory) || !Directory.Exists(systemPackagesDirectory))
        {
            return false;
        }

        foreach (var path in Directory.EnumerateFiles(systemPackagesDirectory, "*.mbpkg"))
        {
            if (File.ResolveLinkTarget(path, false) is null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 为从 installed_apps 动态加载的受保护系统软件包补齐开始菜单分类导航与桌面能力标志
    /// </summary>
    /// <param name="item">基于 manifest_json 构造的桌面目录条目</param>
    /// <param name="locale">有效界面语言</param>
    /// <returns>附加系统分类呈现后的桌面目录条目</returns>
    internal static DesktopCatalogItemDto ApplySystemPresentation(DesktopCatalogItemDto item, string locale)
    {
        var en = locale == "en-US";
        var catSystem = en ? "System" : "系统与安全";
        var catStorage = en ? "Storage" : "文件存储";
        var catAi = en ? "AI Center" : "AI 服务";
        var catHost = en ? "Host Ops" : "主机与系统";

        var hasMbpkgBackend = item.MbpkgBackend == true;
        return item.Id switch
        {
            "mistyberry-store" => item with
            {
                Kind = "system",
                Category = "system",
                AlwaysAllowed = false,
                ShowOnDesktopByDefault = false,
                Navigation = new AppNavigationDto(false, 20, [new("system", catSystem, "ShieldCheck", 10)]),
            },
            "notification-center" => item with
            {
                Kind = "system",
                Category = "utilities",
                AlwaysAllowed = true,
                ShowOnDesktopByDefault = false,
                Navigation = Nav("system", catSystem, "ShieldCheck", 10, 30),
                NotificationScope = "inbox",
            },
            "user-management" => item with
            {
                Kind = "system",
                Category = "security",
                Navigation = Nav("system", catSystem, "ShieldCheck", 10, 40),
                UserManagement = true,
            },
            "secret-management" => item with
            {
                Kind = "system",
                Category = "security",
                Navigation = Nav("system", catSystem, "ShieldCheck", 10, 50),
                SecretManagement = true,
            },
            "system-audit" => item with
            {
                Kind = "system",
                Category = "security",
                PermissionMode = "any",
                Navigation = Nav("system", catSystem, "ShieldCheck", 10, 60),
                AuditManagement = "person",
            },
            "task-management" => item with
            {
                Kind = "system",
                Category = "security",
                Navigation = Nav("system", catSystem, "ShieldCheck", 10, 70),
                ScheduledTaskManagement = true,
            },
            "notification-channels" => item with
            {
                Kind = "system",
                Category = "security",
                Navigation = Nav("system", catSystem, "ShieldCheck", 10, 80),
                NotificationManagement = "channels",
            },
            "ai-settings" => item with
            {
                Kind = "system",
                Category = "ai",
                Navigation = Nav("ai", catAi, "Sparkles", 20, 10),
                AiManagement = "settings",
            },
            "ai-playground" => item with
            {
                Kind = "system",
                Category = "ai",
                Navigation = Nav("ai", catAi, "Sparkles", 20, 20),
                AiManagement = "playground",
            },
            "ai-invocations" => item with
            {
                Kind = "system",
                Category = "ai",
                Navigation = Nav("ai", catAi, "Sparkles", 20, 30),
                AiManagement = "invocations",
            },
            "local-files" => hasMbpkgBackend
                ? item with
                {
                    Kind = "system",
                    Category = "storage",
                    Navigation = Nav("storage", catStorage, "FolderOpen", 30, 10),
                }
                : item with
                {
                    Kind = "system",
                    Category = "storage",
                    Navigation = Nav("storage", catStorage, "FolderOpen", 30, 10),
                    StorageManagement = "local-files",
                    BucketStorage = "full",
                },
            "object-storage" => hasMbpkgBackend
                ? item with
                {
                    Kind = "system",
                    Category = "storage",
                    Navigation = Nav("storage", catStorage, "FolderOpen", 30, 20),
                }
                : item with
                {
                    Kind = "system",
                    Category = "storage",
                    PermissionMode = "any",
                    Navigation = Nav("storage", catStorage, "FolderOpen", 30, 20),
                    StorageManagement = "object-storage",
                },
            "host-monitor" => item with
            {
                Kind = "system",
                Category = "host",
                Navigation = Nav("host", catHost, "Server", 40, 10),
                HostMonitor = true,
            },
            "host-disks" => item with
            {
                Kind = "system",
                Category = "host",
                Navigation = Nav("host", catHost, "Server", 40, 20),
                HostDisks = true,
            },
            "host-services" => item with
            {
                Kind = "system",
                Category = "host",
                Navigation = Nav("host", catHost, "Server", 40, 30),
                HostServices = true,
            },
            "host-packages" => item with
            {
                Kind = "system",
                Category = "host",
                Navigation = Nav("host", catHost, "Server", 40, 40),
                HostPackages = true,
            },
            "host-logs" => item with
            {
                Kind = "system",
                Category = "host",
                Navigation = Nav("host", catHost, "Server", 40, 50),
                HostLogs = true,
            },
            "host-terminal" => hasMbpkgBackend
                ? item with
                {
                    Kind = "system",
                    Category = "host",
                    Navigation = Nav("host", catHost, "Server", 40, 60),
                }
                : item with
                {
                    Kind = "system",
                    Category = "host",
                    Navigation = Nav("host", catHost, "Server", 40, 60),
                    HostTerminal = true,
                    HostSftp = true,
                },
            "host-firewall" => item with
            {
                Kind = "system",
                Category = "host",
                Navigation = Nav("host", catHost, "Server", 40, 70),
                HostFirewall = true,
            },
            "host-ports" => item with
            {
                Kind = "system",
                Category = "host",
                Navigation = Nav("host", catHost, "Server", 40, 80),
                HostPorts = true,
            },
            "host-network" => item with
            {
                Kind = "system",
                Category = "host",
                Navigation = Nav("host", catHost, "Server", 40, 85),
            },
            "host-gateway" => hasMbpkgBackend
                ? item with
                {
                    Kind = "system",
                    Category = "host",
                    Navigation = Nav("host", catHost, "Server", 40, 90),
                }
                : item with
                {
                    Kind = "system",
                    Category = "host",
                    Navigation = Nav("host", catHost, "Server", 40, 90),
                    HostGateway = true,
                },
            "host-backup" => hasMbpkgBackend
                ? item with
                {
                    Kind = "system",
                    Category = "host",
                    Navigation = Nav("host", catHost, "Server", 40, 100),
                }
                : item with
                {
                    Kind = "system",
                    Category = "host",
                    Navigation = Nav("host", catHost, "Server", 40, 100),
                    HostBackup = true,
                },
            _ => item with { Kind = "system" },
        };
    }

    /// <summary>
    /// 仅在系统软件包目录尚未包含预置 .mbpkg 文件时提供最小回退目录以兼容离线单测
    /// </summary>
    /// <param name="locale">有效语言</param>
    /// <returns>最小回退系统应用目录</returns>
    internal static List<DesktopCatalogItemDto> LegacyFallbackItems(string locale)
    {
        var en = locale == "en-US";
        var catSystem = en ? "System" : "系统与安全";
        var catStorage = en ? "Storage" : "文件存储";
        var catAi = en ? "AI Center" : "AI 服务";
        var catHost = en ? "Host Ops" : "主机与系统";

        return
        [
            new("notification-center", en ? "Notifications" : "通知中心", "system", "utilities", "Mail",
                new(960, 640), new(640, 440), true, null,
                en ? "Unified desktop notification inbox" : "统一桌面站内信收件箱与已读管理",
                [], [], false, Version: "1.0.28",
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 30),
                NotificationScope: "inbox"),

            new("user-management", en ? "User Management" : "用户管理", "system", "security", "mistyberry:user-management",
                new(1100, 720), new(800, 520), false, null,
                en ? "Manage system accounts, Sudo privileges and allowed apps" : "管理系统账号、Sudo 提权与可用软件授权开关",
                [], [], true, Version: "1.2.0",
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 40),
                UserManagement: true),

            new("secret-management", en ? "Secret Vault" : "密钥管理", "system", "security", "mistyberry:secret-management",
                new(1120, 720), new(820, 520), false, null,
                en ? "Encrypted secrets and app credential allowlists" : "管理加密密钥、单次解密与软件包借用白名单",
                [], [], true, Version: "1.2.5",
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 50),
                SecretManagement: true),

            new("system-audit", en ? "System Audit" : "系统审计", "system", "security", "mistyberry:system-audit",
                new(1180, 720), new(820, 520), false, null,
                en ? "Monthly audit logs, statistics and exports" : "检索按月归档的系统与操作审计事件",
                [], [], true, Version: "1.1.1",
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 60),
                AuditManagement: "person"),

            new("task-management", en ? "Task Scheduler" : "任务管理", "system", "security", "mistyberry:task-management",
                new(1240, 760), new(800, 520), false, null,
                en ? "Scheduled Cron jobs and execution history" : "管理周期定时任务、手动触发与执行历史",
                [], [], true, Version: "1.2.6",
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 70),
                ScheduledTaskManagement: true),

            new("notification-channels", en ? "Notification Channels" : "通知配置", "system", "security", "mistyberry:notification-channels",
                new(1240, 760), new(860, 540), false, null,
                en ? "External webhook, SMTP and Telegram notification channels" : "维护外部通知发送渠道与级别路由策略",
                [], [], true, Version: "1.0.48",
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 80),
                NotificationManagement: "channels"),

            new("ai-settings", en ? "AI Settings" : "AI 配置", "system", "ai", "mistyberry:ai-settings",
                new(1180, 720), new(820, 520), false, null,
                en ? "AI providers, model routes and pricing rules" : "接入 AI 供应商并统一管理模型路由与计费规则",
                [], [], true, Version: "1.0.54",
                Navigation: Nav("ai", catAi, "Sparkles", 20, 10),
                AiManagement: "settings"),

            new("ai-playground", en ? "AI Playground" : "AI 测试", "system", "ai", "mistyberry:ai-playground",
                new(1260, 820), new(760, 560), false, null,
                en ? "Interactive prompt and model testing workbench" : "在线演练对话模型与多模态能力",
                [], [new("explain-file-with-ai", en ? "Explain File with AI" : "用 AI 解读文件", "lucide:sparkles",
                    [".md", ".txt", ".json", ".yaml", ".yml", ".sh", ".py", ".cs", ".ts", ".js", ".sql", ".log"])],
                true, Version: "1.0.45",
                Navigation: Nav("ai", catAi, "Sparkles", 20, 20),
                AiManagement: "playground"),

            new("ai-invocations", en ? "AI Usage" : "调用与用量", "system", "ai", "mistyberry:ai-invocations",
                new(1280, 780), new(840, 520), false, null,
                en ? "AI invocation ledger and usage widget" : "查询 AI 调用账本与桌面余量监控小组件",
                [new("ai-usage-monitor", en ? "AI Usage" : "AI 余量与账单", "Gauge",
                    new(4, 3), new(3, 2), new(6, 4), Popover: new MistyBerryWidgetPopoverSize(460, 540))],
                [], true, Version: "1.0.52",
                Navigation: Nav("ai", catAi, "Sparkles", 20, 30),
                AiManagement: "invocations"),

            new("local-files", en ? "MistyBerry File" : "文件管理", "system", "storage", "mistyberry:local-files",
                new(1200, 760), new(840, 540), false, null,
                en ? "Browse host files, archives and mounted object buckets" : "管理宿主机文件、归档解压与已挂载对象存储桶",
                [], [], true, Version: "1.1.2",
                Navigation: Nav("storage", catStorage, "FolderOpen", 30, 10),
                StorageManagement: "local-files", BucketStorage: "full",
                Intents: [new("reveal-path", en ? "Reveal in Files" : "打开目录", en ? "Reveal path in MistyBerry File" : "在文件管理中定位目录")]),

            new("object-storage", en ? "Object Storage" : "对象存储", "system", "storage", "mistyberry:object-storage",
                new(1120, 720), new(780, 520), false, null,
                en ? "Configure S3, R2, MinIO and OSS storage buckets" : "配置对象存储供应商与逻辑挂载桶",
                [], [], true, Version: "1.0.2",
                Navigation: Nav("storage", catStorage, "FolderOpen", 30, 20),
                StorageManagement: "object-storage"),

            new("host-monitor", en ? "MistyBerry Resources" : "资源监控", "system", "host", "mistyberry:host-monitor",
                new(1220, 780), new(920, 600), false, null,
                en ? "Live CPU, memory, disk, network and process monitor" : "实时监控 CPU、内存、磁盘、网卡与进程状态",
                [new("resource-monitor", en ? "Resource Monitor" : "资源监控", "mistyberry:host-monitor",
                    new(3, 2), new(2, 2), new(6, 4), Popover: new MistyBerryWidgetPopoverSize(420, 460))],
                [], true, Version: "1.2.1",
                Navigation: Nav("host", catHost, "Server", 40, 10),
                HostMonitor: true),

            new("host-disks", en ? "MistyBerry Disks" : "磁盘管理", "system", "host", "mistyberry:host-disks",
                new(1320, 820), new(920, 560), false, null,
                en ? "Disk partitions, SMART health, LUKS2 and MD RAID" : "物理磁盘分区、挂载、SMART 健康与阵列管理",
                [], [], true, Version: "1.0.0",
                Navigation: Nav("host", catHost, "Server", 40, 20),
                HostDisks: true),

            new("host-services", en ? "MistyBerry Services" : "系统服务", "system", "host", "mistyberry:host-services",
                new(1240, 760), new(860, 540), false, null,
                en ? "Manage systemd units and view journal logs" : "管理宿主机 systemd 服务状态与单元日志",
                [], [], true, Version: "1.2.2",
                Navigation: Nav("host", catHost, "Server", 40, 30),
                HostServices: true),

            new("host-packages", en ? "MistyBerry Apt" : "软件包管理", "system", "host", "mistyberry:host-packages",
                new(1220, 760), new(880, 560), false, null,
                en ? "Debian/Ubuntu APT packages and repositories" : "浏览与管理宿主机 APT 软件包及软件源",
                [], [new("inspect-deb-info", en ? "Inspect Package" : "查看软件包信息", "lucide:package", [".deb", ".list"])],
                true, Version: "1.1.5",
                Navigation: Nav("host", catHost, "Server", 40, 40),
                HostPackages: true),

            new("host-logs", en ? "System Logs" : "系统日志", "system", "host", "mistyberry:host-logs",
                new(1120, 740), new(760, 500), false, null,
                en ? "Journald logs and toolchain inspection" : "查看与清理系统日志及巡检开发工具链",
                [], [], true, Version: "1.1.5",
                Navigation: Nav("host", catHost, "Server", 40, 50),
                HostLogs: true),

            new("host-terminal", en ? "MistyBerry Terminal" : "终端", "system", "host", "mistyberry:host-terminal",
                new(1180, 740), new(880, 560), false, null,
                en ? "Local and SSH pseudo-terminals with SFTP" : "本机与远程 SSH 终端及 SFTP 文件传输",
                [], [
                    new("open-local-cwd", en ? "Open Terminal Here" : "在此打开终端", "lucide:terminal", SupportsDirectories: true),
                    new("open-remote-files", en ? "Remote Transfer" : "远程传输", "lucide:globe", SupportsDirectories: true)
                ],
                true, Version: "1.2.1",
                Navigation: Nav("host", catHost, "Server", 40, 60),
                HostTerminal: true, HostSftp: true),

            new("host-firewall", "MistyBerry FW", "system", "host", "mistyberry:host-firewall",
                new(1220, 760), new(900, 560), false, null,
                en ? "Host firewall rules with auto rollback" : "宿主机防火墙规则与 30 秒防锁死自动回滚",
                [], [], true, Version: "1.1.0",
                Navigation: Nav("host", catHost, "Server", 40, 70),
                HostFirewall: true,
                Intents: [new("prefill-firewall-port", en ? "Firewall Rule" : "防火墙规则", en ? "Prefill port rule in MistyBerry FW" : "在防火墙中预填端口规则")]),

            new("host-ports", en ? "MistyBerry Net" : "网络端口", "system", "host", "mistyberry:host-ports",
                new(1260, 800), new(820, 520), false, null,
                en ? "Listening ports and secure dev preview proxy" : "监听端口巡检与 :83 开发预览安全代理",
                [], [], true, Version: "1.1.1",
                Navigation: Nav("host", catHost, "Server", 40, 80),
                HostPorts: true,
                Intents: [new("focus-process-ports", en ? "Inspect Ports" : "查看进程端口", en ? "Filter listening ports by PID" : "按进程 PID 筛选监听端口")]),

            new("host-network", en ? "MistyBerry NIC" : "网卡管理", "system", "host", "mistyberry:host-network",
                new(1280, 800), new(860, 540), false, null,
                en ? "Physical NIC configuration, routing diagnostics and built-in WireGuard virtual networking" : "宿主机物理网卡持久化配置、路由诊断与内置 WireGuard 虚拟组网",
                [], [], true, Version: "1.0.0",
                Navigation: Nav("host", catHost, "Server", 40, 85)),

            new("host-gateway", en ? "MistyBerry Gateway" : "网关管理", "system", "host", "mistyberry:host-gateway",
                new(1260, 800), new(820, 520), false, null,
                en ? "Reverse proxy routes and configuration preview" : "管理反向代理路由与配置预览",
                [], [], true, Version: "1.1.6",
                Navigation: Nav("host", catHost, "Server", 40, 90),
                HostGateway: true,
                Intents: [new("open-proxy-port", en ? "Reverse Proxy" : "反向代理", en ? "Prefill upstream port in MistyBerry Gateway" : "在网关管理中预填上游端口")]),

            new("host-backup", en ? "MistyBerry Backup" : "系统备份", "system", "host", "mistyberry:host-backup",
                new(1240, 780), new(820, 520), false, null,
                en ? "Encrypted online backup archives and verification" : "创建、校验与下载系统在线备份归档",
                [], [], true, Version: "2.0.5",
                Navigation: Nav("host", catHost, "Server", 40, 100),
                HostBackup: true),
        ];
    }

    /// <summary>
    /// 按应用标识查找最小回退目录中的系统软件包定义
    /// </summary>
    /// <param name="appId">应用唯一标识</param>
    /// <param name="locale">目标语言</param>
    /// <returns>匹配的回退定义或空值</returns>
    internal static DesktopCatalogItemDto? FindLegacyFallback(string appId, string locale = "zh-CN") =>
        LegacyFallbackItems(locale).FirstOrDefault(item => string.Equals(item.Id, appId, StringComparison.Ordinal));

    /// <summary>
    /// 构造指定分类的单层导航元数据
    /// </summary>
    /// <param name="key">分类标识</param>
    /// <param name="name">本地化分类名</param>
    /// <param name="icon">分类图标</param>
    /// <param name="categorySort">分类排序</param>
    /// <param name="appSort">应用排序</param>
    /// <returns>导航对象</returns>
    private static AppNavigationDto Nav(string key, string name, string icon, int categorySort, int appSort) =>
        new(true, appSort, [new(key, name, icon, categorySort)]);
}
