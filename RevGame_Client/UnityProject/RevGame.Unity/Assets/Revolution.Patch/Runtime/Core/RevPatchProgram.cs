// ============================================================
// RevPatchProgram.cs —— 已验规则执行入口。常用算式走宿主已有的机器码，其余指令按调用预算解释。
// 位置：Assets/Revolution.Patch/Runtime/Core
// 调用桥只传四字节的值，误算、异常输入或预算耗尽时返回 false，业务回到原来的纯函数。
// ============================================================
using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Revolution
{
    /// <summary>一条方法的不可变执行计划。生成的强类型桥持有一次调用的引用，计数不会改变业务结果。</summary>
    public sealed partial class RevPatchProgram
    {
        /// <summary>加载时已验证并展开的指令，不需要再次反序列化。</summary>
        private readonly RevPatchInstruction[] _code;
        /// <summary>执行时的栈空间按此值申请，最多 128 个四字节槽。</summary>
        private readonly int _registers;
        /// <summary>输入参数所占的前缀长度，后面的槽是临时值。</summary>
        private readonly int _arguments;
        /// <summary>浮点型返回值不能把非有限数交给外部布局、时钟或其他服务。</summary>
        private readonly bool _returnsFloat;
        /// <summary>加载期识别出的表达式模板，未识别时使用通用解释器。</summary>
        private readonly RevPatchPlan _plan;
        /// <summary>只有指令结构与该安装包自带的 C# 模板完全一致时为真。</summary>
        private readonly bool _hasTemplate;
        /// <summary>只统计主动打开诊断后发生的尝试次数。</summary>
        private long _calls;
        /// <summary>记录被拒绝的结果数，包含未打开命中计数的时段。</summary>
        private long _failures;
        /// <summary>最后一次回退的静态原因文本，多个调用方同时失败时仅供排查。</summary>
        private volatile string _lastError;

        /// <summary>仅允许装配已经通过签名、类型、控制流检查的操作。</summary>
        internal RevPatchProgram(RevPatchSlot slot, RevPatchInstruction[] code, int registers, int arguments, bool template)
        {
            _code = code;
            _registers = registers;
            _arguments = arguments;
            _returnsFloat = slot.Signature.StartsWith("float(", StringComparison.Ordinal);
            _plan = RevPatchPlan.Match(code, arguments);
            _hasTemplate = template;
        }

        /// <summary>本次程序实例的已记录调用次数，只有开启 CollectMetrics 才增长。</summary>
        public long Calls
        {
            get
            {
                return Interlocked.Read(ref _calls);
            }
        }

        /// <summary>因算术错误或超预算而应由宿主回退的次数。</summary>
        public long Failures
        {
            get
            {
                return Interlocked.Read(ref _failures);
            }
        }

        /// <summary>返回性能和错误诊断文本；仅供低频 GM 或构建工具调用。</summary>
        public string Describe()
        {
            return $"路径={(_hasTemplate ? "AOT" : _plan.Shape.ToString())} 指令={_code.Length} 寄存器={_registers} 记录调用={Calls} 回退={Failures} 最近错误={_lastError ?? "无"}";
        }

        /// <summary>生成桥调用此方法再进入安装包中已有的强类型模板，未匹配时继续走短表达式或解释器。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryEnterTemplate()
        {
            if (!_hasTemplate)
            {
                return false;
            }
            if (RevPatch.CollectMetrics)
            {
                Interlocked.Increment(ref _calls);
            }
            return true;
        }

        /// <summary>模板入口仅按已经匹配的固定指令序号读取常量，不接受补丁传入的数组或动态调用目标。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int LiteralBits(int index)
        {
            return _code[index].Data;
        }

        /// <summary>模板放弃非有限或越界的结果。生成桥只回退一次到宿主原生方法，不再次解释同一程序。</summary>
        public void RejectTemplate()
        {
            Reject("预编译公式的数值超出安全范围", out _);
        }

        /// <summary>单参数调用桥使用此入口，避免为一个乘法构造八个参数。小数使用 BitConverter 原始位往返。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryUnary(out int result, int arg)
        {
            if (_arguments != 1)
            {
                return Reject("参数个数不匹配", out result);
            }
            if (RevPatch.CollectMetrics)
            {
                Interlocked.Increment(ref _calls);
            }
            return RunSimple(out result, arg);
        }

        /// <summary>由生成桥按签名提供最多八个原始 32 位输入。失败时丢弃临时结果，桥调用内置的同签名方法。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryExecute(out int result, int a0 = 0, int a1 = 0, int a2 = 0, int a3 = 0, int a4 = 0, int a5 = 0, int a6 = 0, int a7 = 0)
        {
            if (RevPatch.CollectMetrics)
            {
                Interlocked.Increment(ref _calls);
            }
            if (_plan.Shape == RevPatchShape.QuadraticI)
            {
                result = unchecked(a1 + a2 * a0 + a3 * a0 * a0);
                return true;
            }
            if (_plan.Shape != RevPatchShape.Interpreter)
            {
                return RunSimple(out result, a0);
            }
            return Interpret(out result, a0, a1, a2, a3, a4, a5, a6, a7);
        }

        /// <summary>只执行加载阶段已完整匹配的操作序列。专用分支与通用解释器共享浮点返回值检查。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool RunSimple(out int result, int arg)
        {
            int first = _plan.First;
            switch (_plan.Shape)
            {
                case RevPatchShape.Constant: result = first; return true;
                case RevPatchShape.Identity: return Finish(arg, out result);
                case RevPatchShape.ScaleI: result = unchecked(arg * first); return true;
                case RevPatchShape.OffsetI: result = unchecked(arg + first); return true;
                case RevPatchShape.AffineI: result = unchecked(arg * first + _plan.Second); return true;
                case RevPatchShape.AtLeastI: result = arg >= first ? 1 : 0; return true;
                case RevPatchShape.Select: result = arg != 0 ? first : _plan.Second; return true;
                case RevPatchShape.ScaleF: return Finish(Bits(Single(arg) * Single(first)), out result);
                case RevPatchShape.OffsetF: return Finish(Bits(Single(arg) + Single(first)), out result);
                case RevPatchShape.AffineF: return Finish(Bits(Single(arg) * Single(first) + Single(_plan.Second)), out result);
                default: return Interpret(out result, arg, 0, 0, 0, 0, 0, 0, 0);
            }
        }

        /// <summary>按原始位解释单精度，不进行小数到整数的舍入，也不创建字节数组。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float Single(int value)
        {
            return RevPatchBits.Unpack(value);
        }

        /// <summary>将单精度保存到四字节寄存器，保留正负零以及精确尾数。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Bits(float value)
        {
            return RevPatchBits.Pack(value);
        }

        /// <summary>浮点指数位全为一时是无穷大或 NaN，不交给游戏实际状态。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool Finish(int raw, out int result)
        {
            if (_returnsFloat && (raw & 0x7f800000) == 0x7f800000)
            {
                return Reject("浮点结果不是有限值", out result);
            }
            result = raw;
            return true;
        }

        /// <summary>错误分支不构造异常或日志风暴，保存稳定文本供 GM 去读。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool Reject(string reason, out int result)
        {
            Interlocked.Increment(ref _failures);
            _lastError = reason;
            result = 0;
            return false;
        }
    }
}
