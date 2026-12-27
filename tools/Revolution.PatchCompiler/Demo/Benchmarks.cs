// ============================================================
// Benchmarks.cs —— 同进程、同公式、同输入分别测原生 C#、无补丁桥、有补丁桥。
// 位置：Revolution.PatchCompiler/Demo
// 输入随迭代变化，输出校验和要消费。只计纯调用区间，不把文件、预热和日志混到执行时间里。
// ============================================================
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RevPatchExample;
using UpdatedRules = RevPatchRevision.ExampleRules;

namespace Revolution.PatchCompiler
{
    /// <summary>本地 .NET 算术微基准，用于跟踪相对成本。不能代替 Unity IL2CPP 真机和游戏整帧测量。</summary>
    internal static class Benchmarks
    {
        /// <summary>以静态泛型调用两种实现，内层循环不分配 delegate 或 object[]。</summary>
        private interface ICase
        {
            /// <summary>直接调用编译进当前程序的同一公式。</summary>
            static abstract int Native(int i);
            /// <summary>调用框架生成的强类型入口。</summary>
            static abstract int ThroughBridge(int i);
        }

        /// <summary>单精度乘法，采集浮点原始位作为结果，保留正负零差异。</summary>
        private readonly struct Border : ICase
        {
            /// <summary>使用循环变化的边距调用原函数。</summary>
            public static int Native(int i)
            {
                return BitConverter.SingleToInt32Bits(ExampleRules.PanelBorder(i & 255));
            }

            /// <summary>使用完全相同的边距经调用桥取值。</summary>
            public static int ThroughBridge(int i)
            {
                return BitConverter.SingleToInt32Bits(ExampleRulesPatch.PanelBorder(i & 255));
            }
        }

        /// <summary>用交替布尔值走两条动画分支。</summary>
        private readonly struct Scale : ICase
        {
            /// <summary>直接选择动画缩放系数。</summary>
            public static int Native(int i)
            {
                return BitConverter.SingleToInt32Bits(ExampleRules.IntroScale((i & 1) != 0));
            }

            /// <summary>经生成桥选择同一系数。</summary>
            public static int ThroughBridge(int i)
            {
                return BitConverter.SingleToInt32Bits(ExampleRulesPatch.IntroScale((i & 1) != 0));
            }
        }

        /// <summary>四个实际变化的整数参数，测量二次曲线计算。</summary>
        private readonly struct Experience : ICase
        {
            /// <summary>直接计算经验门槛。</summary>
            public static int Native(int i)
            {
                return ExampleRules.ExperienceNeeded(i & 63, i & 255, (i >> 2) & 31, (i >> 6) & 3);
            }

            /// <summary>经生成桥计算同一经验门槛。</summary>
            public static int ThroughBridge(int i)
            {
                return ExampleRulesPatch.ExperienceNeeded(i & 63, i & 255, (i >> 2) & 31, (i >> 6) & 3);
            }
        }

        /// <summary>真实多分支表达式，含整数、单精度、布尔、短路和固定数学函数。</summary>
        private readonly struct Points : ICase
        {
            /// <summary>直接计算本次得分。</summary>
            public static int Native(int i)
            {
                return ExampleRules.Points(i & 127, (i >> 1) & 15, (i & 1) != 0, 1f + (i & 7) * .25f);
            }

            /// <summary>经生成桥计算相同得分。</summary>
            public static int ThroughBridge(int i)
            {
                return ExampleRulesPatch.Points(i & 127, (i >> 1) & 15, (i & 1) != 0, 1f + (i & 7) * .25f);
            }
        }

        /// <summary>同一乘法公式改为新版比例，直接用修改稿 C# 与手机会读到的字节码比较。</summary>
        private readonly struct ChangedBorder : ICase
        {
            /// <summary>调用修改稿中的新边距系数。</summary>
            public static int Native(int i)
            {
                return BitConverter.SingleToInt32Bits(UpdatedRules.PanelBorder(i & 255));
            }

            /// <summary>同样输入通过安装包的固定桥调用新补丁。</summary>
            public static int ThroughBridge(int i)
            {
                return Border.ThroughBridge(i);
            }
        }

        /// <summary>积分上下限和判定门槛变化，方法的分支和语句结构不变。</summary>
        private readonly struct ChangedPoints : ICase
        {
            /// <summary>调用修改稿中的新积分规则。</summary>
            public static int Native(int i)
            {
                return UpdatedRules.Points(i & 127, (i >> 1) & 15, (i & 1) != 0, 1f + (i & 7) * .25f);
            }

            /// <summary>同一桥接收新的常量值。</summary>
            public static int ThroughBridge(int i)
            {
                return Points.ThroughBridge(i);
            }
        }

