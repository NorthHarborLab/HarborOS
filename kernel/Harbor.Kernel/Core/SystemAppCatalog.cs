using Harbor.AppSdk;
using Harbor.Kernel.Contracts;

namespace Harbor.Kernel.Core;

/// <summary>
/// 维护 T0 Vue 系统应用的本地化目录、分类导航与能力元数据
/// </summary>
internal static class SystemAppCatalog
{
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

    /// <summary>
    /// 构建指定语言的 23 项 T0 系统 Vue 应用目录
    /// </summary>
    /// <param name="locale">有效语言</param>
    /// <returns>完整系统应用目录</returns>
    internal static List<DesktopCatalogItemDto> Items(string locale)
    {
        var en = locale == "en-US";
        var catSystem = en ? "System" : "系统与安全";
        var catStorage = en ? "Storage" : "文件存储";
        var catAi = en ? "AI Center" : "AI 服务";
        var catHost = en ? "Host Ops" : "主机与系统";

        return
        [
            new("personal-center", en ? "Personal Center" : "个人中心", "system", "utilities", "CircleUserRound",
                new(860, 600), new(560, 420), true, null,
                en ? "Profile, avatar, password, MFA and active sessions" : "个人资料、头像、密码、双因子验证与活跃会话",
                [], [], false, Version: "1.1.37",
                Permissions: [], OptionalPermissions: [],
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 10),
                SelfService: true, PersonalProfile: "edit"),

            new("harbor-info", en ? "Harbor Info" : "系统信息", "system", "utilities", "harbor:harbor-info",
                new(1060, 680), new(720, 500), true, null,
                en ? "Kernel module status and global security settings" : "聚合查看内核运行状态并维护全局安全策略",
                [], [], false, Version: "1.0.0",
                Permissions: [], OptionalPermissions: ["identity.security/read", "identity.security/edit"],
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 20),
                SystemStatus: true, IdentityAdministration: "security"),

