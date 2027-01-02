global using MistyBerry.AppSdk;
global using System.Text.Json;
global using System.Text.Json.Nodes;
global using static MistyBerry.Agent.Server.Wire;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 定义前端动态消息的编译期序列化契约
/// </summary>
[JsonSerializable(typeof(JsonNode))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(JsonArray))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class AgentJson : JsonSerializerContext;

/// <summary>
/// 统一解析请求字段和编码事件
/// </summary>
internal static class Wire
{
    /// <summary>
    /// 获取可排序的国际标准时间
    /// </summary>
    public static string Now => DateTime.UtcNow.ToString("O");

    /// <summary>
    /// 分配不依赖客户端的标识
    /// </summary>
    public static string NewId => Guid.NewGuid().ToString("N");

    /// <summary>
    /// 编码持久化文档与流消息
    /// </summary>
    /// <param name="value">消息节点</param>
    /// <returns>紧凑文本</returns>
    public static string Encode(JsonNode value) => JsonSerializer.Serialize(value, AgentJson.Default.JsonNode);

    /// <summary>
    /// 解码对象并拒绝空请求
    /// </summary>
    /// <param name="value">消息文本</param>
    /// <returns>对象节点</returns>
    public static JsonObject Decode(string value) =>
        JsonSerializer.Deserialize(value, AgentJson.Default.JsonObject) ?? throw new ArgumentException();

    /// <summary>
    /// 提取可选文本
    /// </summary>
    /// <param name="node">请求或文档</param>
    /// <param name="key">字段名</param>
    /// <param name="fallback">缺省值</param>
    /// <returns>字段文本</returns>
    public static string Str(this JsonNode node, string key, string fallback = "") => node[key]?.ToString() ?? fallback;

    /// <summary>
    /// 读取必需的非空字段
    /// </summary>
    /// <param name="node">请求或文档</param>
    /// <param name="key">字段名</param>
    /// <returns>通过检查的文本</returns>
    public static string Need(this JsonNode node, string key) =>
        !string.IsNullOrWhiteSpace(node.Str(key)) ? node.Str(key) : throw new ArgumentException(key);

    /// <summary>
    /// 读取可选整数
    /// </summary>
    /// <param name="node">请求或文档</param>
    /// <param name="key">字段名</param>
    /// <param name="fallback">缺省值</param>
    /// <returns>整数值</returns>
    public static int Num(this JsonNode node, string key, int fallback = 0) =>
        int.TryParse(node.Str(key), out var value) ? value : fallback;

    /// <summary>
    /// 读取布尔开关
    /// </summary>
    /// <param name="node">请求或文档</param>
    /// <param name="key">字段名</param>
    /// <returns>是否启用</returns>
    public static bool Flag(this JsonNode node, string key) => bool.TryParse(node.Str(key), out var flag) && flag;

    /// <summary>
    /// 构造文本列表
    /// </summary>
    /// <param name="items">字段集合</param>
    /// <returns>数组节点</returns>
    public static JsonArray Strings(params IEnumerable<string> items) =>
        new(items.Select(s => (JsonNode?)s).ToArray());

    /// <summary>
    /// 拒绝过期请求
    /// </summary>
    /// <param name="valid">版本或状态是否匹配</param>
    public static void Check(bool valid)
    {
        if (!valid)
        {
            throw new MistyBerrySdkException(409, "state_changed", "状态已变化, 请刷新后重试");
        }
    }
}

/// <summary>
/// 在私有数据库内串行提交文档和对应的会话事件
/// </summary>
internal sealed class Store : IDisposable
{
    /// <summary>
    /// 持有当前应用的唯一数据库连接
    /// </summary>
    private readonly SqliteConnection connection = (SqliteConnection)SqliteFactory.Instance.CreateConnection();

    /// <summary>
    /// 保护连接和复合写事务的互斥锁
    /// </summary>
    private readonly Lock gate = new();

