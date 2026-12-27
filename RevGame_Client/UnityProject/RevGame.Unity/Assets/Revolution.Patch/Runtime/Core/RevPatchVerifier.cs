// ============================================================
// RevPatchVerifier.cs —— 先证明寄存器和跳转都可靠，解释器才可以走紧凑的数字分派。
// 位置：Assets/Revolution.Patch/Runtime/Core
// 两条路径合流后只保留双方都写入的值，避免取到另一条分支或上一次调用留下的数据。
// ============================================================
using System;
using System.IO;

namespace Revolution
{
    /// <summary>加载期校验器。除签名外，还检查完整控制流上每一处读写的类型和可达性。</summary>
    internal static class RevPatchVerifier
    {
        /// <summary>一百二十八个位分别表示一百二十八个寄存器在到达当前指令前是否必然已经赋值。</summary>
        private struct Assigned
        {
            /// <summary>低半段记录 0 至 63 号槽。</summary>
            private ulong _low;
            /// <summary>高半段记录 64 至 127 号槽。</summary>
            private ulong _high;
            /// <summary>已有至少一个前驱，空集合也可能代表一条合法空参路径。</summary>
            internal bool Seen;

            /// <summary>标记本条路径上刚刚完成写入的目标。</summary>
            internal void Add(int index)
            {
                if (index < 64)
                {
                    _low |= 1UL << index;
                }
                else
                {
                    _high |= 1UL << (index - 64);
                }
            }

            /// <summary>读取前核对来源明确，不能依赖栈或池子里碰巧留下的零。</summary>
            internal bool Has(int index)
            {
                return index < 64 ? (_low & (1UL << index)) != 0 : (_high & (1UL << (index - 64))) != 0;
            }

            /// <summary>取所有前驱的交集。回跳指向已经验证过的位置，不能让之前成立的赋值前提失效。</summary>
            internal void Merge(Assigned source, bool backwards)
            {
                if (!Seen)
                {
                    this = source;
                }
                else if (backwards && ((_low & source._low) != _low || (_high & source._high) != _high))
                {
                    throw new InvalidDataException("RevPatch 循环边破坏了目标位置的赋值前提。");
                }
                else
                {
                    _low &= source._low;
                    _high &= source._high;
                }
            }
        }

        /// <summary>顺序检查前向边和循环回边，拒绝无返回、越界、不可达、类型混用或未写先读的程序。</summary>
        internal static void Verify(RevPatchSignature signature, RevPatchType[] types, RevPatchInstruction[] code)
        {
            int arguments = signature.Arguments.Length;
            if (types.Length < arguments || code[code.Length - 1].Op != RevPatchOp.Return)
            {
                throw new InvalidDataException("RevPatch 参数槽不足或没有返回指令。");
            }

            var ready = new Assigned[code.Length];
            ready[0].Seen = true;
            for (int i = 0; i < types.Length; i++)
            {
                if (types[i] < RevPatchType.Int || types[i] > RevPatchType.Bool)
                {
                    throw new InvalidDataException("RevPatch 未知寄存器类型。");
                }
                if (i < arguments)
                {
                    if (types[i] != signature.Arguments[i])
                    {
                        throw new InvalidDataException("RevPatch 参数槽类型和宿主不符。");
                    }
                    ready[0].Add(i);
                }
            }

            for (int pc = 0; pc < code.Length; pc++)
            {
                RevPatchInstruction inst = code[pc];
                RevPatchOp op = inst.Op;
                Assigned assigned = ready[pc];
                if (!assigned.Seen || op < RevPatchOp.Literal || op > RevPatchOp.Return
                    || inst.D >= types.Length || inst.A >= types.Length || inst.B >= types.Length)
                {
                    throw new InvalidDataException("RevPatch 指令不可达、未知或寄存器越界，序号 " + pc);
                }

                bool writes = op < RevPatchOp.Jump;
                bool jumps = op >= RevPatchOp.Jump && op <= RevPatchOp.JumpFalse;
                bool readsA = op != RevPatchOp.Literal && op != RevPatchOp.Jump;
                bool readsB = (op >= RevPatchOp.AddI && op <= RevPatchOp.MaxI) || op == RevPatchOp.MinF || op == RevPatchOp.MaxF;
                // 保留字段必须清零，不能用无效数据绕过格式检查。输入槽本身只读。
                if ((writes ? inst.D < arguments : inst.D != 0)
                    || (readsA ? !assigned.Has(inst.A) : inst.A != 0)
                    || (readsB ? !assigned.Has(inst.B) : inst.B != 0)
                    || (!jumps && op != RevPatchOp.Literal && inst.Data != 0)
                    || !TypesMatch(inst, types[inst.D], types[inst.A], types[inst.B], signature.Result))
                {
                    throw new InvalidDataException("RevPatch 操作数类型、赋值顺序或保留字段有误，序号 " + pc);
                }
                if (writes)
                {
                    assigned.Add(inst.D);
                }
                if (jumps)
                {
                    if ((uint)inst.Data >= (uint)code.Length)
                    {
                        throw new InvalidDataException("RevPatch 跳转越界，序号 " + pc);
                    }
                    ready[inst.Data].Merge(assigned, inst.Data <= pc);
                }
                if (op != RevPatchOp.Jump && op != RevPatchOp.Return)
                {
                    ready[pc + 1].Merge(assigned, false);
                }
            }
        }

