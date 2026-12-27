// ============================================================
// RuleExpressions.cs —— 只翻译显式支持的表达式，保留 C# 短路规则、运算顺序和真正的重载选择。
// 位置：Revolution.PatchCompiler
// 数学调用按 Roslyn 绑定过的内置方法签名映射，表达式不能提交状态、读文件或访问 Unity。
// ============================================================
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Revolution.PatchCompiler
{
    /// <summary>用语义模型明确数值类型，再按求值顺序发出表达式的寄存器指令。</summary>
    internal sealed partial class RuleLowerer
    {
        /// <summary>在 C# 自身要求提升类型的位置执行转换，比如 int 乘 float 先转成单精度。</summary>
        private byte Expression(ExpressionSyntax expression)
        {
            byte register = Operand(expression);
            var info = _rule.Model.GetTypeInfo(expression);
            return ConvertTo(register, Rule.TypeOf(info.ConvertedType ?? info.Type), expression, false);
        }

        /// <summary>不支持的表达式直接返回源码位置。即使某条分支在当前版本恒为假，也必须检查其语法。</summary>
        private byte Operand(ExpressionSyntax expression)
        {
            switch (expression)
            {
                case LiteralExpressionSyntax literal: return Literal(literal.Token.Value, literal);
                case IdentifierNameSyntax name when _rule.Model.GetSymbolInfo(name).Symbol is ISymbol symbol && _values.TryGetValue(symbol, out byte reg):
                    return reg;
                case MemberAccessExpressionSyntax field when _rule.Model.GetSymbolInfo(field).Symbol is IFieldSymbol constant && constant.IsConst
                    && constant.ContainingType.SpecialType is SpecialType.System_Int32 or SpecialType.System_Single:
                    return Literal(constant.ConstantValue, field);
                case ParenthesizedExpressionSyntax grouped: return Expression(grouped.Expression);
                case PrefixUnaryExpressionSyntax unary when unary.IsKind(SyntaxKind.UnaryMinusExpression) && unary.Operand is LiteralExpressionSyntax:
                    // int.MinValue 的源码是负号加 2147483648，按整个已绑定的常量读取才能保持正确类型。
                    return Literal(_rule.Model.GetConstantValue(unary).Value, unary);
                case PrefixUnaryExpressionSyntax unary:
                {
                    byte value = Expression(unary.Operand);
                    var type = _types[value];
                    return unary.Kind() switch
                    {
                        SyntaxKind.UnaryMinusExpression => Compute(type, type == RevPatchType.Int ? RevPatchOp.NegI : RevPatchOp.NegF, value),
                        SyntaxKind.UnaryPlusExpression => value,
                        SyntaxKind.LogicalNotExpression => Compute(type, RevPatchOp.Not, value),
                        _ => throw Rule.Error(unary, "不支持的一元运算。")
                    };
                }
                case CastExpressionSyntax cast:
                    return ConvertTo(Expression(cast.Expression), Rule.TypeOf(_rule.Model.GetTypeInfo(cast).Type), cast, true);
                case ConditionalExpressionSyntax choice:
                {
                    byte output = Allocate(Rule.TypeOf(_rule.Model.GetTypeInfo(choice).Type));
                    int other = Emit(RevPatchOp.JumpFalse, a: Expression(choice.Condition));
                    Emit(RevPatchOp.Move, output, Expression(choice.WhenTrue));
                    int after = Emit(RevPatchOp.Jump);
                    Fix(other, _code.Count);
                    Emit(RevPatchOp.Move, output, Expression(choice.WhenFalse));
                    Fix(after, _code.Count);
                    return output;
                }
                case BinaryExpressionSyntax binary: return Binary(binary);
                case InvocationExpressionSyntax call: return Call(call);
                default: throw Rule.Error(expression, "不支持的表达式 " + expression.Kind());
            }
        }

        /// <summary>立即数按位保真，浮点 NaN、Infinity 和非四字节值不能写入文件。</summary>
        private byte Literal(object value, SyntaxNode location)
        {
            (RevPatchType type, int data) = value switch
            {
                int i => (RevPatchType.Int, i),
                bool flag => (RevPatchType.Bool, flag ? 1 : 0),
                float f when float.IsFinite(f) => (RevPatchType.Float, BitConverter.SingleToInt32Bits(f)),
                _ => throw Rule.Error(location, "字面量只支持 int、bool 或带 f 后缀的有限单精度数值。")
            };
            byte target = Allocate(type);
            Emit(RevPatchOp.Literal, target, data: data);
            return target;
        }

        /// <summary>只允许 C# 的整数到小数提升，以及代码里明确写出的单精度到整数转换。</summary>
        private byte ConvertTo(byte input, RevPatchType target, SyntaxNode location, bool explicitCast)
        {
            var original = _types[input];
            if (original == target)
            {
                return input;
            }
            if (original == RevPatchType.Int && target == RevPatchType.Float)
            {
                return Compute(target, RevPatchOp.ToFloat, input);
            }
            if (explicitCast && original == RevPatchType.Float && target == RevPatchType.Int)
            {
                return Compute(target, RevPatchOp.ToInt, input);
            }
            throw Rule.Error(location, $"不支持从 {original} 到 {target} 的类型转换。");
        }

        /// <summary>逻辑运算先确定左边是否已经决定结果。未命中的右边不会触发除零或消耗循环预算。</summary>
        private byte Binary(BinaryExpressionSyntax binary)
        {
            byte left = Expression(binary.Left);
            SyntaxKind kind = binary.Kind();
            if (kind is SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression)
            {
                byte value = Compute(RevPatchType.Bool, RevPatchOp.Move, left);
                int end = Emit(kind == SyntaxKind.LogicalAndExpression ? RevPatchOp.JumpFalse : RevPatchOp.JumpTrue, a: left);
                Emit(RevPatchOp.Move, value, Expression(binary.Right));
                Fix(end, _code.Count);
                return value;
            }

            byte right = Expression(binary.Right);
            bool single = _types[left] == RevPatchType.Float;
            var op = kind switch
            {
                SyntaxKind.EqualsExpression => single ? RevPatchOp.EqualF : RevPatchOp.Equal,
                SyntaxKind.NotEqualsExpression => single ? RevPatchOp.NotEqualF : RevPatchOp.NotEqual,
                SyntaxKind.LessThanExpression => single ? RevPatchOp.LessF : RevPatchOp.LessI,
                SyntaxKind.LessThanOrEqualExpression => single ? RevPatchOp.LessEqualF : RevPatchOp.LessEqualI,
                SyntaxKind.GreaterThanExpression => single ? RevPatchOp.GreaterF : RevPatchOp.GreaterI,
                SyntaxKind.GreaterThanOrEqualExpression => single ? RevPatchOp.GreaterEqualF : RevPatchOp.GreaterEqualI,
                _ => Arithmetic(kind, _types[left], binary)
            };
            return Compute(Rule.TypeOf(_rule.Model.GetTypeInfo(binary).Type), op, left, right);
        }

        /// <summary>普通表达式和复合赋值共用同一组整数及小数算术指令。</summary>
        private static RevPatchOp Arithmetic(SyntaxKind kind, RevPatchType type, SyntaxNode location)
        {
            bool single = type == RevPatchType.Float;
            return kind switch
            {
                SyntaxKind.AddExpression or SyntaxKind.AddAssignmentExpression => single ? RevPatchOp.AddF : RevPatchOp.AddI,
                SyntaxKind.SubtractExpression or SyntaxKind.SubtractAssignmentExpression => single ? RevPatchOp.SubF : RevPatchOp.SubI,
                SyntaxKind.MultiplyExpression or SyntaxKind.MultiplyAssignmentExpression => single ? RevPatchOp.MulF : RevPatchOp.MulI,
                SyntaxKind.DivideExpression or SyntaxKind.DivideAssignmentExpression => single ? RevPatchOp.DivF : RevPatchOp.DivI,
                SyntaxKind.ModuloExpression or SyntaxKind.ModuloAssignmentExpression => single ? RevPatchOp.ModF : RevPatchOp.ModI,
                _ => throw Rule.Error(location, "规则不支持运算符 " + kind)
            };
        }

        /// <summary>允许内联同批规则，以及映射到固定操作码的 Math.Min、Math.Max、Math.Abs。设备端不会按字符串寻找方法。</summary>
        private byte Call(InvocationExpressionSyntax call)
        {
            var arguments = call.ArgumentList.Arguments;
            if (_rule.Model.GetSymbolInfo(call).Symbol is not IMethodSymbol target || !target.IsStatic || target.IsGenericMethod
                || arguments.Count != target.Parameters.Length || arguments.Any(arg => arg.NameColon != null || !arg.RefKindKeyword.IsKind(SyntaxKind.None)))
            {
                throw Rule.Error(call, "只支持按声明顺序传值的静态纯函数。");
            }
            var actual = arguments.Select(arg => Expression(arg.Expression)).ToArray();
            if (_inputs.Targets.TryGetValue(target, out var rule))
            {
                return Inline(rule, actual, call);
            }
            INamedTypeSymbol math = _rule.Model.Compilation.GetTypeByMetadataName("System.Math");
            if (!SymbolEqualityComparer.Default.Equals(math, target.ContainingType)
                || target.Parameters.Any(parameter => !SymbolEqualityComparer.Default.Equals(parameter.Type, target.ReturnType)))
            {
                throw Rule.Error(call, "调用目标不在数学白名单或已标记规则集合 " + target.ToDisplayString());
            }
            var type = Rule.TypeOf(target.ReturnType);
            bool single = type == RevPatchType.Float;
            return (target.Name, actual.Length) switch
            {
                ("Min", 2) => Compute(type, single ? RevPatchOp.MinF : RevPatchOp.MinI, actual[0], actual[1]),
                ("Max", 2) => Compute(type, single ? RevPatchOp.MaxF : RevPatchOp.MaxI, actual[0], actual[1]),
                ("Abs", 1) => Compute(type, single ? RevPatchOp.AbsF : RevPatchOp.AbsI, actual[0]),
                _ => throw Rule.Error(call, "目前只支持 Math.Min、Math.Max 和 Math.Abs 的 int、float 重载。")
            };
        }
    }
}
