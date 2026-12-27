// ============================================================
// RevPatchInterpreter.cs —— 单次调用不创建对象，不使用共享的临时变量，也不允许任意宿主调用。
// 位置：Assets/Revolution.Patch/Runtime/Core
// 所有跳转已验证，仍用硬指令预算挡住不收敛的循环。错误不提交任何中间状态。
// ============================================================
using System;
using System.Runtime.CompilerServices;

namespace Revolution
{
    /// <summary>运行通用寄存器程序的分支，与预编译常用表达式共享同一输入和失败语义。</summary>
    public sealed partial class RevPatchProgram
    {
        /// <summary>同步执行纯数值规则。调用方只在返回成功时消费 result，栈空间随本方法返回而释放。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool Interpret(out int result, int a0, int a1, int a2, int a3, int a4, int a5, int a6, int a7)
        {
            // 固定上限的本地值栈防止每次分配数组，也不在多线程或嵌套调用间共用临时值。
            // 只复制实参，其他槽的每次读取都经过加载期“先赋值后使用”的证明。
            Span<int> r = stackalloc int[_registers];
            switch (_arguments)
            {
                case 8: r[7] = a7; goto case 7;
                case 7: r[6] = a6; goto case 6;
                case 6: r[5] = a5; goto case 5;
                case 5: r[4] = a4; goto case 4;
                case 4: r[3] = a3; goto case 3;
                case 3: r[2] = a2; goto case 2;
                case 2: r[1] = a1; goto case 1;
                case 1: r[0] = a0; break;
            }
            var code = _code;
            int pc = 0;
            for (int remaining = RevPatchFormat.MaxSteps; remaining != 0; remaining--)
            {
                ref readonly RevPatchInstruction instruction = ref code[pc++];
                int d = instruction.D;
                int a = instruction.A;
                int b = instruction.B;
                switch (instruction.Op)
                {
                    case RevPatchOp.Literal: r[d] = instruction.Data; break;
                    case RevPatchOp.Move: r[d] = r[a]; break;
                    case RevPatchOp.NegI: r[d] = unchecked(-r[a]); break;
                    case RevPatchOp.NegF: r[d] = Bits(-Single(r[a])); break;
                    case RevPatchOp.Not: r[d] = r[a] == 0 ? 1 : 0; break;
                    case RevPatchOp.ToFloat: r[d] = Bits(r[a]); break;
                    case RevPatchOp.ToInt:
                    {
                        // 边界用 2^31 而非 float(int.MaxValue)，后者已经向上取整。
                        float value = Single(r[a]);
                        if (!(value >= -2147483648f && value < 2147483648f))
                        {
                            return Reject("小数超出整数范围", out result);
                        }
                        r[d] = (int)value;
                        break;
                    }
                    case RevPatchOp.AddI: r[d] = unchecked(r[a] + r[b]); break;
                    case RevPatchOp.SubI: r[d] = unchecked(r[a] - r[b]); break;
                    case RevPatchOp.MulI: r[d] = unchecked(r[a] * r[b]); break;
                    case RevPatchOp.DivI:
                    case RevPatchOp.ModI:
                        if (r[b] == 0 || (r[b] == -1 && r[a] == int.MinValue))
                        {
                            return Reject("整数除零或除法溢出", out result);
                        }
                        r[d] = instruction.Op == RevPatchOp.DivI ? r[a] / r[b] : r[a] % r[b];
                        break;
                    case RevPatchOp.AddF: r[d] = Bits(Single(r[a]) + Single(r[b])); break;
                    case RevPatchOp.SubF: r[d] = Bits(Single(r[a]) - Single(r[b])); break;
                    case RevPatchOp.MulF: r[d] = Bits(Single(r[a]) * Single(r[b])); break;
                    case RevPatchOp.DivF: r[d] = Bits(Single(r[a]) / Single(r[b])); break;
                    case RevPatchOp.ModF: r[d] = Bits(Single(r[a]) % Single(r[b])); break;
                    case RevPatchOp.Equal: r[d] = r[a] == r[b] ? 1 : 0; break;
                    case RevPatchOp.NotEqual: r[d] = r[a] != r[b] ? 1 : 0; break;
                    case RevPatchOp.LessI: r[d] = r[a] < r[b] ? 1 : 0; break;
                    case RevPatchOp.LessEqualI: r[d] = r[a] <= r[b] ? 1 : 0; break;
                    case RevPatchOp.GreaterI: r[d] = r[a] > r[b] ? 1 : 0; break;
                    case RevPatchOp.GreaterEqualI: r[d] = r[a] >= r[b] ? 1 : 0; break;
                    case RevPatchOp.EqualF: r[d] = Single(r[a]) == Single(r[b]) ? 1 : 0; break;
                    case RevPatchOp.NotEqualF: r[d] = Single(r[a]) != Single(r[b]) ? 1 : 0; break;
                    case RevPatchOp.LessF: r[d] = Single(r[a]) < Single(r[b]) ? 1 : 0; break;
                    case RevPatchOp.LessEqualF: r[d] = Single(r[a]) <= Single(r[b]) ? 1 : 0; break;
                    case RevPatchOp.GreaterF: r[d] = Single(r[a]) > Single(r[b]) ? 1 : 0; break;
                    case RevPatchOp.GreaterEqualF: r[d] = Single(r[a]) >= Single(r[b]) ? 1 : 0; break;
                    case RevPatchOp.MinI: r[d] = Math.Min(r[a], r[b]); break;
                    case RevPatchOp.MaxI: r[d] = Math.Max(r[a], r[b]); break;
                    case RevPatchOp.AbsI:
                        if (r[a] == int.MinValue)
                        {
                            return Reject("整数绝对值溢出", out result);
                        }
                        r[d] = Math.Abs(r[a]);
                        break;
                    case RevPatchOp.MinF: r[d] = Bits(Math.Min(Single(r[a]), Single(r[b]))); break;
                    case RevPatchOp.MaxF: r[d] = Bits(Math.Max(Single(r[a]), Single(r[b]))); break;
                    case RevPatchOp.AbsF: r[d] = Bits(Math.Abs(Single(r[a]))); break;
                    case RevPatchOp.Jump: pc = instruction.Data; break;
                    case RevPatchOp.JumpTrue:
                        if (r[a] != 0)
                        {
                            pc = instruction.Data;
                        }
                        break;
                    case RevPatchOp.JumpFalse:
                        if (r[a] == 0)
                        {
                            pc = instruction.Data;
                        }
                        break;
                    case RevPatchOp.Return: return Finish(r[a], out result);
                    default: return Reject("未知操作", out result);
                }
            }
            return Reject("指令超出单次执行预算", out result);
        }
    }
}
