using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MistyBerry.Packager;

/// <summary>
/// 提供零反射的 MistyBerry .mbpkg 安装清单 Draft 2020-12 JSON Schema 生成器
/// </summary>
public static class ManifestSchemaGenerator
{
    /// <summary>
    /// JSON Schema Draft 2020-12 元模式标准标识符
    /// </summary>
    public const string Draft202012Dialect = "https://json-schema.org/draft/2020-12/schema";

    /// <summary>
    /// MistyBerry 软件包清单 Schema 规范标识地址
    /// </summary>
    public const string ManifestSchemaId = "https://mistyberry.local/schemas/manifest.schema.json";

    /// <summary>
    /// 生成覆盖 MistyBerryPackageManifest 全部字段与无界面条件约束的 Draft 2020-12 JSON Schema 文本
    /// </summary>
    /// <returns>带两空格缩进与末尾换行的 UTF-8 JSON Schema 字符串</returns>
    public static string GenerateSchemaJson()
    {
        var schema = BuildRootSchemaNode();
        using (var stream = new MemoryStream())
        {
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                schema.WriteTo(writer);
            }

            return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
        }
    }

    /// <summary>
    /// 生成 Draft 2020-12 manifest.schema.json 并原子写入指定目标文件路径
    /// </summary>
    /// <param name="outputPath">输出 Schema 文件路径</param>
    public static void WriteSchemaToFile(string outputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        var fullPath = Path.GetFullPath(outputPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var content = GenerateSchemaJson();
        File.WriteAllText(fullPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    /// <summary>
    /// 构造顶层清单对象 Schema 树及全部嵌套契约定义
    /// </summary>
    /// <returns>完整的根 JsonObject 模式定义</returns>
    private static JsonObject BuildRootSchemaNode()
    {
        var properties = new JsonObject
        {
            ["schemaVersion"] = new JsonObject
            {
                ["type"] = "integer",
                ["const"] = 1,
                ["description"] = "Manifest contract schema version (fixed at 1)",
            },
            ["id"] = new JsonObject
            {
                ["type"] = "string",
                ["pattern"] = "^[a-z][a-z0-9-]{1,47}$",
                ["description"] = "Globally unique lowercase application identifier",
            },
            ["name"] = new JsonObject
            {
                ["type"] = "string",
                ["minLength"] = 1,
                ["description"] = "Default display name in desktop shell and store",
            },
            ["description"] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = "Default concise summary of application purpose",
            },
            ["version"] = new JsonObject
            {
                ["type"] = "string",
                ["minLength"] = 1,
                ["pattern"] = "^[0-9]+\\.[0-9]+\\.[0-9]+(-[0-9A-Za-z.-]+)?(\\+[0-9A-Za-z.-]+)?$",
                ["description"] = "Semantic version string (SemVer 2.0.0)",
            },
            ["icon"] = new JsonObject
            {
                ["type"] = "string",
                ["minLength"] = 1,
                ["description"] = "Icon identifier (lucide:<name>, mistyberry:<id>, or relative path under web/)",
            },
            ["webEntry"] = NullableRefOrType(new JsonObject
            {
                ["type"] = "string",
                ["minLength"] = 1,
                ["pattern"] = "^(?!/)(?!.*\\.\\.)[^\\\\]+$",
            }, "Frontend HTML entry relative to web/ (typically index.html)"),
            ["defaultSize"] = NullableRef("#/$defs/defaultWindowSize", "Default desktop window size in pixels"),
            ["minSize"] = NullableRef("#/$defs/minWindowSize", "Minimum resizable window size in pixels"),
            ["capabilities"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "string",
                    ["minLength"] = 1,
                },
                ["uniqueItems"] = true,
                ["description"] = "Requested OS SDK capabilities subject to administrator approval",
            },
            ["backend"] = NullableRef("#/$defs/backendSpec", "Optional Native AOT backend process specification (null for pure frontend packages)"),
            ["locales"] = NullableRef("#/$defs/localesMap", "Localized name and description dictionary keyed by BCP-47 locale tag"),
            ["aptDependencies"] = NullableArrayOf("#/$defs/aptDependency", "Optional Debian/Ubuntu APT system package dependencies"),
            ["widgets"] = NullableArrayOf("#/$defs/widgetDefinition", "Optional desktop grid widget registrations"),
            ["fileHandlers"] = NullableArrayOf("#/$defs/fileHandlerDefinition", "Optional file extension or folder context-menu open handlers"),
            ["intents"] = NullableArrayOf("#/$defs/intentDefinition", "Optional cross-app desktop intent receivers"),
            ["commands"] = NullableArrayOf("#/$defs/commandDefinition", "Optional command palette action declarations"),
            ["backup"] = NullableRef("#/$defs/backupSpec", "Optional MistyBerry Backup data paths and consistency hook endpoints"),
            ["services"] = NullableArrayOf("#/$defs/serviceDefinition", "Optional kernel-mediated cross-app service endpoints"),
            ["headless"] = new JsonObject
            {
                ["type"] = "boolean",
                ["default"] = false,
                ["description"] = "Whether the package runs purely as a headless background service without a desktop window",
            },
        };

        var isHeadlessCondition = new JsonObject
        {
            ["anyOf"] = new JsonArray(
                new JsonObject
                {
                    ["properties"] = new JsonObject
                    {
                        ["headless"] = new JsonObject { ["const"] = true },
                    },
                    ["required"] = new JsonArray("headless"),
                },
                new JsonObject
                {
                    ["properties"] = new JsonObject
                    {
                        ["backend"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = new JsonObject
                            {
                                ["headless"] = new JsonObject { ["const"] = true },
                            },
                            ["required"] = new JsonArray("headless"),
                        },
                    },
                    ["required"] = new JsonArray("backend"),
                }),
        };

        return new JsonObject
        {
            ["$schema"] = Draft202012Dialect,
            ["$id"] = ManifestSchemaId,
            ["title"] = "MistyBerry Package Manifest",
            ["description"] = "Authoritative installation manifest contract (manifest.json) for MistyBerry .mbpkg packages",
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray("schemaVersion", "id", "name", "description", "version", "icon", "capabilities"),
            ["properties"] = properties,
            ["if"] = isHeadlessCondition,
            ["then"] = new JsonObject
            {
                ["properties"] = new JsonObject
                {
                    ["backend"] = new JsonObject { ["$ref"] = "#/$defs/backendSpec" },
                },
                ["required"] = new JsonArray("backend"),
            },
            ["else"] = new JsonObject
            {
                ["properties"] = new JsonObject
                {
                    ["webEntry"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                    ["defaultSize"] = new JsonObject { ["$ref"] = "#/$defs/defaultWindowSize" },
                    ["minSize"] = new JsonObject { ["$ref"] = "#/$defs/minWindowSize" },
                },
                ["required"] = new JsonArray("webEntry", "defaultSize", "minSize"),
            },
            ["$defs"] = BuildDefinitionsNode(),
        };
    }

    /// <summary>
    /// 构造 $defs 下的全部子类型 Schema 定义字典
    /// </summary>
    /// <returns>包含所有复合契约定义的 JsonObject</returns>
    private static JsonObject BuildDefinitionsNode() =>
        new()
        {
            ["defaultWindowSize"] = BuildWindowSizeSchema(240, 180),
            ["minWindowSize"] = BuildWindowSizeSchema(200, 150),
            ["localizedText"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("name", "description"),
                ["properties"] = new JsonObject
                {
                    ["name"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                    ["description"] = new JsonObject { ["type"] = "string" },
                },
            },
            ["localesMap"] = new JsonObject
            {
                ["type"] = "object",
                ["propertyNames"] = new JsonObject
                {
                    ["type"] = "string",
                    ["minLength"] = 2,
                },
                ["additionalProperties"] = new JsonObject
                {
                    ["$ref"] = "#/$defs/localizedText",
                },
            },
            ["lifecycleHooks"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["properties"] = new JsonObject
                {
                    ["onInstallPath"] = NullableStringSchema(),
                    ["onUpgradePath"] = NullableStringSchema(),
                    ["onUninstallPath"] = NullableStringSchema(),
                    ["onShutdownPath"] = NullableStringSchema(),
                },
            },
            ["backendSpec"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("entrypoint"),
                ["properties"] = new JsonObject
                {
                    ["entrypoint"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["minLength"] = 1,
                        ["pattern"] = "^(?!.*\\.\\.)[^/\\\\]+$",
                    },
                    ["idleTimeoutSeconds"] = new JsonObject
                    {
                        ["type"] = "integer",
                        ["minimum"] = 0,
                        ["default"] = 300,
                    },
                    ["lifecycle"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["enum"] = new JsonArray("on-demand", "daemon"),
                        ["default"] = "on-demand",
                    },
                    ["maxMemoryMb"] = NullableIntegerSchema(1),
                    ["cpuQuotaPercent"] = NullableIntegerSchema(1, 10000),
                    ["hooks"] = NullableRef("#/$defs/lifecycleHooks", "Optional lifecycle HTTP POST callback paths"),
                    ["headless"] = new JsonObject
                    {
                        ["type"] = "boolean",
                        ["default"] = false,
                    },
                    ["maxTasks"] = NullableIntegerSchema(1),
                    ["lowPriorityCpuWeight"] = NullableIntegerSchema(1, 10000),
                },
            },
            ["aptDependency"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("package"),
                ["properties"] = new JsonObject
                {
                    ["package"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["pattern"] = "^[a-z0-9][a-z0-9+.-]{1,63}$",
                    },
                    ["minVersion"] = NullableRefOrType(new JsonObject
                    {
                        ["type"] = "string",
                        ["pattern"] = "^[0-9][0-9A-Za-z.+:~-]{0,63}$",
                    }, "Optional minimum Debian version checked with dpkg --compare-versions ge"),
                },
            },
            ["widgetSize"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("columns", "rows"),
                ["properties"] = new JsonObject
                {
                    ["columns"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 12 },
                    ["rows"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 12 },
                },
            },
            ["widgetPopoverSize"] = BuildWindowSizeSchema(120, 100),
            ["widgetDefinition"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("id", "name", "icon", "defaultSize"),
                ["properties"] = new JsonObject
                {
                    ["id"] = new JsonObject { ["type"] = "string", ["pattern"] = "^[a-z][a-z0-9-]{1,47}$" },
                    ["name"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                    ["icon"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                    ["defaultSize"] = new JsonObject { ["$ref"] = "#/$defs/widgetSize" },
                    ["minSize"] = NullableRef("#/$defs/widgetSize", "Minimum grid size"),
                    ["maxSize"] = NullableRef("#/$defs/widgetSize", "Maximum grid size"),
                    ["contentOnly"] = new JsonObject { ["type"] = "boolean", ["default"] = false },
                    ["snapToGrid"] = new JsonObject { ["type"] = "boolean", ["default"] = true },
                    ["popover"] = NullableRef("#/$defs/widgetPopoverSize", "Optional popover dimensions in pixels"),
                    ["entry"] = NullableStringSchema(),
                    ["locales"] = NullableRef("#/$defs/localesMap", "Optional widget localized labels"),
                },
            },
            ["fileHandlerDefinition"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("id", "name"),
                ["properties"] = new JsonObject
                {
                    ["id"] = new JsonObject { ["type"] = "string", ["pattern"] = "^[a-z][a-z0-9-]{1,47}$" },
                    ["name"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                    ["icon"] = NullableStringSchema(),
                    ["extensions"] = NullableArrayOfType("string", "Supported file extensions (e.g. .md, .json, or *)"),
                    ["supportsDirectories"] = new JsonObject { ["type"] = "boolean", ["default"] = false },
                    ["locales"] = NullableRef("#/$defs/localesMap", "Optional localized action titles"),
                },
            },
            ["intentDefinition"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("id", "name", "description"),
                ["properties"] = new JsonObject
                {
                    ["id"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                    ["name"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                    ["description"] = new JsonObject { ["type"] = "string" },
                    ["locales"] = NullableRef("#/$defs/localesMap", "Optional localized intent descriptions"),
                },
            },
            ["commandDefinition"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("id", "title"),
                ["properties"] = new JsonObject
                {
                    ["id"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                    ["title"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                    ["keywords"] = NullableArrayOfType("string", "Optional command palette search keywords"),
                    ["locales"] = NullableRef("#/$defs/localesMap", "Optional localized command titles"),
                },
            },
            ["backupSpec"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["properties"] = new JsonObject
                {
                    ["includePaths"] = NullableArrayOfType("string", "Relative data paths included in MistyBerry Backup"),
                    ["preBackupEndpoint"] = NullableStringSchema(),
                    ["postRestoreEndpoint"] = NullableStringSchema(),
                },
            },
            ["serviceDefinition"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("id", "name", "pathPrefix"),
                ["properties"] = new JsonObject
                {
                    ["id"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                    ["name"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                    ["pathPrefix"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                    ["requiredCapability"] = NullableStringSchema(),
                    ["description"] = NullableStringSchema(),
                    ["locales"] = NullableRef("#/$defs/localesMap", "Optional localized service metadata"),
                },
            },
        };

    /// <summary>
    /// 构造带最小宽高下限约束的像素尺寸对象 Schema
    /// </summary>
    /// <param name="minWidth">最小宽度像素下限</param>
    /// <param name="minHeight">最小高度像素下限</param>
    /// <returns>窗口或浮层尺寸 Schema 节点</returns>
    private static JsonObject BuildWindowSizeSchema(int minWidth, int minHeight) =>
        new()
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray("width", "height"),
            ["properties"] = new JsonObject
            {
                ["width"] = new JsonObject { ["type"] = "integer", ["minimum"] = minWidth },
                ["height"] = new JsonObject { ["type"] = "integer", ["minimum"] = minHeight },
            },
        };

    /// <summary>
    /// 构造允许为指定 $ref 引用或 null 的联合 Schema 节点
    /// </summary>
    /// <param name="reference">目标 $ref 路径</param>
    /// <param name="description">字段说明</param>
    /// <returns>anyOf 联合 Schema 节点</returns>
    private static JsonObject NullableRef(string reference, string description) =>
        new()
        {
            ["description"] = description,
            ["anyOf"] = new JsonArray(
                new JsonObject { ["$ref"] = reference },
                new JsonObject { ["type"] = "null" }),
        };

    /// <summary>
    /// 构造允许为内联 Schema 对象或 null 的联合 Schema 节点
    /// </summary>
    /// <param name="nonNullSchema">非空分支 Schema</param>
    /// <param name="description">字段说明</param>
    /// <returns>anyOf 联合 Schema 节点</returns>
    private static JsonObject NullableRefOrType(JsonObject nonNullSchema, string description) =>
        new()
        {
            ["description"] = description,
            ["anyOf"] = new JsonArray(
                nonNullSchema,
                new JsonObject { ["type"] = "null" }),
        };

    /// <summary>
    /// 构造元素指向指定 $ref 的可空数组 Schema 节点
    /// </summary>
    /// <param name="itemRef">数组项 $ref 路径</param>
    /// <param name="description">字段说明</param>
    /// <returns>可空数组 Schema 节点</returns>
    private static JsonObject NullableArrayOf(string itemRef, string description) =>
        new()
        {
            ["description"] = description,
            ["anyOf"] = new JsonArray(
                new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject { ["$ref"] = itemRef },
                },
                new JsonObject { ["type"] = "null" }),
        };

    /// <summary>
    /// 构造元素为基础标量类型的可空数组 Schema 节点
    /// </summary>
    /// <param name="primitiveType">基础 JSON 类型名称</param>
    /// <param name="description">字段说明</param>
    /// <returns>可空标量数组 Schema 节点</returns>
    private static JsonObject NullableArrayOfType(string primitiveType, string description) =>
        new()
        {
            ["description"] = description,
            ["anyOf"] = new JsonArray(
                new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject { ["type"] = primitiveType },
                },
                new JsonObject { ["type"] = "null" }),
        };

    /// <summary>
    /// 构造可空非空字符串字段 Schema 节点
    /// </summary>
    /// <returns>字符串或 null 的 Schema 节点</returns>
    private static JsonObject NullableStringSchema() =>
        new()
        {
            ["type"] = new JsonArray("string", "null"),
            ["minLength"] = 1,
        };

    /// <summary>
    /// 构造带上下限约束的可空整数 Schema 节点
    /// </summary>
    /// <param name="minimum">最小允许整数值</param>
    /// <param name="maximum">可选最大允许整数值</param>
    /// <returns>整数或 null 的 Schema 节点</returns>
    private static JsonObject NullableIntegerSchema(int minimum, int? maximum = null)
    {
        var node = new JsonObject
        {
            ["type"] = new JsonArray("integer", "null"),
            ["minimum"] = minimum,
        };
        if (maximum is { } max)
        {
            node["maximum"] = max;
        }

        return node;
    }
}
