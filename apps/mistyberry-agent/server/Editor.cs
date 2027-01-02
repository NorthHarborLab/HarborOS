using System.Text;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 将编辑器和检查点请求限定在系统授权的共享工作区
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 根据文件名选择编辑器语言
    /// </summary>
    /// <param name="path">相对路径</param>
    /// <returns>语言标识</returns>
    private static string Language(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs" => "csharp", ".ts" or ".tsx" => "typescript", ".js" or ".jsx" => "javascript",
        ".py" => "python", ".md" => "markdown", ".sh" => "shell", ".vue" => "vue",
        ".json" => "json", ".html" => "html", ".css" => "css", ".rs" => "rust", ".go" => "go",
        ".xml" or ".csproj" => "xml", ".yml" or ".yaml" => "yaml", _ => "plaintext"
    };

    /// <summary>
    /// 代理目录遍历和文件操作
    /// </summary>
    /// <param name="operation">编辑器方法名</param>
    /// <param name="input">工作区及文件参数</param>
    /// <returns>编辑器契约结果</returns>
    public async Task<JsonNode> Editor(string operation, JsonObject input)
    {
        var roots = (await sdk.ListSharedWorkspacesAsync(ct)).Items;
        if (operation == "workspaces")
        {
            var rows = roots.Select(root => new JsonObject
            {
                ["projectId"] = Workspace(root).Str("projectId"), ["projectName"] = root.Name,
                ["workspaceId"] = root.Id, ["workspaceName"] = root.Name, ["rootPath"] = root.RootPath,
                ["branch"] = null, ["isPrimary"] = Workspace(root).Flag("isPrimary")
            }).ToArray();
            return new JsonObject { ["items"] = new JsonArray(rows), ["total"] = rows.Length, ["canWrite"] = true };
        }
        var w = roots.FirstOrDefault(r => r.RootPath == input.Str("rootPath") || r.Id == input.Str("workspaceId")) ?? throw new KeyNotFoundException();
        var path = input.Str("relativePath", input.Str("fromRelativePath"));
        var result = new JsonObject { ["rootPath"] = w.RootPath, ["relativePath"] = path, ["branch"] = null };
        switch (operation)
        {
            case "inspectPath":
                var status = await Status(w);
                result["name"] = w.Name;
                result["canWrite"] = true;
                result["matchedProjectId"] = Workspace(w).Str("projectId");
                result["matchedWorkspaceId"] = w.Id;
                result["isGitRepository"] = status.Flag("isGitRepository");
                result["branch"] = status["branch"]?.DeepClone();
                break;
            case "tree":
                var tree = await sdk.GetSharedWorkspaceTreeAsync(w.Id, path, input.Flag("includeIgnored"), ct);
                result["items"] = new JsonArray(tree.Items.Select(f => new JsonObject
                {
                    ["name"] = f.Name, ["relativePath"] = f.RelativePath, ["kind"] = f.IsDirectory ? "directory" : "file",
                    ["sizeBytes"] = f.SizeBytes, ["updatedAt"] = DateTimeOffset.FromUnixTimeMilliseconds(f.ModifiedAtMs).ToString("O"),
                    ["hasChildren"] = f.IsDirectory, ["gitStatus"] = null, ["isIgnored"] = false
                }).ToArray());
                result["truncated"] = tree.Truncated;
                break;
            case "readFile":
            case "fileDiff":
                var read = await sdk.ReadSharedWorkspaceFileAsync(w.Id, Relative(path), ct);
                result["name"] = Path.GetFileName(path);
                result["language"] = Language(path);
                result["content"] = read.Content;
                result["lineEnding"] = read.Content.Contains("\r\n") ? "crlf" : "lf";
                result["etag"] = read.Etag;
                result["isBinary"] = read.IsBinary;
                result["isTooLarge"] = false;
                result["readOnly"] = read.IsBinary;
                result["sizeBytes"] = read.SizeBytes;
                result["updatedAt"] = DateTimeOffset.FromUnixTimeMilliseconds(read.ModifiedAtMs).ToString("O");
                if (operation == "fileDiff")
                {
                    result["modifiedContent"] = read.Content;
                    try
                    {
                        result["originalContent"] = await Git(w, "show", "HEAD:" + path);
                        result["headExists"] = true;
                    }
                    catch (MistyBerrySdkException ex) when (ex.ErrorCode == "git_failed")
                    {
                        result["originalContent"] = "";
                        result["headExists"] = false;
                    }
                }
                break;
            case "writeFile":
                var content = input["content"]?.GetValue<string>() ?? throw new ArgumentException();
                var saved = await Write(w.Id, Relative(path), content, input["expectedEtag"]?.ToString(), ct);
                result["etag"] = saved.Etag;
                result["sizeBytes"] = saved.SizeBytes;
                result["updatedAt"] = DateTimeOffset.FromUnixTimeMilliseconds(saved.ModifiedAtMs).ToString("O");
                break;
            case "uploadFile":
                var folder = input.Str("relativeDirectory").TrimEnd('/');
                var name = input.Need("fileName");
                if (name.Contains('/'))
                {
                    throw new ArgumentException();
                }
                var upload = await Write(w.Id, Relative(folder == "" ? name : folder + "/" + name),
                    input.Str("contentBase64"), null, ct, createOnly: !input.Flag("overwrite"), base64: true);
                result["relativePath"] = upload.RelativePath;
                result["sizeBytes"] = upload.SizeBytes;
                result["updatedAt"] = DateTimeOffset.FromUnixTimeMilliseconds(upload.ModifiedAtMs).ToString("O");
                break;
            case "createEntry":
            case "deleteEntry":
            case "renameEntry":
                var action = operation == "renameEntry" ? "rename" : operation == "deleteEntry" ? "delete" :
                    input.Str("kind") == "directory" ? "mkdir" : "create";
                var target = action == "rename" ? Relative(input.Need("toRelativePath")) : null;
                if (action == "create")
                {
                    await Write(w.Id, Relative(path), input.Str("initialContent"), null, ct, createOnly: true);
                }
                else
                {
                    await sdk.MutateSharedWorkspaceEntryAsync(w.Id, new(action, Relative(path), target), ct);
                }
                result["kind"] = input.Str("kind", "file");
                result["deleted"] = action == "delete";
                result["relativePath"] = target ?? path;
                break;
            case "search":
                var query = input.Need("query");
                var found = await sdk.SearchSharedWorkspaceAsync(w.Id, new(query, input.Flag("isRegex"), input.Flag("caseSensitive"),
                    MaxMatches: Math.Clamp(input.Num("maxResults", 200), 1, 1000)), ct);
                var files = found.Matches.GroupBy(m => m.RelativePath).Select(g => new JsonObject
                {
                    ["relativePath"] = g.Key, ["language"] = Language(g.Key),
                    ["matches"] = new JsonArray(g.Select(m => new JsonObject
                    {
                        ["line"] = m.Line, ["column"] = m.Column, ["matchLength"] = query.Length, ["lineText"] = m.Preview
                    }).ToArray())
                }).ToArray();
                result["query"] = query;
                result["files"] = new JsonArray(files);
                result["filesMatched"] = files.Length;
                result["totalMatches"] = found.Matches.Count;
                result["truncated"] = found.Truncated;
                result["durationMs"] = 0;
                break;
            default:
                throw new NotSupportedException();
        }
        return result;
    }

    /// <summary>
    /// 读取文件磁盘内容和暂存区对象
    /// </summary>
    /// <param name="w">目标工作树</param>
    /// <param name="path">相对路径</param>
    /// <param name="group">检查点组标识</param>
    /// <param name="label">检查点标题</param>
    /// <returns>包含两层版本的检查点</returns>
    private async Task<JsonObject> Capture(MistyBerrySdkSharedWorkspace w, string path, string group, string label)
    {
        var index = new JsonObject { ["mode"] = 0, ["size"] = 0, ["text"] = null, ["digest"] = null };
        var disk = index.DeepClone();
        var record = (await Git(w, "ls-files", "--stage", "-z", "--", Relative(path))).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        Check(record.Length <= 1);
        if (record.Length > 0)
        {
            var fields = record[0].Split([' ', '\t'], 4);
            Check(fields[0] is "100644" or "100755" && fields[2] == "0" && fields[3] == path);
            var text = await Git(w, "cat-file", "blob", fields[1]);
            index["mode"] = int.Parse(fields[0]);
            index["digest"] = fields[1];
            index["text"] = text;
            index["size"] = Encoding.UTF8.GetByteCount(text);
        }
        try
        {
            var read = await sdk.ReadSharedWorkspaceFileAsync(w.Id, path, ct);
            Check(!read.IsBinary);
            disk["mode"] = 33188;
            disk["digest"] = read.Etag;
            disk["size"] = read.SizeBytes;
            disk["text"] = read.Content;
        }
        catch (MistyBerrySdkException ex) when (ex.StatusCode == 404)
        {
            // 文件缺失是检查点的一种有效状态
        }
        return new JsonObject
        {
            ["id"] = NewId, ["groupId"] = group, ["path"] = path, ["label"] = label, ["createdAt"] = Now,
            ["head"] = (await Git(w, "rev-parse", "HEAD")).Trim(), ["index"] = index, ["disk"] = disk,
            ["size"] = index.Num("size") + disk.Num("size"), ["diskMode"] = disk.Num("mode"), ["indexMode"] = index.Num("mode")
        };
    }

    /// <summary>
    /// 保存检查点或在复核预览版本后恢复并保留自动备份
    /// </summary>
    /// <param name="operation">检查点操作</param>
    /// <param name="input">文件选择和预览版本</param>
    /// <returns>检查点清单或差异预览</returns>
    public async Task<JsonNode> Checkpoint(string operation, JsonObject input)
    {
        var w = await Resolve(input.Need("workspaceId"));
        var kind = "checkpoint/" + w.Id;
        if (operation == "create")
        {
            var group = NewId;
            var rows = new List<JsonObject>();
            var paths = input["paths"]?.AsArray() ?? throw new ArgumentException();
            Check(paths.Count is > 0 and <= 32);
            foreach (var path in paths)
            {
                rows.Add(await Capture(w, path!.ToString(), group, input.Need("label")));
                Check(rows.Sum(r => r.Num("size")) <= 16 * 1024 * 1024);
            }
            db.Atomic(() => rows.Select(r => db.Save(owner, kind, r.Need("id"), r)).ToArray());
        }
        else if (operation == "delete")
        {
            db.Atomic(() =>
            {
                foreach (var row in db.List(owner, kind).Where(r => r.Str("groupId") == input.Need("groupId")))
                {
                    db.Delete(owner, kind, row.Need("id"));
                }
                return true;
            });
        }
        else if (operation is "preview" or "restore")
        {
            var saved = Get(kind, input.Need("id"));
            var path = saved.Need("path");
            var current = await Capture(w, path, NewId, "Backup · " + saved.Str("label"));
            var revision = string.Join("/", current.Str("head"), current["disk"]!.Str("digest"), current["index"]!.Str("digest"), current.Str("indexMode"));
            if (operation == "preview")
            {
                return new JsonObject
                {
                    ["id"] = saved.Str("id"), ["path"] = path, ["revision"] = revision,
                    ["currentDisk"] = current["disk"]!.DeepClone(), ["currentIndex"] = current["index"]!.DeepClone(),
                    ["savedDisk"] = saved["disk"]!.DeepClone(), ["savedIndex"] = saved["index"]!.DeepClone()
                };
            }
            var scope = input.Need("scope");
            Check(input.Need("revision") == revision && scope is "disk" or "index" or "both");
            db.Save(owner, kind, current.Need("id"), current);
            if (scope is "disk" or "both")
            {
                if (saved.Num("diskMode") != 0)
                {
                    await Write(w.Id, path, saved["disk"]!.Str("text"), current["disk"]!["digest"]?.ToString(), ct, createOnly: current.Num("diskMode") == 0);
                }
                else if (current.Num("diskMode") != 0)
                {
                    await sdk.MutateSharedWorkspaceEntryAsync(w.Id, new("delete", path), ct);
                }
            }
            if (scope is "index" or "both")
            {
                if (saved.Num("indexMode") != 0)
                {
                    await Git(w, "update-index", "--add", "--cacheinfo", saved.Str("indexMode"), saved["index"]!.Need("digest"), path);
                }
                else
                {
                    await Git(w, "update-index", "--force-remove", "--", path);
                }
            }
        }
        else if (operation != "list")
        {
            throw new NotSupportedException();
        }
        var list = db.List(owner, kind);
        foreach (var row in list)
        {
            row.Remove("disk");
            row.Remove("index");
        }
        return new JsonArray(list.ToArray());
    }
}
