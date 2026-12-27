// ============================================================
// RevPatchBits.cs —— 避免 Unity Mono 在每次转接单精度参数时进入未内联的 BitConverter 调用。
// 位置：Assets/Revolution.Patch/Runtime/Core
// 只重叠两个四字节的纯值字段，不允许引用和指针混排，也不涉及网络字节序。
// ============================================================
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Revolution
{
    /// <summary>生成调用桥和解释器共用的无数组、无装箱单精度位转换。</summary>
    public static class RevPatchBits
    {
#if UNITY_5_3_OR_NEWER
        /// <summary>显式布局的本地值只在当前调用栈上使用，避免多线程共用临时存储。</summary>
        [StructLayout(LayoutKind.Explicit, Size = 4)]
        private struct Word
        {
            /// <summary>从同一存储位置读取或写入整数原始位。</summary>
            [FieldOffset(0)] internal int Integer;
            /// <summary>从同一存储位置读取或写入单精度值。</summary>
            [FieldOffset(0)] internal float Number;
        }
#endif

        /// <summary>将单精度参数按二进制位放进四字节寄存器，不四舍五入。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Pack(float value)
        {
#if UNITY_5_3_OR_NEWER
            Word word = default;
            word.Number = value;
            return word.Integer;
#else
            return BitConverter.SingleToInt32Bits(value);
#endif
        }

        /// <summary>还原单精度数值，不申请字节数组。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Unpack(int value)
        {
#if UNITY_5_3_OR_NEWER
            Word word = default;
            word.Integer = value;
            return word.Number;
#else
            return BitConverter.Int32BitsToSingle(value);
#endif
        }
    }
}
