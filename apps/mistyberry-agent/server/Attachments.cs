using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 分片传输本账号的临时附件, 不将用户提供的文件名用于磁盘路径
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 工作台文件传输的固定分片字节数
    /// </summary>
    private const int PartSize = 262144;

    /// <summary>
    /// 为工作台计算大小写固定的传输摘要
    /// </summary>
    /// <param name="bytes">未经转码的数据</param>
    /// <returns>大写十六进制摘要</returns>
    private static string Digest(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>
    /// 核对附件的工作区和有效期
    /// </summary>
    /// <param name="workspace">当前工作区</param>
    /// <param name="id">上传编号</param>
    /// <returns>上传收据</returns>
    private JsonObject Upload(string workspace, string id)
    {
        var row = Get("attachment", id);
        Check(row.Str("workspaceId") == workspace && string.CompareOrdinal(row.Str("expiresAt"), Now) > 0);
        return row;
    }

    /// <summary>
    /// 移除已上传的所有分片和收据
    /// </summary>
    /// <param name="row">待清除的附件收据</param>
    private void ForgetUpload(JsonObject row)
    {
        var id = row.Need("attachmentId");
        foreach (var index in row["uploaded"]!.AsArray())
        {
            db.Delete(owner, "part", id + "/" + index);
        }
        db.Delete(owner, "attachment", id);
    }

    /// <summary>
    /// 只重组已收齐且通过整文件哈希复核的内容
    /// </summary>
    /// <param name="row">附件收据</param>
    /// <returns>完整原件</returns>
    private byte[] UploadBytes(JsonObject row)
    {
        var bytes = new byte[row.Num("size")];
        for (var start = 0; start < bytes.Length; start += PartSize)
        {
            var part = Get("part", row.Need("attachmentId") + "/" + start / PartSize);
            Convert.FromBase64String(part.Need("content")).CopyTo(bytes, start);
        }
        Check(row.Need("sha256") == Digest(bytes));
        return bytes;
    }

    /// <summary>
    /// 开启或续传相同原件, 对未完成和已完成附件统一限制配额
    /// </summary>
    /// <param name="workspace">所属工作区</param>
    /// <param name="input">声明的文件名, 大小和哈希</param>
    /// <param name="all">本账号有效收据</param>
    /// <returns>可用于续传的收据</returns>
    private JsonObject BeginUpload(string workspace, JsonNode input, List<JsonObject> all)
    {
        var path = Relative(input.Need("relativePath"));
        var size = input.Num("size");
        var digest = input.Need("sha256");
        if (path.Length > 512 || path.Contains('\\') || path.Any(char.IsControl) || size is <= 0 or > 33554432 ||
            digest.Length != 64 || !digest.All(char.IsAsciiHexDigitUpper))
        {
            throw new ArgumentException();
        }
        var found = all.FirstOrDefault(row => row.Str("workspaceId") == workspace && row.Str("relativePath") == path &&
            row.Num("size") == size && row.Str("sha256") == digest);
        if (found is not null)
        {
            return found;
        }
        Check(all.Count < 64 && all.Sum(row => (long)row.Num("size")) + size <= 134217728);
        var id = NewId;
        return db.Save(owner, "attachment", id, new JsonObject
        {
            ["attachmentId"] = id, ["workspaceId"] = workspace, ["relativePath"] = path,
            ["sha256"] = digest, ["size"] = size, ["partSize"] = PartSize, ["ready"] = false,
            ["uploaded"] = new JsonArray(), ["expiresAt"] = DateTime.UtcNow.AddHours(24).ToString("O")
        });
    }

    /// <summary>
    /// 在同一事务校验分片长度, 幂等写入并发布完成标志
    /// </summary>
    /// <param name="workspace">已核对授权的工作区</param>
    /// <param name="operation">固定的附件操作</param>
    /// <param name="args">工作台参数</param>
    /// <returns>附件目录, 收据或文件分片</returns>
    private JsonNode Transfer(string workspace, string operation, JsonArray args) => db.Atomic<JsonNode>(() =>
    {
        if (operation is "listAttachments" or "beginAttachment")
        {
            var all = db.List(owner, "attachment");
            foreach (var expired in all.Where(row => string.CompareOrdinal(row.Str("expiresAt"), Now) <= 0).ToArray())
            {
                ForgetUpload(expired);
                all.Remove(expired);
            }
            return operation == "beginAttachment" ? BeginUpload(workspace, args[1]!, all)
                : new JsonArray(all.Where(row => row.Str("workspaceId") == workspace).ToArray());
        }
        var id = args[1]!.GetValue<string>();
        var row = Upload(workspace, id);
        if (operation == "cancelAttachment")
        {
            ForgetUpload(row);
            return new JsonObject();
        }
        if (operation == "completeAttachment")
        {
            _ = UploadBytes(row);
            row["ready"] = true;
            return db.Save(owner, "attachment", id, row);
        }
        var index = args[2]!.GetValue<int>();
        var size = row.Num("size");
        if (index < 0 || index > (size - 1) / PartSize)
        {
            throw new ArgumentException();
        }
        var key = id + "/" + index;
        if (operation == "downloadAttachmentPart")
        {
            Check(row.Flag("ready"));
            return Get("part", key);
        }
        var content = args[3]!.GetValue<string>();
        if (content.Length > 349528 || !System.Buffers.Text.Base64.IsValid(content))
        {
            throw new ArgumentException();
        }
        var bytes = Convert.FromBase64String(content);
        Check(bytes.Length == Math.Min(PartSize, size - index * PartSize));
        if (db.Find(owner, "part", key) is { } existing)
        {
            Check(existing.Str("sha256") == Digest(bytes));
            return row;
        }
        Check(!row.Flag("ready"));
        db.Save(owner, "part", key, new JsonObject { ["index"] = index, ["content"] = content, ["sha256"] = Digest(bytes) });
        row["uploaded"]!.AsArray().Add((JsonNode)index);
        return db.Save(owner, "attachment", id, row);
    });

    /// <summary>
    /// 预览经签名验证的内联图片或严格 UTF8 文本的显式范围
    /// </summary>
    /// <param name="workspace">工作区编号</param>
    /// <param name="target">附件编号和预览方式</param>
    /// <param name="image">仅发送时使用的原始图片内容</param>
    /// <returns>用户可以复核的内容和版本</returns>
    private JsonObject PreviewAttachment(string workspace, JsonNode target, out MistyBerrySdkAiImage? image)
    {
        var id = target.Need("attachmentId");
        var row = Upload(workspace, id);
        Check(row.Flag("ready") && row.Num("size") <= 4194304);
        var bytes = UploadBytes(row);
        image = null;
        var kind = target.Need("kind");
        var reference = new JsonObject { ["attachmentId"] = id, ["kind"] = kind };
        var mime = "text/plain";
        var content = "";
        var count = 0;
        if (kind == "image")
        {
            if (bytes.Length > 3145728)
            {
                throw new MistyBerrySdkException(413, "image_too_large", "图片合计不能超过 3 MiB");
            }
            mime = bytes[0] switch { 137 => "image/png", 255 => "image/jpeg", _ => "image/webp" };
            image = new(mime, Convert.ToBase64String(bytes));
            if (!MistyBerrySdkAiImage.Valid([image]))
            {
                throw new ArgumentException();
            }
        }
        else if (kind == "text")
        {
            content = SelectLines(new UTF8Encoding(false, true).GetString(bytes), target, reference, out count);
        }
        else
        {
            content = DocumentExcerpt(bytes, row.Need("relativePath"), target, reference, out count);
        }
        Stamp(workspace, reference, row.Need("sha256"));
        return new JsonObject
        {
            ["reference"] = reference, ["relativePath"] = row.Str("relativePath"), ["size"] = bytes.Length,
            ["mimeType"] = mime, ["content"] = content, ["lineCount"] = count
        };
    }
}