            new("notification-center", en ? "Notifications" : "通知中心", "system", "utilities", "Mail",
                new(960, 640), new(640, 440), true, null,
                en ? "Unified desktop notification inbox" : "统一桌面站内信收件箱与已读管理",
                [], [], false, Version: "1.0.28",
                Permissions: ["notification.inbox/read"], OptionalPermissions: ["notification.inbox/mark-read"],
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 30),
                NotificationScope: "inbox"),

            new("user-management", en ? "User Management" : "用户管理", "system", "security", "harbor:user-management",
                new(1100, 720), new(800, 520), false, null,
                en ? "Manage system accounts, Sudo privileges and allowed apps" : "管理系统账号、Sudo 提权与可用软件授权开关",
                [], [], true, Version: "1.2.0",
                Permissions: ["identity.person/read"],
                OptionalPermissions: ["identity.person/create", "identity.person/edit", "identity.person/archive",
                    "identity.person/reset-password", "identity.person/reset-mfa", "identity.person/unlock",
                    "identity.session/read", "identity.session/revoke", "identity.device/read", "identity.device/revoke"],
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 40),
                UserManagement: true),

            new("secret-management", en ? "Secret Vault" : "密钥管理", "system", "security", "harbor:secret-management",
                new(1120, 720), new(820, 520), false, null,
                en ? "Encrypted secrets and app credential allowlists" : "管理加密密钥、单次解密与软件包借用白名单",
                [], [], true, Version: "1.2.4",
                Permissions: ["secret.vault/read"],
                OptionalPermissions: ["secret.vault/reveal", "secret.vault/create", "secret.vault/edit",
                    "secret.vault/export", "secret.vault/delete", "secret.vault/manage-device"],
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 50),
                SecretManagement: true),

            new("system-audit", en ? "System Audit" : "系统审计", "system", "security", "harbor:system-audit",
                new(1180, 720), new(820, 520), false, null,
                en ? "Monthly audit logs, statistics and exports" : "检索按月归档的系统与操作审计事件",
                [], [], true, Version: "1.1.1",
                Permissions: ["audit.event/read", "audit.system/read", "audit.settings/read"],
                OptionalPermissions: ["audit.event/export", "audit.system/export", "audit.settings/edit", "audit.settings/cleanup"],
                PermissionMode: "any",
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 60),
                AuditManagement: "person"),

            new("task-management", en ? "Task Scheduler" : "任务管理", "system", "security", "harbor:task-management",
                new(1240, 760), new(800, 520), false, null,
                en ? "Scheduled Cron jobs and execution history" : "管理周期定时任务、手动触发与执行历史",
                [], [], true, Version: "1.2.6",
                Permissions: ["task.schedule/read"],
                OptionalPermissions: ["task.schedule/create", "task.schedule/edit", "task.schedule/delete", "task.schedule/run"],
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 70),
                ScheduledTaskManagement: true),

            new("notification-channels", en ? "Notification Channels" : "通知配置", "system", "security", "harbor:notification-channels",
                new(1240, 760), new(860, 540), false, null,
                en ? "External webhook, SMTP and Telegram notification channels" : "维护外部通知发送渠道与级别路由策略",
                [], [], true, Version: "1.0.48",
                Permissions: ["notification.channel/read"],
                OptionalPermissions: ["notification.channel/edit", "notification.channel/test", "secret.vault/read"],
                Navigation: Nav("system", catSystem, "ShieldCheck", 10, 80),
                NotificationManagement: "channels"),

            new("ai-settings", en ? "AI Settings" : "AI 配置", "system", "ai", "harbor:ai-settings",
                new(1180, 720), new(820, 520), false, null,
                en ? "AI providers, model routes and pricing rules" : "接入 AI 供应商并统一管理模型路由与计费规则",
                [], [], true, Version: "1.0.54",
                Permissions: ["ai.settings/read"],
                OptionalPermissions: ["ai.settings/edit", "ai.model/read"],
                Navigation: Nav("ai", catAi, "Sparkles", 20, 10),
                AiManagement: "settings"),

            new("ai-playground", en ? "AI Playground" : "AI 测试", "system", "ai", "harbor:ai-playground",
                new(1260, 820), new(760, 560), false, null,
                en ? "Interactive prompt and model testing workbench" : "在线演练对话模型与多模态能力",
                [], [new("explain-file-with-ai", en ? "Explain File with AI" : "用 AI 解读文件", "lucide:sparkles",
                    [".md", ".txt", ".json", ".yaml", ".yml", ".sh", ".py", ".cs", ".ts", ".js", ".sql", ".log"])],
                true, Version: "1.0.45",
                Permissions: ["ai.model/read"],
                OptionalPermissions: ["ai.embedding/invoke", "ai.invocation/invoke", "ai.media-test/create", "ai.media-test/read"],
                Navigation: Nav("ai", catAi, "Sparkles", 20, 20),
                AiManagement: "playground"),

            new("ai-invocations", en ? "AI Usage" : "调用与用量", "system", "ai", "harbor:ai-invocations",
                new(1280, 780), new(840, 520), false, null,
                en ? "AI invocation ledger and usage widget" : "查询 AI 调用账本与桌面余量监控小组件",
                [new("ai-usage-monitor", en ? "AI Usage" : "AI 余量与账单", "Gauge",
                    new(4, 3), new(3, 2), new(6, 4), Popover: new HarborWidgetPopoverSize(460, 540))],
                [], true, Version: "1.0.51",
                Permissions: ["ai.invocation/read"], OptionalPermissions: ["ai.usage/read"],
                Navigation: Nav("ai", catAi, "Sparkles", 20, 30),
                AiManagement: "invocations"),

            new("local-files", en ? "Harbor File" : "文件管理", "system", "storage", "harbor:local-files",
                new(1200, 760), new(840, 540), false, null,
                en ? "Browse host files, archives and mounted object buckets" : "管理宿主机文件、归档解压与已挂载对象存储桶",
                [], [], true, Version: "1.1.0",
                Permissions: ["storage.local-file/read"],
                OptionalPermissions: ["storage.local-file/create", "storage.local-file/edit", "storage.local-file/delete",
                    "storage.local-file/move", "storage.local-file/copy", "storage.local-file/chmod", "storage.local-file/index",
                    "storage.file/read", "storage.bucket/read", "storage.bucket/edit"],
                Navigation: Nav("storage", catStorage, "FolderOpen", 30, 10),
                StorageManagement: "local-files", BucketStorage: "full"),

            new("object-storage", en ? "Object Storage" : "对象存储", "system", "storage", "harbor:object-storage",
                new(1120, 720), new(780, 520), false, null,
                en ? "Configure S3, R2, MinIO and OSS storage buckets" : "配置对象存储供应商与逻辑挂载桶",
                [], [], true, Version: "1.0.2",
                Permissions: ["storage.bucket/read", "storage.provider/read"],
                OptionalPermissions: ["storage.bucket/create", "storage.bucket/edit", "storage.bucket/delete",
                    "storage.provider/create", "storage.provider/edit", "storage.provider/delete", "storage.provider/test",
                    "secret.vault/read", "storage.file/read", "storage.file/edit"],
                PermissionMode: "any",
                Navigation: Nav("storage", catStorage, "FolderOpen", 30, 20),
                StorageManagement: "object-storage"),

            new("host-monitor", en ? "Harbor Resources" : "资源监控", "system", "host", "harbor:host-monitor",
                new(1220, 780), new(920, 600), false, null,
                en ? "Live CPU, memory, disk, network and process monitor" : "实时监控 CPU、内存、磁盘、网卡与进程状态",
                [new("resource-monitor", en ? "Resource Monitor" : "资源监控", "harbor:host-monitor",
                    new(3, 2), new(2, 2), new(6, 4), Popover: new HarborWidgetPopoverSize(420, 460))],
                [], true, Version: "1.2.1",
                Permissions: ["host.monitor/read"], OptionalPermissions: ["host.monitor/manage"],
                Navigation: Nav("host", catHost, "Server", 40, 10),
                HostMonitor: true),

            new("host-disks", en ? "Harbor Disks" : "磁盘管理", "system", "host", "harbor:host-disks",
                new(1320, 820), new(920, 560), false, null,
                en ? "Disk partitions, SMART health, LUKS2 and MD RAID" : "物理磁盘分区、挂载、SMART 健康与阵列管理",
                [], [], true, Version: "1.0.0",
                Permissions: ["host.disk/read"],
                OptionalPermissions: ["host.disk/smart", "host.disk/smart-test", "host.disk/mount", "host.disk/partition",
                    "host.disk/format", "host.disk/raid", "host.disk/raid-destroy", "host.disk/luks-unlock",
                    "host.disk/luks-keyslot", "host.disk/luks-header-export", "host.disk/luks-auto-unlock", "host.disk/settings"],
                Navigation: Nav("host", catHost, "Server", 40, 20),
                HostDisks: true),

            new("host-services", en ? "Harbor Services" : "系统服务", "system", "host", "harbor:host-services",
                new(1240, 760), new(860, 540), false, null,
                en ? "Manage systemd units and view journal logs" : "管理宿主机 systemd 服务状态与单元日志",
                [], [], true, Version: "1.2.1",
                Permissions: ["host.service/read"], OptionalPermissions: ["host.service/control"],
                Navigation: Nav("host", catHost, "Server", 40, 30),
                HostServices: true),

            new("host-packages", en ? "Harbor Apt" : "软件包管理", "system", "host", "harbor:host-packages",
                new(1220, 760), new(880, 560), false, null,
                en ? "Debian/Ubuntu APT packages and repositories" : "浏览与管理宿主机 APT 软件包及软件源",
                [], [new("inspect-deb-info", en ? "Inspect Package" : "查看软件包信息", "lucide:package", [".deb", ".list"])],
                true, Version: "1.1.5",
                Permissions: ["host.package/read"],
                OptionalPermissions: ["host.package/manage", "host.package.source/read", "host.package.source/manage"],
                Navigation: Nav("host", catHost, "Server", 40, 40),
                HostPackages: true),

            new("host-logs", en ? "System Logs" : "系统日志", "system", "host", "harbor:host-logs",
                new(1120, 740), new(760, 500), false, null,
                en ? "Journald logs and toolchain inspection" : "查看与清理系统日志及巡检开发工具链",
                [], [], true, Version: "1.1.5",
                Permissions: ["host.logs/read"], OptionalPermissions: ["host.logs/manage"],
                Navigation: Nav("host", catHost, "Server", 40, 50),
                HostLogs: true),

            new("host-terminal", en ? "Harbor Terminal" : "终端", "system", "host", "harbor:host-terminal",
                new(1180, 740), new(880, 560), false, null,
                en ? "Local and SSH pseudo-terminals with SFTP" : "本机与远程 SSH 终端及 SFTP 文件传输",
                [], [new("open-terminal-here", en ? "Open Terminal Here" : "在此打开终端", "lucide:terminal", SupportsDirectories: true)],
                true, Version: "1.2.1",
                Permissions: ["host.terminal/read"],
                OptionalPermissions: ["host.terminal/connect", "host.remote/manage", "host.sftp/read",
                    "host.sftp/write", "host.sftp/transfer", "storage.local-file/read"],
                Navigation: Nav("host", catHost, "Server", 40, 60),
                HostTerminal: true, HostSftp: true),

            new("host-firewall", en ? "Harbor FW" : "防火墙", "system", "host", "harbor:host-firewall",
                new(1220, 760), new(900, 560), false, null,
                en ? "Host firewall rules with auto rollback" : "宿主机防火墙规则与 30 秒防锁死自动回滚",
                [], [], true, Version: "1.1.0",
                Permissions: ["host.firewall/read"], OptionalPermissions: ["host.firewall/manage"],
                Navigation: Nav("host", catHost, "Server", 40, 70),
                HostFirewall: true),

            new("host-ports", en ? "Harbor Net" : "网络端口", "system", "host", "harbor:host-ports",
                new(1260, 800), new(820, 520), false, null,
                en ? "Listening ports and secure dev preview proxy" : "监听端口巡检与 :83 开发预览安全代理",
                [], [], true, Version: "1.1.1",
                Permissions: ["host.ports/read"], OptionalPermissions: ["host.ports/preview", "host.ports/manage"],
                Navigation: Nav("host", catHost, "Server", 40, 80),
                HostPorts: true),

            new("host-gateway", en ? "Harbor Gateway" : "网关管理", "system", "host", "harbor:host-gateway",
                new(1260, 800), new(820, 520), false, null,
                en ? "Reverse proxy routes and configuration preview" : "管理反向代理路由与配置预览",
                [], [], true, Version: "1.1.6",
                Permissions: ["host.gateway/read"], OptionalPermissions: ["host.gateway/manage"],
                Navigation: Nav("host", catHost, "Server", 40, 90),
                HostGateway: true),

            new("host-backup", en ? "Harbor Backup" : "系统备份", "system", "host", "harbor:host-backup",
                new(1240, 780), new(820, 520), false, null,
                en ? "Encrypted online backup archives and verification" : "创建、校验与下载系统在线备份归档",
                [], [], true, Version: "2.0.5",
                Permissions: ["host.backup/read"], OptionalPermissions: ["host.backup/manage"],
                Navigation: Nav("host", catHost, "Server", 40, 100),
                HostBackup: true),
        ];
    }

    /// <summary>
    /// 按应用标识查找系统内置 T0 基础软件包定义
    /// </summary>
    /// <param name="appId">应用唯一标识</param>
    /// <param name="locale">目标语言</param>
    /// <returns>匹配的 T0 定义或空值</returns>
    internal static DesktopCatalogItemDto? Find(string appId, string locale = "zh-CN") =>
        Items(locale).FirstOrDefault(item => string.Equals(item.Id, appId, StringComparison.Ordinal));

    /// <summary>
    /// 判断指定应用标识是否属于受保护的系统内置 T0 基础软件包
    /// </summary>
    /// <param name="appId">应用唯一标识</param>
    /// <returns>属于 T0 基础包返回真</returns>
    internal static bool IsSystemPackage(string appId) => Find(appId) is not null;
}
