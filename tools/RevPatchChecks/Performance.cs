using RevGame.Patches;
using Revolution;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CandidateRules = RevGame.PreviewCases.GameRules;

namespace RevGame.RevPatchChecks
{
    /// <summary>
    /// 独立 .NET 性能对照，直接链接本仓宿主、真实生成桥及其配套静态模板。
    /// 所有输入只在内存内计算，不连接玩家、不写存档，不能作为游戏帧或 IL2CPP 证据。
    /// </summary>
    internal static class Performance
    {
        /// <summary>每批输入规模，循环期间不分配数组。</summary>
        private const int Count = 100000;
        /// <summary>已排序样本的中位数取 10，P95 取 19，均从零编号。</summary>
        private const int Samples = 21;

        /// <summary>原生和补丁处理同一个整数下标生成的各项实参。泛型值类型避免每次调用走委托。</summary>
        private interface IRule
        {
            /// <summary>按同一版 C# 直接执行。</summary>
            static abstract int Direct(int n);
            /// <summary>通过游戏实际生成的强类型方法入口执行。</summary>
            static abstract int Bridge(int n);
        }

        /// <summary>选章页允许的布尔判断，分别比较原生、没有覆盖以及相同结构的模板执行。</summary>
        private readonly struct Menu : IRule
        {
            /// <summary>每次使用递增输入，覆盖已解锁、完成、已有推荐等多种情况。</summary>
            public static int Direct(int n)
            {
                return GameRules.Recommend(n % 6 + 1, 4, (n & 1) != 0, (n & 2) != 0, (n & 4) != 0) ? 1 : 0;
            }

            /// <summary>相同输入直接交给选章桥。</summary>
            public static int Bridge(int n)
            {
                return GameRulesPatch.Recommend(n % 6 + 1, 4, (n & 1) != 0, (n & 2) != 0, (n & 4) != 0) ? 1 : 0;
            }
        }

        /// <summary>真实修改稿把默认顺序 0 换成 2。原生对照也必须用修改后的同一个函数。</summary>
        private readonly struct Opening : IRule
        {
            /// <summary>空规则本来就非常短，保留函数调用并在记录里明确这一条件。</summary>
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static int Direct(int n)
            {
                return CandidateRules.OpeningOrder(n % 3);
            }

            /// <summary>性能对照两端都付出一次不可内联的调用成本，避免编译器把常数的整轮循环折叠掉。</summary>
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static int Bridge(int n)
            {
                return GameRulesPatch.OpeningOrder(n % 3);
            }
        }

        /// <summary>章末力量对比新增分支，测同一批非恒定输入下通用解释器的代价。</summary>
        private readonly struct Reward : IRule
        {
            /// <summary>直接调用变化稿，而非安装包内旧公式。</summary>
            public static int Direct(int n)
            {
                return CandidateRules.Outnumbered((n & 15) + 1, (n >> 3) % 19, 3) ? 1 : 0;
            }

            /// <summary>使用真实结算入口所依赖的同名生成桥。</summary>
            public static int Bridge(int n)
            {
                return GameRulesPatch.Outnumbered((n & 15) + 1, (n >> 3) % 19, 3) ? 1 : 0;
            }
        }

        /// <summary>一个样本只走一条路径。每次返回值都进入校验和，不在计时中打印。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Loop<T>(int start, bool bridge) where T : struct, IRule
        {
            int sum = 0;
            if (bridge)
            {
                for (int n = start; n < start + Count; n++)
                {
                    sum += T.Bridge(n);
                }
            }
            else
            {
                for (int n = start; n < start + Count; n++)
                {
                    sum += T.Direct(n);
                }
            }
            return sum;
        }

        /// <summary>先预热再轮换顺序。变化稿只比较语义等价的两方，不把旧公式伪装成新版未命中。</summary>
        private static void Measure<T>(string id, RevPatchSet set, bool changed) where T : struct, IRule
        {
            string[] names = changed ? new[] { "native-new", "patch-new" } : new[] { "native", "unpatched", "patch" };
            var times = new double[names.Length][];
            var sums = new long[names.Length];
            var bytes = new long[names.Length];
            for (int phase = 0; phase < names.Length; phase++)
            {
                times[phase] = new double[Samples];
            }
            for (int round = -6; round < Samples; round++)
            {
                for (int step = 0; step < names.Length; step++)
                {
                    int mode = (round + step + 6) % names.Length;
                    if (mode == names.Length - 1)
                    {
                        RevPatch.Activate(set);
                    }
                    else
                    {
                        RevPatch.Reset();
                    }
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    long stamp = Stopwatch.GetTimestamp();
                    int sum = Loop<T>(257 * (round + 6), mode > 0);
                    long ticks = Stopwatch.GetTimestamp() - stamp;
                    long delta = GC.GetAllocatedBytesForCurrentThread() - before;
                    if (round >= 0)
                    {
                        times[mode][round] = ticks * 1e9 / Stopwatch.Frequency / Count;
                        sums[mode] += sum;
                        bytes[mode] += delta;
                    }
                }
            }
            RevPatch.Activate(set);
            Console.WriteLine(RevPatch.Details(id));
            for (int i = 0; i < names.Length; i++)
            {
                Array.Sort(times[i]);
                Console.WriteLine($"{names[i]} p50={times[i][10]:F2} p95={times[i][19]:F2} ns/call allocated={bytes[i]} B checksum={sums[i]}");
            }
        }

        /// <summary>只有 --bench 选择此路径。命令退出前撤销所有隔离的活动规则，不与功能回归混跑。</summary>
        internal static void Compare(RevPatchSet same, RevPatchSet changed)
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture} warmup=6 samples={Samples} count={Count}");
            RevPatch.CollectMetrics = false;
            try
            {
                Measure<Menu>("Menu.Recommend", same, false);
                Measure<Opening>("Endless.OpeningOrder", changed, true);
                Measure<Reward>("Campaign.Outnumbered", changed, true);
            }
            finally
            {
                RevPatch.Reset();
            }
        }
    }
}
