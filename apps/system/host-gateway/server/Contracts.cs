using System.Text.Json.Serialization;

namespace MistyBerry.Gateway.Server;

/// <summary>
/// 自定义代理标头
/// </summary>
/// <param name="Name">名称</param>
/// <param name="Value">内容</param>
internal sealed record HeaderRule(
    string Name,
    string Value);

/// <summary>
/// 跨源访问策略
/// </summary>
/// <param name="Enabled">是否开启</param>
/// <param name="AllowOrigins">允许的来源</param>
/// <param name="AllowMethods">允许的方法</param>
/// <param name="AllowHeaders">允许的标头</param>
/// <param name="AllowCredentials">是否传递凭据</param>
internal sealed record CorsPolicy(
    bool Enabled = false,
    string[]? AllowOrigins = null,
    string[]? AllowMethods = null,
    string[]? AllowHeaders = null,
    bool AllowCredentials = false);

/// <summary>
/// 按路径匹配的子路由
/// </summary>
/// <param name="PathPrefix">路径前缀</param>
/// <param name="Upstreams">目标源站</param>
/// <param name="StripPrefix">是否移除前缀</param>
/// <param name="EnableWebSocket">是否允许协议升级</param>
/// <param name="DisableBuffering">是否禁用缓冲</param>
internal sealed record ProxyRoute(
    string PathPrefix,
    string[] Upstreams,
    bool StripPrefix = false,
    bool EnableWebSocket = true,
    bool DisableBuffering = false);

/// <summary>
/// 桌面站点的配置和运行状态
/// </summary>
/// <param name="Name">站点名称</param>
/// <param name="Domain">主域名</param>
/// <param name="ListenPort">监听端口</param>
/// <param name="UpstreamUrl">默认源站</param>
/// <param name="EnableTls">是否开启加密</param>
/// <param name="ForceHttps">是否强制加密跳转</param>
/// <param name="CertificateId">绑定证书标识</param>
/// <param name="EnableWebSocket">是否允许协议升级</param>
/// <param name="MaxBodySizeMb">请求体上限</param>
/// <param name="Enabled">是否生效</param>
/// <param name="Description">站点说明</param>
/// <param name="DomainAliases">域名别名</param>
/// <param name="ExtraUpstreams">备用源站</param>
/// <param name="LoadBalancingPolicy">负载策略</param>
/// <param name="ConnectTimeoutSeconds">连接超时秒数</param>
/// <param name="ReadWriteTimeoutSeconds">读写超时秒数</param>
/// <param name="TlsSkipVerify">是否跳过上游证书验证</param>
/// <param name="PreserveHostHeader">是否保留主机头</param>
/// <param name="DisableBuffering">是否禁用缓冲</param>
/// <param name="EnableHttp3">是否开启第三版超文本协议</param>
/// <param name="EnableCompression">是否压缩响应</param>
/// <param name="EnableHsts">是否要求严格传输</param>
/// <param name="AllowCidrs">允许的网段</param>
/// <param name="DenyCidrs">拒绝的网段</param>
/// <param name="Cors">跨源策略</param>
/// <param name="RequestHeaders">请求标头</param>
/// <param name="ResponseHeaders">响应标头</param>
/// <param name="Routes">子路由</param>
/// <param name="Id">站点标识</param>
/// <param name="Version">并发版本</param>
/// <param name="UpdatedAtMs">修改毫秒时间戳</param>
/// <param name="CertificateName">证书名称</param>
/// <param name="LastHealthStatus">最近探测状态</param>
/// <param name="LastCheckedAtMs">最近探测毫秒时间戳</param>
/// <param name="UpdatedAt">修改时间</param>
/// <param name="RoutesOnly">是否仅代理声明的兼容路径</param>
internal sealed record Site(
    string Name,
    string Domain,
    int ListenPort,
    string UpstreamUrl,
    bool EnableTls = false,
    bool ForceHttps = false,
    string? CertificateId = null,
    bool EnableWebSocket = true,
    int MaxBodySizeMb = 50,
    bool Enabled = true,
    string? Description = null,
    string[]? DomainAliases = null,
    string[]? ExtraUpstreams = null,
    string LoadBalancingPolicy = "round_robin",
    int ConnectTimeoutSeconds = 10,
    int ReadWriteTimeoutSeconds = 60,
    bool TlsSkipVerify = false,
    bool PreserveHostHeader = true,
    bool DisableBuffering = false,
    bool EnableHttp3 = false,
    bool EnableCompression = true,
    bool EnableHsts = false,
    string[]? AllowCidrs = null,
    string[]? DenyCidrs = null,
    CorsPolicy? Cors = null,
    HeaderRule[]? RequestHeaders = null,
    HeaderRule[]? ResponseHeaders = null,
    ProxyRoute[]? Routes = null,
    string Id = "",
    int Version = 0,
    long UpdatedAtMs = 0,
    string? CertificateName = null,
    string? LastHealthStatus = null,
    long? LastCheckedAtMs = null,
    DateTimeOffset UpdatedAt = default,
    bool RoutesOnly = false);

