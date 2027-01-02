namespace MistyBerry.DataStudio;

/// <summary>
/// 定义单个目标数据库引擎的数据工作台驱动抽象, 业务服务只依赖该接口而不引用具体驱动类
/// </summary>
public interface IDataStudioDriver
{
    /// <summary>
    /// 获取驱动负责的规范化引擎标识
    /// </summary>
    string Engine { get; }

    /// <summary>
    /// 建立连接并执行轻量探测以返回服务端版本与往返耗时, 连接失败返回 Reachable 为 false 而不抛出
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>连通性测试结果</returns>
    Task<DataStudioTestResult> TestAsync(DataStudioConnectionSettings settings, CancellationToken cancellationToken);

    /// <summary>
    /// 列出可见 schema 与 table, view, index, function, trigger 等对象
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="schema">可选 schema 过滤, 为空时返回全部用户 schema</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>schema 列表与对象树</returns>
    Task<DataStudioObjectList> ListObjectsAsync(
        DataStudioConnectionSettings settings,
        string? schema,
        CancellationToken cancellationToken);

    /// <summary>
    /// 读取单表列信息, 主键, 索引与建表 DDL
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="schema">可选 schema</param>
    /// <param name="table">表名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>表结构描述</returns>
    Task<DataStudioTableDescription> DescribeTableAsync(
        DataStudioConnectionSettings settings,
        string? schema,
        string table,
        CancellationToken cancellationToken);

    /// <summary>
    /// 按方言转义标识符并参数化过滤值分页读取单表数据与总行数
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="request">分页, 排序与过滤请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>当前页数据与总行数</returns>
    Task<DataStudioTablePage> BrowseTableAsync(
        DataStudioConnectionSettings settings,
        DataStudioBrowseRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// 按语句切分执行用户 SQL, 只读连接启用引擎保护
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="request">SQL 文本, 行数与超时限制</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>逐条语句结果集</returns>
    Task<DataStudioExecutionResult> ExecuteAsync(
        DataStudioConnectionSettings settings,
        DataStudioExecuteRequest request,
        CancellationToken cancellationToken);
}
