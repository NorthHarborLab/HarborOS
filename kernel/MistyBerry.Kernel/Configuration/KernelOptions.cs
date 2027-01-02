namespace MistyBerry.Kernel.Configuration;

/// <summary>
/// 定义 MistyBerry.Kernel 微内核的三源端口监听, 数据目录与宿主机守护连接配置
/// </summary>
public sealed class KernelOptions
{
    /// <summary>
    /// 默认绑定网卡地址 (0.0.0.0 同时兼容局域网 IP 远程调试与本机 127.0.0.1 开机桌面访问)
    /// </summary>
    public string BindAddress { get; set; } = "0.0.0.0";

    /// <summary>
    /// 主管理源监听端口 (承载 Vue 3 桌面外壳, T0 系统工具与受控 API)
    /// </summary>
    public int ShellPort { get; set; } = 81;

    /// <summary>
    /// 独立跨源软件包沙箱端口 (仅只读分发已安装 .mbpkg 的前端静态资产)
    /// </summary>
    public int PackagePort { get; set; } = 82;

    /// <summary>
    /// 独立跨源本地开发服预览端口 (凭一次性引导票据兑换预览会话)
    /// </summary>
    public int DevPreviewPort { get; set; } = 83;

    /// <summary>
    /// 系统持久化数据根目录 (存放 system/*.db, public-packages/ 与 private-apps/)
    /// </summary>
    public string DataDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "data");

    /// <summary>
    /// 宿主机特权守护进程 Unix 域套接字路径
    /// </summary>
    public string HostAgentSocketPath { get; set; } = "/run/mistyberry/host-agent.sock";

    /// <summary>
    /// 是否自动同步宿主机 Linux 用户并启用 PAM 认证 (为空时在正式监听模式下默认开启)
    /// </summary>
    public bool? AutoSyncLinuxUsersOnStartup { get; set; }

    /// <summary>
    /// 可选显式覆写的公开包源 Origin (为空时根据当前请求实际 Host/IP 动态派生)
    /// </summary>
    public string? PublicPackageOrigin { get; set; }

    /// <summary>
    /// 可选显式覆写的公开开发预览 Origin (为空时根据当前请求实际 Host/IP 动态派生)
    /// </summary>
    public string? PublicDevPreviewOrigin { get; set; }

    /// <summary>
    /// 独立 HTTPS 外链入口, 仅允许经本机受信代理抵达, 未配置时关闭
    /// </summary>
    public string? ExternalShareOrigin { get; set; }

    /// <summary>
    /// 获取系统 SQLite 数据库存放目录路径
    /// </summary>
    public string SystemDatabaseDirectory => Path.Combine(Path.GetFullPath(DataDirectory), "system");

    /// <summary>
    /// 获取供 :82 只读分发的公开软件包前端资产根目录路径
    /// </summary>
    public string PublicPackagesDirectory => Path.Combine(Path.GetFullPath(DataDirectory), "public-packages");

    /// <summary>
    /// 获取与 :82 物理隔离的私有软件后端可执行文件根目录路径
    /// </summary>
    public string PrivateAppsDirectory => Path.Combine(Path.GetFullPath(DataDirectory), "private-apps");

    /// <summary>
    /// 获取供 MistyBerry File 在线浏览与编辑的受控宿主机工作区根目录路径
    /// </summary>
    public string WorkspaceDirectory => Path.Combine(Path.GetFullPath(DataDirectory), "workspace");

    /// <summary>
    /// 获取系统在线加密备份归档 (.hbk) 存放目录路径
    /// </summary>
    public string BackupsDirectory => Path.Combine(Path.GetFullPath(DataDirectory), "backups");

    /// <summary>
    /// 获取每个已安装 .mbpkg 软件专属隔离持久化数据根目录路径
    /// </summary>
    public string AppDataRootDirectory => Path.Combine(Path.GetFullPath(DataDirectory), "app-data");

    /// <summary>
    /// 获取软件中心本地预置/离线 .mbpkg 软件仓库扫描目录路径
    /// </summary>
    public string PackagesCatalogDirectory => Path.Combine(Path.GetFullPath(DataDirectory), "package-repo");

    /// <summary>
    /// 获取受控软件入站与内核 SDK 出站 Unix 域套接字运行目录路径
    /// </summary>
    public string RuntimeSocketsDirectory => Path.Combine(Path.GetFullPath(DataDirectory), "run-sockets");

    /// <summary>
    /// 获取内核系统能力网关监听的 Unix 域套接字完整路径
    /// </summary>
    public string KernelSdkSocketPath => Path.Combine(RuntimeSocketsDirectory, "kernel-sdk.sock");

    /// <summary>
    /// 主源桌面静态文件目录
    /// </summary>
    public string WebRootDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "wwwroot");

    /// <summary>
    /// 供 :82 只读分发的 T0 系统 Vue 应用静态包根目录
    /// </summary>
    public string SystemPackagesDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "system-packages");
}
