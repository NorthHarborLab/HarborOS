namespace Harbor.Kernel;

/// <summary>
/// HarborOS Native AOT 微内核可执行程序启动入口
/// </summary>
public static class Program
{
    /// <summary>
    /// 初始化核心 SQLite 数据库并启动三源监听微内核服务
    /// </summary>
    /// <param name="args">命令行参数</param>
    /// <returns>进程退出码</returns>
    public static async Task<int> Main(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--version")
            {
                Console.WriteLine(KernelApplication.KernelVersion);
                return 0;
            }
        }

        await using var app = await KernelApplication.BuildInitializedAsync(args).ConfigureAwait(false);
        await app.RunAsync().ConfigureAwait(false);
        return 0;
    }
}
