using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 表示 Telegram 机器人配置缺失, 绑定过期或上游服务不可用的受控业务异常
/// </summary>
internal sealed class TelegramOperationException : Exception
{
    /// <summary>
    /// 使用 HTTP 状态码, 稳定错误码和可读消息初始化异常
    /// </summary>
    /// <param name="statusCode">HTTP 状态码</param>
    /// <param name="code">稳定机器错误码</param>
    /// <param name="message">面向用户的中文说明</param>
    internal TelegramOperationException(int statusCode, string code, string message)
        : base(message)
    {
        StatusCode = statusCode;
        Code = code;
    }

    /// <summary>
    /// 对应 HTTP 状态码
    /// </summary>
    internal int StatusCode { get; }

    /// <summary>
    /// 稳定机器错误码
    /// </summary>
    internal string Code { get; }
}

/// <summary>
/// 管理 Telegram 机器人公开资料查询, 用户私聊口令绑定核验, 渠道测试与外部通知投递
/// </summary>
internal sealed partial class TelegramNotificationService
{
    /// <summary>
    /// 官方 Telegram Bot API 默认根地址
    /// </summary>
    private static readonly Uri DefaultBaseAddress = new("https://api.telegram.org/");

    /// <summary>
    /// 核心账号数据库
    /// </summary>
    private readonly SqliteDatabase _coreDb;

    /// <summary>
    /// 运维与通知数据库
    /// </summary>
    private readonly SqliteDatabase _opsDb;

    /// <summary>
    /// 内核密钥解析服务
    /// </summary>
    private readonly SecretVaultService _vault;

    /// <summary>
    /// 外部 HTTP 客户端
    /// </summary>
    private readonly HttpClient _http;

    /// <summary>
    /// 审计日志存储
    /// </summary>
    private readonly RollingAuditStore _audit;

    /// <summary>
    /// 可被环境变量覆盖的 Telegram API 根地址 (便于本地测试桩替换)
    /// </summary>
    private readonly Uri _baseAddress;

    /// <summary>
    /// 初始化 Telegram 绑定与外部通知服务
    /// </summary>
    /// <param name="coreDb">核心账号数据库</param>
    /// <param name="opsDb">运维与通知数据库</param>
    /// <param name="vault">密钥解析服务</param>
    /// <param name="http">外部 HTTP 客户端</param>
    /// <param name="audit">滚动审计日志存储</param>
    public TelegramNotificationService(
        SqliteDatabase coreDb,
        [FromKeyedServices("Ops")] SqliteDatabase opsDb,
        SecretVaultService vault,
        HttpClient http,
        RollingAuditStore audit)
    {
        _coreDb = coreDb;
        _opsDb = opsDb;
        _vault = vault;
        _http = http;
        _audit = audit;
        var overrideBase = Environment.GetEnvironmentVariable("MISTYBERRY_TELEGRAM_API_BASE_URL");
        _baseAddress = !string.IsNullOrWhiteSpace(overrideBase) && Uri.TryCreate(overrideBase, UriKind.Absolute, out var parsed)
            ? parsed
            : DefaultBaseAddress;
    }

