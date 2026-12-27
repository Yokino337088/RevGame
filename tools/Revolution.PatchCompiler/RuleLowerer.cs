// ============================================================
// RuleLowerer.cs —— 把 Roslyn 已经绑定的纯函数翻译成使用固定槽位的短指令。
// 位置：Revolution.PatchCompiler
// 每个模块对应一个调用入口。跨规则调用在此展开，设备上不保留可用于查找程序集或对象的方法名。
// ============================================================
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Revolution.PatchCompiler
{
    /// <summary>一个规则调用层独占符号表，各内联层共享寄存器表和指令表。表长有硬上限。</summary>
    internal sealed partial class RuleLowerer
    {
        /// <summary>整组经过审查的方法，供白名单调用查找。</summary>
        private readonly RuleInputs _inputs;
        /// <summary>当前正在翻译的方法，位置和类型来自其独立语义模型。</summary>
        private readonly Rule _rule;
        /// <summary>内联调用时定位上级，阻止直接递归和间接递归。</summary>
        private readonly RuleLowerer _caller;
        /// <summary>最终写入单个 rvp 文件的操作序列。</summary>
        private readonly List<RevPatchInstruction> _code;
        /// <summary>所有输入、临时变量和局部变量的固定类型表。</summary>
        private readonly List<RevPatchType> _types;
        /// <summary>局部变量和参数按 Roslyn 的符号身份映射，两个作用域同名时不会覆盖对方。</summary>
        private readonly Dictionary<ISymbol, byte> _values = new Dictionary<ISymbol, byte>(SymbolEqualityComparer.Default);
        /// <summary>活动循环计数器不允许由循环体自己改写，避免把有限次循环改成无限循环。</summary>
        private readonly HashSet<ISymbol> _counters = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        /// <summary>内联函数允许多处提前返回，每处都跳至同一个交接点。</summary>
        private readonly List<int> _exits = new List<int>();
        /// <summary>仅内联调用使用，外层程序直接生成 Return 指令。</summary>
        private readonly byte _inlineResult;

        /// <summary>入口参数按位于寄存器表前缀的固定顺序排布，运行时直接拷贝参数即可。</summary>
        internal RuleLowerer(RuleInputs inputs, Rule rule)
        {
            _inputs = inputs;
            _rule = rule;
            _code = new List<RevPatchInstruction>();
            _types = new List<RevPatchType>();
            foreach (IParameterSymbol parameter in rule.Method.Parameters)
            {
                _values.Add(parameter, Allocate(Rule.TypeOf(parameter.Type)));
            }
        }

        /// <summary>内联时只绑定调用者已按顺序算好的参数，不传递可写引用，也不重复计算实参。</summary>
        private RuleLowerer(RuleLowerer caller, Rule rule, byte[] arguments)
        {
            _inputs = caller._inputs;
            _rule = rule;
            _caller = caller;
            _code = caller._code;
            _types = caller._types;
            _inlineResult = Allocate(Rule.TypeOf(rule.Method.ReturnType));
            for (int i = 0; i < arguments.Length; i++)
            {
                _values.Add(rule.Method.Parameters[i], arguments[i]);
            }
        }

        /// <summary>完成整条规则翻译，按小端顺序落成二进制，再交给设备同款校验器复核。</summary>
        internal byte[] Compile()
        {
            Body();
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer, Encoding.ASCII, true);
            writer.Write(RevPatchFormat.Magic);
            writer.Write((byte)_rule.Id.Length);
            writer.Write((byte)_rule.Signature.Length);
            writer.Write((byte)_types.Count);
            writer.Write((byte)0);
            writer.Write((ushort)_code.Count);
            writer.Write(Encoding.ASCII.GetBytes(_rule.Id));
            writer.Write(Encoding.ASCII.GetBytes(_rule.Signature));
            foreach (RevPatchType type in _types)
            {
                writer.Write((byte)type);
            }
            foreach (RevPatchInstruction instruction in _code)
            {
                writer.Write((byte)instruction.Op);
                writer.Write(instruction.D);
                writer.Write(instruction.A);
                writer.Write(instruction.B);
                writer.Write(instruction.Data);
            }
            writer.Flush();
            byte[] bytes = buffer.ToArray();
            RevPatchFormat.Decode(bytes, new RevPatchSlot(0, _rule.Id, _rule.Signature));
            return bytes;
        }

        /// <summary>仅用于生成可选宿主模板，直接复用已由运行时校验器读回的源指令和类型顺序。</summary>
        internal (RevPatchInstruction[] Code, RevPatchType[] Types) TemplateInput()
        {
            return (_code.ToArray(), _types.ToArray());
        }

        /// <summary>表达式和块式函数共用返回路径。封闭集合要求所有控制流都明确产出一个结果。</summary>
        private void Body()
        {
            if (_rule.Syntax.ExpressionBody != null)
            {
                Return(Expression(_rule.Syntax.ExpressionBody.Expression));
            }
            else if (!Statements(_rule.Syntax.Body.Statements))
            {
                throw Rule.Error(_rule.Syntax, "每条规则路径必须明确 return。");
            }
            foreach (int exit in _exits)
            {
                Fix(exit, _code.Count);
            }
        }

        /// <summary>直接调用其他规则会增加指令而不会增加运行时调用栈，上层补丁摘要也随下层行为变化。</summary>
        private byte Inline(Rule rule, byte[] arguments, SyntaxNode location)
        {
            int depth = 0;
            for (var scope = this; scope != null; scope = scope._caller)
            {
                if (scope._rule == rule || ++depth > 8)
                {
                    throw Rule.Error(location, "规则调用存在递归或内联深度超过 8 层。");
                }
            }
            var child = new RuleLowerer(this, rule, arguments);
            child.Body();
            return child._inlineResult;
        }

        /// <summary>根函数真正返回，内联函数只写入约定结果槽，再跳到调用者下一条指令。</summary>
        private void Return(byte value)
        {
            if (_caller == null)
            {
                Emit(RevPatchOp.Return, a: value);
            }
            else
            {
                Emit(RevPatchOp.Move, _inlineResult, value);
                _exits.Add(Emit(RevPatchOp.Jump));
            }
        }

        /// <summary>每个中间量永久分配一个槽，避免控制流合并时产生隐含的类型变化。</summary>
        private byte Allocate(RevPatchType type)
        {
            if (_types.Count == RevPatchFormat.MaxRegisters)
            {
                throw Rule.Error(_rule.Syntax, "规则超过 128 个寄存器，请把复杂计算移到宿主或拆成独立入口。");
            }
            _types.Add(type);
            return (byte)(_types.Count - 1);
        }

        /// <summary>只在构建期增长列表，写入前检查一条方法的指令容量。</summary>
        private int Emit(RevPatchOp op, byte d = 0, byte a = 0, byte b = 0, int data = 0)
        {
            if (_code.Count == RevPatchFormat.MaxInstructions)
            {
                throw Rule.Error(_rule.Syntax, "单方法超过 1024 条指令。");
            }
            _code.Add(new RevPatchInstruction(op, d, a, b, data));
            return _code.Count - 1;
        }

        /// <summary>结果保存在新寄存器中，操作数计算顺序与 C# 一致。</summary>
        private byte Compute(RevPatchType type, RevPatchOp op, byte a, byte b = 0)
        {
            byte value = Allocate(type);
            Emit(op, value, a, b);
            return value;
        }

        /// <summary>分支目标只有写完块后才知道，回填到已发出的跳转指令中。</summary>
        private void Fix(int index, int target)
        {
            var current = _code[index];
            _code[index] = new RevPatchInstruction(current.Op, current.D, current.A, current.B, target);
        }
    }
}