/// <summary>
/// 兼容内核路由接口的站点摘要
/// </summary>
/// <param name="Name">路由名称</param>
/// <param name="Domain">代理域名</param>
/// <param name="UpstreamUrl">源站地址</param>
/// <param name="PathPrefix">路径前缀</param>
/// <param name="TlsMode">加密模式</param>
/// <param name="CertSecretRef">证书引用</param>
/// <param name="PreserveHost">是否保留主机头</param>
/// <param name="WebsocketEnabled">是否允许升级</param>
/// <param name="Enabled">是否启用</param>
/// <param name="Id">站点标识</param>
/// <param name="Version">并发版本</param>
/// <param name="LastHealthStatus">最近探测状态</param>
/// <param name="LastCheckedAtMs">最近探测时间</param>
/// <param name="UpdatedAtMs">修改时间</param>
/// <param name="ListenPort">监听端口</param>
internal sealed record GatewayRoute(
    string Name,
    string Domain,
    string UpstreamUrl,
    string PathPrefix = "/",
    string TlsMode = "none",
    string? CertSecretRef = null,
    bool PreserveHost = true,
    bool WebsocketEnabled = true,
    bool Enabled = true,
    string? Id = null,
    int? Version = null,
    string? LastHealthStatus = null,
    long? LastCheckedAtMs = null,
    long UpdatedAtMs = 0,
    int? ListenPort = null);

/// <summary>
/// 兼容内核的路由集合
/// </summary>
/// <param name="Items">全部路由</param>
internal sealed record RouteList(
    GatewayRoute[] Items);

/// <summary>
/// 已登记的站点
/// </summary>
/// <param name="Items">全部站点</param>
internal sealed record SiteList(
    Site[] Items);

/// <summary>
/// 访问源站的探测结果
/// </summary>
/// <param name="Id">站点标识</param>
/// <param name="Healthy">是否可达</param>
/// <param name="StatusCode">响应状态码</param>
/// <param name="LatencyMs">响应延迟毫秒数</param>
/// <param name="Detail">探测说明</param>
internal sealed record ProbeResult(
    string Id,
    bool Healthy,
    int StatusCode,
    long LatencyMs,
    string Detail);

/// <summary>
/// 目标代理引擎
/// </summary>
/// <param name="Engine">引擎名称</param>
internal sealed record EngineInput(
    string Engine);

/// <summary>
/// 生成的配置预览
/// </summary>
/// <param name="Engine">引擎名称</param>
/// <param name="Content">配置文本</param>
/// <param name="ConfigFileTarget">配置文件目标</param>
/// <param name="ActiveSiteCount">已启用站点数</param>
internal sealed record Preview(
    string Engine,
    string Content,
    string ConfigFileTarget,
    int ActiveSiteCount);

/// <summary>
/// 配置应用结果
/// </summary>
/// <param name="Engine">引擎名称</param>
/// <param name="Applied">是否应用</param>
/// <param name="Reloaded">是否重载</param>
/// <param name="Message">结果说明</param>
internal sealed record ApplyResult(
    string Engine,
    bool Applied,
    bool Reloaded,
    string Message);

