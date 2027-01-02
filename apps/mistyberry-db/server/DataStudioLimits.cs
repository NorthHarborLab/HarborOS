namespace MistyBerry.DataStudio;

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
    /// 升级版数据工作台单次浏览或查询允许返回的最大行数硬上限
    /// </summary>
    public const int MaxBrowseRows = 50_000;

    /// <summary>
    /// 单单元格未截断原始拉取允许的最大字节数 8 MiB
    /// </summary>
    public const int MaxRawCellBytes = 8 * 1024 * 1024;

    /// <summary>
    /// 流式数据导出每批读取与刷新的记录行数
    /// </summary>
    public const int ExportBatchSize = 1_000;

    /// <summary>
    /// 流式数据导出单次允许导出的总行数上限
    /// </summary>
    public const int MaxExportRows = 100_000;

    /// <summary>
    /// 数据导入每批参数化写入的记录行数
    /// </summary>
    public const int ImportBatchSize = 500;

    /// <summary>
    /// 数据导入预览推导返回的最大样本行数
    /// </summary>
    public const int MaxImportPreviewRows = 50;

    /// <summary>
    /// 数据同步按主键游标流式分块比对的单块行数
    /// </summary>
    public const int DataSyncChunkSize = 1_000;

    /// <summary>
    /// 数据同步单表保留的单元格差异样本行上限
    /// </summary>
    public const int MaxSyncDiffSamples = 200;

    /// <summary>
    /// 大型 SQL 文件流式执行允许的最大文件字节数 64 MiB
    /// </summary>
    public const long MaxSqlFileBytes = 64L * 1024 * 1024;

    /// <summary>
    /// 将请求的最大行数收敛到默认值与上限之间
    /// </summary>
    /// <param name="requested">请求的最大行数</param>
    /// <returns>生效的最大行数</returns>
    public static int ClampRows(int? requested) =>
        requested is null or <= 0 ? DefaultMaxRows : Math.Min(requested.Value, MaxRows);

    /// <summary>
    /// 将升级版工作台浏览或查询行数收敛到 50000 行硬上限以内
    /// </summary>
    /// <param name="requested">请求的行数上限</param>
    /// <param name="limitEnabled">是否启用限制记录开关</param>
    /// <param name="defaultRows">未指定时的默认行数</param>
    /// <returns>生效的行数上限</returns>
    public static int ClampBrowseRows(int? requested, bool limitEnabled = true, int defaultRows = 100)
    {
        if (!limitEnabled)
        {
            return MaxBrowseRows;
        }

        var fallback = defaultRows <= 0 ? DefaultPageSize : Math.Min(defaultRows, MaxBrowseRows);
        return requested is null or <= 0 ? fallback : Math.Min(requested.Value, MaxBrowseRows);
    }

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
