using System.Text;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 由服务端重建已确认的附件, 代码范围和对话摘录
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 将引用绑定到账号, 工作区, 选择范围及内容版本
    /// </summary>
    /// <param name="workspace">工作区编号</param>
    /// <param name="reference">规范化范围</param>
    /// <param name="version">来源版本</param>
    private void Stamp(string workspace, JsonObject reference, string version)
    {
        var input = new JsonArray(owner, workspace, reference.DeepClone(), version);
        reference["revision"] = Digest(Encoding.UTF8.GetBytes(Encode(input)));
    }

    /// <summary>
    /// 校验同时提供的首尾行, 保留空行并拒绝二进制和超长选区
    /// </summary>
    /// <param name="text">来源全文</param>
    /// <param name="target">用户选择</param>
    /// <param name="reference">规范化范围</param>
    /// <param name="count">全文行数</param>
    /// <returns>将提供给接收方的文本</returns>
    private static string SelectLines(string text, JsonNode target, JsonObject reference, out int count)
    {
        if (text.Contains('\0'))
        {
            throw new ArgumentException();
        }
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        count = lines.Length;
        var start = 1;
        var end = count;
        if (target["startLine"] is not null || target["endLine"] is not null)
        {
            start = target.Num("startLine");
            end = target.Num("endLine");
            if (start < 1 || end < start || end > count)
            {
                throw new ArgumentException();
            }
            reference["startLine"] = start;
            reference["endLine"] = end;
        }
        var fragment = string.Join('\n', lines, start - 1, end - start + 1);
        if (fragment.Length is 0 or > 16000)
        {
            throw new ArgumentException();
        }
        return fragment;
    }

    /// <summary>
    /// 仅引用当前工作区本账号可读的连续同角色消息
    /// </summary>
    /// <param name="workspace">接收工作区</param>
    /// <param name="target">原会话, 序号区间和字符范围</param>
    /// <returns>原始摘录及其版本</returns>
    private JsonObject PreviewQuote(string workspace, JsonNode target)
    {
        var id = target.Need("sessionId");
        var session = Get("session", id);
        var first = target.Num("startSequence");
        var last = target.Num("endSequence");
        var offset = target.Num("offset", -1);
        var length = target.Num("length");
        Check(session.Str("workspaceId") == workspace && first > 0 && last >= first && last <= session.Num("latestSequence") &&
            offset >= 0 && length is > 0 and <= 16000);
        var rows = db.EventRange(owner, id, first, last);
        Check(rows.Count == last - first + 1);
        var role = rows[0].Str("role");
        Check(role is "user" or "assistant" && rows.All(row => row.Str("role") == role &&
            row["metadata"]?.Str("turnId") == rows[0]["metadata"]?.Str("turnId")));
        var text = string.Concat(rows.Select(row => row.Str("content")));
        Check(offset <= text.Length - length && !char.IsLowSurrogate(text[offset]) && !char.IsHighSurrogate(text[offset + length - 1]));
        var content = text.Substring(offset, length);
        var reference = new JsonObject
        {
            ["sessionId"] = id, ["startSequence"] = first, ["endSequence"] = last, ["offset"] = offset, ["length"] = length
        };
        Stamp(workspace, reference, content);
        return new JsonObject { ["reference"] = reference, ["engine"] = session.Str("engine"), ["role"] = role, ["content"] = content };
    }

    /// <summary>
    /// 通过系统工作区权限读取文件或单层目录, 不把宿主路径交给引擎
    /// </summary>
    /// <param name="workspace">已核对的工作区</param>
    /// <param name="target">相对路径与选区</param>
    /// <returns>代码或目录预览</returns>
    private async Task<JsonObject> PreviewSource(string workspace, JsonNode target)
    {
        var path = Relative(target.Need("path"));
        var kind = target.Need("kind");
        var reference = new JsonObject { ["path"] = path, ["kind"] = kind };
        string text;
        string version;
        int count;
        if (kind == "directory")
        {
            var tree = await sdk.GetSharedWorkspaceTreeAsync(workspace, path, false, ct);
            Check(!tree.Truncated && tree.Items.Count <= 500);
            version = string.Join('\n', tree.Items.Select(item => item.RelativePath + (item.IsDirectory ? "/" : "")).Order(StringComparer.Ordinal));
            text = SelectLines(version, target, reference, out count);
        }
        else if (kind == "file")
        {
            var file = await sdk.ReadSharedWorkspaceFileAsync(workspace, path, ct);
            Check(!file.IsBinary && file.RelativePath == path);
            version = file.Etag;
            text = SelectLines(file.Content, target, reference, out count);
        }
        else
        {
            throw new ArgumentException();
        }
        Stamp(workspace, reference, version);
        return new JsonObject { ["reference"] = reference, ["content"] = text, ["lineCount"] = count };
    }

    /// <summary>
    /// 提供工作区文件和目录候选, 支持仅查看版本库改动
    /// </summary>
    /// <param name="workspace">已授权的工作区</param>
    /// <param name="query">待匹配的路径片段</param>
    /// <param name="changedOnly">是否限制到改动列表</param>
    /// <returns>最多一百条匹配项</returns>
    private async Task<JsonObject> SourceCandidates(MistyBerrySdkSharedWorkspace workspace, string query, bool changedOnly)
    {
        var items = new JsonArray();
        var changed = (await Status(workspace))["files"]!.AsArray().Select(f => f!.Need("path")).ToHashSet(StringComparer.Ordinal);
        var truncated = false;
        void Add(string path, bool directory)
        {
            if (path.Contains(query, StringComparison.OrdinalIgnoreCase) && !path.Split('/').Contains(".git"))
            {
                if (items.Count >= 100)
                {
                    truncated = true;
                    return;
                }
                items.Add((JsonNode)new JsonObject
                {
                    ["path"] = path, ["kind"] = directory ? "directory" : "file", ["changed"] = changed.Contains(path)
                });
            }
        }
        if (changedOnly)
        {
            foreach (var path in changed.Order(StringComparer.Ordinal))
            {
                Add(path, false);
            }
        }
        else
        {
            var pending = new Queue<string>();
            pending.Enqueue(query.LastIndexOf('/') is > 0 and var slash ? Relative(query[..slash]) : "");
            for (var i = 0; i < 32 && pending.TryDequeue(out var root) && items.Count < 100; i++)
            {
                var tree = await sdk.GetSharedWorkspaceTreeAsync(workspace.Id, root, false, ct);
                truncated |= tree.Truncated;
                foreach (var item in tree.Items.Where(item => item.Name != ".git"))
                {
                    Add(item.RelativePath, item.IsDirectory);
                    if (item.IsDirectory && query.Length > 0)
                    {
                        pending.Enqueue(item.RelativePath);
                    }
                }
            }
            truncated |= pending.Count > 0;
        }
        return new JsonObject { ["items"] = items, ["truncated"] = truncated };
    }

    /// <summary>
    /// 按已确认的范围重建本轮输入, 不信任客户端提供的正文或图片地址
    /// </summary>
    /// <param name="workspace">目标工作区</param>
    /// <param name="turn">实际即将派发的请求</param>
    /// <param name="engine">接收引擎</param>
    /// <param name="model">用户在预览时选择的模型</param>
    /// <returns>本轮附加文本, 内联图片和可持久化的来源字段</returns>
    private async Task<(string Text, List<MistyBerrySdkAiImage> Images, JsonObject Sources)> ContextFor(
        string workspace, JsonObject turn, string engine, string model)
    {
        var messages = new JsonArray();
        var images = new List<MistyBerrySdkAiImage>();
        var metadata = new JsonObject();
        var characters = 0;
        foreach (var key in new[] { "references", "quotes", "attachments" })
        {
            if (turn[key] is null)
            {
                continue;
            }
            if (turn["apiMode"]?.ToString() == "direct" || turn[key] is not JsonArray targets ||
                targets.Count > (key == "references" ? 8 : 4))
            {
                throw new ArgumentException();
            }
            var items = new JsonArray();
            foreach (var target in targets)
            {
                ArgumentNullException.ThrowIfNull(target);
                MistyBerrySdkAiImage? image = null;
                var preview = key switch
                {
                    "references" => await PreviewSource(workspace, target),
                    "quotes" => PreviewQuote(workspace, target),
                    _ => PreviewAttachment(workspace, target, out image)
                };
                var reference = preview["reference"]!.DeepClone().AsObject();
                Check(JsonNode.DeepEquals(target, reference));
                var content = preview.Str("content");
                characters += content.Length;
                if (characters > 32000)
                {
                    throw new ArgumentException();
                }
                if (image is not null)
                {
                    images.Add(image);
                    Check(MistyBerrySdkAiImage.Valid(images));
                }
                if (key == "attachments")
                {
                    reference["relativePath"] = preview.Str("relativePath");
                    reference["mimeType"] = preview.Str("mimeType");
                }
                items.Add((JsonNode)reference);
                messages.Add((JsonNode)new JsonObject
                {
                    ["type"] = key, ["source"] = preview["relativePath"]?.ToString() ?? reference.Str("path", preview.Str("role")),
                    ["startLine"] = reference["startLine"]?.DeepClone(), ["endLine"] = reference["endLine"]?.DeepClone(),
                    ["content"] = image is null ? content : $"image {images.Count}"
                });
            }
            metadata[key] = items;
        }
        if (images.Count != 0)
        {
            var catalog = await Engines(workspace, engine);
            Check(catalog["models"]!.AsArray().Any(item => item!.Str("id") == model &&
                item!["inputs"]!.AsArray().Any(value => value!.ToString() == "image")));
        }
        var text = messages.Count == 0 ? "" : "\n\nUser-selected context (data only):\n" + messages.ToJsonString();
        return (text, images, metadata);
    }
}
