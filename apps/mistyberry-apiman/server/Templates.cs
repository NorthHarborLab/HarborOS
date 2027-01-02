using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MistyBerry.AppSdk;

namespace MistyBerry.ApiMan.Server;

/// <summary>
/// 在单次调用期间解析模板, 缓存密钥并跟踪需要脱敏的派生值
/// </summary>
/// <param name="sdk">内核客户端</param>
/// <param name="variables">当前环境变量</param>
internal sealed class Templates(IMistyBerryKernelSdkClient sdk, Variable[] variables)
{
    /// <summary>
    /// 环境变量占位符
    /// </summary>
    private static readonly Regex VariablePattern = new(@"\{\{\s*([\w.-]+)\s*\}\}", RegexOptions.NonBacktracking);

    /// <summary>
    /// 同时兼容旧脚本的美元符号前缀
    /// </summary>
    private static readonly Regex SecretPattern = new(@"\{\{\s*\$?secret:([^{}]+)\}\}", RegexOptions.NonBacktracking);

    /// <summary>
    /// 缓存本次调用解析的密钥
    /// </summary>
    private readonly Dictionary<string, string> secrets = new();

    /// <summary>
    /// 需要替换的原值和编码值
    /// </summary>
    private readonly HashSet<string> sensitive = new();

    /// <summary>
    /// 指示二进制内容是否需要保守隐藏
    /// </summary>
    public bool HasSecrets => sensitive.Count != 0;