/// <summary>
/// 删除操作结果
/// </summary>
/// <param name="Deleted">删除是否成功</param>
internal sealed record Deletion(
    bool Deleted);

/// <summary>
/// 可供选择的密钥元数据
/// </summary>
/// <param name="Reference">引用标识</param>
/// <param name="Label">显示名称</param>
/// <param name="Path">密钥路径</param>
internal sealed record SecretOption(
    string Reference,
    string Label,
    string Path);

/// <summary>
/// 网关引擎与站点总览
/// </summary>
/// <param name="HostAgentConnected">宿主代理是否可用</param>
/// <param name="BuiltinInstalled">内置引擎是否安装</param>
/// <param name="BuiltinVersion">内置引擎版本</param>
/// <param name="BuiltinActive">内置引擎是否运行</param>
/// <param name="BuiltinListeningPorts">内置引擎监听端口</param>
/// <param name="CaddyInstalled">是否安装 Caddy</param>
/// <param name="CaddyVersion">Caddy 服务版本</param>
/// <param name="CaddyActive">Caddy 服务运行状态</param>
/// <param name="NginxInstalled">是否安装 Nginx</param>
/// <param name="NginxVersion">Nginx 服务版本</param>
/// <param name="NginxActive">Nginx 服务运行状态</param>
/// <param name="PreferredEngine">首选引擎</param>
/// <param name="CanManage">是否可管理</param>
/// <param name="Sites">全部站点</param>
/// <param name="Certificates">证书摘要</param>
/// <param name="SecretOptions">密钥选项</param>
internal sealed record Overview(
    bool HostAgentConnected,
    bool BuiltinInstalled,
    string BuiltinVersion,
    bool BuiltinActive,
    int[] BuiltinListeningPorts,
    bool CaddyInstalled,
    string? CaddyVersion,
    bool CaddyActive,
    bool NginxInstalled,
    string? NginxVersion,
    bool NginxActive,
    string PreferredEngine,
    bool CanManage,
    Site[] Sites,
    Certificate[] Certificates,
    SecretOption[] SecretOptions);

/// <summary>
/// 自签名或导入证书的请求
/// </summary>
/// <param name="Name">证书名称</param>
/// <param name="Domains">证书域名</param>
/// <param name="ValidityDays">有效天数</param>
/// <param name="CertificatePem">证书链</param>
/// <param name="PrivateKeyPem">匹配私钥</param>
/// <param name="Domain">单个域名</param>
/// <param name="Sans">备用域名</param>
/// <param name="CertPem">叶证书</param>
/// <param name="KeySecretRef">密钥库引用</param>
/// <param name="AutoRenew">是否自动续期</param>
/// <param name="RenewBeforeDays">提前续期天数</param>
internal sealed record CertificateInput(
    string Name,
    string[]? Domains = null,
    int ValidityDays = 365,
    string? CertificatePem = null,
    string? PrivateKeyPem = null,
    string? Domain = null,
    string[]? Sans = null,
    string? CertPem = null,
    string? KeySecretRef = null,
    bool AutoRenew = false,
    int RenewBeforeDays = 30);

