using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MistyBerry.Code.Server;

/// <summary>
/// 通过非交互进程管理工作区的 Git 仓库和用户公钥
/// </summary>
internal static class GitService
{
    /// <summary>
    /// 客户端可显示的最大差异字符数
    /// </summary>
    private const int MaxDiffChars = 250000;

    /// <summary>
    /// 单文件逐行归属追踪允许的最大文件字节数 (2 MiB)
    /// </summary>
    private const long MaxBlameFileBytes = 2 * 1024 * 1024;

    /// <summary>
    /// 读取 HEAD 文件内容允许的最大字节数 (2 MiB)
    /// </summary>
    private const long MaxHeadContentBytes = 2 * 1024 * 1024;

    /// <summary>
    /// 单文件逐行归属追踪允许解析的最大行数
    /// </summary>
    private const int MaxBlameLines = 20000;

    /// <summary>
    /// 使用单元分隔符保留提交主题中的空格
    /// </summary>
    private const string LogFormat = "--pretty=format:%H%x1f%h%x1f%P%x1f%an%x1f%ae%x1f%ad%x1f%D%x1f%s";

    /// <summary>
    /// 禁用终端交互和路径通配符展开并固定输出语言
    /// </summary>
    private static readonly Dictionary<string, string> EnvironmentVariables = new()
    {
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["GIT_SSH_COMMAND"] = "ssh -o BatchMode=yes -o StrictHostKeyChecking=accept-new -o ConnectTimeout=10",
        ["LC_ALL"] = "C.UTF-8",
        ["GIT_EDITOR"] = "true",
        ["GIT_SEQUENCE_EDITOR"] = "true",
        ["GIT_LITERAL_PATHSPECS"] = "1",
        ["GIT_OPTIONAL_LOCKS"] = "0"
    };

    /// <summary>
    /// 通过统一的参数列表及环境调用宿主机 Git
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="args">命令参数</param>
    /// <returns>原始进程结果</returns>
    private static Task<HostCommandResult> RunAsync(string rootPath, CancellationToken ct, params string[] args)
    {
        ct.ThrowIfCancellationRequested();
        if (!Directory.Exists(rootPath))
        {
            throw new ArgumentException("工作区不存在");
        }

        var git = HostProcessRunner.ResolveGitBinary() ?? throw new ArgumentException("未找到 Git");
        return HostProcessRunner.RunAsync(git, args, rootPath, TimeSpan.FromMinutes(3), EnvironmentVariables, ct);
    }

    /// <summary>
    /// 执行必须成功的命令并保留原始输出分隔符
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="args">命令参数</param>
    /// <returns>原始标准输出</returns>
    private static async Task<string> ReadAsync(string rootPath, CancellationToken ct, params string[] args)
    {
        var result = await RunAsync(rootPath, ct, args);
        EnsureSuccess(result);
        return result.Stdout;
    }

    /// <summary>
    /// 检查退出码并报告命令错误
    /// </summary>
    /// <param name="result">命令结果</param>
    private static void EnsureSuccess(HostCommandResult result)
    {
        if (result.ExitCode != 0)
        {
            throw new ArgumentException(Combined(result) is { Length: > 0 } error ? error : $"命令失败, 退出码 {result.ExitCode}");
        }
    }

    /// <summary>
    /// 合并标准输出与进度或错误信息
    /// </summary>
    /// <param name="result">命令结果</param>
    /// <returns>去除首尾空白的命令输出</returns>
    private static string Combined(HostCommandResult result) => (result.Stdout + "\n" + result.Stderr).Trim();

    /// <summary>
    /// 校验引用参数并阻止传入命令选项和复合修订表达式
    /// </summary>
    /// <param name="value">待验证的值</param>
    /// <returns>安全的引用名称</returns>
    private static string Ref(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value[0] is '-' or '+' || value.Contains("..", StringComparison.Ordinal) ||
            value.Contains("@{", StringComparison.Ordinal) || value.Any(c => char.IsControl(c) || " ~^:?*[\\".Contains(c)))
        {
            throw new ArgumentException("引用名无效");
        }