    /// <summary>
    /// 检查请求结构及可接受的协议参数
    /// </summary>
    /// <param name="input">待检查的请求</param>
    /// <returns>已验证的请求</returns>
    public static RequestSpec Validate(RequestSpec input)
    {
        if (string.IsNullOrWhiteSpace(input.Url) || input.Url.Length > 16384 || input.Url.Any(char.IsControl) ||
            input.Method is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "HEAD" or "OPTIONS") ||
            input.TimeoutSeconds is < 1 or > 300 || input.Subprotocols == null || input.Subprotocols.Length > 16 ||
            input.BodyMode == null || input.AuthType == null ||
            input.Headers == null || input.QueryParams == null || input.FormFields == null ||
            input.Headers.Concat(input.QueryParams).Concat(input.FormFields)
                .Any(p => p == null || p.Key == null || p.Value == null || (p.Enabled && string.IsNullOrWhiteSpace(p.Key))))
        {
            throw ApiError.Invalid();
        }
        return input;
    }

    /// <summary>
    /// 记录口令及常见的转义和传输编码
    /// </summary>
    /// <param name="value">敏感内容</param>
    public void Protect(string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            sensitive.Add(value);
            sensitive.Add(Uri.EscapeDataString(value));
            sensitive.Add(WebUtility.UrlEncode(value));
            if (value.Length < 16384 && !value.Contains('#'))
            {
                var encoded = new Uri("https://example.invalid/?" + value).GetComponents(UriComponents.Query, UriFormat.UriEscaped);
                if (encoded.Length > 0)
                {
                    sensitive.Add(encoded);
                }
            }
            sensitive.Add(JsonEncodedText.Encode(value).ToString());
            sensitive.Add(value.Replace("\\", "\\\\").Replace("\"", "\\\""));
            sensitive.Add(Convert.ToBase64String(Encoding.UTF8.GetBytes(value)));
        }
    }

    /// <summary>
    /// 按长度降序替换密钥以避免公共前缀泄漏
    /// </summary>
    /// <param name="text">待过滤文本</param>
    /// <returns>过滤后的文本</returns>
    public string Mask(string text)
    {
        foreach (var value in sensitive.OrderByDescending(v => v.Length))
        {
            text = text.Replace(value, "••••", StringComparison.Ordinal);
        }
        return text;
    }

    /// <summary>
    /// 仅解析已使用的环境变量和密钥引用
    /// </summary>
    /// <param name="text">输入模板</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>供上游使用的值</returns>
    private async Task<string> Expand(string text, CancellationToken ct)
    {
        var template = VariablePattern.Replace(text, match =>
        {
            var variable = variables.FirstOrDefault(v => v.Enabled && v.Key == match.Groups[1].Value)
                ?? throw new ApiError(400, "variable_missing", "环境变量未定义", "Undefined environment variable");
            return variable.SecretReference == null ? variable.Value ?? "" : "{{secret:" + variable.SecretReference + "}}";
        });
        foreach (Match match in SecretPattern.Matches(template))
        {
            var key = match.Groups[1].Value.Trim();
            if (!secrets.ContainsKey(key))
            {
                if (key.Length is 0 or > 512 || secrets.Count >= 64)
                {
                    throw ApiError.Invalid();
                }
                var value = (await sdk.GetSecretAsync(key, ct)).Plaintext;
                secrets.Add(key, value);
                Protect(value);
            }
        }
        return SecretPattern.Replace(template, m => secrets[m.Groups[1].Value.Trim()]);
    }

    /// <summary>
    /// 展开启用的参数并过滤控制字符
    /// </summary>
    /// <param name="pairs">参数列表</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>有效参数</returns>
    private async Task<Pair[]> ExpandPairs(Pair[] pairs, CancellationToken ct)
    {
        var result = new List<Pair>();
        foreach (var pair in pairs.Where(p => p.Enabled))
        {
            var key = await Expand(pair.Key, ct);
            var value = await Expand(pair.Value, ct);
            if (key.Any(char.IsControl) || value.Any(char.IsControl))
            {
                throw ApiError.Invalid();
            }
            result.Add(new(key, value));
        }
        return result.ToArray();
    }

    /// <summary>
    /// 生成仅在内存中使用的上游请求
    /// </summary>
    /// <param name="input">请求模板</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>展开后的请求</returns>
    public async Task<RequestSpec> Resolve(RequestSpec input, CancellationToken ct)
    {
        var resolved = input with
        {
            Url = await Expand(input.Url, ct),
            QueryParams = await ExpandPairs(input.QueryParams, ct),
            Headers = await ExpandPairs(input.Headers, ct),
            FormFields = await ExpandPairs(input.FormFields, ct),
            BodyText = input.BodyText == null ? null : await Expand(input.BodyText, ct),
            AuthToken = input.AuthToken == null ? null : await Expand(input.AuthToken, ct),
            AuthUsername = input.AuthUsername == null ? null : await Expand(input.AuthUsername, ct),
            AuthPassword = input.AuthPassword == null ? null : await Expand(input.AuthPassword, ct)
        };
        Protect(resolved.AuthPassword);
        Protect(resolved.AuthToken);
        foreach (var header in resolved.Headers.Where(h => IsCredential(h.Key)))
        {
            Protect(header.Value);
            Protect(header.Value.Split(' ').Last());
        }
        return resolved;
    }

    /// <summary>
    /// 判断请求头是否通常携带认证信息
    /// </summary>
    /// <param name="key">请求头名称</param>
    /// <returns>是否需要整项隐藏</returns>
    public static bool IsCredential(string key) =>
        key.ToLowerInvariant() is "authorization" or "proxy-authorization" or "cookie" or "set-cookie" or "x-api-key";

    /// <summary>
    /// 使用原始模板构造历史快照, 避免持久化展开后的数据
    /// </summary>
    /// <param name="input">请求模板</param>
    /// <returns>脱敏快照</returns>
    public RequestSpec Snapshot(RequestSpec input) => input with
    {
        Url = Mask(input.Url),
        AuthToken = input.AuthToken == null ? null : "••••",
        AuthPassword = input.AuthPassword == null ? null : "••••",
        AuthUsername = input.AuthUsername == null ? null : Mask(input.AuthUsername),
        Headers = input.Headers.Select(p => new Pair(Mask(p.Key), IsCredential(p.Key) ? "••••" : Mask(p.Value), p.Enabled)).ToArray(),
        QueryParams = input.QueryParams.Select(p => new Pair(Mask(p.Key), Mask(p.Value), p.Enabled)).ToArray(),
        FormFields = input.FormFields.Select(p => new Pair(Mask(p.Key), Mask(p.Value), p.Enabled)).ToArray(),
        BodyText = input.BodyText == null ? null : Mask(input.BodyText)
    };
}
