// ============================================================
// RuleStatements.cs —— 每条顺序、分支、循环语句都要能落实为可验证的局部控制流。
// 位置：Revolution.PatchCompiler
// 单条语句返回 true 表示各条路径已经 return，构建工具因而不产生未使用的跳转或隐式返回。
// ============================================================
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Revolution.PatchCompiler
{
    /// <summary>语句层翻译器，只接受能够跟踪每一次赋值和退出位置的语法。</summary>
    internal sealed partial class RuleLowerer
    {
        /// <summary>顺序扫描语句，拒绝已返回路径上的冗余语句，保证设备上的每条指令都有可达路径。</summary>
        private bool Statements(IEnumerable<StatementSyntax> statements)
        {
            bool done = false;
            foreach (var statement in statements)
            {
                if (done)
                {
                    throw Rule.Error(statement, "return 后存在不可达语句。");
                }
                done = Statement(statement);
            }
            return done;
        }

        /// <summary>只有此处列出的语句才能进入补丁。未知语法直接中止构建，不会被静默跳过。</summary>
        private bool Statement(StatementSyntax statement)
        {
            switch (statement)
            {
                case BlockSyntax block: return Statements(block.Statements);
                case ReturnStatementSyntax ret when ret.Expression != null:
                    Return(Expression(ret.Expression));
                    return true;
                case IfStatementSyntax branch:
                {
                    int otherwise = Emit(RevPatchOp.JumpFalse, a: Expression(branch.Condition));
                    bool yesDone = Statement(branch.Statement);
                    if (branch.Else == null)
                    {
                        Fix(otherwise, _code.Count);
                        return false;
                    }
                    int end = yesDone ? -1 : Emit(RevPatchOp.Jump);
                    Fix(otherwise, _code.Count);
                    bool noDone = Statement(branch.Else.Statement);
                    if (!yesDone)
                    {
                        Fix(end, _code.Count);
                    }
                    return yesDone && noDone;
                }
                case SwitchStatementSyntax choose: return Switch(choose);
                case LocalDeclarationStatementSyntax local when local.Modifiers.Count == 0 && local.UsingKeyword.IsKind(SyntaxKind.None):
                    Declare(local.Declaration);
                    return false;
                case ExpressionStatementSyntax expr:
                    Assignment(expr.Expression);
                    return false;
                case ForStatementSyntax loop:
                    For(loop);
                    return false;
                default: throw Rule.Error(statement, "不支持的规则语句 " + statement.Kind());
            }
        }

        /// <summary>只登记声明处新产生的值类型符号，无初值的局部量仍须通过 C# 和 VM 两道先写后读检查。</summary>
        private void Declare(VariableDeclarationSyntax declaration)
        {
            foreach (var variable in declaration.Variables)
            {
                if (_rule.Model.GetDeclaredSymbol(variable) is not ILocalSymbol symbol || symbol.RefKind != RefKind.None)
                {
                    throw Rule.Error(variable, "只支持普通局部变量。");
                }
                byte slot = Allocate(Rule.TypeOf(symbol.Type));
                _values.Add(symbol, slot);
                if (variable.Initializer != null)
                {
                    Emit(RevPatchOp.Move, slot, Expression(variable.Initializer.Value));
                }
            }
        }

        /// <summary>参数和循环索引对业务语句只读，避免修改输入或跳过静态循环上界。</summary>
        private byte Target(ExpressionSyntax expression)
        {
            if (expression is not IdentifierNameSyntax || _rule.Model.GetSymbolInfo(expression).Symbol is not ILocalSymbol local
                || !_values.TryGetValue(local, out byte output) || _counters.Contains(local))
            {
                throw Rule.Error(expression, "只能修改方法内的普通局部变量。");
            }
            return output;
        }

        /// <summary>支持简单赋值、自增和数值复合赋值，不允许把写操作嵌到表达式中引入顺序歧义。</summary>
        private void Assignment(ExpressionSyntax expression)
        {
            if (expression is AssignmentExpressionSyntax assignment)
            {
                byte target = Target(assignment.Left);
                byte source = Expression(assignment.Right);
                if (assignment.IsKind(SyntaxKind.SimpleAssignmentExpression))
                {
                    Emit(RevPatchOp.Move, target, source);
                }
                else
                {
                    Emit(Arithmetic(assignment.Kind(), _types[target], expression), target, target, source);
                }
                return;
            }
            if (expression is PostfixUnaryExpressionSyntax postfix
                && (postfix.IsKind(SyntaxKind.PostIncrementExpression) || postfix.IsKind(SyntaxKind.PostDecrementExpression)))
            {
                byte target = Target(postfix.Operand);
                bool single = _types[target] == RevPatchType.Float;
                bool add = postfix.IsKind(SyntaxKind.PostIncrementExpression);
                var op = add ? (single ? RevPatchOp.AddF : RevPatchOp.AddI) : (single ? RevPatchOp.SubF : RevPatchOp.SubI);
                Emit(op, target, target, Literal(single ? (object)1f : 1, expression));
                return;
            }
            throw Rule.Error(expression, "只支持局部变量赋值、+=、-=、*=、/=、%=、i++ 和 i--。");
        }

        /// <summary>仅接受从零开始、步长为一、上限是 1 至 64 的常量循环。额外执行预算涵盖嵌套情况。</summary>
        private void For(ForStatementSyntax loop)
        {
            if (loop.Declaration == null || loop.Declaration.Variables.Count != 1
                || loop.Declaration.Variables[0].Initializer?.Value is not LiteralExpressionSyntax zero || zero.Token.Value is not 0
                || _rule.Model.GetDeclaredSymbol(loop.Declaration.Variables[0]) is not ILocalSymbol counter || counter.Type.SpecialType != SpecialType.System_Int32
                || loop.Condition is not BinaryExpressionSyntax condition || !condition.IsKind(SyntaxKind.LessThanExpression)
                || condition.Left is not IdentifierNameSyntax || !SymbolEqualityComparer.Default.Equals(_rule.Model.GetSymbolInfo(condition.Left).Symbol, counter)
                || condition.Right is not LiteralExpressionSyntax bound || bound.Token.Value is not int upper || upper < 1 || upper > 64
                || loop.Incrementors.Count != 1 || loop.Incrementors[0] is not PostfixUnaryExpressionSyntax step || !step.IsKind(SyntaxKind.PostIncrementExpression)
                || !SymbolEqualityComparer.Default.Equals(_rule.Model.GetSymbolInfo(step.Operand).Symbol, counter))
            {
                throw Rule.Error(loop, "循环限 for (int i = 0; i < 4; i++) 形式，字面上限为 1 至 64。");
            }
            Declare(loop.Declaration);
            _counters.Add(counter);
            int begin = _code.Count;
            int exit = Emit(RevPatchOp.JumpFalse, a: Expression(condition));
            if (Statement(loop.Statement))
            {
                throw Rule.Error(loop, "循环体每次都返回，请直接使用条件分支。");
            }
            _counters.Remove(counter);
            Assignment(step);
            Emit(RevPatchOp.Jump, data: begin);
            Fix(exit, _code.Count);
        }

        /// <summary>每个整数 case 展开为比较和跳转。先计算一次选择值，所有 break 一起指向选择块之后。</summary>
        private bool Switch(SwitchStatementSyntax choose)
        {
            byte selector = Expression(choose.Expression);
            if (_types[selector] != RevPatchType.Int || choose.Sections.Count == 0)
            {
                throw Rule.Error(choose, "switch 只接受有分支的整数选择。");
            }
            var entries = new List<(int From, int Section)>();
            int fallback = -1;
            for (int i = 0; i < choose.Sections.Count; i++)
            {
                foreach (var label in choose.Sections[i].Labels)
                {
                    if (label is DefaultSwitchLabelSyntax)
                    {
                        fallback = i;
                    }
                    else if (label is CaseSwitchLabelSyntax item)
                    {
                        byte match = Compute(RevPatchType.Bool, RevPatchOp.Equal, selector, Expression(item.Value));
                        entries.Add((Emit(RevPatchOp.JumpTrue, a: match), i));
                    }
                    else
                    {
                        throw Rule.Error(label, "不支持模式匹配 case。");
                    }
                }
            }

            int other = Emit(RevPatchOp.Jump);
            var starts = new int[choose.Sections.Count];
            var breaks = new List<int>();
            for (int i = 0; i < starts.Length; i++)
            {
                starts[i] = _code.Count;
                var statements = choose.Sections[i].Statements;
                bool leaves = statements.Last() is BreakStatementSyntax;
                if (leaves)
                {
                    Statements(statements.Take(statements.Count - 1));
                    breaks.Add(Emit(RevPatchOp.Jump));
                }
                else if (!Statements(statements))
                {
                    throw Rule.Error(choose.Sections[i], "case 分支末尾须明确 return 或 break。");
                }
            }
            foreach (var edge in entries)
            {
                Fix(edge.From, starts[edge.Section]);
            }
            foreach (int edge in breaks)
            {
                Fix(edge, _code.Count);
            }
            Fix(other, fallback >= 0 ? starts[fallback] : _code.Count);
            return fallback >= 0 && breaks.Count == 0;
        }
    }
}
