using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>一次完整审查的业务目录、授权清单和候选脚本。源码由 Python 从指定 Git 视图读取。</summary>
internal sealed record PatchScope(string Root, PatchRule[] Rules, Dictionary<string, string> Files);

/// <summary>每个规则只能由一个明确的类型、文件和方法重载调用。JSON 的字段与仓库名单逐项对应。</summary>
internal sealed record PatchRule(string id, string signature, string method, string file, string owner, string caller,
    string parameters);

/// <summary>RevPatch 采用默认拒绝。显式名单只授权一个低频调用表达式，不向同目录、回调或委托传播权限。</summary>
internal static class PatchGuard
{
    /// <summary>受限规则唯一声明文件，由发布端再次使用 Roslyn 语义白名单编译。</summary>
    private const string Definition = "Core/Patches/GameRules.cs";
    /// <summary>业务唯一生成桥，发布端会与编译器重建的完整源码逐字比对。</summary>
    private const string Bridge = "Core/GameRulesPatch.g.cs";
    /// <summary>只有交付服务可以启动、撤销及检查版本，不能手工注册或执行槽。</summary>
    private const string Service = "Flow/States/GameUpdates.cs";
    /// <summary>GM 只能查询元数据和运行隔离基准，不能给实战执行注入入口。</summary>
    private const string Diagnostics = "Bootstrap/Diagnostics/GameGmCommands.Updates.cs";
    /// <summary>条件编译中的每条分支都要参与，避免把新调用藏在编辑器当前没定义的符号后面。</summary>
    private static readonly Regex Directives = new(@"(?m)^[ \t]*#[^\r\n]*");

    /// <summary>按实际语法读取规范化的名称，拒绝改参数类型、变更重载或套入子类冒用许可。</summary>
    private static string Owner(SyntaxNode node)
    {
        return string.Join(".", node.Ancestors().Reverse().Select(ancestor => ancestor switch
        {
            BaseNamespaceDeclarationSyntax ns => ns.Name.ToString(),
            TypeDeclarationSyntax type => type.Identifier.ValueText,
            _ => null
        }).Where(name => name != null));
    }

    /// <summary>记录每个形参的真实类型；ref、out 或泛型变更不得与值传递混用。</summary>
    private static string Parameters(MethodDeclarationSyntax method)
    {
        return string.Join(",", method.ParameterList.Parameters.Select(p =>
            p.Modifiers.Count == 0 ? p.Type?.ToString() : "!"));
    }

    /// <summary>仅允许从本文件的直接方法体调用，不允许把同名方法组带入更新循环或定时回调。</summary>
    private static bool MatchCall(SyntaxToken token, string path, PatchRule rule)
    {
        if (token.Parent is not IdentifierNameSyntax type ||
            type.Parent is not MemberAccessExpressionSyntax access || access.Expression != type ||
            access.Name.Identifier.ValueText != rule.method || access.Name is not IdentifierNameSyntax ||
            access.Parent is not InvocationExpressionSyntax call || call.Expression != access || path != rule.file)
        {
            return false;
        }
        var method = call.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
        if (method == null || method.Identifier.ValueText != rule.caller || method.TypeParameterList != null ||
            Owner(method) != rule.owner || Parameters(method) != rule.parameters ||
            call.Ancestors().Any(n => n is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or QueryExpressionSyntax))
        {
            return false;
        }
        // 仅选关页可以逐张检查固定章节卡。其他入口都必须在抽签、战斗和动态列表循环外作一次判断。
        var loops = call.Ancestors().Where(n => n is WhileStatementSyntax or DoStatementSyntax or
            ForStatementSyntax or CommonForEachStatementSyntax).Take(2).ToArray();
        if (loops.Length != 0 && (loops.Length != 1 || rule.id != "Menu.Recommend" ||
            loops[0] is not ForStatementSyntax loop || loop.Condition?.WithoutTrivia().ToString().Replace(" ", "") != "i<_chapters.Length"))
        {
            return false;
        }
        int arguments = rule.signature.EndsWith("()", StringComparison.Ordinal) ? 0 : rule.signature.Count(c => c == ',') + 1;
        return call.ArgumentList.Arguments.Count == arguments;
    }

    /// <summary>控制面也逐项限定。生成桥之外禁止自行声明补丁槽、调用解释器或用别名转发。</summary>
    private static bool AllowedApi(SyntaxToken token, string path)
    {
        string member = token.Parent?.Parent is MemberAccessExpressionSyntax access && access.Expression == token.Parent
            ? access.Name.Identifier.ValueText : "";
        return token.ValueText switch
        {
            "RevPatchable" => path == Definition && token.Parent?.Parent is AttributeSyntax,
            "RevPatchCatalog" => path == Service && member == "RegisterAll",
            "RevPatchPlayer" => path == Service && member is "PrepareLocalAsync" or "RequiresLocalRestore",
            "RevPatchPerformance" => path == Diagnostics && member == "Compare",
            "RevPatchDelivery" or "RevPatchRelease" or "RevPatchUpdate" => path == Service,
            "RevPatch" => (path == Service && member is "Reset" or "Status" or "Details") ||
                          (path == Diagnostics && member is "Details" or "CollectMetrics" or "Status"),
            _ => false
        };
    }