    /// <summary>
    /// 校验 Telegram Bot Token 格式
    /// </summary>
    /// <returns>匹配数字 ID 加冒号令牌的正则</returns>
    [GeneratedRegex(@"\A\d+:[A-Za-z0-9_-]{20,}\z", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();

    /// <summary>
    /// 解析通知级别顺序
    /// </summary>
    /// <param name="severity">级别文本</param>
    /// <returns>排序值, 非法时返回 -1</returns>
    internal static int SeverityRank(string severity) => severity switch
    {
        "info" => 0,
        "warning" => 1,
        "critical" => 2,
        _ => -1,
    };

    /// <summary>
    /// 获取通知级别中文显示名称
    /// </summary>
    /// <param name="severity">级别文本</param>
    /// <returns>中文名称</returns>
    private static string SeverityZh(string severity) => severity switch
    {
        "critical" => "紧急告警",
        "warning" => "重要警告",
        _ => "普通通知",
    };

    /// <summary>
    /// 读取已配置的 Telegram 机器人公开资料 (不含凭据)
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>机器人用户名与显示名称</returns>
    internal async Task<(string BotUsername, string BotDisplayName)> GetBotProfileAsync(CancellationToken ct)
    {
        var (token, timeout) = await ResolveTelegramChannelAsync(requireEnabled: false, ct).ConfigureAwait(false);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var profile = await GetResultAsync(token, "getMe", JsonValueKind.Object, cts.Token, ct).ConfigureAwait(false);
        var username = ReadText(profile, "username")?.TrimStart('@');
        if (string.IsNullOrWhiteSpace(username))
        {
            throw Unavailable();
        }

        return (username, ReadText(profile, "first_name") ?? username);
    }

    /// <summary>
    /// 在机器人最近私聊消息中倒序匹配一次性绑定口令
    /// </summary>
    /// <param name="bindingCode">待匹配口令</param>
    /// <param name="notBeforeMs">口令签发 UTC 毫秒时间戳</param>
    /// <param name="accountLabel">确认消息中展示的账号标签</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>匹配结果与脱敏展示资料</returns>
    internal async Task<(bool Matched, string? ChatId, string? Username, string? DisplayName)> MatchBindingAsync(
        string bindingCode,
        long notBeforeMs,
        string accountLabel,
        CancellationToken ct)
    {
        var (token, timeout) = await ResolveTelegramChannelAsync(requireEnabled: false, ct).ConfigureAwait(false);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var updates = await GetResultAsync(
            token,
            "getUpdates?limit=100&timeout=0&allowed_updates=%5B%22message%22%5D",
            JsonValueKind.Array,
            cts.Token,
            ct).ConfigureAwait(false);
        var earliest = (notBeforeMs / 1000) - 60;
        for (var i = updates.GetArrayLength() - 1; i >= 0; i--)
        {
            var update = updates[i];
            if (update.ValueKind != JsonValueKind.Object ||
                !update.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object ||
                !message.TryGetProperty("chat", out var chat) || chat.ValueKind != JsonValueKind.Object ||
                !chat.TryGetProperty("type", out var chatType) || chatType.ValueKind != JsonValueKind.String ||
                !chatType.ValueEquals("private") ||
                !chat.TryGetProperty("id", out var chatIdProp) || chatIdProp.ValueKind != JsonValueKind.Number ||
                !chatIdProp.TryGetInt64(out var chatNumber) ||
                !message.TryGetProperty("date", out var dateProp) || dateProp.ValueKind != JsonValueKind.Number ||
                !dateProp.TryGetInt64(out var seconds) || seconds < earliest ||
                ReadText(message, "text") is not { } text ||
                !MatchesCode(text, bindingCode))
            {
                continue;
            }

            message.TryGetProperty("from", out var from);
            var username = (ReadText(from, "username") ?? ReadText(chat, "username"))?.TrimStart('@');
            var first = ReadText(from, "first_name") ?? ReadText(chat, "first_name");
            var last = ReadText(from, "last_name") ?? ReadText(chat, "last_name");
            var displayName = $"{first} {last}".Trim();
            var chatId = chatNumber.ToString(CultureInfo.InvariantCulture);

            try
            {
                await SendMessageRawAsync(token, chatId, $"已成功绑定 MistyBerry 账号: {accountLabel}", cts.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 确认回执失败不影响已完成的绑定匹配, 避免泄露请求地址中的凭据
            }

            return (true, chatId, LimitName(username, 64), LimitName(displayName, 128));
        }

        return (false, null, null, null);
    }

    /// <summary>
    /// 执行单个通知渠道的干跑校验或测试消息投递
    /// </summary>
    /// <param name="channel">待测试渠道配置</param>
    /// <param name="input">测试目标与模式</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>测试结果 DTO</returns>
    internal async Task<NotificationChannelTestResultDto> TestChannelAsync(
        NotificationChannelDto channel,
        NotificationChannelTestInput input,
        CancellationToken ct)
    {
        var code = string.IsNullOrWhiteSpace(channel.Code) ? channel.Id : channel.Code;
        var adapter = channel.Kind == "smtp" ? "email" : channel.Kind;
        var target = input.Target.Trim();

        if (adapter == "telegram")
        {
            if (string.IsNullOrWhiteSpace(target) || target.Length > 64)
            {
                return new NotificationChannelTestResultDto(code, adapter, input.DryRun, false, "invalid_target", "请填写有效的 Telegram Chat ID");
            }

            string token;
            TimeSpan timeout;
            try
            {
                (token, timeout) = await ResolveTokenFromChannelAsync(channel, ct).ConfigureAwait(false);
            }
            catch (TelegramOperationException ex)
            {
                return new NotificationChannelTestResultDto(code, adapter, input.DryRun, false, ex.Code, ex.Message);
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try
            {
                if (input.DryRun)
                {
                    var me = await GetResultAsync(token, "getMe", JsonValueKind.Object, cts.Token, ct).ConfigureAwait(false);
                    var botName = ReadText(me, "username");
                    if (string.IsNullOrWhiteSpace(botName))
                    {
                        return new NotificationChannelTestResultDto(code, adapter, true, false, "notification_telegram_unavailable", "暂时无法连接 Telegram 机器人服务");
                    }

                    return new NotificationChannelTestResultDto(code, adapter, true, true);
                }

                await SendMessageRawAsync(token, target, "[MistyBerry 渠道测试] Telegram 通知渠道连接正常", cts.Token).ConfigureAwait(false);
                return new NotificationChannelTestResultDto(code, adapter, false, true);
            }
            catch (TelegramOperationException ex)
            {
                return new NotificationChannelTestResultDto(code, adapter, input.DryRun, false, ex.Code, ex.Message);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
            {
                return new NotificationChannelTestResultDto(code, adapter, input.DryRun, false, "notification_telegram_unavailable", "暂时无法连接 Telegram 机器人服务");
            }
        }

        if (adapter == "webhook")
        {
            if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            {
                return new NotificationChannelTestResultDto(code, adapter, input.DryRun, false, "invalid_target", "请填写有效的 http:// 或 https:// Webhook 地址");
            }

            if (input.DryRun)
            {
                return new NotificationChannelTestResultDto(code, adapter, true, true);
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                var payload = new InboxMessageDto(
                    SnowflakeId.NewId().ToString(CultureInfo.InvariantCulture),
                    "info",
                    "notification-channels",
                    "MistyBerry 渠道测试",
                    "Webhook 通知渠道连接正常",
                    false,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                using var response = await _http.PostAsJsonAsync(uri, payload, KernelJsonContext.Default.InboxMessageDto, cts.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return new NotificationChannelTestResultDto(code, adapter, false, true);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
            {
                return new NotificationChannelTestResultDto(code, adapter, false, false, "webhook_delivery_failed", "Webhook 测试请求失败");
            }
        }

        if (adapter == "email")
        {
            var host = ReadSettingsString(channel.SettingsJson, "host");
            var fromAddress = ReadSettingsString(channel.SettingsJson, "fromAddress");
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(fromAddress))
            {
                return new NotificationChannelTestResultDto(code, adapter, input.DryRun, false, "smtp_unconfigured", "请先配置 SMTP 主机与发件地址");
            }

            return input.DryRun
                ? new NotificationChannelTestResultDto(code, adapter, true, true)
                : new NotificationChannelTestResultDto(code, adapter, false, false, "smtp_not_implemented", "当前微内核仅支持 SMTP 配置干跑校验");
        }

        return new NotificationChannelTestResultDto(code, adapter, input.DryRun, false, "unsupported_channel", "不支持的通知渠道类型");
    }

    /// <summary>
    /// 按级别投递策略和用户个人偏好向已启用的外部渠道分发通知
    /// </summary>
    /// <param name="targetAccountId">指定目标账号, 为空时按系统级别策略广播</param>
    /// <param name="severity">通知级别</param>
    /// <param name="source">通知来源</param>
    /// <param name="title">通知标题</param>
    /// <param name="body">通知正文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步分发任务</returns>
    internal async Task DispatchExternalAsync(
        long? targetAccountId,
        string severity,
        string source,
        string title,
        string body,
        CancellationToken ct)
    {
        var rank = SeverityRank(severity);
        if (rank < 0)
        {
            return;
        }

        var channels = await _opsDb.QueryListAsync("""
            SELECT id,name,kind,endpoint_or_target,secret_key_ref,min_severity,enabled,updated_at_ms,code,settings_json
            FROM notification_channels WHERE enabled=1 ORDER BY id DESC
            """, r => new NotificationChannelDto(
            r.GetString(0),
            r.GetString(1),
            r.GetString(2),
            r.GetString(3),
            r.GetNullableString(4),
            r.GetString(5),
            r.GetBoolean(6),
            r.GetInt64(7),
            r.GetNullableString(8),
            r.GetNullableString(9)), cancellationToken: ct).ConfigureAwait(false);

        var eligible = channels.Where(c => SeverityRank(c.MinSeverity) <= rank).ToArray();
        if (eligible.Length == 0)
        {
            return;
        }

        var msgPayload = new InboxMessageDto(
            SnowflakeId.NewId().ToString(CultureInfo.InvariantCulture),
            severity,
            source,
            title,
            body,
            false,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        foreach (var webhook in eligible.Where(c => c.Kind == "webhook" && !string.IsNullOrWhiteSpace(c.EndpointOrTarget)))
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                using var resp = await _http.PostAsJsonAsync(webhook.EndpointOrTarget, msgPayload, KernelJsonContext.Default.InboxMessageDto, cts.Token).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
            {
                await _audit.RecordAsync("notification", "notification.delivery", source, targetAccountId, webhook.Id, "failed", msgPayload.Id, "kernel", ct: ct).ConfigureAwait(false);
            }
        }

        var tgChannel = eligible.FirstOrDefault(c => c.Kind == "telegram" || c.Code == "telegram");
        if (tgChannel is null)
        {
            return;
        }

        HashSet<long>? allowedAccounts = null;
        if (targetAccountId is { } explicitId)
        {
            allowedAccounts = [explicitId];
        }
        else
        {
            var policy = await _opsDb.QuerySingleOrDefaultAsync(
                "SELECT is_enabled,target_account_ids_json FROM notification_level_policies WHERE level=$lvl",
                r => (Enabled: r.GetBoolean(0), TargetsJson: r.GetString(1)),
                p => p.AddWithValue("$lvl", severity),
                ct).ConfigureAwait(false);
            if (!policy.Enabled)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(policy.TargetsJson))
            {
                var ids = ParseIdList(policy.TargetsJson);
                if (ids.Count > 0)
                {
                    allowedAccounts = ids;
                }
            }
        }

        var recipients = await _coreDb.QueryListAsync("""
            SELECT a.id,p.telegram_chat_id,p.notification_policy_json
            FROM accounts a JOIN account_profiles p ON a.id=p.account_id
            WHERE a.status='active' AND p.telegram_chat_id IS NOT NULL AND p.telegram_chat_id<>''
            """, r => (Id: r.GetInt64(0), ChatId: r.GetString(1), PolicyJson: r.GetNullableString(2)),
            cancellationToken: ct).ConfigureAwait(false);

        var targets = recipients.Where(r =>
            (allowedAccounts is null || allowedAccounts.Contains(r.Id)) &&
            IsChannelEnabledInUserPolicy(r.PolicyJson, severity, "telegramEnabled")).ToArray();
        if (targets.Length == 0)
        {
            return;
        }

        string token;
        TimeSpan timeout;
        try
        {
            (token, timeout) = await ResolveTokenFromChannelAsync(tgChannel, ct).ConfigureAwait(false);
        }
        catch (TelegramOperationException)
        {
            return;
        }

        var formatted = $"[{SeverityZh(severity)}] {title}\n{body}\n来源: {source}";
        foreach (var recipient in targets)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try
            {
                await SendMessageRawAsync(token, recipient.ChatId, formatted, cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or TelegramOperationException)
            {
                await _audit.RecordAsync("notification", "notification.delivery", source, recipient.Id, tgChannel.Id, "failed", msgPayload.Id, "kernel", ct: ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 从数据库中定位并解析全局 Telegram 机器人凭据与超时
    /// </summary>
    /// <param name="requireEnabled">是否要求渠道处于启用状态</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>Bot Token 与超时时长</returns>
    private async Task<(string Token, TimeSpan Timeout)> ResolveTelegramChannelAsync(bool requireEnabled, CancellationToken ct)
    {
        var channel = await _opsDb.QuerySingleOrDefaultAsync("""
            SELECT id,name,kind,endpoint_or_target,secret_key_ref,min_severity,enabled,updated_at_ms,code,settings_json
            FROM notification_channels
            WHERE code='telegram' OR kind='telegram'
            ORDER BY enabled DESC,id DESC LIMIT 1
            """, r => new NotificationChannelDto(
            r.GetString(0),
            r.GetString(1),
            r.GetString(2),
            r.GetString(3),
            r.GetNullableString(4),
            r.GetString(5),
            r.GetBoolean(6),
            r.GetInt64(7),
            r.GetNullableString(8),
            r.GetNullableString(9)), cancellationToken: ct).ConfigureAwait(false);
        if (channel is null || (requireEnabled && !channel.Enabled))
        {
            throw new TelegramOperationException(409, "notification_telegram_unconfigured", "管理员尚未配置或启用 Telegram 机器人");
        }

        return await ResolveTokenFromChannelAsync(channel, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 解析指定 Telegram 渠道引用的 Bot Token 并校验格式
    /// </summary>
    /// <param name="channel">Telegram 渠道配置</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已校验的 Bot Token 与超时时间</returns>
    private async Task<(string Token, TimeSpan Timeout)> ResolveTokenFromChannelAsync(NotificationChannelDto channel, CancellationToken ct)
    {
        string? raw;
        try
        {
            raw = await _vault.TryResolveReferenceAsync(channel.SecretKeyRef, null, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            ct.ThrowIfCancellationRequested();
            throw Unavailable();
        }

        var token = SecretVaultService.ExtractCredentialField(raw, "botToken", "token", "apiKey", "value");
        if (string.IsNullOrWhiteSpace(token) || !TokenPattern().IsMatch(token))
        {
            throw new TelegramOperationException(409, "notification_telegram_unconfigured", "管理员尚未配置全局 Telegram 机器人凭据");
        }

        var seconds = ReadSettingsInt(channel.SettingsJson, "timeoutSeconds") ?? 10;
        return (token, TimeSpan.FromSeconds(Math.Clamp(seconds, 2, 60)));
    }

    /// <summary>
    /// 调用 Telegram Bot API GET 接口并返回已校验的 result 字段
    /// </summary>
    /// <param name="token">已校验的 Bot Token</param>
    /// <param name="method">方法名与查询参数</param>
    /// <param name="expectedKind">期望的 result JSON 类型</param>
    /// <param name="timeoutToken">带超时的取消令牌</param>
    /// <param name="outerToken">外部取消令牌</param>
    /// <returns>克隆后的 result JSON 节点</returns>
    private async Task<JsonElement> GetResultAsync(
        string token,
        string method,
        JsonValueKind expectedKind,
        CancellationToken timeoutToken,
        CancellationToken outerToken)
    {
        try
        {
            using var response = await _http.GetAsync(Endpoint(token, method), timeoutToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw Unavailable();
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutToken).ConfigureAwait(false);
            if (doc.RootElement.TryGetProperty("ok", out var okProp) &&
                okProp.ValueKind == JsonValueKind.True &&
                doc.RootElement.TryGetProperty("result", out var resultProp) &&
                resultProp.ValueKind == expectedKind)
            {
                return resultProp.Clone();
            }
        }
        catch (TelegramOperationException)
        {
            throw;
        }
        catch (Exception)
        {
            outerToken.ThrowIfCancellationRequested();
        }

        throw Unavailable();
    }

    /// <summary>
    /// 通过 sendMessage 接口发送纯文本消息
    /// </summary>
    /// <param name="token">已校验的 Bot Token</param>
    /// <param name="chatId">目标会话 ID</param>
    /// <param name="text">消息正文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步发送任务</returns>
    private async Task SendMessageRawAsync(string token, string chatId, string text, CancellationToken ct)
    {
        var payload = new TelegramSendMessagePayload(chatId, text);
        using var response = await _http.PostAsJsonAsync(
            Endpoint(token, "sendMessage"),
            payload,
            KernelJsonContext.Default.TelegramSendMessagePayload,
            ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new TelegramOperationException(429, "notification_telegram_rate_limited", "Telegram 请求受限, 请稍后重试");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new TelegramOperationException((int)response.StatusCode >= 500 ? 503 : 400, "notification_telegram_rejected", "Telegram 发送消息失败");
        }
    }

    /// <summary>
    /// 基于受控根地址拼接 Bot API 端点 URI
    /// </summary>
    /// <param name="token">已校验的 Bot Token</param>
    /// <param name="method">接口方法与参数</param>
    /// <returns>安全校验后的绝对 URI</returns>
    private Uri Endpoint(string token, string method)
    {
        var endpoint = new Uri(_baseAddress, $"./bot{token}/{method}");
        if (endpoint.Scheme != Uri.UriSchemeHttps && endpoint.Scheme != Uri.UriSchemeHttp)
        {
            throw new InvalidOperationException("Telegram endpoint scheme must be HTTP or HTTPS");
        }

        return endpoint;
    }

    /// <summary>
    /// 构造不泄露凭据或上游地址的服务不可用异常
    /// </summary>
    /// <returns>受控异常实例</returns>
    private static TelegramOperationException Unavailable() =>
        new(503, "notification_telegram_unavailable", "暂时无法连接 Telegram 机器人服务");

    /// <summary>
    /// 判断消息正文是否匹配一次性绑定口令或 /start 命令
    /// </summary>
    /// <param name="text">消息正文</param>
    /// <param name="code">预期口令</param>
    /// <returns>匹配时返回 true</returns>
    internal static bool MatchesCode(string text, string code)
    {
        if (text == code)
        {
            return true;
        }

        var space = text.IndexOf(' ');
        if (space < 0 || text[(space + 1)..].Trim() != code)
        {
            return false;
        }

        var command = text[..space];
        return command == "/start" ||
            (command.StartsWith("/start@", StringComparison.Ordinal) &&
             command.Length > 7 &&
             command[7..].All(c => char.IsAsciiLetterOrDigit(c) || c == '_'));
    }

    /// <summary>
    /// 从 JSON 对象读取非空字符串字段
    /// </summary>
    /// <param name="source">JSON 对象</param>
    /// <param name="key">字段名</param>
    /// <returns>去除首尾空白的文本或空值</returns>
    private static string? ReadText(JsonElement source, string key) =>
        source.ValueKind == JsonValueKind.Object &&
        source.TryGetProperty(key, out var prop) &&
        prop.ValueKind == JsonValueKind.String &&
        prop.GetString()?.Trim() is { Length: > 0 } value
            ? value
            : null;

    /// <summary>
    /// 按字符上限安全截断显示名称
    /// </summary>
    /// <param name="name">原始名称</param>
    /// <param name="limit">最大 UTF-16 单元数</param>
    /// <returns>安全截断结果或空值</returns>
    private static string? LimitName(string? name, int limit)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        if (name.Length <= limit)
        {
            return name;
        }

        return name[..(char.IsHighSurrogate(name[limit - 1]) ? limit - 1 : limit)];
    }

    /// <summary>
    /// 从设置 JSON 中读取整数选项
    /// </summary>
    /// <param name="settingsJson">渠道设置 JSON</param>
    /// <param name="propertyName">字段名</param>
    /// <returns>整数值或空值</returns>
    private static int? ReadSettingsInt(string? settingsJson, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(settingsJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty(propertyName, out var prop) &&
                prop.ValueKind == JsonValueKind.Number &&
                prop.TryGetInt32(out var val))
            {
                return val;
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    /// <summary>
    /// 从设置 JSON 中读取字符串选项
    /// </summary>
    /// <param name="settingsJson">渠道设置 JSON</param>
    /// <param name="propertyName">字段名</param>
    /// <returns>字符串值或空值</returns>
    private static string? ReadSettingsString(string? settingsJson, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(settingsJson);
            return ReadText(doc.RootElement, propertyName);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// 解析目标账号 ID JSON 数组
    /// </summary>
    /// <param name="json">ID 数组文本</param>
    /// <returns>合法账号雪花 ID 集合</returns>
    private static HashSet<long> ParseIdList(string json)
    {
        var result = new HashSet<long>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                if (elem.ValueKind == JsonValueKind.String && long.TryParse(elem.GetString(), CultureInfo.InvariantCulture, out var id))
                {
                    result.Add(id);
                }
                else if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt64(out var numId))
                {
                    result.Add(numId);
                }
            }
        }
        catch (JsonException)
        {
        }

        return result;
    }

    /// <summary>
    /// 判断用户个人通知策略中指定级别是否启用指定外部渠道开关
    /// </summary>
    /// <param name="policyJson">个人策略 JSON</param>
    /// <param name="severity">通知级别</param>
    /// <param name="channelKey">渠道字段名 (例如 telegramEnabled)</param>
    /// <returns>明确开启时返回 true</returns>
    internal static bool IsChannelEnabledInUserPolicy(string? policyJson, string severity, string channelKey)
    {
        if (string.IsNullOrWhiteSpace(policyJson))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(policyJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("items", out var items) ||
                items.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object &&
                    string.Equals(ReadText(item, "level"), severity, StringComparison.OrdinalIgnoreCase) &&
                    item.TryGetProperty(channelKey, out var flag))
                {
                    return flag.ValueKind == JsonValueKind.True;
                }
            }
        }
        catch (JsonException)
        {
        }

        return false;
    }
}
