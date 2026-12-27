// ============================================================
// RevPatchTypes.cs —— 规则只交换可复制的数字，杜绝把 Unity 对象、文件句柄或委托交给远端逻辑。
// 位置：Assets/Revolution.Patch/Runtime/Core
// 编译器和设备共用这一份编号表。新增或修改编码必须同步升级 RVP 版本，已发布编号不能重用。
// ============================================================
using System;

namespace Revolution
{
    /// <summary>把一个静态纯函数登记为可补丁入口。离线编译器读此标记，运行时不做反射扫描。</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class RevPatchableAttribute : Attribute
    {
        /// <summary>跨 C# 重命名、目录变化和设备构建保持不变的业务标识。</summary>
        public readonly string Id;

        /// <summary>保存调用双方约定的唯一标识，合法性在构建规则和初始化调用桥时各检查一次。</summary>
        public RevPatchableAttribute(string id)
        {
            Id = id;
        }
    }

    /// <summary>每个寄存器只有一种类型。小数按原始位保存，布尔值必须为零或一。</summary>
    internal enum RevPatchType : byte
    {
        /// <summary>有符号 32 位整数。</summary>
        Int = 1,
        /// <summary>IEEE 754 单精度小数。</summary>
        Float = 2,
        /// <summary>逻辑判断结果。</summary>
        Bool = 3
    }

    /// <summary>RVP1 封闭操作集合。允许固定数学运算和局部跳转，无字符串求值、任意方法调用或外部写入。</summary>
    internal enum RevPatchOp : byte
    {
        /// <summary>把立即数写进目标槽。</summary>
        Literal = 1,
        /// <summary>复制相同类型的槽，赋值和条件合流都使用它。</summary>
        Move = 2,
        /// <summary>整数相反数。</summary>
        NegI = 3,
        /// <summary>小数相反数。</summary>
        NegF = 4,
        /// <summary>布尔反转。</summary>
        Not = 5,
        /// <summary>整数转单精度。</summary>
        ToFloat = 6,
        /// <summary>单精度朝零截断为整数。</summary>
        ToInt = 7,
        /// <summary>整数加法。</summary>
        AddI = 8,
        /// <summary>整数减法。</summary>
        SubI = 9,
        /// <summary>整数乘法。</summary>
        MulI = 10,
        /// <summary>整数除法，拒绝零除数和最小值除负一。</summary>
        DivI = 11,
        /// <summary>整数取余。</summary>
        ModI = 12,
        /// <summary>小数加法。</summary>
        AddF = 13,
        /// <summary>小数减法。</summary>
        SubF = 14,
        /// <summary>小数乘法。</summary>
        MulF = 15,
        /// <summary>小数除法。</summary>
        DivF = 16,
        /// <summary>小数取余。</summary>
        ModF = 17,
        /// <summary>整数或布尔值相等。</summary>
        Equal = 18,
        /// <summary>整数或布尔值不等。</summary>
        NotEqual = 19,
        /// <summary>整数严格小于。</summary>
        LessI = 20,
        /// <summary>整数小于等于。</summary>
        LessEqualI = 21,
        /// <summary>整数严格大于。</summary>
        GreaterI = 22,
        /// <summary>整数大于等于。</summary>
        GreaterEqualI = 23,
        /// <summary>单精度相等，按数值比较而非按位比较。</summary>
        EqualF = 24,
        /// <summary>单精度不等。</summary>
        NotEqualF = 25,
        /// <summary>单精度严格小于。</summary>
        LessF = 26,
        /// <summary>单精度小于等于。</summary>
        LessEqualF = 27,
        /// <summary>单精度严格大于。</summary>
        GreaterF = 28,
        /// <summary>单精度大于等于。</summary>
        GreaterEqualF = 29,
        /// <summary>宿主白名单中的整数最小值。</summary>
        MinI = 30,
        /// <summary>宿主白名单中的整数最大值。</summary>
        MaxI = 31,
        /// <summary>宿主白名单中的整数绝对值。</summary>
        AbsI = 32,
        /// <summary>宿主白名单中的单精度最小值。</summary>
        MinF = 33,
        /// <summary>宿主白名单中的单精度最大值。</summary>
        MaxF = 34,
        /// <summary>宿主白名单中的单精度绝对值。</summary>
        AbsF = 35,
        /// <summary>跳到同一方法里的绝对指令序号。</summary>
        Jump = 36,
        /// <summary>条件为真时跳转。</summary>
        JumpTrue = 37,
        /// <summary>条件为假时跳转。</summary>
        JumpFalse = 38,
        /// <summary>从 A 返回结果并结束本次执行。</summary>
        Return = 39
    }

    /// <summary>每条指令固定八字节，加载时一次解码成值类型数组，执行时使用数字下标定位参数。</summary>
    internal readonly struct RevPatchInstruction
    {
        /// <summary>决定哪些字段有效以及输入输出的合法类型。</summary>
        internal readonly RevPatchOp Op;
        /// <summary>目的寄存器序号，流程指令必须为零。</summary>
        internal readonly byte D;
        /// <summary>左操作数、跳转条件或返回值。</summary>
        internal readonly byte A;
        /// <summary>右操作数，非二元运算必须为零。</summary>
        internal readonly byte B;
        /// <summary>立即数原始位或绝对跳转目标，普通运算必须为零。</summary>
        internal readonly int Data;

        /// <summary>统一构造编码器和解码器共享的只读指令。</summary>
        internal RevPatchInstruction(RevPatchOp op, byte d = 0, byte a = 0, byte b = 0, int data = 0)
        {
            Op = op;
            D = d;
            A = a;
            B = b;
            Data = data;
        }
    }
}
