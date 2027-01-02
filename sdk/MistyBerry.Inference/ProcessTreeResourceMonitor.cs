using System.Globalization;

namespace MistyBerry.Inference;

/// <summary>
/// 记录整棵应用进程树某次物理驻留内存与子进程数采样结果
/// </summary>
/// <param name="TotalRssBytes">根进程及全部后代进程的物理 RSS 总字节数</param>
/// <param name="ChildProcessCount">存活的后代子进程数量</param>
public sealed record ProcessTreeMemorySample(long TotalRssBytes, int ChildProcessCount);

/// <summary>
/// 基于 Linux /proc 文件系统采集进程树真实物理内存 (RSS) 与子进程总数
/// </summary>
public static class ProcessTreeResourceMonitor
{
    /// <summary>
    /// 限制单次进程树遍历的最大节点数, 防止异常进程树引发无限递归
    /// </summary>
    private const int MaxVisitedPids = 1024;

    /// <summary>
    /// 从指定根进程递归统计进程树当前的物理驻留字节数与后代数量
    /// </summary>
    /// <param name="rootPid">根进程编号</param>
    /// <returns>包含总 RSS 字节数和后代进程数的采样快照</returns>
    public static ProcessTreeMemorySample SampleProcessTree(int rootPid)
    {
        if (!OperatingSystem.IsLinux() || rootPid <= 0)
        {
            return new ProcessTreeMemorySample(0, 0);
        }

        var pageSize = (long)Math.Max(Environment.SystemPageSize, 4096);
        var visited = new HashSet<int>();
        var queue = new Queue<int>();
        visited.Add(rootPid);
        queue.Enqueue(rootPid);
        long totalRssBytes = 0;

        while (queue.Count > 0 && visited.Count <= MaxVisitedPids)
        {
            var pid = queue.Dequeue();
            totalRssBytes += ReadProcessRssBytes(pid, pageSize);
            foreach (var childPid in ReadDirectChildren(pid))
            {
                if (visited.Count >= MaxVisitedPids)
                {
                    break;
                }

                if (visited.Add(childPid))
                {
                    queue.Enqueue(childPid);
                }
            }
        }

        return new ProcessTreeMemorySample(totalRssBytes, Math.Max(0, visited.Count - 1));
    }

    /// <summary>
    /// 读取单个进程的 /proc/{pid}/statm 第二列驻留页数并换算为字节
    /// </summary>
    /// <param name="pid">目标进程编号</param>
    /// <param name="pageSize">宿主机内存页字节数</param>
    /// <returns>进程 RSS 字节数, 进程退出或无权限时返回零</returns>
    private static long ReadProcessRssBytes(int pid, long pageSize)
    {
        try
        {
            var text = File.ReadAllText($"/proc/{pid}/statm");
            var firstSpace = text.IndexOf(' ');
            if (firstSpace < 0)
            {
                return 0;
            }

            var rest = text.AsSpan(firstSpace + 1).TrimStart();
            var secondSpace = rest.IndexOfAny(" \n\r\t".AsSpan());
            var rssToken = secondSpace < 0 ? rest : rest[..secondSpace];
            if (long.TryParse(rssToken, NumberStyles.None, CultureInfo.InvariantCulture, out var pages) && pages > 0)
            {
                return checked(pages * pageSize);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException)
        {
            return 0;
        }

        return 0;
    }

    /// <summary>
    /// 读取指定进程全部线程下的直接子进程编号列表
    /// </summary>
    /// <param name="pid">目标进程编号</param>
    /// <returns>直接子进程编号集合</returns>
    private static List<int> ReadDirectChildren(int pid)
    {
        var result = new List<int>();
        var taskDir = $"/proc/{pid}/task";
        try
        {
            if (!Directory.Exists(taskDir))
            {
                return result;
            }

            foreach (var tidPath in Directory.EnumerateDirectories(taskDir))
            {
                var childrenPath = Path.Combine(tidPath, "children");
                if (!File.Exists(childrenPath))
                {
                    continue;
                }

                string content;
                try
                {
                    content = File.ReadAllText(childrenPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                foreach (var token in content.Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var childPid) && childPid > 0)
                    {
                        result.Add(childPid);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return result;
        }

        return result;
    }
}