        return value;
    }

    /// <summary>
    /// 校验十六进制提交标识
    /// </summary>
    /// <param name="sha">提交哈希</param>
    /// <returns>完整或缩写的哈希</returns>
    private static string CommitId(string? sha)
    {
        if (sha is null || !Regex.IsMatch(sha, @"\A[0-9a-fA-F]{4,64}\z", RegexOptions.NonBacktracking))
        {
            throw new ArgumentException("提交标识无效");
        }

        return sha;
    }

    /// <summary>
    /// 校验 Git 文件路径并允许操作符号链接本身
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="path">文件路径</param>
    /// <returns>规范化相对路径</returns>
    private static string GitPath(string rootPath, string path) =>
        Path.GetRelativePath(rootPath, WorkspaceFileService.ResolveChild(rootPath, path, allowLeafLink: true));

    /// <summary>
    /// 尝试读取当前分支并兼容空仓库和分离状态
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>当前分支或空值</returns>
    internal static async Task<string?> TryGetCurrentBranchAsync(string rootPath, CancellationToken ct)
    {
        if (!Directory.Exists(rootPath) || HostProcessRunner.ResolveGitBinary() is null)
        {
            return null;
        }

        var result = await RunAsync(rootPath, ct, "symbolic-ref", "--quiet", "--short", "HEAD");
        return result.ExitCode == 0 ? result.Stdout.Trim() : null;
    }

    /// <summary>
    /// 读取分支上下游和索引及工作树的完整状态
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>仓库状态快照</returns>
    internal static async Task<CodeGitStatusDto> GetStatusAsync(string? workspaceId, string rootPath, CancellationToken ct)
    {
        var result = await RunAsync(rootPath, ct, "status", "--porcelain=v2", "--branch", "--untracked-files=all", "-z", "--show-stash");
        if (result.ExitCode != 0)
        {
            if (result.Stderr.Contains("not a git repository", StringComparison.OrdinalIgnoreCase))
            {
                return new(workspaceId, rootPath, false, null, null, null, null, 0, 0, 0, true, []);
            }

            EnsureSuccess(result);
        }

        var stash = await RunAsync(rootPath, ct, "rev-list", "--count", "refs/stash");
        int.TryParse(stash.Stdout.Trim(), out var count);
        string? branch = null;
        string? upstream = null;
        string? head = null;
        var ahead = 0;
        var behind = 0;
        var files = new List<CodeGitFileStatusDto>();
        var records = result.Stdout.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < records.Length; i++)
        {
            var entry = records[i];
            if (entry.StartsWith("# ", StringComparison.Ordinal))
            {
                var header = entry.Split(' ', 4);
                switch (header[1])
                {
                    case "branch.head":
                        branch = header[2] == "(detached)" ? null : header[2];
                        break;
                    case "branch.oid":
                        head = header[2] == "(initial)" ? null : header[2];
                        break;
                    case "branch.upstream":
                        upstream = header[2];
                        break;
                    case "branch.ab":
                        int.TryParse(header[2].AsSpan(1), out ahead);
                        int.TryParse(header[3].AsSpan(1), out behind);
                        break;
                    case "stash":
                        // rev-list 包含祖先提交, 优先使用储藏日志的实际条数
                        int.TryParse(header[2], out count);
                        break;
                }
            }
            else if (entry[0] == '?')
            {
                files.Add(new(entry[2..], null, "?", "?", false, false, true, false));
            }
            else if (entry[0] is '1' or '2' or 'u')
            {
                var fields = entry.Split(' ', entry[0] switch { '1' => 9, '2' => 10, _ => 11 });
                var xy = fields[1];
                var original = entry[0] == '2' ? records[++i] : null;
                var conflict = entry[0] == 'u';
                files.Add(new(fields[^1], original, xy[0].ToString(), xy[1].ToString(),
                    !conflict && xy[0] != '.', conflict || xy[1] != '.', false, conflict));
            }
        }

        return new(workspaceId, rootPath, true, branch, branch, upstream, head, ahead, behind, count, files.Count == 0, files.ToArray());
    }

    /// <summary>
    /// 读取指定目录子树内各路径与祖先目录的 Git 变更标记及忽略集合
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="relativePath">可选目录或文件相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>路径变更标记字典与忽略路径集合</returns>
    internal static async Task<(Dictionary<string, string> Statuses, HashSet<string> IgnoredPaths)> GetTreeGitMetadataAsync(
        string rootPath, string? relativePath, CancellationToken ct)
    {
        var statuses = new Dictionary<string, string>(StringComparer.Ordinal);
        var ignored = new HashSet<string>(StringComparer.Ordinal);
        var git = HostProcessRunner.ResolveGitBinary();
        if (git is null || !Directory.Exists(rootPath))
        {
            return (statuses, ignored);
        }

        var args = new List<string>
        {
            "status",
            "--porcelain=v1",
            "-z",
            "--untracked-files=all",
            "--ignored=matching"
        };
        var scope = string.IsNullOrWhiteSpace(relativePath)
            ? null
            : relativePath.Replace('\\', '/').Trim('/');
        if (!string.IsNullOrEmpty(scope))
        {
            if (Path.IsPathRooted(scope) || scope.Split('/').Contains(".."))
            {
                return (statuses, ignored);
            }

            args.Add("--");
            args.Add(scope);
        }

        var result = await HostProcessRunner.RunAsync(
            git, args, rootPath, TimeSpan.FromSeconds(10), EnvironmentVariables, ct);
        if (result.ExitCode != 0 || string.IsNullOrEmpty(result.Stdout))
        {
            return (statuses, ignored);
        }

        var records = result.Stdout.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < records.Length; i++)
        {
            var entry = records[i];
            if (entry.Length < 4 || entry[2] != ' ')
            {
                continue;
            }

            var x = entry[0];
            var y = entry[1];
            var normalized = entry[3..].Replace('\\', '/').TrimEnd('/');
            if (x is 'R' or 'C' || y is 'R' or 'C')
            {
                i++;
            }

            if (string.IsNullOrEmpty(normalized))
            {
                continue;
            }

            if (x == '!' && y == '!')
            {
                ignored.Add(normalized);
                continue;
            }

            var badge = ResolvePorcelainBadge(x, y);
            if (badge is null)
            {
                continue;
            }

            MergeGitStatus(statuses, normalized, badge);
            var slash = normalized.LastIndexOf('/');
            while (slash > 0)
            {
                var ancestor = normalized[..slash];
                MergeGitStatus(statuses, ancestor, badge);
                slash = ancestor.LastIndexOf('/');
            }
        }

        return (statuses, ignored);
    }

    /// <summary>
    /// 读取单个工作区文件的 Git 简码状态
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="relativePath">文件相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>Git 简码或空值</returns>
    internal static async Task<string?> GetFileGitStatusAsync(string rootPath, string relativePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return null;
        }

        var normalized = relativePath.Replace('\\', '/').Trim('/');
        var (statuses, _) = await GetTreeGitMetadataAsync(rootPath, normalized, ct);
        return statuses.TryGetValue(normalized, out var badge) ? badge : null;
    }

    /// <summary>
    /// 将 Git porcelain v1 双字符状态映射为资源管理器简码
    /// </summary>
    /// <param name="indexStatus">暂存区状态字符</param>
    /// <param name="worktreeStatus">工作区状态字符</param>
    /// <returns>标准简码或空值</returns>
    private static string? ResolvePorcelainBadge(char indexStatus, char worktreeStatus)
    {
        if (indexStatus == '?' && worktreeStatus == '?')
        {
            return "??";
        }

        if ((indexStatus == 'U' && worktreeStatus == 'U') ||
            (indexStatus == 'A' && worktreeStatus == 'A') ||
            (indexStatus == 'D' && worktreeStatus == 'D') ||
            (indexStatus == 'A' && worktreeStatus == 'U') ||
            (indexStatus == 'U' && worktreeStatus == 'A') ||
            (indexStatus == 'D' && worktreeStatus == 'U') ||
            (indexStatus == 'U' && worktreeStatus == 'D'))
        {
            return $"{indexStatus}{worktreeStatus}";
        }

        if (indexStatus == 'D' || worktreeStatus == 'D')
        {
            return "D";
        }

        if (indexStatus == 'A')
        {
            return "A";
        }

        if (indexStatus == 'R')
        {
            return "R";
        }

        if (indexStatus is 'M' or 'T' or 'C' || worktreeStatus is 'M' or 'T' or 'C')
        {
            return "M";
        }

        return null;
    }

    /// <summary>
    /// 按冲突高于修改高于重命名高于删除高于新增的优先级合并目录或文件状态
    /// </summary>
    /// <param name="statuses">状态映射字典</param>
    /// <param name="path">规范化相对路径</param>
    /// <param name="badge">候选状态简码</param>
    private static void MergeGitStatus(Dictionary<string, string> statuses, string path, string badge)
    {
        if (!statuses.TryGetValue(path, out var existing) || GitStatusPriority(badge) > GitStatusPriority(existing))
        {
            statuses[path] = badge;
        }
    }

    /// <summary>
    /// 返回 Git 状态简码用于目录聚合时的显示优先级
    /// </summary>
    /// <param name="badge">状态简码</param>
    /// <returns>数值越大优先级越高</returns>
    private static int GitStatusPriority(string badge)
    {
        return badge switch
        {
            "UU" or "AA" or "DD" or "AU" or "UA" or "DU" or "UD" => 5,
            "M" => 4,
            "R" => 3,
            "D" => 2,
            "A" or "??" or "U" => 1,
            _ => 0
        };
    }

    /// <summary>
    /// 获取暂存区或工作树差异并补充未跟踪文件内容
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="staged">是否查看暂存区</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已限制长度的统一差异</returns>
    internal static async Task<CodeGitDiffDto> GetDiffAsync(
        string workspaceId, string rootPath, string? relativePath, bool staged, CancellationToken ct)
    {
        var path = string.IsNullOrEmpty(relativePath) ? null : GitPath(rootPath, relativePath);
        var args = new List<string> { "diff", "--no-ext-diff", "--no-color" };
        if (staged)
        {
            args.Add("--cached");
        }

        if (path is not null)
        {
            args.AddRange(["--", path]);
        }

        var diff = await ReadAsync(rootPath, ct, args.ToArray());
        if (!staged && path is not null && diff.Length == 0 && File.Exists(Path.Combine(rootPath, path)))
        {
            var untracked = await ReadAsync(rootPath, ct, "ls-files", "--others", "--exclude-standard", "-z", "--", path);
            if (untracked == path + "\0")
            {
                var result = await RunAsync(rootPath, ct, "diff", "--no-index", "--", "/dev/null", path);
                if (result.ExitCode != 1)
                {
                    EnsureSuccess(result);
                }

                diff = result.Stdout;
            }
        }

        return new(workspaceId, path, staged, LimitDiff(diff), diff.Length > MaxDiffChars);
    }

    /// <summary>
    /// 截断超长差异
    /// </summary>
    /// <param name="text">待解析文本</param>
    /// <returns>返回给客户端的差异内容</returns>
    private static string LimitDiff(string text) => text.Length > MaxDiffChars ? text[..MaxDiffChars] : text;

    /// <summary>
    /// 校验客户端传入的相对文件路径格式并拒绝越界或选项前缀
    /// </summary>
    /// <param name="path">待校验的相对文件路径</param>
    /// <returns>保留文件名原始字符的规范化相对路径</returns>
    internal static string ValidateRelativeGitPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("文件路径不能为空");
        }

        if (path.Contains('\0'))
        {
            throw new ArgumentException("文件路径无效");
        }

        // 同时检查两种分隔符的越界路径, 在 Unix 上保留文件名中的反斜杠和首尾空格
        var normalized = path.Replace('\\', '/');
        if (Path.IsPathRooted(normalized) || normalized.Split('/').Contains(".."))
        {
            throw new ArgumentException("路径必须位于根目录内");
        }

        var relative = OperatingSystem.IsWindows() ? normalized : path;
        var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var collapsed = string.Join('/', segments.Where(static segment => segment != "."));
        if (collapsed.Length >= 3 && char.IsAsciiLetter(collapsed[0]) && collapsed[1] == ':' && collapsed[2] is '/' or '\\')
        {
            throw new ArgumentException("路径必须位于根目录内");
        }

        if (string.IsNullOrWhiteSpace(collapsed) || collapsed.StartsWith('-'))
        {
            throw new ArgumentException("文件路径无效");
        }

        return collapsed;
    }

    /// <summary>
    /// 结合工作区根目录校验子路径安全性并保留 Git 文件名
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="path">相对文件路径</param>
    /// <returns>绝对路径与规范化相对路径元组</returns>
    private static (string FullPath, string GitRelativePath) ResolveSafeGitPath(string rootPath, string? path)
    {
        var validated = ValidateRelativeGitPath(path);
        try
        {
            var fullPath = WorkspaceFileService.ResolveChild(rootPath, validated, allowLeafLink: true);
            return (fullPath, validated);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new ArgumentException(ex.Message, ex);
        }
    }

    /// <summary>
    /// 读取单文件的逐行 Git 归属信息, 对非仓库, 未跟踪, 空文件或超大文件优雅返回空结果
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="path">相对文件路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>逐行归属结果</returns>
    internal static async Task<CodeGitBlameResultDto> GetBlameAsync(string rootPath, string? path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (fullPath, gitRelativePath) = ResolveSafeGitPath(rootPath, path);
        if (!Directory.Exists(rootPath) || HostProcessRunner.ResolveGitBinary() is null)
        {
            return new CodeGitBlameResultDto(gitRelativePath, false, []);
        }

        // Git 追踪的是末级符号链接自身, 不探测链接目标
        var fileInfo = new FileInfo(fullPath);
        if (fileInfo.LinkTarget is null && (!fileInfo.Exists || fileInfo.Length <= 0 || fileInfo.Length > MaxBlameFileBytes))
        {
            return new CodeGitBlameResultDto(gitRelativePath, false, []);
        }

        // 索引可能仅包含同名目录的子文件, 按完整路径匹配首条记录并排除子模块
        var tracked = await RunAsync(rootPath, ct, "ls-files", "--stage", "-z", "--", gitRelativePath);
        var pathStart = tracked.Stdout.IndexOf('\t') + 1;
        if (tracked.ExitCode != 0 || pathStart == 0 || tracked.Stdout.StartsWith("160000 ", StringComparison.Ordinal) ||
            !tracked.Stdout.AsSpan(pathStart).StartsWith(gitRelativePath + '\0', StringComparison.Ordinal))
        {
            return new CodeGitBlameResultDto(gitRelativePath, false, []);
        }

        var lineRange = $"1,{MaxBlameLines.ToString(CultureInfo.InvariantCulture)}";
        var result = await RunAsync(rootPath, ct, "blame", "--line-porcelain", "--no-textconv", "--encoding=UTF-8", "-L", lineRange, "--", gitRelativePath);
        if (result.ExitCode != 0 || string.IsNullOrEmpty(result.Stdout))
        {
            return new CodeGitBlameResultDto(gitRelativePath, false, []);
        }

        var lines = ParseBlamePorcelain(result.Stdout, MaxBlameLines);
        return new CodeGitBlameResultDto(gitRelativePath, lines.Length > 0, lines);
    }

    /// <summary>
    /// 高效解析 git blame --line-porcelain 输出文本并构造逐行归属数组
    /// </summary>
    /// <param name="output">原始 porcelain 标准输出</param>
    /// <param name="maxLines">最大返回行数上限</param>
    /// <returns>解析后的归属行数组</returns>
    internal static CodeGitBlameLineDto[] ParseBlamePorcelain(string output, int maxLines)
    {
        if (string.IsNullOrEmpty(output) || maxLines <= 0)
        {
            return [];
        }

        var lines = new List<CodeGitBlameLineDto>();
        var metadataCache = new Dictionary<string, (string Author, long AuthorTimeUnix, string Summary)>(StringComparer.Ordinal);
        string? currentSha = null;
        var currentLine = 0;
        var currentAuthor = string.Empty;
        long currentAuthorTime = 0;
        var currentSummary = string.Empty;
        var hasAuthor = false;
        var hasAuthorTime = false;
        var hasSummary = false;

        var span = output.AsSpan();
        while (!span.IsEmpty && lines.Count < maxLines)
        {
            var newlineIndex = span.IndexOf('\n');
            ReadOnlySpan<char> rawLine;
            if (newlineIndex < 0)
            {
                rawLine = span;
                span = ReadOnlySpan<char>.Empty;
            }
            else
            {
                rawLine = span[..newlineIndex];
                span = span[(newlineIndex + 1)..];
            }

            if (currentSha is null)
            {
                var header = rawLine.TrimEnd('\r');
                if (header.IsEmpty)
                {
                    continue;
                }

                var firstSpace = header.IndexOf(' ');
                if (firstSpace is not (40 or 64) || !IsHexSpan(header[..firstSpace]))
                {
                    continue;
                }

                currentSha = header[..firstSpace].ToString();
                currentLine = ParseBlameFinalLineNumber(header[(firstSpace + 1)..], lines.Count + 1);
                currentAuthor = string.Empty;
                currentAuthorTime = 0;
                currentSummary = string.Empty;
                hasAuthor = false;
                hasAuthorTime = false;
                hasSummary = false;
                continue;
            }

            if (!rawLine.IsEmpty && rawLine[0] == '\t')
            {
                if ((!hasAuthor || !hasAuthorTime || !hasSummary) && metadataCache.TryGetValue(currentSha, out var cached))
                {
                    if (!hasAuthor)
                    {
                        currentAuthor = cached.Author;
                    }

                    if (!hasAuthorTime)
                    {
                        currentAuthorTime = cached.AuthorTimeUnix;
                    }

                    if (!hasSummary)
                    {
                        currentSummary = cached.Summary;
                    }
                }

                if (hasAuthor || hasAuthorTime || hasSummary)
                {
                    metadataCache[currentSha] = (currentAuthor, currentAuthorTime, currentSummary);
                }

                var uncommitted = !currentSha.AsSpan().ContainsAnyExcept('0');
                lines.Add(new CodeGitBlameLineDto(
                    currentLine,
                    currentSha,
                    currentSha[..7],
                    currentAuthor,
                    currentAuthorTime,
                    currentSummary,
                    uncommitted));
                currentSha = null;
                continue;
            }

            var meta = rawLine.TrimEnd('\r');
            if (meta.StartsWith("author ", StringComparison.Ordinal))
            {
                currentAuthor = meta[7..].ToString();
                hasAuthor = true;
            }
            else if (meta.StartsWith("author-time ", StringComparison.Ordinal))
            {
                if (long.TryParse(meta[12..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedUnix))
                {
                    currentAuthorTime = parsedUnix;
                    hasAuthorTime = true;
                }
            }
            else if (meta.StartsWith("summary ", StringComparison.Ordinal))
            {
                currentSummary = meta[8..].ToString();
                hasSummary = true;
            }
        }

        return lines.ToArray();
    }

    /// <summary>
    /// 从 blame 头部行剩余片段中解析目标行号
    /// </summary>
    /// <param name="afterSha">提交哈希后的头部文本切片</param>
    /// <param name="fallbackLine">解析失败时的回退行号</param>
    /// <returns>从 1 开始的目标文件行号</returns>
    private static int ParseBlameFinalLineNumber(ReadOnlySpan<char> afterSha, int fallbackLine)
    {
        var secondSpace = afterSha.IndexOf(' ');
        if (secondSpace < 0)
        {
            return fallbackLine;
        }

        var afterOrigLine = afterSha[(secondSpace + 1)..];
        var thirdSpace = afterOrigLine.IndexOf(' ');
        var finalLineSpan = thirdSpace < 0 ? afterOrigLine : afterOrigLine[..thirdSpace];
        if (int.TryParse(finalLineSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
        {
            return parsed;
        }

        return fallbackLine;
    }

    /// <summary>
    /// 判断字符切片是否全部由十六进制数字组成
    /// </summary>
    /// <param name="span">待检查的字符切片</param>
    /// <returns>是否全为十六进制字符</returns>
    private static bool IsHexSpan(ReadOnlySpan<char> span)
    {
        if (span.IsEmpty)
        {
            return false;
        }

        for (var i = 0; i < span.Length; i++)
        {
            if (!char.IsAsciiHexDigit(span[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 读取指定文件在当前 HEAD 提交中的 UTF-8 文本内容, 对非仓库, 空提交或新文件优雅返回空内容
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="path">相对文件路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>HEAD 文件原始内容响应</returns>
    internal static async Task<CodeGitHeadContentDto> GetHeadContentAsync(string rootPath, string? path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (_, gitRelativePath) = ResolveSafeGitPath(rootPath, path);
        if (!Directory.Exists(rootPath) || HostProcessRunner.ResolveGitBinary() is null)
        {
            return new CodeGitHeadContentDto(gitRelativePath, false, false, string.Empty);
        }

        var repoProbe = await RunAsync(rootPath, ct, "rev-parse", "--is-inside-work-tree");
        if (repoProbe.ExitCode != 0 || repoProbe.Stdout.Trim() != "true")
        {
            return new CodeGitHeadContentDto(gitRelativePath, false, false, string.Empty);
        }

        // ls-tree 按工作区相对路径查找, 即使工作区位于仓库子目录或磁盘文件类型已改变
        var entry = await RunAsync(rootPath, ct, "ls-tree", "-l", "-z", "HEAD", "--", gitRelativePath);
        // 只解析文件名之前的模式, 类型, 对象哈希和字节数, 排除目录及子模块
        var separator = entry.Stdout.IndexOf('\t');
        var fields = separator < 0 ? [] : entry.Stdout[..separator].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (entry.ExitCode != 0 || fields.Length != 4 || fields[1] != "blob")
        {
            return new CodeGitHeadContentDto(gitRelativePath, true, false, string.Empty);
        }

        if (!long.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) ||
            size < 0 || size > MaxHeadContentBytes)
        {
            return new CodeGitHeadContentDto(gitRelativePath, IsGitRepository: true, ExistsInHead: true, Content: string.Empty, IsTooLarge: true);
        }

        // 固定已验证的 HEAD 文件对象, 避免读取期间分支切换导致对象类型或内容变化
        var result = await RunAsync(rootPath, ct, "show", "--no-textconv", fields[2], "--");
        if (result.ExitCode != 0)
        {
            return new CodeGitHeadContentDto(gitRelativePath, true, false, string.Empty);
        }

        // 进程的标准输出读取器会移除开头的 UTF-8 BOM, 根据原始字节数恢复
        var content = result.Stdout;
        var outputBytes = Encoding.UTF8.GetByteCount(content);
        if (outputBytes > MaxHeadContentBytes)
        {
            return new CodeGitHeadContentDto(gitRelativePath, IsGitRepository: true, ExistsInHead: true, Content: string.Empty, IsTooLarge: true);
        }

        if (size == outputBytes + Encoding.UTF8.Preamble.Length)
        {
            content = "\uFEFF" + content;
        }

        return new CodeGitHeadContentDto(gitRelativePath, true, true, content);
    }

    /// <summary>
    /// 读取分支及其签出的工作树并排除符号引用
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>本地及远端分支清单</returns>
    internal static async Task<CodeGitBranchListDto> GetBranchesAsync(string rootPath, CancellationToken ct)
    {
        var worktrees = await ReadAsync(rootPath, ct, "worktree", "list", "--porcelain", "-z");
        var paths = new Dictionary<string, string>();
        string? path = null;
        foreach (var field in worktrees.Split('\0'))
        {
            if (field.StartsWith("worktree ", StringComparison.Ordinal))
            {
                path = field[9..];
            }
            else if (path is not null && field.StartsWith("branch ", StringComparison.Ordinal))
            {
                paths[field[7..]] = path;
            }
        }

        // for-each-ref 的十六进制转义为 %1f, log 使用 %x1f
        var output = await ReadAsync(rootPath, ct, "for-each-ref",
            "--format=%(refname)%1f%(refname:short)%1f%(HEAD)%1f%(objectname:short)%1f%(upstream:short)%1f%(symref:short)",
            "refs/heads", "refs/remotes");
        var items = new List<CodeGitBranchItemDto>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.TrimEnd('\r').Split('\x1f');
            if (fields.Length != 6 || fields[5].Length > 0)
            {
                continue;
            }

            var remote = fields[0].StartsWith("refs/remotes/", StringComparison.Ordinal);
            items.Add(new(fields[1], fields[2] == "*", remote, fields[4].Length == 0 ? null : fields[4],
                fields[3], paths.GetValueOrDefault(fields[0])));
        }

        var current = items.FirstOrDefault(item => item.IsCurrent)?.Name ?? await TryGetCurrentBranchAsync(rootPath, ct);
        return new(current, items.ToArray());
    }

    /// <summary>
    /// 按拓扑顺序读取全部引用的历史和当前分支同步状态
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="limit">提交数量上限</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>日志列表</returns>
    internal static async Task<CodeGitLogResultDto> GetLogAsync(string rootPath, int limit, CancellationToken ct)
    {
        var status = await GetStatusAsync(null, rootPath, ct);
        var items = status.IsGitRepository ? await LogAsync(rootPath, "--all", limit, ct) : [];
        return new(status.Branch, status.Upstream, status.Ahead, status.Behind, items);
    }

    /// <summary>
    /// 读取指定范围内的提交并解析父节点和引用
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="range">提交范围</param>
    /// <param name="limit">提交数量上限</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>提交序列</returns>
    private static async Task<CodeGitCommitItemDto[]> LogAsync(string rootPath, string range, int limit, CancellationToken ct)
    {
        var output = await ReadAsync(rootPath, ct, "log", range, "--topo-order", "-n",
            Math.Max(1, limit).ToString(CultureInfo.InvariantCulture), "--date=iso-strict", LogFormat, "--");
        var items = new List<CodeGitCommitItemDto>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split('\x1f', 8);
            var refs = fields[6].Split(", ", StringSplitOptions.RemoveEmptyEntries)
                .Select(value => value.StartsWith("HEAD -> ", StringComparison.Ordinal) ? value[8..] : value)
                .Where(value => value != "HEAD").ToArray();
            items.Add(new(fields[0], fields[1], fields[2].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                fields[3], fields[4], fields[5], fields[7], refs));
        }

        return items.ToArray();
    }

    /// <summary>
    /// 读取提交的元数据正文和相对第一父提交的文件差异
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="sha">提交哈希</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>提交详情</returns>
    internal static async Task<CodeGitCommitDetailDto> GetCommitDetailAsync(string rootPath, string sha, CancellationToken ct)
    {
        var item = (await LogAsync(rootPath, CommitId(sha), 1, ct)).Single();
        var prefix = await ReadAsync(rootPath, ct, "rev-parse", "--show-prefix");
        var body = await ReadAsync(rootPath, ct, "show", "-s", "--format=%b", item.Hash, "--");
        var files = await ReadAsync(rootPath, ct, "show", "--format=", "--diff-merges=first-parent", "--name-only", "-z", item.Hash, "--");
        var diff = await ReadAsync(rootPath, ct, "show", "--format=", "--diff-merges=first-parent", "--no-ext-diff", "--no-color", item.Hash, "--");
        return new(item.Hash, item.ShortHash, item.Parents, item.AuthorName, item.AuthorEmail, item.CommittedAt, item.Subject,
            body.TrimEnd(), files.Split('\0', StringSplitOptions.RemoveEmptyEntries), LimitDiff(diff), diff.Length > MaxDiffChars, prefix.TrimEnd('\r', '\n'));
    }

    /// <summary>
    /// 分别计算双方独有的提交及从合并基点开始的文件差异
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="baseRef">基准引用</param>
    /// <param name="targetRef">目标引用</param>
    /// <param name="limit">提交数量上限</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>双向提交及目标差异</returns>
    internal static async Task<CodeGitCompareResultDto> CompareAsync(
        string rootPath, string baseRef, string targetRef, int limit, CancellationToken ct)
    {
        var range = $"{Ref(baseRef)}...{Ref(targetRef)}";
        var onlyBase = await LogAsync(rootPath, $"{targetRef}..{baseRef}", limit, ct);
        var onlyTarget = await LogAsync(rootPath, $"{baseRef}..{targetRef}", limit, ct);
        var names = await ReadAsync(rootPath, ct, "diff", "--name-status", "-z", range, "--");
        var fields = names.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var files = new List<CodeGitCompareFileDto>();
        for (var i = 0; i < fields.Length; i++)
        {
            var status = fields[i][0];
            if (status is 'C' or 'R')
            {
                i++;
            }

            files.Add(new(fields[++i], status.ToString()));
        }

        var diff = await ReadAsync(rootPath, ct, "diff", "--no-ext-diff", "--no-color", range, "--");
        return new(baseRef, targetRef, onlyBase, onlyTarget, files.ToArray(), LimitDiff(diff), diff.Length > MaxDiffChars);
    }

    /// <summary>
    /// 校验文件选择并仅在显式全选时使用整个工作区
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="all">是否作用于全部文件</param>
    /// <param name="paths">选中的相对路径</param>
    /// <returns>可传递给 Git 的路径列表</returns>
    private static string[] SelectedPaths(string rootPath, bool all, IReadOnlyList<string> paths)
    {
        if (all)
        {
            return ["."];
        }

        if (paths.Count == 0)
        {
            throw new ArgumentException("未选择文件");
        }

        return paths.Select(path => GitPath(rootPath, path)).Distinct().ToArray();
    }

    /// <summary>
    /// 暂存或取消暂存给定路径的变更
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="unstage">是否取消暂存</param>
    /// <param name="all">是否作用于全部文件</param>
    /// <param name="paths">选中的相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>操作后的状态</returns>
    internal static async Task<CodeGitStatusDto> StageAsync(
        string workspaceId, string rootPath, bool unstage, bool all, IReadOnlyList<string> paths, CancellationToken ct)
    {
        var selected = SelectedPaths(rootPath, all, paths);
        string[] args = unstage ? ["reset", "--", .. selected] : ["add", "-A", "--", .. selected];
        await ReadAsync(rootPath, ct, args);
        return await GetStatusAsync(workspaceId, rootPath, ct);
    }

    /// <summary>
    /// 从索引恢复已跟踪文件并按需仅清理选中的未跟踪文件
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="all">是否作用于全部文件</param>
    /// <param name="includeUntracked">是否包含未跟踪文件</param>
    /// <param name="paths">选中的相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>操作后的状态</returns>
    internal static async Task<CodeGitStatusDto> DiscardAsync(
        string workspaceId, string rootPath, bool all, bool includeUntracked, IReadOnlyList<string> paths, CancellationToken ct)
    {
        var selected = SelectedPaths(rootPath, all, paths);
        var tracked = await ReadAsync(rootPath, ct, ["ls-files", "-z", "--", .. selected]);
        if (tracked.Length > 0)
        {
            var restore = all ? selected : tracked.Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
            await ReadAsync(rootPath, ct, ["restore", "--worktree", "--", .. restore]);
        }

        if (includeUntracked)
        {
            await ReadAsync(rootPath, ct, ["clean", "-fd", "--", .. selected]);
        }

        return await GetStatusAsync(workspaceId, rootPath, ct);
    }

    /// <summary>
    /// 提交索引并读取最终提交标识
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="message">说明文本</param>
    /// <param name="stageAll">是否先暂存全部变更</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新提交信息</returns>
    internal static async Task<CodeGitCommitResultDto> CommitAsync(
        string workspaceId, string rootPath, string message, bool stageAll, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        if (stageAll)
        {
            await ReadAsync(rootPath, ct, "add", "-A", "--", ".");
        }

        var summary = await ReadAsync(rootPath, ct, "commit", "-m", message);
        var sha = await ReadAsync(rootPath, ct, "rev-parse", "HEAD");
        var branch = await TryGetCurrentBranchAsync(rootPath, ct);
        return new(workspaceId, sha.Trim(), branch, branch, summary.Trim());
    }

    /// <summary>
    /// 切换或创建本地分支并按需建立远程跟踪关系
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="branch">分支名称</param>
    /// <param name="createNew">是否创建分支</param>
    /// <param name="startPoint">起始引用</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>签出后的状态</returns>
    internal static async Task<CodeGitStatusDto> CheckoutAsync(
        string workspaceId, string rootPath, string branch, bool createNew, string? startPoint, CancellationToken ct)
    {
        Ref(branch);
        var args = new List<string> { "checkout" };
        if (createNew)
        {
            args.AddRange(["-b", branch]);
            if (!string.IsNullOrWhiteSpace(startPoint))
            {
                args.Add(Ref(startPoint));
            }
        }
        else
        {
            var list = await GetBranchesAsync(rootPath, ct);
            if (list.Items.Any(item => item.IsRemote && item.Name == branch) && branch.IndexOf('/') is > 0)
            {
                var local = Ref(branch[(branch.IndexOf('/') + 1)..]);
                if (list.Items.Any(item => !item.IsRemote && item.Name == local))
                {
                    branch = local;
                }
                else
                {
                    args.Add("-t");
                }
            }

            args.Add(branch);
        }

        args.Add("--");
        await ReadAsync(rootPath, ct, args.ToArray());
        return await GetStatusAsync(workspaceId, rootPath, ct);
    }

    /// <summary>
    /// 删除本地分支或推送远端分支删除请求
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="branch">分支名称</param>
    /// <param name="force">是否强制删除</param>
    /// <param name="isRemote">是否为远端分支</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>分支变更结果</returns>
    internal static Task<CodeGitBranchOperationResultDto> DeleteBranchAsync(
        string workspaceId, string rootPath, string branch, bool force, bool isRemote, CancellationToken ct)
    {
        Ref(branch);
        if (!isRemote)
        {
            return BranchOperationAsync(workspaceId, rootPath, "delete", ct, "branch", force ? "-D" : "-d", branch);
        }

        var parts = branch.Split('/', 2);
        if (parts.Length != 2)
        {
            throw new ArgumentException("远程分支缺少远程名称");
        }

        return BranchOperationAsync(workspaceId, rootPath, "delete", ct, "push", RemoteName(parts[0]), "--delete", Ref(parts[1]));
    }

    /// <summary>
    /// 重命名本地分支
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="oldName">原分支名称</param>
    /// <param name="newName">新分支名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>分支变更结果</returns>
    internal static Task<CodeGitBranchOperationResultDto> RenameBranchAsync(
        string workspaceId, string rootPath, string oldName, string newName, CancellationToken ct) =>
        BranchOperationAsync(workspaceId, rootPath, "rename", ct, "branch", "-m", Ref(oldName), Ref(newName));

    /// <summary>
    /// 合并指定分支或中止合并
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="branch">分支名称</param>
    /// <param name="noFf">是否禁止快进合并</param>
    /// <param name="abort">是否中止操作</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>分支变更结果</returns>
    internal static Task<CodeGitBranchOperationResultDto> MergeBranchAsync(
        string workspaceId, string rootPath, string branch, bool noFf, bool abort, CancellationToken ct)
    {
        var args = new List<string> { "merge" };
        if (abort)
        {
            args.Add("--abort");
        }
        else
        {
            args.Add("--no-edit");
            if (noFf)
            {
                args.Add("--no-ff");
            }

            args.Add(Ref(branch));
        }

        return BranchOperationAsync(workspaceId, rootPath, "merge", ct, args.ToArray());
    }

    /// <summary>
    /// 启动继续或中止变基
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="onto">变基目标</param>
    /// <param name="abort">是否中止操作</param>
    /// <param name="continueRebase">是否继续变基</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>分支变更结果</returns>
    internal static Task<CodeGitBranchOperationResultDto> RebaseBranchAsync(
        string workspaceId, string rootPath, string? onto, bool abort, bool continueRebase, CancellationToken ct)
    {
        var args = new List<string> { "rebase" };
        if (abort || continueRebase)
        {
            args.Add(abort ? "--abort" : "--continue");
        }
        else if (!string.IsNullOrWhiteSpace(onto))
        {
            args.Add(Ref(onto));
        }

        return BranchOperationAsync(workspaceId, rootPath, "rebase", ct, args.ToArray());
    }

    /// <summary>
    /// 拣选指定提交或控制正在进行的拣选
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="sha">提交哈希</param>
    /// <param name="abort">是否中止操作</param>
    /// <param name="continuePick">是否继续拣选</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>分支变更结果</returns>
    internal static Task<CodeGitBranchOperationResultDto> CherryPickAsync(
        string workspaceId, string rootPath, string? sha, bool abort, bool continuePick, CancellationToken ct) =>
        BranchOperationAsync(workspaceId, rootPath, "cherry-pick", ct, "cherry-pick", abort ? "--abort" : continuePick ? "--continue" : CommitId(sha));

    /// <summary>
    /// 执行分支操作并刷新工作区状态
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="operation">操作名称</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="args">命令参数</param>
    /// <returns>命令摘要与新状态</returns>
    private static async Task<CodeGitBranchOperationResultDto> BranchOperationAsync(
        string workspaceId, string rootPath, string operation, CancellationToken ct, params string[] args)
    {
        var result = await RunAsync(rootPath, ct, args);
        EnsureSuccess(result);
        return new(operation, Combined(result), await GetStatusAsync(workspaceId, rootPath, ct));
    }

    /// <summary>
    /// 校验远程名称并避免被解释为地址或命令选项
    /// </summary>
    /// <param name="value">待验证的值</param>
    /// <returns>远程名称</returns>
    private static string RemoteName(string value)
    {
        if (!Regex.IsMatch(value, @"\A[A-Za-z0-9_][A-Za-z0-9._-]*\z", RegexOptions.NonBacktracking))
        {
            throw new ArgumentException("远程名称无效");
        }

        return Ref(value);
    }

    /// <summary>
    /// 校验远程地址并禁止外部协议助手语法
    /// </summary>
    /// <param name="url">拉取地址</param>
    /// <returns>远程地址</returns>
    private static string RemoteUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.StartsWith('-') || url.Any(char.IsControl) ||
            Regex.IsMatch(url, @"\A[\w+.-]+::", RegexOptions.NonBacktracking))
        {
            throw new ArgumentException("远程地址无效");
        }

        return url;
    }

    /// <summary>
    /// 查询每个远程实际使用的拉取和推送地址
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>远程清单</returns>
    internal static async Task<CodeGitRemoteListDto> GetRemotesAsync(string rootPath, CancellationToken ct)
    {
        var names = await ReadAsync(rootPath, ct, "remote");
        var items = new List<CodeGitRemoteItemDto>();
        foreach (var name in names.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var fetch = await ReadAsync(rootPath, ct, "remote", "get-url", "--", name);
            var push = await ReadAsync(rootPath, ct, "remote", "get-url", "--push", "--", name);
            items.Add(new(name, fetch.Trim(), push.Trim()));
        }

        return new(items.ToArray());
    }

    /// <summary>
    /// 创建或更新远程并同步独立推送地址
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="name">名称</param>
    /// <param name="url">拉取地址</param>
    /// <param name="pushUrl">推送地址</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>更新后的远程清单</returns>
    internal static async Task<CodeGitRemoteListDto> SaveRemoteAsync(
        string rootPath, string name, string url, string? pushUrl, CancellationToken ct)
    {
        RemoteName(name);
        RemoteUrl(url);
        if (!string.IsNullOrWhiteSpace(pushUrl))
        {
            RemoteUrl(pushUrl);
        }

        var names = await ReadAsync(rootPath, ct, "remote");
        var exists = names.Split('\n').Contains(name);
        await ReadAsync(rootPath, ct, "remote", exists ? "set-url" : "add", name, url);
        var key = $"remote.{name}.pushurl";
        if (!string.IsNullOrWhiteSpace(pushUrl))
        {
            await ReadAsync(rootPath, ct, "config", "--local", "--replace-all", key, pushUrl);
        }
        else if (exists)
        {
            var result = await RunAsync(rootPath, ct, "config", "--local", "--unset-all", key);
            if (result.ExitCode != 5)
            {
                EnsureSuccess(result);
            }
        }

        return await GetRemotesAsync(rootPath, ct);
    }

    /// <summary>
    /// 删除远程配置
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="name">名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>更新后的远程清单</returns>
    internal static async Task<CodeGitRemoteListDto> RemoveRemoteAsync(string rootPath, string name, CancellationToken ct)
    {
        await ReadAsync(rootPath, ct, "remote", "remove", RemoteName(name));
        return await GetRemotesAsync(rootPath, ct);
    }

    /// <summary>
    /// 测量远程分支查询的连通性与延迟
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="remote">远程名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>连通性结果</returns>
    internal static async Task<CodeGitConnectionTestResultDto> TestConnectionAsync(string rootPath, string? remote, CancellationToken ct)
    {
        var name = string.IsNullOrWhiteSpace(remote) ? "origin" : RemoteName(remote);
        var timer = Stopwatch.StartNew();
        var result = await RunAsync(rootPath, ct, "ls-remote", "--heads", name);
        timer.Stop();
        var ok = result.ExitCode == 0;
        return new(ok, name, ok ? $"远程分支数 {result.Stdout.Count(c => c == '\n')}" : Combined(result), timer.ElapsedMilliseconds);
    }

    /// <summary>
    /// 抓取远程引用并按需清除失效分支
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="remote">远程名称</param>
    /// <param name="prune">是否清理失效引用</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>抓取结果</returns>
    internal static Task<CodeGitSyncResultDto> FetchAsync(
        string workspaceId, string rootPath, string? remote, bool prune, CancellationToken ct)
    {
        var args = new List<string> { "fetch" };
        if (prune)
        {
            args.Add("--prune");
        }

        return SyncAsync(workspaceId, rootPath, args, remote, null, ct);
    }

    /// <summary>
    /// 拉取并合并或变基远程变更
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="remote">远程名称</param>
    /// <param name="branch">分支名称</param>
    /// <param name="rebase">是否使用变基</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拉取结果</returns>
    internal static Task<CodeGitSyncResultDto> PullAsync(
        string workspaceId, string rootPath, string? remote, string? branch, bool rebase, CancellationToken ct) =>
        SyncAsync(workspaceId, rootPath, ["pull", rebase ? "--rebase" : "--no-rebase"], remote, branch, ct);

    /// <summary>
    /// 推送分支并按需配置上游及租约保护
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="remote">远程名称</param>
    /// <param name="branch">分支名称</param>
    /// <param name="setUpstream">是否设置上游</param>
    /// <param name="forceWithLease">是否启用带租约的强制推送</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>推送结果</returns>
    internal static Task<CodeGitSyncResultDto> PushAsync(
        string workspaceId, string rootPath, string? remote, string? branch, bool setUpstream, bool forceWithLease, CancellationToken ct)
    {
        var args = new List<string> { "push" };
        if (setUpstream)
        {
            args.Add("--set-upstream");
            if (string.IsNullOrWhiteSpace(branch))
            {
                branch = "HEAD";
            }
        }

        if (forceWithLease)
        {
            args.Add("--force-with-lease");
        }

        return SyncAsync(workspaceId, rootPath, args, remote, branch, ct);
    }

    /// <summary>
    /// 构建可选远程及分支参数并返回同步后的状态
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="args">命令参数</param>
    /// <param name="remote">远程名称</param>
    /// <param name="branch">分支名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>同步摘要及完整输出</returns>
    private static async Task<CodeGitSyncResultDto> SyncAsync(
        string workspaceId, string rootPath, List<string> args, string? remote, string? branch, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(remote) || !string.IsNullOrWhiteSpace(branch))
        {
            remote = string.IsNullOrWhiteSpace(remote) ? "origin" : RemoteName(remote);
            args.Add(remote);
        }

        if (!string.IsNullOrWhiteSpace(branch))
        {
            args.Add(Ref(branch));
        }

        var result = await RunAsync(rootPath, ct, args.ToArray());
        EnsureSuccess(result);
        var output = Combined(result);
        return new(args[0], remote, output.Split('\n').Last(), output, await GetStatusAsync(workspaceId, rootPath, ct));
    }

    /// <summary>
    /// 解析储藏日志的引用来源分支和创建时间
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>按时间倒序排列的储藏</returns>
    internal static async Task<CodeGitStashListDto> GetStashesAsync(string rootPath, CancellationToken ct)
    {
        var output = await ReadAsync(rootPath, ct, "stash", "list", "--format=%gd%x1f%gs%x1f%cI");
        var items = new List<CodeGitStashItemDto>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split('\x1f', 3);
            var subject = fields[1];
            var separator = subject.IndexOf(": ", StringComparison.Ordinal);
            var branch = separator < 0 ? "" : subject[..separator];
            if (branch.StartsWith("WIP on ", StringComparison.Ordinal))
            {
                branch = branch[7..];
            }
            else if (branch.StartsWith("On ", StringComparison.Ordinal))
            {
                branch = branch[3..];
            }

            items.Add(new(fields[0], items.Count, branch, separator < 0 ? subject : subject[(separator + 2)..], fields[2]));
        }

        return new(items.ToArray());
    }

    /// <summary>
    /// 暂存本地变更到储藏栈
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="message">说明文本</param>
    /// <param name="includeUntracked">是否包含未跟踪文件</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新的储藏清单</returns>
    internal static async Task<CodeGitStashListDto> StashPushAsync(
        string rootPath, string? message, bool includeUntracked, CancellationToken ct)
    {
        var args = new List<string> { "stash", "push" };
        if (includeUntracked)
        {
            args.Add("--include-untracked");
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            args.AddRange(["-m", message]);
        }

        await ReadAsync(rootPath, ct, args.ToArray());
        return await GetStashesAsync(rootPath, ct);
    }

    /// <summary>
    /// 将可选储藏索引或引用规范为完整引用
    /// </summary>
    /// <param name="stashRef">储藏引用</param>
    /// <returns>储藏引用</returns>
    private static string StashReference(string? stashRef)
    {
        if (string.IsNullOrWhiteSpace(stashRef))
        {
            return "stash@{0}";
        }

        if (int.TryParse(stashRef, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
        {
            return $"stash@{{{index}}}";
        }

        return Regex.IsMatch(stashRef, @"\Astash@\{[0-9]+\}\z", RegexOptions.NonBacktracking)
            ? stashRef : throw new ArgumentException("储藏引用无效");
    }

    /// <summary>
    /// 应用储藏并按需弹出
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="stashRef">储藏引用</param>
    /// <param name="pop">是否在应用后移除</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新的储藏清单</returns>
    internal static async Task<CodeGitStashListDto> StashApplyAsync(
        string rootPath, string? stashRef, bool pop, CancellationToken ct)
    {
        await ReadAsync(rootPath, ct, "stash", pop ? "pop" : "apply", StashReference(stashRef));
        return await GetStashesAsync(rootPath, ct);
    }

    /// <summary>
    /// 丢弃指定的单条储藏
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="stashRef">储藏引用</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新的储藏清单</returns>
    internal static async Task<CodeGitStashListDto> StashDropAsync(string rootPath, string? stashRef, CancellationToken ct)
    {
        await ReadAsync(rootPath, ct, "stash", "drop", StashReference(stashRef));
        return await GetStashesAsync(rootPath, ct);
    }

    /// <summary>
    /// 枚举用户公钥并尽可能读取指纹
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>可用公钥清单</returns>
    internal static async Task<CodeSshKeyListDto> ListSshKeysAsync(CancellationToken ct)
    {
        var directory = new DirectoryInfo(Path.Combine(HostProcessRunner.ResolveUserHome(), ".ssh"));
        var items = new List<CodeSshKeyItemDto>();
        if (directory.Exists && directory.LinkTarget is null)
        {
            foreach (var file in directory.EnumerateFiles("*.pub").OrderBy(file => file.Name, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                if (file.LinkTarget is not null || file.Length > 65536)
                {
                    continue;
                }

                try
                {
                    if (await ReadKeyAsync(file.FullName, ct) is { } key)
                    {
                        items.Add(key);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 跳过枚举后已移除或不可读的公钥
                }
            }
        }

        return new(items.ToArray());
    }

    /// <summary>
    /// 读取单行公钥并调用本机密钥工具查询指纹
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>公钥信息或空值</returns>
    private static async Task<CodeSshKeyItemDto?> ReadKeyAsync(string path, CancellationToken ct)
    {
        var text = (await File.ReadAllTextAsync(path, ct)).Trim();
        var fields = text.Split([' ', '\t'], 3, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 2 || text.IndexOfAny(['\r', '\n']) >= 0 ||
            !Regex.IsMatch(fields[0], @"\A(?:ssh-|ecdsa-|sk-)[\w@.-]+\z", RegexOptions.NonBacktracking))
        {
            return null;
        }

        var fingerprint = "";
        if (HostProcessRunner.ProbeBinary("ssh-keygen") is { } binary)
        {
            var result = await HostProcessRunner.RunAsync(binary, ["-lf", path], Path.GetDirectoryName(path)!,
                TimeSpan.FromSeconds(10), ct: ct);
            if (result.ExitCode == 0)
            {
                fingerprint = result.Stdout.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1) ?? "";
            }
        }

        return new(Path.GetFileName(path), fields[0], text, fingerprint, path);
    }

    /// <summary>
    /// 在用户密钥目录生成新的密钥对并仅返回公钥
    /// </summary>
    /// <param name="name">名称</param>
    /// <param name="comment">公钥备注</param>
    /// <param name="keyType">密钥类型</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新生成的公钥信息</returns>
    internal static async Task<CodeSshKeyItemDto> GenerateSshKeyAsync(
        string name, string? comment, string? keyType, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var type = string.IsNullOrWhiteSpace(keyType) ? "ed25519" : keyType.ToLowerInvariant();
        if (type is not ("ed25519" or "ecdsa") || string.IsNullOrEmpty(name) || name is "." or ".." ||
            !Regex.IsMatch(name, @"\A[A-Za-z0-9._-]+\z", RegexOptions.NonBacktracking) ||
            comment?.IndexOfAny(['\0', '\r', '\n']) >= 0)
        {
            throw new ArgumentException("密钥名称或参数无效");
        }

        var home = HostProcessRunner.ResolveUserHome();
        var directory = WorkspaceFileService.ResolveChild(home, ".ssh");
        var path = WorkspaceFileService.ResolveChild(directory, name);
        var publicPath = WorkspaceFileService.ResolveChild(directory, name + ".pub");
        if (Path.Exists(path) || Path.Exists(publicPath))
        {
            throw new ArgumentException("密钥文件已存在");
        }

        var binary = HostProcessRunner.ProbeBinary("ssh-keygen") ?? throw new ArgumentException("未找到 ssh-keygen");
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var args = new List<string> { "-t", type, "-N", "", "-f", path };
        if (!string.IsNullOrWhiteSpace(comment))
        {
            args.AddRange(["-C", comment]);
        }

        var result = await HostProcessRunner.RunAsync(binary, args, directory, TimeSpan.FromSeconds(30), ct: ct);
        EnsureSuccess(result);
        return await ReadKeyAsync(publicPath, ct) ?? throw new ArgumentException("无法读取新公钥");
    }
}
