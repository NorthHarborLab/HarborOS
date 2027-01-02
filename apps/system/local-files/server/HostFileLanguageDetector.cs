using System.Collections.Frozen;

namespace MistyBerry.Files.Server;

/// <summary>
/// 根据文件名, 扩展名与可选脚本首行解释器指令推断语法高亮语言标识与 MIME 类型
/// </summary>
internal static class HostFileLanguageDetector
{
    /// <summary>
    /// 保存精确文件名到语法高亮语言标识的不区分大小写冻结映射
    /// </summary>
    private static readonly FrozenDictionary<string, string> ExactFileNameLanguages =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["dockerfile"] = "dockerfile",
            ["containerfile"] = "dockerfile",
            ["makefile"] = "shell",
            ["gnumakefile"] = "shell",
            ["cmakelists.txt"] = "plaintext",
            [".bashrc"] = "shell",
            [".bash_profile"] = "shell",
            [".bash_logout"] = "shell",
            [".profile"] = "shell",
            [".zshrc"] = "shell",
            [".zprofile"] = "shell",
            [".gitignore"] = "ini",
            [".gitattributes"] = "ini",
            [".gitmodules"] = "ini",
            [".editorconfig"] = "ini",
            [".npmrc"] = "ini",
            [".env"] = "ini",
            ["nginx.conf"] = "ini",
            ["tsconfig.json"] = "jsonc",
            ["jsconfig.json"] = "jsonc",
            ["package.json"] = "json",
            ["composer.json"] = "json",
            ["compose.yaml"] = "yaml",
            ["compose.yml"] = "yaml",
            ["docker-compose.yaml"] = "yaml",
            ["docker-compose.yml"] = "yaml",
            ["pnpm-lock.yaml"] = "yaml",
            ["cargo.toml"] = "toml",
            ["pyproject.toml"] = "toml",
            ["readme"] = "plaintext",
            ["license"] = "plaintext",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 保存文件扩展名到语法高亮语言标识的不区分大小写冻结映射
    /// </summary>
    private static readonly FrozenDictionary<string, string> ExtensionLanguages =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".xml"] = "xml",
            [".xaml"] = "xml",
            [".plist"] = "xml",
            [".csproj"] = "xml",
            [".fsproj"] = "xml",
            [".vbproj"] = "xml",
            [".slnx"] = "xml",
            [".props"] = "xml",
            [".targets"] = "xml",
            [".nuspec"] = "xml",
            [".resx"] = "xml",
            [".config"] = "xml",
            [".svg"] = "xml",
            [".json"] = "json",
            [".jsonl"] = "json",
            [".har"] = "json",
            [".jsonc"] = "jsonc",
            [".md"] = "markdown",
            [".mdx"] = "markdown",
            [".markdown"] = "markdown",
            [".py"] = "python",
            [".pyi"] = "python",
            [".pyw"] = "python",
            [".cs"] = "csharp",
            [".csx"] = "csharp",
            [".sh"] = "shell",
            [".bash"] = "shell",
            [".zsh"] = "shell",
            [".fish"] = "shell",
            [".ksh"] = "shell",
            [".ts"] = "typescript",
            [".tsx"] = "typescript",
            [".mts"] = "typescript",
            [".cts"] = "typescript",
            [".js"] = "javascript",
            [".jsx"] = "javascript",
            [".mjs"] = "javascript",
            [".cjs"] = "javascript",
            [".vue"] = "vue",
            [".yaml"] = "yaml",
            [".yml"] = "yaml",
            [".toml"] = "toml",
            [".ini"] = "ini",
            [".conf"] = "ini",
            [".cfg"] = "ini",
            [".properties"] = "ini",
            [".service"] = "ini",
            [".socket"] = "ini",
            [".timer"] = "ini",
            [".mount"] = "ini",
            [".target"] = "ini",
            [".path"] = "ini",
            [".env"] = "ini",
            [".html"] = "html",
            [".htm"] = "html",
            [".css"] = "css",
            [".scss"] = "css",
            [".less"] = "css",
            [".sql"] = "sql",
            [".dockerfile"] = "dockerfile",
            [".rs"] = "rust",
            [".go"] = "go",
            [".java"] = "java",
            [".kt"] = "java",
            [".kts"] = "java",
            [".c"] = "c",
            [".h"] = "c",
            [".cpp"] = "cpp",
            [".cc"] = "cpp",
            [".cxx"] = "cpp",
            [".hpp"] = "cpp",
            [".hh"] = "cpp",
            [".hxx"] = "cpp",
            [".txt"] = "plaintext",
            [".log"] = "plaintext",
            [".out"] = "plaintext",
            [".err"] = "plaintext",
            [".csv"] = "plaintext",
            [".tsv"] = "plaintext",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 保存常见扩展名到 MIME 媒体类型的冻结映射表
    /// </summary>
    private static readonly FrozenDictionary<string, string> MimeTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".txt"] = "text/plain",
            [".log"] = "text/plain",
            [".md"] = "text/markdown",
            [".json"] = "application/json",
            [".jsonc"] = "application/json",
            [".xml"] = "application/xml",
            [".csproj"] = "application/xml",
            [".slnx"] = "application/xml",
            [".props"] = "application/xml",
            [".targets"] = "application/xml",
            [".yaml"] = "application/yaml",
            [".yml"] = "application/yaml",
            [".toml"] = "application/toml",
            [".ini"] = "text/plain",
            [".conf"] = "text/plain",
            [".service"] = "text/plain",
            [".csv"] = "text/csv",
            [".sh"] = "application/x-sh",
            [".py"] = "text/x-python",
            [".js"] = "text/javascript",
            [".mjs"] = "text/javascript",
            [".ts"] = "text/typescript",
            [".tsx"] = "text/typescript",
            [".cs"] = "text/x-csharp",
            [".vue"] = "text/x-vue",
            [".rs"] = "text/x-rust",
            [".go"] = "text/x-go",
            [".java"] = "text/x-java-source",
            [".c"] = "text/x-c",
            [".cpp"] = "text/x-c++src",
            [".sql"] = "application/sql",
            [".css"] = "text/css",
            [".html"] = "text/html",
            [".pdf"] = "application/pdf",
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".gif"] = "image/gif",
            [".webp"] = "image/webp",
            [".bmp"] = "image/bmp",
            [".avif"] = "image/avif",
            [".svg"] = "image/svg+xml",
            [".ico"] = "image/x-icon",
            [".mp3"] = "audio/mpeg",
            [".wav"] = "audio/wav",
            [".flac"] = "audio/flac",
            [".ogg"] = "audio/ogg",
            [".m4a"] = "audio/mp4",
            [".aac"] = "audio/aac",
            [".opus"] = "audio/opus",
            [".mp4"] = "video/mp4",
            [".mkv"] = "video/x-matroska",
            [".webm"] = "video/webm",
            [".mov"] = "video/quicktime",
            [".ogv"] = "video/ogg",
            [".zip"] = "application/zip",
            [".tar"] = "application/x-tar",
            [".gz"] = "application/gzip",
            [".xz"] = "application/x-xz",
            [".7z"] = "application/x-7z-compressed",
            [".db"] = "application/x-sqlite3",
            [".sqlite"] = "application/x-sqlite3",
            [".sqlite3"] = "application/x-sqlite3",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 按文件名, 扩展名与可选文本首行识别对应的语法高亮语言
    /// </summary>
    /// <param name="fileName">不含目录的文件名</param>
    /// <param name="extension">可选小写扩展名</param>
    /// <param name="firstLine">可选文本内容首行用于无扩展名脚本 Shebang 识别</param>
    /// <returns>规范化的语法高亮语言标识</returns>
    public static string DetectLanguage(string fileName, string? extension = null, string? firstLine = null)
    {
        var safeName = (fileName ?? string.Empty).Trim();
        if (safeName.Length > 0)
        {
            if (ExactFileNameLanguages.TryGetValue(safeName, out var exact))
            {
                return exact;
            }

            if (safeName.StartsWith("Dockerfile.", StringComparison.OrdinalIgnoreCase)
                || safeName.StartsWith("Containerfile.", StringComparison.OrdinalIgnoreCase))
            {
                return "dockerfile";
            }

            if (safeName.StartsWith(".env.", StringComparison.OrdinalIgnoreCase))
            {
                return "ini";
            }
        }

        var ext = string.IsNullOrEmpty(extension) ? Path.GetExtension(safeName) : extension;
        if (!string.IsNullOrEmpty(ext) && ExtensionLanguages.TryGetValue(ext, out var byExt))
        {
            return byExt;
        }

        if (!string.IsNullOrWhiteSpace(firstLine) && firstLine.StartsWith("#!", StringComparison.Ordinal))
        {
            if (firstLine.Contains("python", StringComparison.OrdinalIgnoreCase))
            {
                return "python";
            }

            if (firstLine.Contains("node", StringComparison.OrdinalIgnoreCase)
                || firstLine.Contains("deno", StringComparison.OrdinalIgnoreCase)
                || firstLine.Contains("bun", StringComparison.OrdinalIgnoreCase))
            {
                return "javascript";
            }

            if (firstLine.Contains("sh", StringComparison.OrdinalIgnoreCase)
                || firstLine.Contains("bash", StringComparison.OrdinalIgnoreCase)
                || firstLine.Contains("zsh", StringComparison.OrdinalIgnoreCase))
            {
                return "shell";
            }
        }

        return "plaintext";
    }

    /// <summary>
    /// 根据扩展名推断文件 MIME 媒体类型
    /// </summary>
    /// <param name="extension">文件扩展名</param>
    /// <returns>匹配的 MIME 类型或默认二进制流类型</returns>
    public static string ResolveMimeType(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return "application/octet-stream";
        }

        return MimeTypes.TryGetValue(extension, out var mime) ? mime : "application/octet-stream";
    }
}
