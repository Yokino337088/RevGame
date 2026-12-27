#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Revolution
{
    /// <summary>
    /// 只测数值执行。使用编译器生成的随包常量，不碰游戏注册表、缓存和存档。
    /// 输出不包含网络、签名和一次性解码开销。每个样本是整批耗时除以调用数。
    /// </summary>
    public static class RevPatchPerformance
    {
        /// <summary>交错计时的批次数量，避免把某一分钟的 CPU 频率变化只算到某一种路径。</summary>
        private const int Samples = 21;
        /// <summary>同目录 Tests/RevPatch/Bench 中的规则编译结果，由工作流重建后核对。</summary>
        private const string Border = "UlZQMQwMAwADAEJlbmNoLkJvcmRlcmZsb2F0KGZsb2F0KQICAgEBAAAzMzM/DwIAAQAAAAAnAAIAAAAAAA==";
        /// <summary>四参二次式的可信示例字节。</summary>
        private const string Growth = "UlZQMQwUCQAGAEJlbmNoLkdyb3d0aGludChpbnQsaW50LGludCxpbnQpAQEBAQEBAQEBCgQCAAAAAAAIBQEEAAAAAAoGAwAAAAAACgcGAAAAAAAICAUHAAAAACcACAAAAAAA";
        /// <summary>通用条件分支的可信示例字节。</summary>
        private const string Bonus = "UlZQMQsMDwASAEJlbmNoLkJvbnVzaW50KGludCxpbnQpAQEBAQEBAQMDAQMBAQEBAQMAAAcAAAAKBAADAAAAAAgFBAEAAAAAAgIFAAAAAAABBgAAFAAAABcHAAYAAAAAAggHAAAAAAAmAAcACwAAAAEJAAACAAAAFwoBCQAAAAACCAoAAAAAACYACAAPAAAAAQsAAAsAAAAIDAILAAAAACcADAAAAAAAAQ0AAAIAAAAJDgINAAAAACcADgAAAAAA";

        /// <summary>一次对照只拥有自己解码的示例，绝不替换运行中的游戏版本。</summary>
        private sealed class Sample
        {
            /// <summary>每次执行从当前示例取得目标，模拟桥对活动方法的读取。</summary>
            public volatile RevPatchProgram Program;

            /// <summary>预热后交错跑三种路径。未命中在同一桥回退原函数。</summary>
            public string Compare(int rule, int count, string name, string signature, string content)
            {
                var slot = new RevPatchSlot(0, name, signature);
                var program = RevPatchFormat.Decode(Convert.FromBase64String(content), slot);
                var values = new[] { new double[Samples], new double[Samples], new double[Samples] };
                var totals = new long[3];
                var checksums = new int[3];
                for (int round = -2; round < Samples; ++round)
                {
                    for (int turn = 0; turn < 3; turn++)
                    {
                        int mode = (turn + round + 3) % 3;
                        Program = mode == 2 ? program : null;
                        int calls = round < 0 ? 512 : count;
                        long allocated = Allocated();
                        long start = Stopwatch.GetTimestamp();
                        int checksum = Batch(rule, mode == 0, calls);
                        long ticks = Stopwatch.GetTimestamp() - start;
                        long end = Allocated();
                        if (round >= 0)
                        {
                            totals[mode] += allocated < 0 || end < 0 ? -1 : end - allocated;
                            checksums[mode] = checksum;
                            values[mode][round] = ticks * (1e9 / Stopwatch.Frequency) / calls;
                        }
                    }
                }
                var text = new StringBuilder();
                text.Append(name).Append(" ").Append(program.Describe());
                string[] labels = { "原生", "未命中", "命中" };
                for (int i = 0; i < values.Length; i++)
                {
                    Array.Sort(values[i]);
                    text.AppendFormat(CultureInfo.InvariantCulture, "\n{0} P50={1:F2} P95={2:F2} ns/次 分配={3}B 校验和={4}",
                        labels[i], values[i][10], values[i][19], totals[i] < 0 ? "不可用" : totals[i].ToString(), checksums[i]);
                }
                return text.ToString();
            }

            /// <summary>命中时调用补丁内核。直接组跳过桥；回退组保留与已命中组相同的目标读取。</summary>
            private int Batch(int rule, bool native, int count)
            {
                int sum = 0;
                unchecked
                {
                    for (int i = 0; i < count; ++i)
                    {
                        var p = native ? null : Program;
                        int level = i & 63;
                        int chapter = (i >> 4) % 6 + 1;
                        int value;
                        if (rule == 0)
                        {
                            value = p != null && p.TryUnary(out int raw, RevPatchBits.Pack(level))
                                ? raw : RevPatchBits.Pack(NativeBorder(level));
                        }
                        else if (rule == 1)
                        {
                            value = p != null && p.TryExecute(out int raw, level, 100, chapter, 3)
                                ? raw : NativeGrowth(level, 100, chapter, 3);
                        }
                        else
                        {
                            value = p != null && p.TryExecute(out int raw, level, chapter)
                                ? raw : NativeBonus(level, chapter);
                        }
                        sum = sum * 31 + value;
                    }
                }
                return sum;
            }
        }

        /// <summary>收集当前线程托管分配。平台不支持计数时明确返回不可用。</summary>
        private static long Allocated()
        {
            try
            {
                return GC.GetAllocatedBytesForCurrentThread();
            }
            catch (NotSupportedException)
            {
                return -1;
            }
            catch (NotImplementedException)
            {
                return -1;
            }
        }

        /// <summary>保留独立原生函数的同参调用，不允许编译器直接把整批输入折叠成常数。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float NativeBorder(float source)
        {
            return source * .70f;
        }

        /// <summary>二次曲线的直接 C# 对照。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int NativeGrowth(int level, int basis, int slope, int quadratic)
        {
            return basis + slope * level + quadratic * level * level;
        }

        /// <summary>条件奖励的直接 C# 对照，计算顺序与规则源保持一致。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int NativeBonus(int level, int chapter)
        {
            int points = level * 7 + chapter;
            if (level >= 20 && chapter >= 2)
            {
                return points + 11;
            }
            return points - 2;
        }

        /// <summary>在编辑态或开发包空闲时单独运行。结果含校验和，不能作为实际战斗帧或整条桥延时。</summary>
        public static string Compare(int count = 8192)
        {
            if (count < 1024 || count > 65536)
            {
                throw new ArgumentOutOfRangeException(nameof(count), "每批次数须在 1024 到 65536 之间。");
            }
            var sample = new Sample();
            return $"每路径 {Samples} 批，每批 {count} 次，分配为全部批次合计。命中统计开关={RevPatch.CollectMetrics}\n"
                + sample.Compare(0, count, "Bench.Border", "float(float)", Border) + "\n"
                + sample.Compare(1, count, "Bench.Growth", "int(int,int,int,int)", Growth) + "\n"
                + sample.Compare(2, count, "Bench.Bonus", "int(int,int)", Bonus);
        }
    }
}
#endif
