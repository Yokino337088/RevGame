// ============================================================
// RevPatchPlan.cs —— 常见短公式在加载期一次匹配操作与数据流，命中后调用包内预编译算式。
// 位置：Assets/Revolution.Patch/Runtime/Core
// 只按完整序列识别，不根据方法名、参数值或经验猜测。其余合法语句保留在有界解释器中。
// ============================================================
namespace Revolution
{
    /// <summary>预编译形状。每个分支均保留原有运算先后，浮点乘加不做代数重排。</summary>
    internal enum RevPatchShape : byte
    {
        /// <summary>通用寄存器解释器。</summary>
        Interpreter,
        /// <summary>直接返回一个常数。</summary>
        Constant,
        /// <summary>直接返回第一个输入。</summary>
        Identity,
        /// <summary>整数加固定偏移。</summary>
        OffsetI,
        /// <summary>小数加固定偏移。</summary>
        OffsetF,
        /// <summary>整数按固定系数缩放。</summary>
        ScaleI,
        /// <summary>小数按固定系数缩放。</summary>
        ScaleF,
        /// <summary>先对整数缩放，再加偏移。</summary>
        AffineI,
        /// <summary>先对小数缩放，再加偏移。</summary>
        AffineF,
        /// <summary>布尔值决定采用哪一个常数。</summary>
        Select,
        /// <summary>比较整数与固定下限。</summary>
        AtLeastI,
        /// <summary>自变量和三个整型系数一起传入的二次式。</summary>
        QuadraticI
    }

    /// <summary>保存经过完全匹配的短公式和至多两个常数，无分派表、反射或动态代码。</summary>
    internal readonly struct RevPatchPlan
    {
        /// <summary>默认值表示必须按原指令解释。</summary>
        internal readonly RevPatchShape Shape;
        /// <summary>第一个常量，保留声明时的全部原始位。</summary>
        internal readonly int First;
        /// <summary>线性式偏移或布尔值为假时的结果。</summary>
        internal readonly int Second;

        /// <summary>只由验证完成后的匹配器创建。</summary>
        private RevPatchPlan(RevPatchShape shape, int first = 0, int second = 0)
        {
            Shape = shape;
            First = first;
            Second = second;
        }

        /// <summary>纯数学的快速指令只允许引用约定的输入槽和相邻临时量，寄存器关系对不上则保留原程序。</summary>
        internal static RevPatchPlan Match(RevPatchInstruction[] code, int arguments)
        {
            int n = code.Length;
            byte returned = code[n - 1].A;
            if (n == 1 && returned == 0)
            {
                return new RevPatchPlan(RevPatchShape.Identity);
            }
            if (n == 2 && code[0].Op == RevPatchOp.Literal && returned == code[0].D)
            {
                return new RevPatchPlan(RevPatchShape.Constant, code[0].Data);
            }
            if (arguments == 0)
            {
                return default;
            }

            // “输入 op 常数”以及“输入 * 常数 + 常数”，要求最后一次写入就是返回的那个槽。
            if ((n == 3 || n == 5) && code[0].Op == RevPatchOp.Literal && code[1].A == 0 && code[1].B == code[0].D)
            {
                int first = code[0].Data;
                if (n == 3 && returned == code[1].D)
                {
                    switch (code[1].Op)
                    {
                        case RevPatchOp.AddI: return new RevPatchPlan(RevPatchShape.OffsetI, first);
                        case RevPatchOp.AddF: return new RevPatchPlan(RevPatchShape.OffsetF, first);
                        case RevPatchOp.MulI: return new RevPatchPlan(RevPatchShape.ScaleI, first);
                        case RevPatchOp.MulF: return new RevPatchPlan(RevPatchShape.ScaleF, first);
                        case RevPatchOp.GreaterEqualI: return new RevPatchPlan(RevPatchShape.AtLeastI, first);
                    }
                }
                if (n == 5 && code[2].Op == RevPatchOp.Literal && code[2].D != code[1].D
                    && code[3].A == code[1].D && code[3].B == code[2].D && returned == code[3].D)
                {
                    if (code[1].Op == RevPatchOp.MulI && code[3].Op == RevPatchOp.AddI)
                    {
                        return new RevPatchPlan(RevPatchShape.AffineI, first, code[2].Data);
                    }
                    if (code[1].Op == RevPatchOp.MulF && code[3].Op == RevPatchOp.AddF)
                    {
                        return new RevPatchPlan(RevPatchShape.AffineF, first, code[2].Data);
                    }
                }
            }

            // if (flag) return a; return b; 与 flag ? a : b 有不同的数据流，各自核对真实跳转位置。
            if (code[0].Op == RevPatchOp.JumpFalse && code[0].A == 0)
            {
                if (n == 5 && code[0].Data == 3 && code[1].Op == RevPatchOp.Literal && code[2].Op == RevPatchOp.Return
                    && code[2].A == code[1].D && code[3].Op == RevPatchOp.Literal && returned == code[3].D)
                {
                    return new RevPatchPlan(RevPatchShape.Select, code[1].Data, code[3].Data);
                }
                if (n == 7 && code[0].Data == 4 && code[1].Op == RevPatchOp.Literal && code[2].Op == RevPatchOp.Move
                    && code[2].A == code[1].D && returned == code[2].D && code[3].Op == RevPatchOp.Jump && code[3].Data == 6
                    && code[4].Op == RevPatchOp.Literal && code[5].Op == RevPatchOp.Move && code[5].A == code[4].D && returned == code[5].D)
                {
                    return new RevPatchPlan(RevPatchShape.Select, code[1].Data, code[4].Data);
                }
            }

            // 整型二次式 b + m*x + q*x*x。第二项暂存期间第三项不得覆盖它。
            if (arguments == 4 && n == 6 && code[0].Op == RevPatchOp.MulI && code[0].A == 2 && code[0].B == 0
                && code[1].Op == RevPatchOp.AddI && code[1].A == 1 && code[1].B == code[0].D
                && code[2].Op == RevPatchOp.MulI && code[2].A == 3 && code[2].B == 0 && code[2].D != code[1].D
                && code[3].Op == RevPatchOp.MulI && code[3].A == code[2].D && code[3].B == 0 && code[3].D != code[1].D
                && code[4].Op == RevPatchOp.AddI && code[4].A == code[1].D && code[4].B == code[3].D && returned == code[4].D)
            {
                return new RevPatchPlan(RevPatchShape.QuadraticI);
            }
            return default;
        }
    }
}