    /// <summary>仅拒绝指向补丁的反射查询。普通 UI、协议和编辑工具的反射不受本项政策影响。</summary>
    private static bool Reflection(InvocationExpressionSyntax call)
    {
        string api = call.Expression.GetLastToken().ValueText;
        if (api is not ("GetType" or "GetMethod" or "GetMember" or "GetField" or "GetProperty" or
            "CreateDelegate" or "InvokeMember" or "GetDeclaredMethod" or "GetRuntimeMethod"))
        {
            return false;
        }
        // 保留原文定位，也能识别用相邻常量拼出的规则类型名。运行时动态字符串仍需人工审查。
        string names = string.Concat(call.DescendantTokens().Where(t => t.IsKind(SyntaxKind.StringLiteralToken) ||
            t.IsKind(SyntaxKind.InterpolatedStringTextToken)).Select(t => t.ValueText));
        return names.Contains("GameRules", StringComparison.Ordinal) || names.Contains("RevPatch", StringComparison.Ordinal)
            || names.Contains("RevGame.Patches.", StringComparison.Ordinal);
    }

    /// <summary>检查完整目录并双向盘点。多一次、少一次、方法签名不一致均会阻断提交和交付。</summary>
    internal static IEnumerable<Diagnostic> Inspect(PatchScope scope)
    {
        var definitions = new HashSet<string>();
        var callers = new HashSet<string>();
        var diagnostics = new List<Diagnostic>();
        foreach ((string path, string source) in scope.Files)
        {
            if (path == Bridge)
            {
                continue;
            }
            // 保持物理行号和列号，诊断直接定位到预处理分支原文。
            var tree = CSharpSyntaxTree.ParseText(Directives.Replace(source, m => new string(' ', m.Length)));
            var root = tree.GetRoot();
            // 逐处保留真实行列，旧调用不享受新增违规比较的豁免。
            void Report(SyntaxToken token, string reason)
            {
                var location = tree.GetLineSpan(token.Span).StartLinePosition;
                diagnostics.Add(new Diagnostic(scope.Root + path, location.Line + 1, location.Character + 1, "REV250", reason));
            }

            if (path.StartsWith("Core/Patches/", StringComparison.Ordinal))
            {
                if (path != Definition)
                {
                    Report(root.GetFirstToken(), "热更规则只允许放在 " + Definition);
                }
                foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    var attributes = method.AttributeLists.SelectMany(a => a.Attributes).ToArray();
                    string? id = attributes.Length == 1 && attributes[0].Name.ToString() == "RevPatchable" &&
                        attributes[0].ArgumentList?.Arguments.Count == 1 &&
                        attributes[0].ArgumentList?.Arguments[0].Expression is LiteralExpressionSyntax literal
                            ? literal.Token.ValueText : null;
                    var rule = scope.Rules.FirstOrDefault(r => r.id == id);
                    if (rule == null || rule.method != method.Identifier.ValueText || Owner(method) != "RevGame.Patches.GameRules" ||
                        rule.signature != $"{method.ReturnType}({Parameters(method)})" || !definitions.Add(rule.id))
                    {
                        Report(method.Identifier, "该方法编号、名称或签名没有得到低频白名单授权，禁止热更性能敏感逻辑。");
                    }
                }
            }
            foreach (var token in root.DescendantTokens())
            {
                string name = token.ValueText;
                if (!token.IsKind(SyntaxKind.IdentifierToken))
                {
                    continue;
                }
                if (name == "GameRulesPatch")
                {
                    var rule = scope.Rules.FirstOrDefault(r => MatchCall(token, path, r));
                    if (rule == null || !callers.Add(rule.id))
                    {
                        Report(token, "只允许名单指定的低频方法直接调用一次指定桥，禁止别名、委托、回调及性能敏感路径。");
                    }
                }
                else if (name == "GameRules" && !(path == Definition && token.Parent is ClassDeclarationSyntax))
                {
                    Report(token, "禁止绕开白名单调用 GameRules 原方法，业务只可使用已批准的静态桥。");
                }
                else if (name.StartsWith("RevPatch", StringComparison.Ordinal) && !AllowedApi(token, path))
                {
                    Report(token, "禁止手工声明热更入口、注册槽或直接执行解释器。");
                }
            }
            foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                // 同一个静态类里不写 GameRules 前缀也能直接调用另一条规则，仍然会绕过指定入口。
                if (path == Definition && call.Expression is IdentifierNameSyntax direct &&
                    scope.Rules.Any(rule => rule.method == direct.Identifier.ValueText))
                {
                    Report(direct.Identifier, "规则之间禁止直接转调，只有各自授权的低频调用点可以进入。");
                }
                else if (Reflection(call))
                {
                    Report(call.Expression.GetLastToken(), "反射可绕过低频入口检查，请改用明确的静态调用。");
                }
            }
        }
        foreach (var rule in scope.Rules)
        {
            if (!definitions.Contains(rule.id) || !callers.Contains(rule.id))
            {
                diagnostics.Add(new Diagnostic(scope.Root + rule.file, 1, 1, "REV250",
                    $"{rule.id} 必须有唯一匹配声明和调用点 {rule.owner}.{rule.caller}。"));
            }
        }
        return diagnostics;
    }
}
