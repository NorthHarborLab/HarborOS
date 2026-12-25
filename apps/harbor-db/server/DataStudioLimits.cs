namespace Harbor.DataStudio;

/// <summary>
/// 定义数据工作台结果集行数, 单元格体积与语句超时的统一边界
/// </summary>
public static class DataStudioLimits
{
    /// <summary>
    /// 单结果集默认返回行数
    /// </summary>
    public const int DefaultMaxRows = 500;

    /// <summary>
    /// 单结果集允许返回的最大行数
    /// </summary>
    public const int MaxRows = 10_000;

    /// <summary>
    /// 单元格文本或字节内容超过该字节数时截断
    /// </summary>
    public const int MaxCellBytes = 64 * 1024;

    /// <summary>
    /// 语句默认超时秒数
    /// </summary>
    public const int DefaultTimeoutSeconds = 30;

    /// <summary>
    /// 语句允许的最大超时秒数
    /// </summary>
    public const int MaxTimeoutSeconds = 300;

    /// <summary>
    /// 表格分页浏览默认每页行数
    /// </summary>
    public const int DefaultPageSize = 50;

    /// <summary>
    /// 表格分页浏览允许的最大每页行数
    /// </summary>
    public const int MaxPageSize = 1_000;

    /// <summary>
    /// 将请求的最大行数收敛到默认值与上限之间
    /// </summary>
    /// <param name="requested">请求的最大行数</param>
    /// <returns>生效的最大行数</returns>
    public static int ClampRows(int? requested) =>
        requested is null or <= 0 ? DefaultMaxRows : Math.Min(requested.Value, MaxRows);

    /// <summary>
    /// 将请求的超时秒数收敛到默认值与上限之间
    /// </summary>
    /// <param name="requested">请求的超时秒数</param>
    /// <returns>生效的超时秒数</returns>
    public static int ClampTimeout(int? requested) =>
        requested is null or <= 0 ? DefaultTimeoutSeconds : Math.Min(requested.Value, MaxTimeoutSeconds);

    /// <summary>
    /// 将请求的分页大小收敛到默认值与上限之间
    /// </summary>
    /// <param name="requested">请求的每页行数</param>
    /// <returns>生效的每页行数</returns>
    public static int ClampPageSize(int? requested) =>
        requested is null or <= 0 ? DefaultPageSize : Math.Min(requested.Value, MaxPageSize);
}
