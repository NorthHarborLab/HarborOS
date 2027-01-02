using System.Text.Json;

namespace MistyBerry.DevKit.Server;

/// <summary>
/// 串行执行应用实例内的片段读取和原子更新
/// </summary>
/// <param name="appDataDir">内核分配的持久化目录</param>
internal sealed class SnippetStore(string appDataDir)
{
    /// <summary>
    /// 私有片段文件路径
    /// </summary>
    private readonly string _path = Path.Combine(appDataDir, "snippets.json");

    /// <summary>
    /// 保护完整的读改写过程
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>
    /// 获取快照或应用一次变更后返回新快照
    /// </summary>
    /// <param name="change">返回是否需要写入的变更操作</param>
    /// <returns>最新快照, 目标不存在时返回空引用</returns>
    public List<Snippet>? Access(Func<List<Snippet>, bool>? change = null)
    {
        lock (_gate)
        {
            List<Snippet> items;
            try
            {
                using var input = File.OpenRead(_path);
                items = JsonSerializer.Deserialize(input, DevKitJson.Default.ListSnippet)
                    ?? throw new InvalidDataException();
            }
            catch (FileNotFoundException)
            {
                items = [];
            }

            if (change is null)
            {
                return items;
            }

            if (!change(items))
            {
                return null;
            }

            var temp = _path + "." + Guid.NewGuid().ToString("N");
            try
            {
                using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(output, items, DevKitJson.Default.ListSnippet);
                    output.Flush(true);
                }

                File.Move(temp, _path, overwrite: true);
            }
            finally
            {
                File.Delete(temp);
            }

            return items;
        }
    }
}
