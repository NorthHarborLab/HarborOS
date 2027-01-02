using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MistyBerry.CSharpGuard;

/// <summary>
/// 提供 MistyBerry 原生 Roslyn 静态门禁检查器, 覆盖 XML 注释完整性, 显式花括号风格与 Native AOT 架构边界
/// </summary>
internal static class Program
{
    /// <summary>
    /// 匹配跳过扫描的设计器生成文件
    /// </summary>
    private static readonly Regex SkipPathPattern = new(
        @"\.Designer\.cs$|\.g\.cs$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// 匹配禁止在 MistyBerry.Sqlite 之外直接实例化的底层数据库类型
    /// </summary>
    private static readonly Regex RawSqliteTypePattern = new(
        @"(?:^|\.)(SqliteConnection|SqliteCommand)$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// 匹配禁止在 Native AOT 基座与 SDK 中调用的动态程序集加载或反射激活入口
    /// </summary>
    private static readonly Regex ForbiddenReflectionCallPattern = new(
        @"(?:^|\.)(Assembly\.Load(?:From|File|Bytes)?|Activator\.CreateInstance|AddControllers(?:WithViews)?)(?:<[^>]+>)?$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// 解析守卫模式与可选扫描根目录并执行对应 Roslyn 检查
    /// </summary>
    /// <param name="args">命令行参数: mode [--roots dir1 dir2 ...]</param>
    /// <returns>零表示全部通过, 非零表示存在违规或参数错误</returns>
    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Usage: mistyberry-csharp-guard <xml-comments|style|aot-boundary> [--roots <dir>...]");
            return 2;
        }

        var mode = args[0];
        var customRoots = new List<string>();
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] is "--roots" or "-Roots")
            {
                for (var j = i + 1; j < args.Length && !args[j].StartsWith('-'); j++)
                {
                    customRoots.Add(args[j]);
                    i = j;
                }
            }
            else if (!args[i].StartsWith('-'))
            {
                customRoots.Add(args[i]);
            }
            else
            {
                Console.Error.WriteLine($"Unknown option: {args[i]}");
                return 2;
            }
        }

        var repositoryRoot = FindRepositoryRoot();
        return mode switch
        {
            "xml-comments" => RunXmlComments(repositoryRoot, customRoots.Count > 0 ? customRoots : ["kernel", "sdk", "tests"]),
            "style" => RunStyle(repositoryRoot, customRoots.Count > 0 ? customRoots : ["kernel", "sdk", "tests"]),
            "aot-boundary" => RunAotBoundary(repositoryRoot, customRoots.Count > 0 ? customRoots : ["kernel", "sdk"]),
            _ => UnknownMode(mode),
        };
    }

    /// <summary>
    /// 输出未知模式错误并返回退出码 2
    /// </summary>
    /// <param name="mode">未知模式名称</param>
    /// <returns>退出码 2</returns>
    private static int UnknownMode(string mode)
    {
        Console.Error.WriteLine($"Unknown guard mode: {mode}");
        return 2;
    }

    /// <summary>
    /// 定位包含 MistyBerry.slnx 的仓库根目录
    /// </summary>
    /// <returns>仓库根目录绝对路径</returns>
    private static string FindRepositoryRoot()
    {
        var current = Directory.GetCurrentDirectory();
        if (File.Exists(Path.Combine(current, "MistyBerry.slnx")))
        {
            return current;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MistyBerry.slnx")))
            {
                return dir.FullName;
            }
        }

        return current;
    }

    /// <summary>
    /// 枚举指定根目录下的全部手写 C# 源码文件, 跳过构建输出和依赖目录
    /// </summary>
    /// <param name="repositoryRoot">仓库根目录</param>
    /// <param name="scanRoots">待扫描根目录列表</param>
    /// <returns>按路径排序的绝对文件路径序列</returns>
    private static IEnumerable<string> EnumerateSourceFiles(
        string repositoryRoot,
        IReadOnlyList<string> scanRoots)
    {
        var results = new List<string>();
        foreach (var scanRoot in scanRoots)
        {
            var absRoot = Path.IsPathRooted(scanRoot)
                ? scanRoot
                : Path.Combine(repositoryRoot, scanRoot);
            if (!Directory.Exists(absRoot))
            {
                throw new DirectoryNotFoundException($"Scan root does not exist: {scanRoot}");
            }

            foreach (var file in Directory.EnumerateFiles(absRoot, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(repositoryRoot, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.Ordinal) ||
                    rel.Contains("/obj/", StringComparison.Ordinal) ||
                    rel.Contains("/node_modules/", StringComparison.Ordinal) ||
                    rel.StartsWith(".artifacts/", StringComparison.Ordinal) ||
                    rel.StartsWith("bin/", StringComparison.Ordinal) ||
                    rel.StartsWith("obj/", StringComparison.Ordinal) ||
                    SkipPathPattern.IsMatch(rel))
                {
                    continue;
                }

                results.Add(file);
            }
        }

        results.Sort(StringComparer.Ordinal);
        return results;
    }

    /// <summary>
    /// 判断源码头部是否带有自动生成标记
    /// </summary>
    /// <param name="source">源码文本</param>
    /// <returns>为生成文件时返回 true</returns>
    private static bool IsAutoGenerated(string source)
    {
        var length = Math.Min(500, source.Length);
        return source.AsSpan(0, length).Contains("<auto-generated".AsSpan(), StringComparison.Ordinal);
    }

    /// <summary>
    /// 判断语法节点是否属于强制要求 XML 文档注释的声明
    /// </summary>
    /// <param name="node">待检查语法节点</param>
    /// <returns>需要检查时返回 true</returns>
    private static bool IsTrackedDeclaration(SyntaxNode node) =>
        node is BaseTypeDeclarationSyntax
            or DelegateDeclarationSyntax
            or BaseMethodDeclarationSyntax
            or PropertyDeclarationSyntax
            or IndexerDeclarationSyntax
            or EventDeclarationSyntax
            or EventFieldDeclarationSyntax
            or FieldDeclarationSyntax
            or EnumMemberDeclarationSyntax;

    /// <summary>
    /// 提取语法声明节点的可读名称
    /// </summary>
    /// <param name="node">声明节点</param>
    /// <returns>声明标识符文本</returns>
    private static string GetDeclarationName(SyntaxNode node) =>
        node switch
        {
            BaseTypeDeclarationSyntax t => t.Identifier.ValueText,
            DelegateDeclarationSyntax d => d.Identifier.ValueText,
            MethodDeclarationSyntax m => m.Identifier.ValueText,
            ConstructorDeclarationSyntax c => c.Identifier.ValueText,
            DestructorDeclarationSyntax dt => dt.Identifier.ValueText,
            PropertyDeclarationSyntax p => p.Identifier.ValueText,
            EventDeclarationSyntax e => e.Identifier.ValueText,
            EnumMemberDeclarationSyntax em => em.Identifier.ValueText,
            IndexerDeclarationSyntax => "Indexer",
            OperatorDeclarationSyntax o => "Operator" + o.OperatorToken.ValueText,
            ConversionOperatorDeclarationSyntax co => "Conversion" + co.Type,
            FieldDeclarationSyntax f => string.Join("And", f.Declaration.Variables.Select(v => v.Identifier.ValueText)),
            EventFieldDeclarationSyntax ef => string.Join("And", ef.Declaration.Variables.Select(v => v.Identifier.ValueText)),
            _ => node.Kind().ToString(),
        };

    /// <summary>
    /// 执行全量 C# 声明的三行中文 summary 与参数返回值 XML 注释校验
    /// </summary>
    /// <param name="repositoryRoot">仓库根目录</param>
    /// <param name="scanRoots">扫描目录</param>
    /// <returns>退出码</returns>
    private static int RunXmlComments(string repositoryRoot, IReadOnlyList<string> scanRoots)
    {
        var files = EnumerateSourceFiles(repositoryRoot, scanRoots).ToList();
        var violations = new List<string>();
        var checkedFiles = 0;
        var checkedDeclarations = 0;

        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            if (IsAutoGenerated(source))
            {
                continue;
            }

            checkedFiles++;
            var rel = Path.GetRelativePath(repositoryRoot, file).Replace('\\', '/');
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();

            foreach (var node in root.DescendantNodes())
            {
                if (!IsTrackedDeclaration(node))
                {
                    continue;
                }

                checkedDeclarations++;
                var existingDoc = string.Empty;
                foreach (var trivia in node.GetLeadingTrivia())
                {
                    if (trivia.HasStructure && trivia.GetStructure() is DocumentationCommentTriviaSyntax)
                    {
                        existingDoc = trivia.ToFullString();
                        break;
                    }
                }

                var missing = new List<string>();
                var summaryMatch = Regex.Match(
                    existingDoc,
                    @"(?ms)/// <summary>\r?\n\s*/// (?<body>[^\r\n]+)\r?\n\s*/// </summary>");
                if (!summaryMatch.Success || !Regex.IsMatch(summaryMatch.Groups["body"].Value, @"[\u4e00-\u9fff]"))
                {
                    missing.Add("summary");
                }

                var paramList = node switch
                {
                    BaseMethodDeclarationSyntax m => m.ParameterList,
                    TypeDeclarationSyntax t => t.ParameterList,
                    DelegateDeclarationSyntax d => d.ParameterList,
                    _ => null,
                };
                if (paramList is not null)
                {
                    foreach (var p in paramList.Parameters)
                    {
                        var pName = p.Identifier.ValueText;
                        if (!Regex.IsMatch(existingDoc, @"<param\s+name=""" + Regex.Escape(pName) + @""">"))
                        {
                            missing.Add($"param:{pName}");
                        }
                    }
                }
                else if (node is IndexerDeclarationSyntax idx)
                {
                    foreach (var p in idx.ParameterList.Parameters)
                    {
                        var pName = p.Identifier.ValueText;
                        if (!Regex.IsMatch(existingDoc, @"<param\s+name=""" + Regex.Escape(pName) + @""">"))
                        {
                            missing.Add($"param:{pName}");
                        }
                    }
                }

                var typeParamList = node switch
                {
                    MethodDeclarationSyntax m => m.TypeParameterList,
                    TypeDeclarationSyntax t => t.TypeParameterList,
                    DelegateDeclarationSyntax d => d.TypeParameterList,
                    _ => null,
                };
                if (typeParamList is not null)
                {
                    foreach (var tp in typeParamList.Parameters)
                    {
                        var tpName = tp.Identifier.ValueText;
                        if (!Regex.IsMatch(existingDoc, @"<typeparam\s+name=""" + Regex.Escape(tpName) + @""">"))
                        {
                            missing.Add($"typeparam:{tpName}");
                        }
                    }
                }

                var returnType = node switch
                {
                    MethodDeclarationSyntax m => m.ReturnType.ToString(),
                    DelegateDeclarationSyntax d => d.ReturnType.ToString(),
                    OperatorDeclarationSyntax o => o.ReturnType.ToString(),
                    ConversionOperatorDeclarationSyntax co => co.Type.ToString(),
                    _ => null,
                };
                if (returnType is not null && returnType != "void" && !existingDoc.Contains("<returns>", StringComparison.Ordinal))
                {
                    missing.Add("returns");
                }

                if (missing.Count > 0)
                {
                    var line = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    violations.Add($"{rel}:{line}: {node.Kind()} {GetDeclarationName(node)} missing {string.Join(",", missing)}");
                }
            }
        }

        if (violations.Count > 0)
        {
            foreach (var v in violations)
            {
                Console.WriteLine(v);
            }

            Console.Error.WriteLine($"C# XML comment verification failed: {violations.Count} declaration(s) are incomplete");
            return 1;
        }

        Console.WriteLine($"C# XML comment verification passed: files={checkedFiles}, declarations={checkedDeclarations}");
        return 0;
    }

    /// <summary>
    /// 执行控制流显式花括号与 XML 文档标签行格式校验
    /// </summary>
    /// <param name="repositoryRoot">仓库根目录</param>
    /// <param name="scanRoots">扫描目录</param>
    /// <returns>退出码</returns>
    private static int RunStyle(string repositoryRoot, IReadOnlyList<string> scanRoots)
    {
        var files = EnumerateSourceFiles(repositoryRoot, scanRoots).ToList();
        var violations = new List<string>();
        var checkedFiles = 0;
        var checkedComments = 0;
        var checkedBodies = 0;

        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            if (IsAutoGenerated(source))
            {
                continue;
            }

            checkedFiles++;
            var rel = Path.GetRelativePath(repositoryRoot, file).Replace('\\', '/');
            var tree = CSharpSyntaxTree.ParseText(source);
            var root = tree.GetRoot();
            var lines = tree.GetText().Lines;

            foreach (var node in root.DescendantNodes())
            {
                StatementSyntax? body = node switch
                {
                    IfStatementSyntax s => s.Statement,
                    ForStatementSyntax s => s.Statement,
                    ForEachStatementSyntax s => s.Statement,
                    ForEachVariableStatementSyntax s => s.Statement,
                    WhileStatementSyntax s => s.Statement,
                    DoStatementSyntax s => s.Statement,
                    UsingStatementSyntax s => s.Statement,
                    LockStatementSyntax s => s.Statement,
                    FixedStatementSyntax s => s.Statement,
                    ElseClauseSyntax s when s.Statement is not IfStatementSyntax => s.Statement,
                    _ => null,
                };
                if (body is null)
                {
                    continue;
                }

                checkedBodies++;
                if (body is not BlockSyntax)
                {
                    var line = lines.GetLineFromPosition(node.SpanStart).LineNumber + 1;
                    violations.Add($"{rel}:{line}: {node.Kind()} requires a braced body");
                }
            }

            foreach (var trivia in root.DescendantTrivia())
            {
                if (!trivia.HasStructure || trivia.GetStructure() is not DocumentationCommentTriviaSyntax doc)
                {
                    continue;
                }

                checkedComments++;
                SyntaxNode? owner = trivia.Token.Parent;
                while (owner is not null && owner is not MemberDeclarationSyntax)
                {
                    owner = owner.Parent;
                }

                var docLine = lines.GetLineFromPosition(trivia.SpanStart).LineNumber + 1;
                if (owner is null || trivia.SpanStart > owner.SpanStart)
                {
                    violations.Add($"{rel}:{docLine}: XML documentation must precede declaration attributes");
                }

                var paramNames = new HashSet<string>(StringComparer.Ordinal);
                var typeParamNames = new HashSet<string>(StringComparer.Ordinal);
                var paramList = owner switch
                {
                    BaseMethodDeclarationSyntax m => m.ParameterList,
                    TypeDeclarationSyntax t => t.ParameterList,
                    DelegateDeclarationSyntax d => d.ParameterList,
                    _ => null,
                };
                if (paramList is not null)
                {
                    foreach (var p in paramList.Parameters)
                    {
                        paramNames.Add(p.Identifier.ValueText);
                    }
                }
                else if (owner is IndexerDeclarationSyntax idx)
                {
                    foreach (var p in idx.ParameterList.Parameters)
                    {
                        paramNames.Add(p.Identifier.ValueText);
                    }
                }

                var typeParamList = owner switch
                {
                    MethodDeclarationSyntax m => m.TypeParameterList,
                    TypeDeclarationSyntax t => t.TypeParameterList,
                    DelegateDeclarationSyntax d => d.TypeParameterList,
                    _ => null,
                };
                if (typeParamList is not null)
                {
                    foreach (var tp in typeParamList.Parameters)
                    {
                        typeParamNames.Add(tp.Identifier.ValueText);
                    }
                }

                var seenTags = new HashSet<string>(StringComparer.Ordinal);
                var prevEndLine = -1;
                foreach (var elem in doc.Content)
                {
                    if (elem is not XmlElementSyntax && elem is not XmlEmptyElementSyntax)
                    {
                        continue;
                    }

                    var startLine = lines.GetLineFromPosition(elem.SpanStart).LineNumber;
                    var endLine = lines.GetLineFromPosition(elem.Span.End - 1).LineNumber;
                    if (startLine <= prevEndLine)
                    {
                        violations.Add($"{rel}:{startLine + 1}: XML documentation elements must occupy separate lines");
                    }

                    prevEndLine = endLine;
                    var (tagName, attrs) = elem switch
                    {
                        XmlElementSyntax xe => (xe.StartTag.Name.LocalName.ValueText, xe.StartTag.Attributes),
                        XmlEmptyElementSyntax ee => (ee.Name.LocalName.ValueText, ee.Attributes),
                        _ => (string.Empty, default),
                    };
                    var paramName = string.Empty;
                    foreach (var attr in attrs)
                    {
                        if (attr is XmlNameAttributeSyntax nameAttr)
                        {
                            paramName = nameAttr.Identifier.Identifier.ValueText;
                        }
                    }

                    if (tagName is "param" or "typeparam" or "summary" or "returns" or "value" &&
                        !seenTags.Add($"{tagName}:{paramName}"))
                    {
                        violations.Add($"{rel}:{startLine + 1}: duplicate XML documentation tag {tagName}:{paramName}");
                    }

                    if ((tagName == "param" && !paramNames.Contains(paramName)) ||
                        (tagName == "typeparam" && !typeParamNames.Contains(paramName)))
                    {
                        violations.Add($"{rel}:{startLine + 1}: XML documentation references undeclared {tagName}:{paramName}");
                    }

                    if (tagName is "summary" or "param" or "typeparam" or "returns" &&
                        (elem is not XmlElementSyntax description ||
                         !description.DescendantNodes().OfType<XmlTextSyntax>()
                             .Any(part => Regex.IsMatch(part.ToString(), @"[\u4e00-\u9fff]"))))
                    {
                        violations.Add($"{rel}:{startLine + 1}: Chinese explanation required for {tagName}:{paramName}");
                    }

                    if (elem is XmlElementSyntax element)
                    {
                        // 仅校验说明正文, 保留代码示例和 URL 等技术内容
                        var text = string.Concat(element.Content.OfType<XmlTextSyntax>()
                            .SelectMany(part => part.TextTokens).Select(token => token.ValueText)).Trim();
                        if (Regex.IsMatch(text, @"[，。；：？！、（）“”‘’【】《》…—]|(?<!\.)\.$"))
                        {
                            violations.Add($"{rel}:{startLine + 1}: use half-width punctuation without a final period in {tagName}");
                        }
                    }

                    if (elem is XmlElementSyntax && tagName == "summary")
                    {
                        var startText = lines[startLine].ToString().Trim();
                        var endText = lines[endLine].ToString().Trim();
                        if (endLine != startLine + 2 || startText != "/// <summary>" || endText != "/// </summary>")
                        {
                            violations.Add($"{rel}:{startLine + 1}: summary must use separate opening, body and closing lines");
                        }
                    }
                }
            }
        }

        if (violations.Count > 0)
        {
            foreach (var v in violations)
            {
                Console.WriteLine(v);
            }

            Console.Error.WriteLine($"C# style verification failed: {violations.Count} violation(s)");
            return 1;
        }

        Console.WriteLine($"C# style verification passed: files={checkedFiles}, comments={checkedComments}, bodies={checkedBodies}");
        return 0;
    }

    /// <summary>
    /// 执行 Native AOT 架构边界与 SQLite 写门控封装校验
    /// </summary>
    /// <param name="repositoryRoot">仓库根目录</param>
    /// <param name="scanRoots">扫描目录</param>
    /// <returns>退出码</returns>
    private static int RunAotBoundary(string repositoryRoot, IReadOnlyList<string> scanRoots)
    {
        var files = EnumerateSourceFiles(repositoryRoot, scanRoots).ToList();
        var violations = new List<string>();
        var checkedFiles = 0;

        foreach (var file in files)
        {
            var rel = Path.GetRelativePath(repositoryRoot, file).Replace('\\', '/');
            checkedFiles++;
            var isSqliteFoundation = rel.StartsWith("kernel/MistyBerry.Sqlite/", StringComparison.Ordinal);
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file));
            var root = tree.GetRoot();
            var lines = tree.GetText().Lines;

            foreach (var node in root.DescendantNodes())
            {
                if (node is UsingDirectiveSyntax u && u.Name is not null)
                {
                    var ns = u.Name.ToString();
                    if (ns.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                        ns.StartsWith("Quartz", StringComparison.Ordinal) ||
                        ns.StartsWith("Microsoft.AspNetCore.Mvc", StringComparison.Ordinal))
                    {
                        var line = lines.GetLineFromPosition(node.SpanStart).LineNumber + 1;
                        violations.Add($"{rel}:{line}: Forbidden non-AOT namespace '{ns}' in kernel/sdk");
                    }
                }
                else if (node is ClassDeclarationSyntax cls && cls.BaseList is not null)
                {
                    foreach (var bt in cls.BaseList.Types)
                    {
                        var baseName = bt.Type.ToString();
                        if (baseName is "ControllerBase" or "Controller")
                        {
                            var line = lines.GetLineFromPosition(bt.SpanStart).LineNumber + 1;
                            violations.Add($"{rel}:{line}: MVC ControllerBase is forbidden; use Minimal APIs for Native AOT");
                        }
                    }
                }
                else if (node is InvocationExpressionSyntax inv)
                {
                    var expr = inv.Expression.ToString();
                    if (ForbiddenReflectionCallPattern.IsMatch(expr))
                    {
                        var line = lines.GetLineFromPosition(node.SpanStart).LineNumber + 1;
                        violations.Add($"{rel}:{line}: Forbidden dynamic reflection/MVC call '{expr}' in Native AOT codebase");
                    }
                }
                else if (!isSqliteFoundation && node is ObjectCreationExpressionSyntax obj)
                {
                    if (RawSqliteTypePattern.IsMatch(obj.Type.ToString()))
                    {
                        var line = lines.GetLineFromPosition(node.SpanStart).LineNumber + 1;
                        violations.Add($"{rel}:{line}: Direct SqliteConnection/SqliteCommand instantiation is restricted to kernel/MistyBerry.Sqlite; use SqliteDatabase write gate");
                    }
                }
            }
        }

        if (violations.Count > 0)
        {
            foreach (var v in violations)
            {
                Console.WriteLine(v);
            }

            Console.Error.WriteLine($"Native AOT & SQLite boundary verification failed: {violations.Count} violation(s)");
            return 1;
        }

        Console.WriteLine($"Native AOT & SQLite boundary passed: files={checkedFiles}, 0 violations");
        return 0;
    }
}
