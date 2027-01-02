using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Gateway;

/// <summary>
/// 表示当前进入微内核的 HTTP 请求所属的三源隔离网关角色
/// </summary>
public enum OriginRole
{
    /// <summary>
    /// 主管理源 (:81), 承载桌面 Shell, 内置系统工具与受控 API
    /// </summary>
    Shell = 0,

    /// <summary>
    /// 跨源软件包静态沙箱源 (:82), 仅提供无凭据只读前端静态资源
    /// </summary>
    Package = 1,

    /// <summary>
    /// 本地开发预览隔离源 (:83), 凭单次引导票据建立预览会话
    /// </summary>
    DevPreview = 2,

    /// <summary>
    /// 端口未识别或连接端口与 Host 头端口冲突的非法请求
    /// </summary>
    Rejected = 3,
}

/// <summary>
/// 根据监听端口与当前请求 Host 动态判定三源隔离角色并派生兼容 IP 直连与本机 Kiosk 的多源地址
/// </summary>
public static class ThreeOriginResolver
{
    /// <summary>
    /// 解析当前 HTTP 请求命中的三源隔离角色
    /// </summary>
    /// <param name="context">当前 HTTP 上下文</param>
    /// <param name="options">微内核端口与源配置</param>
    /// <returns>判定后的源隔离角色</returns>
    public static OriginRole ResolveRole(HttpContext context, KernelOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);

        var localPort = context.Connection.LocalPort;
        var hostPort = context.Request.Host.Port;

        if (localPort > 0 && hostPort.HasValue && hostPort.Value != localPort)
        {
            return OriginRole.Rejected;
        }

        var effectivePort = localPort > 0
            ? localPort
            : hostPort ?? options.ShellPort;

        if (effectivePort == options.ShellPort)
        {
            return OriginRole.Shell;
        }

        if (effectivePort == options.PackagePort)
        {
            return OriginRole.Package;
        }

        if (effectivePort == options.DevPreviewPort)
        {
            return OriginRole.DevPreview;
        }

        return OriginRole.Rejected;
    }

    /// <summary>
    /// 基于当前请求的协议与实际访问 IP/域名动态构造桌面三源配置快照
    /// </summary>
    /// <param name="context">当前 HTTP 上下文</param>
    /// <param name="options">微内核端口与可选显式源配置</param>
    /// <param name="version">微内核版本字符串</param>
    /// <returns>下发给前端 Shell 的桌面配置响应</returns>
    public static DesktopConfigResponse BuildDesktopConfig(
        HttpContext context,
        KernelOptions options,
        string version)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);

        var scheme = string.IsNullOrWhiteSpace(context.Request.Scheme)
            ? "http"
            : context.Request.Scheme.ToLowerInvariant();
        var hostOnly = string.IsNullOrWhiteSpace(context.Request.Host.Host)
            ? throw new BadHttpRequestException("Host is required")
            : context.Request.Host.Host;
        var shellPort = context.Request.Host.Port ?? options.ShellPort;

        var shellOrigin = FormatOrigin(scheme, hostOnly, shellPort);
        var packageOrigin = !string.IsNullOrWhiteSpace(options.PublicPackageOrigin)
            ? options.PublicPackageOrigin.TrimEnd('/')
            : FormatOrigin(scheme, hostOnly, options.PackagePort);
        var previewOrigin = !string.IsNullOrWhiteSpace(options.PublicDevPreviewOrigin)
            ? options.PublicDevPreviewOrigin.TrimEnd('/')
            : FormatOrigin(scheme, hostOnly, options.DevPreviewPort);

        return new DesktopConfigResponse(
            OsName: "MistyBerry",
            Version: version,
            ShellOrigin: shellOrigin,
            PackageOrigin: packageOrigin,
            DevPreviewOrigin: previewOrigin,
            IsHttps: context.Request.IsHttps);
    }

    /// <summary>
    /// 组装协议, 主机名 (含 IPv6 方括号) 与端口号为规范 Origin 字符串
    /// </summary>
    /// <param name="scheme">小写 http 或 https</param>
    /// <param name="host">不含端口的主机名或 IP</param>
    /// <param name="port">目标端口号</param>
    /// <returns>不含末尾斜杠的 Origin 文本</returns>
    private static string FormatOrigin(string scheme, string host, int port)
    {
        var isDefaultPort = (scheme == "http" && port == 80) || (scheme == "https" && port == 443);
        if (isDefaultPort)
        {
            return $"{scheme}://{host}";
        }

        return $"{scheme}://{host}:{port}";
    }
}
