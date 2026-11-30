using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>为 RevGame Skill 创建可查询的实时源码索引。只读 C# 文件，扫描不会启动 Unity。</summary>
internal static class CodeSearch
{
    /// <summary>代码索引可读取的两个项目自有源码目录。</summary>
    private static readonly string[] Scopes = { "GameScripts", "Editor/RevGame" };

    /// <summary>某条源码声明的地址与所属类型。</summary>
    /// <param name="Name">原始标识符或静态注册的工具名。</param>
    /// <param name="Kind">声明种类，工具注册为 action。</param>
    /// <param name="Owner">所在类型，partial 声明会有多个地址。</param>
    /// <param name="Path">从 Unity Assets 开始的相对路径。</param>
    /// <param name="Line">可直接打开源文件的物理行号，从一开始。</param>
    private sealed record Entry(string Name, string Kind, string Owner, string Path, int Line);

    /// <summary>执行符号搜索、完整索引或目录清单。无参数仍由 Program 执行原规范检查。</summary>
    internal static void Run(string[] args, string[][] symbols)
    {
        string command = args[0];
        bool search = command == "search";
        if (command is not ("search" or "index" or "folders") || args.Length < (search ? 3 : 2)
            || args.Length > (search ? 5 : 3))
        {
            Console.Error.WriteLine("用法：search <RevGame根> <关键词> [Assets下的范围] [上限]；index|folders <RevGame根> [范围]");
            Environment.ExitCode = 2;
            return;
        }
        string root = Path.GetFullPath(args[1]);
        string assets = Path.Combine(root, "RevGame_Client", "UnityProject", "RevGame.Unity", "Assets");
        string scope = args.ElementAtOrDefault(search ? 3 : 2)?.Replace('\\', '/') ?? "GameScripts";
        string location = Path.GetFullPath(Path.Combine(assets, scope));
        string relative = Path.GetRelativePath(assets, location).Replace('\\', '/');
        if (!Scopes.Any(x => relative == x || relative.StartsWith(x + '/', StringComparison.Ordinal)) || !Directory.Exists(location))
        {
            Console.Error.WriteLine("范围需要位于 Assets/GameScripts 或 Assets/Editor/RevGame 中。");
            Environment.ExitCode = 2;
            return;
        }
        string[] files = Directory.GetFiles(location, "*.cs", SearchOption.AllDirectories);
        if (command == "folders")
        {
            var folders = files.GroupBy(file => Path.GetDirectoryName(Path.GetRelativePath(assets, file))!.Replace('\\', '/'))
                .OrderBy(group => group.Key, StringComparer.Ordinal);
            foreach (var folder in folders)
            {
                Console.WriteLine($"{folder.Key}\t{folder.Count()}");
            }
            return;
        }
        string query = search ? args[2].Trim() : string.Empty;
        int limit = 60;
        if (search && (query.Length == 0 || (args.Length == 5 && (!int.TryParse(args[4], out limit) || limit < 1))))
        {
            Console.Error.WriteLine("关键词不能为空，上限需为正整数。");
            Environment.ExitCode = 2;
            return;
        }
        var matches = files.SelectMany(file => ReadFile(file, assets, symbols))
            .Distinct()
            .Where(row => !search || Contains(row.Name, query) || Contains(row.Owner, query) || Contains(row.Path, query))
            .OrderBy(row => search && string.Equals(row.Name, query, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(row => row.Path, StringComparer.Ordinal).ThenBy(row => row.Line).ThenBy(row => row.Name, StringComparer.Ordinal);
        if (search)
        {
            foreach (Entry entry in matches.Take(limit))
            {
                Console.WriteLine($"{entry.Path}:{entry.Line}\t{entry.Kind}\t{entry.Owner}\t{entry.Name}");
            }
        }
        else
        {
            foreach (Entry entry in matches)
            {
                Console.WriteLine(JsonSerializer.Serialize(entry));
            }
        }
    }

    /// <summary>支持不区分大小写的源码搜索，也可传入中文 GM 完整名。</summary>
    private static bool Contains(string value, string query)
    {
        return value.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>借用 RevPolicy 已维护的编译符号组合，获取 Editor、安卓、WebGL 条件下的实际声明。</summary>
    private static IEnumerable<Entry> ReadFile(string file, string assets, string[][] symbols)
    {
        string path = Path.GetRelativePath(assets, file).Replace('\\', '/');
        // 只有程序集属性或条件声明的文件也可通过文件名找到。
        yield return new Entry(Path.GetFileName(file), "file", string.Empty, path, 1);
        string content = File.ReadAllText(file);
        foreach (string[] defines in symbols)
        {
            var tree = CSharpSyntaxTree.ParseText(content, new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: defines));
            foreach (SyntaxNode node in tree.GetRoot().DescendantNodes())
            {
                var declaration = Describe(node);
                if (declaration.Name.Length == 0)
                {
                    continue;
                }
                string owner = string.Join(".", node.Ancestors().OfType<TypeDeclarationSyntax>().Reverse().Select(x => x.Identifier.ValueText));
                int line = tree.GetLineSpan(node.Span).StartLinePosition.Line + 1;
                yield return new Entry(declaration.Name, declaration.Kind, owner, path, line);
            }
        }
    }

    /// <summary>只记录定义和静态工具注册。引用关系由调用方使用 rg 或 IDE 查找。</summary>
    private static (string Name, string Kind) Describe(SyntaxNode node)
    {
        return node switch
        {
            BaseTypeDeclarationSyntax type => (type.Identifier.ValueText, "type"),
            DelegateDeclarationSyntax type => (type.Identifier.ValueText, "delegate"),
            MethodDeclarationSyntax method => (method.Identifier.ValueText, "method"),
            ConstructorDeclarationSyntax ctor => (ctor.Identifier.ValueText, "constructor"),
            PropertyDeclarationSyntax property => (property.Identifier.ValueText, "property"),
            EventDeclarationSyntax evt => (evt.Identifier.ValueText, "event"),
            EnumMemberDeclarationSyntax member => (member.Identifier.ValueText, "enum-value"),
            VariableDeclaratorSyntax variable when variable.Parent?.Parent is FieldDeclarationSyntax or EventFieldDeclarationSyntax
                => (variable.Identifier.ValueText, "field"),
            AttributeSyntax attribute when attribute.Name.ToString().EndsWith("RevAutomationAction", StringComparison.Ordinal)
                && attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax literal
                && literal.IsKind(SyntaxKind.StringLiteralExpression) => (literal.Token.ValueText, "action"),
            InvocationExpressionSyntax invocation when invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression
                is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
                && (invocation.Expression.ToString().EndsWith("RevRuntimeAutomation.Register", StringComparison.Ordinal)
                    || invocation.Expression.ToString().EndsWith("RevGM.Register", StringComparison.Ordinal)
                    || invocation.Expression.ToString().EndsWith("RegisterCommand", StringComparison.Ordinal))
                => (literal.Token.ValueText, "action"),
            _ => (string.Empty, string.Empty)
        };
    }
}