        /// <summary>操作码的输入输出类型只能取白名单中的组合，例如比较结果必须放进布尔槽。</summary>
        private static bool TypesMatch(RevPatchInstruction inst, RevPatchType d, RevPatchType a, RevPatchType b, RevPatchType result)
        {
            const RevPatchType integer = RevPatchType.Int;
            const RevPatchType single = RevPatchType.Float;
            const RevPatchType boolean = RevPatchType.Bool;
            switch (inst.Op)
            {
                case RevPatchOp.Literal:
                    return d == boolean ? (uint)inst.Data <= 1 : d != single || (inst.Data & 0x7f800000) != 0x7f800000;
                case RevPatchOp.Move: return d == a;
                case RevPatchOp.NegI:
                case RevPatchOp.AbsI: return d == integer && a == integer;
                case RevPatchOp.NegF:
                case RevPatchOp.AbsF: return d == single && a == single;
                case RevPatchOp.Not: return d == boolean && a == boolean;
                case RevPatchOp.ToFloat: return d == single && a == integer;
                case RevPatchOp.ToInt: return d == integer && a == single;
                case RevPatchOp.AddI:
                case RevPatchOp.SubI:
                case RevPatchOp.MulI:
                case RevPatchOp.DivI:
                case RevPatchOp.ModI:
                case RevPatchOp.MinI:
                case RevPatchOp.MaxI: return d == integer && a == integer && b == integer;
                case RevPatchOp.AddF:
                case RevPatchOp.SubF:
                case RevPatchOp.MulF:
                case RevPatchOp.DivF:
                case RevPatchOp.ModF:
                case RevPatchOp.MinF:
                case RevPatchOp.MaxF: return d == single && a == single && b == single;
                case RevPatchOp.Equal:
                case RevPatchOp.NotEqual: return d == boolean && a == b && a != single;
                case RevPatchOp.LessI:
                case RevPatchOp.LessEqualI:
                case RevPatchOp.GreaterI:
                case RevPatchOp.GreaterEqualI: return d == boolean && a == integer && b == integer;
                case RevPatchOp.EqualF:
                case RevPatchOp.NotEqualF:
                case RevPatchOp.LessF:
                case RevPatchOp.LessEqualF:
                case RevPatchOp.GreaterF:
                case RevPatchOp.GreaterEqualF: return d == boolean && a == single && b == single;
                case RevPatchOp.Jump: return true;
                case RevPatchOp.JumpTrue:
                case RevPatchOp.JumpFalse: return a == boolean;
                case RevPatchOp.Return: return a == result;
                default: return false;
            }
        }
    }
}