        /// <summary>直接给经验公式新增分支，用来单独报告不能使用原模板的真实解释成本。</summary>
        private readonly struct ChangedExperience : ICase
        {
            /// <summary>原生参照也执行新增分支，避免拿新补丁与较短的旧公式比较。</summary>
            public static int Native(int i)
            {
                return UpdatedRules.ExperienceNeeded(i & 63, i & 255, (i >> 2) & 31, (i >> 6) & 3);
            }

            /// <summary>安装包调用桥保持不变，控制流修改由通用解释器执行。</summary>
            public static int ThroughBridge(int i)
            {
                return Experience.ThroughBridge(i);
            }
        }

        /// <summary>每个计时样本连续执行的调用数，足够摊薄计时器读数开销。</summary>
        private const int Count = 250000;
        /// <summary>奇数次轮换顺序采样，中位数降低系统调度抖动的影响。</summary>
        private const int Samples = 15;

        /// <summary>在两条独立循环里直接调用对应公式，通过返回的累积值防止死代码删除。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Loop<T>(bool useBridge, int start) where T : struct, ICase
        {
            int checksum = 0;
            if (useBridge)
            {
                for (int i = start; i < start + Count; i++)
                {
                    checksum = unchecked(checksum + T.ThroughBridge(i));
                }
            }
            else
            {
                for (int i = start; i < start + Count; i++)
                {
                    checksum = unchecked(checksum + T.Native(i));
                }
            }
            return checksum;
        }

        /// <summary>按轮次轮换原生、未命中、激活顺序。计时窗口内不做补丁切换、文件读取或断言。</summary>
        private static void Measure<T>(string id, RevPatchSet active, bool changed = false) where T : struct, ICase
        {
            // 修改稿不测未命中的旧公式，因为它本来就会产生不同结果。
            int modes = changed ? 2 : 3;
            var samples = new[] { new double[Samples], new double[Samples], new double[Samples] };
            var allocations = new long[3];
            var sums = new int[3];
            for (int round = -6; round < Samples; round++)
            {
                for (int order = 0; order < modes; order++)
                {
                    int mode = (round + order + 6) % modes;
                    if (mode == modes - 1)
                    {
                        RevPatch.Activate(active);
                    }
                    else
                    {
                        RevPatch.Reset();
                    }
                    long bytes = GC.GetAllocatedBytesForCurrentThread();
                    long before = Stopwatch.GetTimestamp();
                    int checksum = Loop<T>(mode != 0, 257 * (round + 6));
                    long elapsed = Stopwatch.GetTimestamp() - before;
                    long created = GC.GetAllocatedBytesForCurrentThread() - bytes;
                    if (round >= 0)
                    {
                        sums[mode] = unchecked(sums[mode] * 31 + checksum);
                        allocations[mode] += created;
                        samples[mode][round] = elapsed * 1e9 / Stopwatch.Frequency / Count;
                    }
                }
            }
            RevPatch.Activate(active);
            Console.WriteLine(RevPatch.Details(id));
            string[] names = changed ? new[] { "native-new", "patch-new" } : new[] { "native", "unpatched", "patched" };
            for (int i = 0; i < modes; i++)
            {
                Array.Sort(samples[i]);
                double median = samples[i][Samples / 2];
                double ratio = median / samples[0][Samples / 2];
                Console.WriteLine($"  {names[i],-10} median={median:F2} ns/call ratio={ratio:F2}x allocated={allocations[i]} B checksum={sums[i]}");
            }
        }

        /// <summary>用相同的 C# 源码编译出真实 RVP 文件并激活。相同输入保证原生与补丁路径的结果可比较。</summary>
        internal static void Run()
        {
            RevPatchCatalog.RegisterAll();
            RevPatch.CollectMetrics = false;
            var active = RevPatch.Prepare(Showcase.Build(false).Programs.Values);
            Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}  warmup=6 samples={Samples} calls/sample={Count} metrics=off");
            try
            {
                Measure<Border>("Demo.PanelBorder", active);
                Measure<Scale>("Demo.IntroScale", active);
                Measure<Experience>("Demo.ExperienceNeeded", active);
                Measure<Points>("Demo.Points", active);
                Console.WriteLine("改动后同一份规则的原生 C# 与 RVP1 激活对照");
                var changed = RevPatch.Prepare(Showcase.Build(true).Programs.Values);
                Measure<ChangedBorder>("Demo.PanelBorder", changed, true);
                Measure<ChangedPoints>("Demo.Points", changed, true);
                Measure<ChangedExperience>("Demo.ExperienceNeeded", changed, true);
            }
            finally
            {
                RevPatch.Reset();
            }
        }
    }
}