/// <summary>
/// 不含密钥的证书摘要
/// </summary>
/// <param name="Id">证书标识</param>
/// <param name="Name">证书名称</param>
/// <param name="Domains">域名列表</param>
/// <param name="SourceKind">证书来源</param>
/// <param name="Issuer">证书颁发者</param>
/// <param name="Subject">证书主体</param>
/// <param name="ThumbprintSha256">证书指纹</param>
/// <param name="NotBefore">开始时间</param>
/// <param name="NotAfter">到期时间</param>
/// <param name="DaysRemaining">剩余天数</param>
/// <param name="IsExpired">是否过期</param>
/// <param name="Version">并发版本</param>
/// <param name="CreatedAt">创建时间</param>
/// <param name="AutoRenew">自动续期开关</param>
/// <param name="RenewBeforeDays">提前续期天数</param>
/// <param name="Status">证书状态</param>
/// <param name="UpdatedAtMs">更新时间</param>
/// <param name="LastRenewedAt">最近续期时间</param>
/// <param name="LastRenewalError">最近续期错误</param>
/// <param name="AcmeProvider">自动签发服务</param>
/// <param name="AcmeEmail">自动签发邮箱</param>
/// <param name="AcmeChallengeType">验证方式</param>
/// <param name="AcmeDnsProvider">域名解析商</param>
/// <param name="AcmeDnsSecretReference">域名解析密钥引用</param>
internal sealed record Certificate(
    string Id,
    string Name,
    string[] Domains,
    string SourceKind,
    string Issuer,
    string Subject,
    string ThumbprintSha256,
    DateTimeOffset NotBefore,
    DateTimeOffset NotAfter,
    int DaysRemaining,
    bool IsExpired,
    int Version,
    DateTimeOffset CreatedAt,
    bool AutoRenew,
    int RenewBeforeDays,
    string Status,
    long UpdatedAtMs,
    DateTimeOffset? LastRenewedAt = null,
    string? LastRenewalError = null,
    string? AcmeProvider = null,
    string? AcmeEmail = null,
    string? AcmeChallengeType = null,
    string? AcmeDnsProvider = null,
    string? AcmeDnsSecretReference = null);

/// <summary>
/// 返回网关可用的证书条目集合
/// </summary>
/// <param name="Items">证书摘要列表</param>
internal sealed record CertificateList(
    Certificate[] Items);

/// <summary>
/// 证书续期设置
/// </summary>
/// <param name="AutoRenew">是否自动续期</param>
/// <param name="RenewBeforeDays">提前天数</param>
/// <param name="Version">并发版本</param>
/// <param name="Name">可选的新证书名称</param>
internal sealed record RenewalInput(
    bool AutoRenew,
    int RenewBeforeDays,
    int Version,
    string? Name = null);

/// <summary>
/// 续期前校验的版本
/// </summary>
/// <param name="Version">期望版本</param>
internal sealed record VersionInput(
    int? Version = null);

/// <summary>
/// 证书巡检调度配置
/// </summary>
/// <param name="Enabled">是否启用</param>
/// <param name="ScheduleKind">调度类型</param>
/// <param name="IntervalSeconds">检查间隔</param>
/// <param name="CronExpression">计划表达式</param>
/// <param name="TimeZoneId">时区标识</param>
/// <param name="DefaultRenewBeforeDays">默认提前天数</param>
/// <param name="Revision">修订标识</param>
/// <param name="UpdatedAtUtc">更新时间</param>
/// <param name="Synced">是否同步到系统调度器</param>
internal sealed record Schedule(
    bool Enabled = false,
    string ScheduleKind = "interval",
    int IntervalSeconds = 86400,
    string? CronExpression = null,
    string TimeZoneId = "UTC",
    int DefaultRenewBeforeDays = 30,
    string? Revision = "",
    DateTimeOffset UpdatedAtUtc = default,
    bool Synced = false);

/// <summary>
/// 为网关契约与数据库列生成静态序列化元数据
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(HeaderRule))]
[JsonSerializable(typeof(CorsPolicy))]
[JsonSerializable(typeof(ProxyRoute))]
[JsonSerializable(typeof(Site))]
[JsonSerializable(typeof(GatewayRoute))]
[JsonSerializable(typeof(RouteList))]
[JsonSerializable(typeof(SiteList))]
[JsonSerializable(typeof(ProbeResult))]
[JsonSerializable(typeof(EngineInput))]
[JsonSerializable(typeof(Preview))]
[JsonSerializable(typeof(ApplyResult))]
[JsonSerializable(typeof(Deletion))]
[JsonSerializable(typeof(SecretOption))]
[JsonSerializable(typeof(Overview))]
[JsonSerializable(typeof(CertificateInput))]
[JsonSerializable(typeof(Certificate))]
[JsonSerializable(typeof(CertificateList))]
[JsonSerializable(typeof(RenewalInput))]
[JsonSerializable(typeof(VersionInput))]
[JsonSerializable(typeof(Schedule))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(ProxyRoute[]))]
[JsonSerializable(typeof(HeaderRule[]))]
internal partial class GatewayJson : JsonSerializerContext;
