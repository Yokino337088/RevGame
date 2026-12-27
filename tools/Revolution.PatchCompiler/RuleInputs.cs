// ============================================================
// RuleInputs.cs —— 在构建机解析纯规则，设备完全不需要 Roslyn。
// 位置：Revolution.PatchCompiler
// 只读取签名和语法树，绝不编译加载用户程序集。引用的类型、方法必须由语义模型确认为白名单成员。
// ============================================================
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Revolution.PatchCompiler
{
    /// <summary>一个入口的语义信息。声明归属保留到调用桥生成，以便编译出直接指向原函数的静态调用。</summary>
    internal sealed class Rule
    {
        /// <summary>稳定编号在整个规则集合中唯一。</summary>
        internal readonly string Id;
        /// <summary>Roslyn 绑定过的真实方法，跨文件内联按符号匹配。</summary>
        internal readonly IMethodSymbol Method;
        /// <summary>方法源码节点，保留行列方便诊断。</summary>
        internal readonly MethodDeclarationSyntax Syntax;
        /// <summary>方法所在文件的语义模型，内联到另一个文件时也用它解析原来的符号。</summary>
        internal readonly SemanticModel Model;
        /// <summary>只含参数类型和返回类型，不受参数改名或本地文件名影响。</summary>
        internal readonly string Signature;
        /// <summary>生成桥所在命名空间与规则类相同。</summary>
        internal readonly string Namespace;

        /// <summary>收窄为无外部状态的公开静态函数，并确认属性来自框架程序集。</summary>
        internal Rule(SemanticModel model, MethodDeclarationSyntax syntax)
        {
            Syntax = syntax;
            Model = model;
            Method = model.GetDeclaredSymbol(syntax);
            Namespace = Method.ContainingNamespace.ToDisplayString();

            if (Method.DeclaredAccessibility != Accessibility.Public || !Method.IsStatic || Method.IsGenericMethod
                || Method.ReturnsByRef || Method.ReturnsByRefReadonly || Method.IsAsync || syntax.Modifiers.Count != 2
                || Method.Parameters.Length > RevPatchFormat.MaxArguments || (syntax.Body == null && syntax.ExpressionBody == null)
                || !ValidName(syntax.Identifier) || Method.Name == Method.ContainingType.Name + "Patch")
            {
                throw Error(syntax, "规则需要 public static 方法，最多 8 个值参数，不支持泛型、引用或异步。");
            }
            foreach (ParameterSyntax parameter in syntax.ParameterList.Parameters)
            {
                if (parameter.Default != null || parameter.Modifiers.Count != 0 || parameter.AttributeLists.Count != 0 || !ValidName(parameter.Identifier))
                {
                    throw Error(parameter, "参数只允许普通值，不支持默认值、属性、转义标识符和 __revPatch 开头的保留名称。");
                }
            }

            var attributes = Method.GetAttributes();
            var expected = model.Compilation.GetTypeByMetadataName(typeof(RevPatchableAttribute).FullName);
            if (attributes.Length != 1 || !SymbolEqualityComparer.Default.Equals(attributes[0].AttributeClass, expected)
                || attributes[0].ConstructorArguments.Length != 1 || attributes[0].ConstructorArguments[0].Value is not string id
                || syntax.AttributeLists.Count != 1 || syntax.AttributeLists[0].Target != null)
            {
                throw Error(syntax, "每个规则必须有且仅有一个 [RevPatchable(\"业务.方法\")] 标记。");
            }
            RevPatchFormat.CheckId(id);
            Id = id;
            string args = string.Join(",", Method.Parameters.Select(parameter => NameOf(parameter.Type)));
            Signature = $"{NameOf(Method.ReturnType)}({args})";
        }

        /// <summary>禁止转义名称和生成器保留前缀，避免声明与生成桥的局部变量冲突。</summary>
        internal static bool ValidName(SyntaxToken token)
        {
            return token.Text == token.ValueText && !token.Text.StartsWith("__revPatch", StringComparison.Ordinal);
        }

        /// <summary>以真实内置类型为准，不能靠一个同名类获得白名单权限。</summary>
        internal static RevPatchType TypeOf(ITypeSymbol type)
        {
            return type?.SpecialType switch
            {
                SpecialType.System_Int32 => RevPatchType.Int,
                SpecialType.System_Single => RevPatchType.Float,
                SpecialType.System_Boolean => RevPatchType.Bool,
                _ => throw new InvalidDataException("规则只支持 int、float、bool，实际类型为 " + type?.ToDisplayString())
            };
        }

        /// <summary>保持运行时签名与生成器使用完全相同的三个关键字。</summary>
        internal static string NameOf(ITypeSymbol type)
        {
            return TypeOf(type) switch
            {
                RevPatchType.Int => "int",
                RevPatchType.Float => "float",
                _ => "bool"
            };
        }

        /// <summary>把拒绝原因定位到源码，不要求开发者阅读字节码猜测错误。</summary>
        internal static InvalidDataException Error(SyntaxNode node, string reason)
        {
            FileLinePositionSpan location = node.GetLocation().GetLineSpan();
            return new InvalidDataException($"{location.Path}({location.StartLinePosition.Line + 1},{location.StartLinePosition.Character + 1}) {reason}");
        }
    }

    /// <summary>装配独立规则目录。这里不接受混合业务类，从源头避免一个被忽略的改动误报可热更。</summary>
    internal sealed class RuleInputs
    {
        /// <summary>使用项目 Unity 2022.3 支持的语言版本，不靠本机更新的 SDK 额外放开语法。</summary>
        private static readonly CSharpParseOptions Language = new CSharpParseOptions(LanguageVersion.CSharp9);
        /// <summary>只引入框架标记和本机核心类型，禁止引用任意用户项目 DLL 或下载依赖。</summary>
        private static readonly MetadataReference[] References =
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location), "System.Runtime.dll")),
            MetadataReference.CreateFromFile(typeof(RevPatchableAttribute).Assembly.Location)
        };

        /// <summary>绑定后用来检查桥是否能和原规则同时通过编译。</summary>
        private readonly CSharpCompilation _compilation;
        /// <summary>按业务标识升序输出，消除目录遍历顺序带来的误差。</summary>
        internal readonly SortedDictionary<string, Rule> Rules = new SortedDictionary<string, Rule>(StringComparer.Ordinal);
        /// <summary>只有集合内明确标记的纯函数才允许相互调用，其他调用必须是固定数学白名单。</summary>
        internal readonly Dictionary<IMethodSymbol, Rule> Targets = new Dictionary<IMethodSymbol, Rule>(SymbolEqualityComparer.Default);
        /// <summary>方法体以外的结构摘要，便于发布端判断是否需要升级宿主。</summary>
        internal readonly string Host;
        /// <summary>实际调用签名摘要，必须与设备注册结果逐字节一致。</summary>
        internal readonly string Contract;

        /// <summary>编译单元必须完全由规则类组成。任何预处理分支都可能让编辑器和目标设备执行不同代码。</summary>
        internal RuleInputs(IEnumerable<(string File, string Text)> files)
        {
            var trees = files.Select(file => CSharpSyntaxTree.ParseText(file.Text, Language, file.File)).ToArray();
            _compilation = CSharpCompilation.Create("RevPatchInput", trees, References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true, allowUnsafe: false));
            RequireValid(_compilation);
            var headers = new List<string>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (SyntaxTree tree in trees)
            {
                var root = tree.GetCompilationUnitRoot();
                if (root.ContainsDirectives || root.AttributeLists.Count != 0 || root.Externs.Count != 0)
                {
                    throw Rule.Error(root, "规则目录中不允许条件编译、程序集属性或外部别名。");
                }
                var model = _compilation.GetSemanticModel(tree);
                foreach (var node in root.DescendantNodes().OfType<MemberDeclarationSyntax>())
                {
                    switch (node)
                    {
                        case NamespaceDeclarationSyntax space when space.Externs.Count == 0:
                            break;
                        case ClassDeclarationSyntax cls when cls.Parent is NamespaceDeclarationSyntax && cls.Modifiers.Count == 2
                            && cls.Modifiers.Any(SyntaxKind.StaticKeyword) && cls.Modifiers.Any(SyntaxKind.PublicKeyword)
                            && cls.AttributeLists.Count == 0 && cls.TypeParameterList == null && cls.BaseList == null
                            && cls.Members.Count > 0 && Rule.ValidName(cls.Identifier):
                            break;
                        case MethodDeclarationSyntax method when method.Parent is ClassDeclarationSyntax:
                        {
                            var rule = new Rule(model, method);
                            if (!Rules.TryAdd(rule.Id, rule) || !names.Add(rule.Method.ContainingType.ToDisplayString() + "." + rule.Method.Name))
                            {
                                throw Rule.Error(node, "重复业务编号或方法重载 " + rule.Id);
                            }
                            Targets.Add(rule.Method, rule);
                            break;
                        }
                        default: throw Rule.Error(node, "独立规则目录只允许命名空间、public static 类和已标记方法，不允许字段或其他业务代码。");
                    }
                }
                headers.Add(HeaderFingerprint(root));
            }
            if (Rules.Count == 0)
            {
                throw new InvalidDataException("指定目录中没有可热更新的纯函数。");
            }
            headers.Sort(StringComparer.Ordinal);
            Host = Digest(Encoding.UTF8.GetBytes(string.Join("\n", headers)));
            Contract = Digest(Encoding.UTF8.GetBytes(string.Concat(Rules.Values.Select(rule => rule.Id + "\n" + rule.Signature + "\n"))));
        }

        /// <summary>构建机只做编译诊断，不执行规则源码，也不加载扫描目录里的程序集。</summary>
        private static void RequireValid(CSharpCompilation compilation)
        {
            var errors = compilation.GetDiagnostics().Where(item => item.Severity == DiagnosticSeverity.Error).Take(8).ToArray();
            if (errors.Length != 0)
            {
                throw new InvalidDataException(string.Join(Environment.NewLine, errors.Select(item => item.ToString())));
            }
        }

        /// <summary>去除每个函数体，按含长度的 C# 标记串散列。空格、注释、换行和文件的绝对路径不影响结果。</summary>
        private static string HeaderFingerprint(CompilationUnitSyntax root)
        {
            var stripped = root.ReplaceNodes(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), (original, _) =>
                original.WithBody(SyntaxFactory.Block()).WithExpressionBody(null).WithSemicolonToken(default));
            var text = new StringBuilder();
            foreach (SyntaxToken token in stripped.DescendantTokens())
            {
                text.Append(token.Text.Length).Append(':').Append(token.Text);
            }
            return Digest(Encoding.UTF8.GetBytes(text.ToString()));
        }

        /// <summary>生成后的 C# 与原规则一起过语义检查，及早拒绝冲突命名或无法解析的引用。</summary>
        internal void CheckBridge(string source)
        {
            RequireValid(_compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, Language, "RevPatchCatalog.g.cs")));
        }

        /// <summary>生成文件名、目录版本和签名约定所用的小写 SHA-256 文本。</summary>
        internal static string Digest(byte[] bytes)
        {
            return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        }
    }
}
