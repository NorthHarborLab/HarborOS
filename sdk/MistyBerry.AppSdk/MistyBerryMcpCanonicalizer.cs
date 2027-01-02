using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MistyBerry.AppSdk;

/// <summary>
/// 提供静态零反射 MCP 工具调用参数的按键字典序规范化序列化, SHA-256 摘要计算与单次票据范围构造工具
/// </summary>
public static class MistyBerryMcpCanonicalizer
{
    /// <summary>
    /// 递归按属性名 Ordinal 字典序克隆 JSON 节点并保持数组顺序与标量原始类型不变
    /// </summary>
    /// <param name="node">待规范化的 JSON 节点, 允许为空</param>
    /// <returns>按键名排序后的独立 JSON 节点副本</returns>
    public static JsonNode? CanonicalizeNode(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            var sorted = new JsonObject();
            foreach (var pair in obj.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                sorted[pair.Key] = CanonicalizeNode(pair.Value);
            }

            return sorted;
        }

        if (node is JsonArray array)
        {
            var cloned = new JsonArray();
            foreach (var item in array)
            {
                cloned.Add(CanonicalizeNode(item));
            }

            return cloned;
        }

        return node?.DeepClone();
    }

    /// <summary>
    /// 将任意 JSON 节点递归按键字典序整理后输出为零缩进紧凑 JSON 文本
    /// </summary>
    /// <param name="node">待序列化的 JSON 节点, 为空时输出字面量 null</param>
    /// <returns>与内核静态 MCP 摘要校验完全一致的紧凑 JSON 字符串</returns>
    public static string SerializeCanonicalJson(JsonNode? node)
    {
        var canonical = CanonicalizeNode(node);
        if (canonical is null)
        {
            return "null";
        }

        using (var stream = new MemoryStream())
        {
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
            {
                canonical.WriteTo(writer);
            }

            return Encoding.UTF8.GetString(stream.ToArray());
        }
    }

    /// <summary>
    /// 计算静态 MCP 工具参数对象按键递归排序后的紧凑 UTF-8 JSON 小写十六进制 SHA-256 摘要
    /// </summary>
    /// <param name="arguments">工具输入参数对象, 为空时按空对象计算</param>
    /// <returns>64 位小写十六进制 SHA-256 参数摘要</returns>
    public static string ComputeArgumentDigest(JsonObject? arguments = null)
    {
        var target = arguments ?? new JsonObject();
        var canonicalJson = SerializeCanonicalJson(target);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// 构造绑定单一静态 MCP 工具名与精确参数摘要的单次能力票据范围约束 JSON
    /// </summary>
    /// <param name="toolName">目标静态 MCP 工具全名</param>
    /// <param name="arguments">将要传入该工具的参数对象, 为空时按空对象计算</param>
    /// <returns>包含 purpose 与 argumentDigest 的紧凑规范 JSON 字符串</returns>
    public static string BuildSingleToolScopeJson(string toolName, JsonObject? arguments = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        var scope = new JsonObject
        {
            ["argumentDigest"] = ComputeArgumentDigest(arguments),
            ["purpose"] = toolName,
        };
        return SerializeCanonicalJson(scope);
    }
}
