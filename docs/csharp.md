# C# 编码与审阅规范

适用于内核、守护进程、SDK、独立应用、测试、工具和所有手写 C#。与 [AGENT.md](../AGENT.md) 同时生效。仓库特意采用比 [C# XML 文档编译器检查](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/xmldoc/) 更严格的规则，让审阅人可以从声明读出职责和限制。

## 注释是代码的一部分

1. **全量覆盖。** 所有手写声明均须注释，覆盖 `public`、`protected`、`internal`、`private`、组合访问级别、文件局部类型与默认可见性。包括类型、嵌套类型、记录、委托、枚举及成员、构造函数、方法、运算符、属性、索引器、事件、字段、常量、测试类及测试方法。每个手写 `partial` 声明单独说明本部分职责。禁止把手写文件标为自动生成。
2. **格式固定。** 使用 `///`。`<summary>` 起始标签、单行中文正文、结束标签严格各占一行。完整注释放在所有特性之前。其余顶层标签各占一行。正文使用英文半角标点，末尾不加句号。不得仅写 `<inheritdoc/>`、复述英文标识符或复制无关说明。
3. **契约完整。** 每个参数（含主构造函数、位置记录、索引器参数）提供同名 `<param>`，每个泛型参数提供 `<typeparam>`。方法、委托及运算符的非 `void` 返回值均提供 `<returns>`，包括 `Task`、`ValueTask` 和测试异步方法。说明空值、单位、边界与取消语义。对外异常说明使用 `<exception>`，需补充约束时使用单行 `<remarks>`。
4. **能据此审阅。** 字段指出持有者和生命周期，常量写明单位与限制原因，写操作指出影响范围、事务边界和重复执行结果。权限、并发、隐私与迁移代码说明为何需要相应检查。测试说明前提、动作与预期。内部复杂分支用中文行注释解释原因，不能替代声明文档。
5. **同步维护。** 参数、默认值、权限、失败语义或行为改变时同一个补丁更新注释和测试。审阅人对照实现逐项核验。脚本仅能覆盖部分语法形态，不能证明中文内容准确。生成物应修改模板或生成源，禁止手工覆盖生成结果。

## 示例

两个片段分别放入实现文件和 xUnit 测试文件。批量上限仅作示例。私有字段说明数据归属，公开方法说明异常和返回值，测试从调用方视角验证约束。

```csharp
using System;
using System.Collections.Generic;

namespace MistyBerry.Examples;

/// <summary>
/// 按有界批次读取待写记录
/// </summary>
public sealed class Batch
{
    /// <summary>
    /// 限制单次扫描记录数, 避免长时间占用写入队列
    /// </summary>
    private const int BatchLimit = 128;

    /// <summary>
    /// 当前读取器允许的记录数上限, 创建后保持不变
    /// </summary>
    private readonly int _limit;

    /// <summary>
    /// 创建批次读取器, 将上限固定到当前实例
    /// </summary>
    /// <param name="limit">单批最大记录数, 必须大于零且不超过系统上限</param>
    /// <exception cref="ArgumentOutOfRangeException">上限超出允许范围时抛出</exception>
    public Batch(int limit = BatchLimit)
    {
        if (limit is < 1 or > BatchLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        _limit = limit;
    }

    /// <summary>
    /// 读取合法批次的首项, 不改变原有顺序
    /// </summary>
    /// <typeparam name="T">待写记录类型</typeparam>
    /// <param name="batch">调用方持有的批次快照</param>
    /// <returns>批次中的第一条记录</returns>
    /// <exception cref="ArgumentNullException">批次为 null 时抛出</exception>
    /// <exception cref="ArgumentException">批次为空或超出批量上限时抛出</exception>
    public T FirstRecord<T>(IReadOnlyList<T> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Count == 0 || batch.Count > _limit)
        {
            throw new ArgumentException("invalid_batch_size", nameof(batch));
        }

        return batch[0];
    }
}
```

```csharp
using System;
using Xunit;

namespace MistyBerry.Examples;

/// <summary>
/// 验证批次首项读取规则
/// </summary>
public sealed class BatchTests
{
    /// <summary>
    /// 验证空批次会被拒绝, 防止用默认值代替缺失记录
    /// </summary>
    [Fact]
    public void EmptyBatchIsRejected()
    {
        var reader = new Batch();
        Assert.Throws<ArgumentException>(() => reader.FirstRecord(Array.Empty<int>()));
    }
}
```

私有实现通过其所属类型的公开行为测试，禁止仅为测试放宽生产访问级别。

## 代码布局与扩展

- 使用文件级命名空间。遵循 [.editorconfig](../.editorconfig) 和 [Rider 共享配置](../MistyBerry.slnx.DotSettings)，C# 缩进 4 个空格。所有 `if`、`else`、`for`、`foreach`、`while`、`do`、`using`、`lock`、`fixed` 执行体必须使用显式 `{}`，单条语句同样适用。`using var` 资源声明的释放范围必须清晰。
- 类型、方法和公开成员采用 PascalCase，局部变量和参数采用 camelCase。异步方法按现有契约使用 `Async` 后缀并传递取消令牌。异步释放资源用 `await using`。不得吞掉取消或把失败转成假成功。
- 新增内核功能优先放入 `Contracts/<Feature>Contracts.cs`、`SystemTools/<Feature>Endpoints.cs` 或 `Core/` 和 `Migrations/<Db>/`。保持 `KernelJsonContext`、`CoreApi` 为 `partial`，新增 DTO 注册 `[JsonSerializable]`，覆盖实际使用的容器类型。JSON、路由和 MCP 均不得依赖运行时反射发现。
- 以 [Directory.Build.props](../Directory.Build.props) 的可空分析、文档输出、锁文件和警告即错误为基线。禁止以覆盖属性、批量 `NoWarn`、跳过目录或删除测试消除失败。Native AOT 限制参阅 [Microsoft 指南](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/native-aot)。

## 审阅清单

- [ ] 每个改动声明的注释与行为一致，特性位置、标点、泛型参数及返回标签正确。
- [ ] 失败与取消时权限、事务、资源释放和审计记录仍符合约定。涉及敏感信息的注释与测试只使用虚构数据。
- [ ] 对照[数据访问规范](database.md)和[依赖方向](architecture.md)复核调用链，增加成功、拒绝和边界测试。
- [ ] 执行[三项 Roslyn 门禁及补充检查](testing.md)，记录扫描根、文件数、失败位置和构建结果。
