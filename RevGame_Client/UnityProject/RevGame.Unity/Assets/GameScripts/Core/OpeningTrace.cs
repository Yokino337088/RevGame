#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace RevGame.Core
{
    /// <summary>隔离局首击窗口。从大厅开始到首击下一帧停止，只在读回时排序，不把临时负载带进正式游戏。</summary>
    public static class OpeningTrace
    {
        /// <summary>接单后依次记录加载、布阵、开战至交火和首击帧。每帧只归入一个区间。</summary>
        private static readonly List<double>[] Windows = { new List<double>(2048), new List<double>(2048), new List<double>(2048), new List<double>(1) };
        /// <summary>当前阶段，负数表示没有采样。</summary>
        private static int _phase = -1;
        /// <summary>同一个游戏宿主 Update 的上次时间。</summary>
        private static long _last;
        /// <summary>第一次真实反馈所属游戏帧。</summary>
        private static int _hit;
        /// <summary>上一帧结算起始到结束的毫秒数。</summary>
        private static double _tick;
        /// <summary>只计首次交火帧的表现和借用。</summary>
        private static double _feedback;
        /// <summary>首批申请数量。</summary>
        private static int _requests;
        /// <summary>直接命中局内备用对象的次数。</summary>
        private static int _held;
        /// <summary>限制布阵时借出的数量，模拟预算提前耗尽。负数不限制。</summary>
        public static int Limit { get; private set; } = -1;
        /// <summary>隔离玩法可按同一帧数停在准备界面，对照玩家立即开始或稍后开始。</summary>
        public static int Hold { get; private set; }
        /// <summary>仅首次交火当前帧接受新增数据。</summary>
        public static bool Hitting => _phase == 3;
        /// <summary>真实完成的试播步骤。</summary>
        private static int _steps;
        /// <summary>最重一帧预热耗时。</summary>
        private static double _peak;
        /// <summary>只在读取时记录当前脚本环境，不参与热路径。</summary>
        private static readonly string Domain = Guid.NewGuid().ToString("N");
        /// <summary>预热累计耗时。</summary>
        private static double _total;
        /// <summary>没有分到余量的尝试帧数。</summary>
        private static int _missed;

        /// <summary>只在隔离窗口更新，避免跨盘带入数据。</summary>
        public static void Work(int step, double peak, double total, int missed)
        {
            if (_phase >= 0)
            {
                _steps = Math.Max(_steps, step);
                _peak = peak;
                _total = total;
                _missed = missed;
            }
        }

        /// <summary>单轮参数有效期到显式清理或退出播放。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            _phase = -1;
            Limit = -1;
            Hold = 0;
        }

        /// <summary>大厅接单。固定帧数和限额只作用于测试夹具及布阵准备，不干预攻击或显示预算。</summary>
        public static string Begin(int limit, int hold)
        {
            if (_phase >= 0 || limit < -1 || limit > 256 || hold < 0 || hold > 180)
            {
                throw new InvalidOperationException("先清理旧窗口，布阵借用上限为 -1 到 256，停留为 0 到 180 帧");
            }
            foreach (var window in Windows)
            {
                window.Clear();
            }
            _hit = _requests = _held = 0;
            _tick = _feedback = _peak = _total = 0;
            _steps = _missed = 0;
            Hold = hold;
            Limit = limit;
            _phase = 0;
            _last = Stopwatch.GetTimestamp();
            return "started";
        }

        /// <summary>只向前标记，不把未就绪的旧场景算作交火。</summary>
        public static void Mark(int phase)
        {
            if (_phase >= 0 && phase > _phase && phase <= 3)
            {
                _phase = phase;
                if (phase == 3)
                {
                    _hit = Time.frameCount;
                }
            }
        }

        /// <summary>更新边界读取一次。首击发生时区间归首击，避免在两个阶段重复计算。</summary>
        public static void Sample()
        {
            if (_phase < 0)
            {
                return;
            }
            long now = Stopwatch.GetTimestamp();
            var window = Windows[_phase];
            window.Add((now - _last) * 1000d / Stopwatch.Frequency);
            _last = now;
            if (_phase == 3 || window.Count >= 12000)
            {
                _phase = -1;
            }
        }

        /// <summary>记录同帧同步战斗步骤，不叠加其内部的通知。</summary>
        public static void Tick(double ms)
        {
            if (Hitting)
            {
                _tick += ms;
            }
        }

        /// <summary>记录首帧晚更新或无尽每次真实启动。</summary>
        public static void Feedback(long start, bool request, bool held)
        {
            if (Hitting)
            {
                _feedback += (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                _requests += request ? 1 : 0;
                _held += held ? 1 : 0;
            }
        }

        /// <summary>每段单独统计帧数、累计时间和长尾；未观测到的阶段保留空值。</summary>
        private static object Stats(List<double> values)
        {
            if (values.Count == 0)
            {
                return null;
            }
            double[] sorted = values.ToArray();
            Array.Sort(sorted);
            double total = 0;
            int slow = 0;
            foreach (double ms in sorted)
            {
                total += ms;
                slow += ms >= 30 ? 1 : 0;
            }
            return new Dictionary<string, object>
            {
                ["n"] = sorted.Length, ["total"] = total, ["slow"] = slow,
                ["p95"] = sorted[(int)Math.Ceiling(sorted.Length * .95) - 1], ["max"] = sorted[sorted.Length - 1]
            };
        }

        /// <summary>首击后统一返回各阶段数据。未捕获到首击时不声明完成。</summary>
        public static object State()
        {
            return new Dictionary<string, object>
            {
                ["done"] = _hit > 0 && _phase < 0, ["frame"] = _hit, ["limit"] = Limit, ["hold"] = Hold,
                ["load"] = Stats(Windows[0]), ["setup"] = Stats(Windows[1]), ["lead"] = Stats(Windows[2]),
                ["hit"] = Stats(Windows[3]), ["tick"] = _tick, ["feedback"] = _feedback,
                ["domain"] = Domain, ["steps"] = _steps, ["peak"] = _peak, ["spent"] = _total, ["missed"] = _missed,
                ["requests"] = _requests, ["held"] = _held
            };
        }
    }
}
#endif