    /// <summary>
    /// 初始化分账号存储并恢复异常退出的运行状态
    /// </summary>
    /// <param name="directory">应用私有目录</param>
    public Store(string directory)
    {
        Directory.CreateDirectory(directory);
        connection.ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "agent.db"), Pooling = false
        }.ToString();
        connection.Open();
        Execute("""
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS documents(
                owner TEXT, kind TEXT, id TEXT, body TEXT, PRIMARY KEY(owner,kind,id));
            CREATE TABLE IF NOT EXISTS session_events(
                owner TEXT, session TEXT, sequence INTEGER, body TEXT, PRIMARY KEY(owner,session,sequence));
            DELETE FROM documents WHERE kind='part' AND EXISTS(
                SELECT 1 FROM documents a WHERE a.kind='attachment' AND a.owner=documents.owner
                AND a.id=substr(documents.id,1,32) AND unixepoch(json_extract(a.body,'$.expiresAt'))<=unixepoch());
            DELETE FROM documents WHERE kind='attachment' AND unixepoch(json_extract(body,'$.expiresAt'))<=unixepoch();
            UPDATE documents SET body=json_set(body,'$.status','failed','$.reason','server_restarted','$.finishedAt',strftime('%Y-%m-%dT%H:%M:%fZ','now'))
                WHERE kind='operation' AND json_extract(body,'$.status')='running';
            UPDATE documents SET body=json_remove(body,'$.reference','$.summary','$.workspace','$.workspaceCreated')
                WHERE kind='operation' AND json_extract(body,'$.expiresAtMs')<=unixepoch('subsec')*1000;
            """);
        Atomic(() =>
        {
            foreach (var session in Execute("SELECT body FROM documents WHERE kind='session' AND json_extract(body,'$.status') IN ('running','waiting-approval')"))
            {
                session["status"] = "interrupted";
                session["pendingApproval"] = null;
                session["approvals"] = new JsonArray();
                session["lastError"] = "server_restarted";
                Append(session, "status", "interrupted");
            }
            return true;
        });
    }

    /// <summary>
    /// 交付时发现结果过期或工作区已失权, 清除短期字段并保留去重记录和终态
    /// </summary>
    /// <param name="owner">任务所属账号</param>
    /// <param name="id">已核实的逻辑任务号</param>
    internal void DiscardOperationResult(string owner, string id) =>
        Execute("""
            UPDATE documents SET body=json_remove(body,'$.reference','$.summary','$.workspace','$.workspaceCreated')
            WHERE owner=@p0 AND kind='operation' AND id=@p1
            """, owner, id);

    /// <summary>
    /// 执行参数化命令并读取首列中的文档
    /// </summary>
    /// <param name="sql">固定查询模板</param>
    /// <param name="values">按序号绑定的值</param>
    /// <returns>反序列化后的结果行</returns>
    private List<JsonObject> Execute(string sql, params object[] values)
    {
        lock (gate)
        {
            using (var command = connection.CreateCommand())
            {
                command.CommandText = sql;
                for (var i = 0; i < values.Length; i++)
                {
                    command.Parameters.AddWithValue($"@p{i}", values[i]);
                }
                var result = new List<JsonObject>();
                using (var rows = command.ExecuteReader())
                {
                    do
                    {
                        while (rows.Read())
                        {
                            if (rows.GetName(0) == "body")
                            {
                                result.Add(Decode(rows.GetString(0)));
                            }
                        }
                    } while (rows.NextResult());
                }
                return result;
            }
        }
    }

    /// <summary>
    /// 在独占写门控内原子更新多条记录
    /// </summary>
    /// <typeparam name="T">提交后的返回类型</typeparam>
    /// <param name="action">同步数据库操作</param>
    /// <returns>提交后的快照</returns>
    public T Atomic<T>(Func<T> action)
    {
        lock (gate)
        {
            Execute("BEGIN IMMEDIATE");
            try
            {
                var result = action();
                Execute("COMMIT");
                return result;
            }
            catch
            {
                Execute("ROLLBACK");
                throw;
            }
        }
    }

    /// <summary>
    /// 查找账号下的单个文档
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="kind">文档类别</param>
    /// <param name="id">文档标识</param>
    /// <returns>匹配的文档或空值</returns>
    public JsonObject? Find(string owner, string kind, string id) =>
        Execute("SELECT body FROM documents WHERE owner=@p0 AND kind=@p1 AND id=@p2", owner, kind, id).SingleOrDefault();

    /// <summary>
    /// 读取账号下指定类别的文档
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="kind">文档类别</param>
    /// <returns>按最后写入倒序排列的文档</returns>
    public List<JsonObject> List(string owner, string kind) =>
        Execute("SELECT body FROM documents WHERE owner=@p0 AND kind=@p1 ORDER BY rowid DESC", owner, kind);

    /// <summary>
    /// 写入或替换文档
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="kind">文档类别</param>
    /// <param name="id">文档标识</param>
    /// <param name="body">文档内容</param>
    /// <returns>写入的文档</returns>
    public JsonObject Save(string owner, string kind, string id, JsonObject body)
    {
        Execute("INSERT OR REPLACE INTO documents VALUES(@p0,@p1,@p2,@p3)", owner, kind, id, Encode(body));
        return body;
    }

    /// <summary>
    /// 移除账号下的指定文档
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="kind">文档类别</param>
    /// <param name="id">文档标识</param>
    public void Delete(string owner, string kind, string id) =>
        Execute("DELETE FROM documents WHERE owner=@p0 AND kind=@p1 AND id=@p2", owner, kind, id);

    /// <summary>
    /// 在会话事务中推进序号并追加事件
    /// </summary>
    /// <param name="session">会话快照</param>
    /// <param name="kind">事件类别</param>
    /// <param name="text">事件正文</param>
    /// <param name="tool">可选工具名</param>
    /// <param name="payload">可选交互元数据, 不含用户答案和原始 RPC</param>
    /// <returns>更新后的会话</returns>
    public JsonObject Append(JsonObject session, string kind, string text, string? tool = null, JsonObject? payload = null)
    {
        var id = session.Need("id");
        var owner = session.Need("ownerAccountId");
        var seq = session.Num("latestSequence") + 1;
        var type = payload?.Str("type");
        var terminal = kind == "error" || kind == "status" && text is "completed" or "interrupted" or "failed";
        var state = payload?.Str("status");
        var metadata = new JsonObject
        {
            ["schema"] = "mistyberry.turn.v1", ["engine"] = session.Str("engine"), ["turnId"] = session.Str("turnKey"),
            ["type"] = kind switch
            {
                _ when terminal => "turn.end",
                "user" => "turn.start",
                "assistant" => "message.delta",
                "thinking" => "reasoning.delta",
                "approval" => "permission.request",
                "tool" when type == "usage_update" => "usage",
                "tool" when type == "plan" => "plan",
                "tool" => "tool.update",
                _ => string.IsNullOrEmpty(type) ? "status" : type
            },
            ["terminal"] = terminal,
            ["status"] = terminal ? kind == "error" ? "failed" : text : state,
            ["operation"] = payload?["method"]?.DeepClone(),
            ["toolId"] = (payload?["itemId"] ?? payload?["toolCallId"])?.DeepClone()
        };
        var entry = new JsonObject
        {
            ["sessionId"] = id, ["sequence"] = seq, ["kind"] = kind, ["content"] = text,
            ["role"] = kind is "assistant" or "user" ? kind : null, ["toolName"] = tool,
            ["payload"] = payload?.DeepClone(), ["metadata"] = metadata, ["approvalId"] = payload?["approvalId"]?.DeepClone(), ["createdAt"] = Now
        };
        Execute("INSERT INTO session_events VALUES(@p0,@p1,@p2,@p3)", owner, id, seq, Encode(entry));
        session["latestSequence"] = seq;
        session["lastSequence"] = seq;
        session["updatedAt"] = Now;
        return Save(owner, "session", id, session);
    }

    /// <summary>
    /// 只读取用户选中的消息范围, 不扫描后续历史
    /// </summary>
    /// <param name="owner">当前账号</param>
    /// <param name="id">来源会话</param>
    /// <param name="first">起始序号</param>
    /// <param name="last">结束序号</param>
    /// <returns>有序事件</returns>
    public List<JsonObject> EventRange(string owner, string id, int first, int last) =>
        Execute("SELECT body FROM session_events WHERE owner=@p0 AND session=@p1 AND sequence BETWEEN @p2 AND @p3 ORDER BY sequence", owner, id, first, last);

    /// <summary>
    /// 按游标增量读取事件
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">会话标识</param>
    /// <param name="after">不含的起始序号</param>
    /// <returns>有序的历史记录</returns>
    public List<JsonObject> Events(string owner, string id, int after) =>
        Execute("SELECT body FROM session_events WHERE owner=@p0 AND session=@p1 AND sequence>@p2 ORDER BY sequence", owner, id, after);

    /// <summary>
    /// 关闭数据库连接
    /// </summary>
    public void Dispose() => connection.Dispose();
}
