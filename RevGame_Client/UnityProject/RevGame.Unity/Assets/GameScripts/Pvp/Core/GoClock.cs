// 纯逻辑围棋时钟。外层用单调时钟测量一手耗时，本类不读取 DateTime，也不自行启线程或计时器。
using System;

namespace RevGame.Pvp
{
    /// <summary>可复制的时钟快照；单位秒。网络通常重放每手 elapsedMs，快照用于本地保存与测试。</summary>
    public struct GoClockSnapshot
    {
        /// <summary>黑白双方开局各自的主用时，单位为秒。</summary>
        public double MainSeconds;
        /// <summary>进入读秒后每一段的时长，单位为秒。</summary>
        public double ByoyomiSeconds;
        /// <summary>开局配置的每方读秒段数。</summary>
        public int ByoyomiCount;
        /// <summary>黑方已经提交到快照的剩余主用时，单位为秒。</summary>
        public double BlackMainRemaining;
        /// <summary>白方已经提交到快照的剩余主用时，单位为秒。</summary>
        public double WhiteMainRemaining;
        /// <summary>快照记录的黑方剩余读秒段数。</summary>
        public int BlackPeriods;
        /// <summary>快照记录的白方剩余读秒段数。</summary>
        public int WhitePeriods;
        /// <summary>快照中的黑方超时标记，供恢复时重建结算状态。</summary>
        public bool BlackTimedOut;
        /// <summary>快照中的白方超时标记，供恢复时重建结算状态。</summary>
        public bool WhiteTimedOut;
    }

    /// <summary>
    /// 每局一份、两色各自计时。只有已提交的落子/pass 才 Advance 一次；显示调用 Peek，不累计扣两遍。
    /// 主时限耗尽进入日式读秒；每消耗完整周期丢掉一次，落子后最后未用尽周期回满。
    /// </summary>
    public sealed class GoClock
    {
        /// <summary>本局配置的每方主用时，用秒表示并用于校验恢复数据。</summary>
        private readonly double _mainSeconds;
        /// <summary>本局每段读秒的秒数，主用时耗尽后按此分段。</summary>
        private readonly double _byoyomiSeconds;
        /// <summary>本局开局给每方预留的读秒段数。</summary>
        private readonly int _byoyomiCount;
        /// <summary>按阵营枚举值索引已提交的主用时，编号零预留给无阵营。</summary>
        private readonly double[] _main = new double[3];
        /// <summary>按阵营枚举值保存尚可使用的读秒段数。</summary>
        private readonly int[] _periods = new int[3];
        /// <summary>按阵营存放已经确认的超时状态，供结算查询和快照恢复使用。</summary>
        private readonly bool[] _timedOut = new bool[3];

        /// <summary>所有时间数值由配置传入；数组长度 3 只是 Empty/Black/White 的协议结构。</summary>
        public GoClock(double mainSeconds, double byoyomiSeconds, int byoyomiCount)
        {
            if (!ValidSeconds(mainSeconds) || !ValidSeconds(byoyomiSeconds) || byoyomiSeconds <= 0 || byoyomiCount < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(mainSeconds), "主时限须非负，读秒周期与次数须为正数。");
            }
            _mainSeconds = mainSeconds;
            _byoyomiSeconds = byoyomiSeconds;
            _byoyomiCount = byoyomiCount;
            _main[1] = mainSeconds;
            _main[2] = mainSeconds;
            _periods[1] = byoyomiCount;
            _periods[2] = byoyomiCount;
        }

        /// <summary>
        /// 提交该方这一手的完整思考时长（秒）。false 表示参数非法/该方已超时，状态不变；
        /// 本次刚耗尽时间仍返回 true，并通过 IsTimedOut 报告，外层据此生成确定的超时命令。
        /// </summary>
        public bool Advance(GoSide side, double elapsedSeconds)
        {
            if (!ValidSide(side) || !ValidSeconds(elapsedSeconds) || _timedOut[(int)side])
            {
                return false;
            }
            Read(side, elapsedSeconds, out double mainRemaining, out int periods, out _, out bool timedOut);
            _main[(int)side] = mainRemaining;
            _periods[(int)side] = periods;
            _timedOut[(int)side] = timedOut;
            return true;
        }

        /// <summary>当前主时限剩余，主时限为零时返回本次读秒剩余；不修改时钟，可每帧用于显示。</summary>
        public double PeekRemaining(GoSide side, double elapsedSeconds = 0)
        {
            if (!ValidSide(side) || !ValidSeconds(elapsedSeconds))
            {
                return 0;
            }
            Read(side, elapsedSeconds, out double mainRemaining, out _, out double periodRemaining, out bool timedOut);
            return timedOut ? 0 : mainRemaining > 0 ? mainRemaining : periodRemaining;
        }

        /// <summary>预览扣除本手已过时间后的读秒段数，参数非法时返回零，预览不提交到棋钟。</summary>
        public int PeekPeriods(GoSide side, double elapsedSeconds = 0)
        {
            if (!ValidSide(side) || !ValidSeconds(elapsedSeconds))
            {
                return 0;
            }
            Read(side, elapsedSeconds, out _, out int periods, out _, out _);
            return periods;
        }

        /// <summary>返回该方已经提交的剩余主用时，单位为秒，非法阵营返回零。</summary>
        public double MainRemaining(GoSide side)
        {
            return ValidSide(side) ? _main[(int)side] : 0;
        }

        /// <summary>用本手经过的秒数试算指定阵营是否超时，试算阶段不写棋钟。</summary>
        public bool IsTimedOut(GoSide side, double elapsedSeconds = 0)
        {
            if (!ValidSide(side) || !ValidSeconds(elapsedSeconds))
            {
                return false;
            }
            Read(side, elapsedSeconds, out _, out _, out _, out bool timedOut);
            return timedOut;
        }

        /// <summary>拷贝双方用时、读秒和超时状态到快照，供同步或复盘重新装入。</summary>
        public GoClockSnapshot Capture()
        {
            return new GoClockSnapshot
            {
                MainSeconds = _mainSeconds,
                ByoyomiSeconds = _byoyomiSeconds,
                ByoyomiCount = _byoyomiCount,
                BlackMainRemaining = _main[1],
                WhiteMainRemaining = _main[2],
                BlackPeriods = _periods[1],
                WhitePeriods = _periods[2],
                BlackTimedOut = _timedOut[1],
                WhiteTimedOut = _timedOut[2]
            };
        }

        /// <summary>快照全量预检再提交；不能让错误的重连包只恢复黑方、白方却仍停在旧时钟。</summary>
        public bool TryRestore(GoClockSnapshot snapshot)
        {
            if (snapshot.MainSeconds != _mainSeconds || snapshot.ByoyomiSeconds != _byoyomiSeconds || snapshot.ByoyomiCount != _byoyomiCount)
            {
                return false;
            }
            if (!ValidState(snapshot.BlackMainRemaining, snapshot.BlackPeriods, snapshot.BlackTimedOut) ||
                !ValidState(snapshot.WhiteMainRemaining, snapshot.WhitePeriods, snapshot.WhiteTimedOut))
            {
                return false;
            }
            _main[1] = snapshot.BlackMainRemaining;
            _main[2] = snapshot.WhiteMainRemaining;
            _periods[1] = snapshot.BlackPeriods;
            _periods[2] = snapshot.WhitePeriods;
            _timedOut[1] = snapshot.BlackTimedOut;
            _timedOut[2] = snapshot.WhiteTimedOut;
            return true;
        }

        /// <summary>按相同计时规则和快照复制一个独立棋钟，调用方可在副本上试算。</summary>
        public GoClock Clone()
        {
            GoClock clone = new GoClock(_mainSeconds, _byoyomiSeconds, _byoyomiCount);
            clone.TryRestore(Capture());
            return clone;
        }

        /// <summary>从已提交的棋钟试算本手时间，先扣主用时，超出部分换算为读秒段数和超时标记。</summary>
        private void Read(GoSide side, double elapsed, out double mainRemaining, out int periods, out double periodRemaining, out bool timedOut)
        {
            int index = (int)side;
            // 先从这一方已经提交的主用时扣，本手多出的部分才进入读秒段数判断。
            mainRemaining = Math.Max(0, _main[index] - elapsed);
            periods = _periods[index];
            periodRemaining = _byoyomiSeconds;
            timedOut = _timedOut[index];
            if (timedOut)
            {
                periodRemaining = 0;
                return;
            }
            if (elapsed <= _main[index] && _main[index] > 0)
            {
                return;
            }
            double overtime = Math.Max(0, elapsed - _main[index]);
            // 先比较总预算，避免恶意巨大 elapsed 在逐周期循环里拖慢主线程或整数转换溢出。
            if (overtime >= _byoyomiSeconds * periods)
            {
                periods = 0;
                periodRemaining = 0;
                timedOut = true;
                return;
            }
            int used = (int)Math.Floor(overtime / _byoyomiSeconds);
            periods -= used;
            periodRemaining = _byoyomiSeconds - (overtime - used * _byoyomiSeconds);
        }

        /// <summary>校验恢复的单方时间状态是否符合本局主用时、读秒段数和超时约定。</summary>
        private bool ValidState(double mainRemaining, int periods, bool timedOut)
        {
            if (!ValidSeconds(mainRemaining) || mainRemaining > _mainSeconds || periods < 0 || periods > _byoyomiCount)
            {
                return false;
            }
            return timedOut ? mainRemaining == 0 && periods == 0 : periods > 0;
        }

        /// <summary>校验秒数是有限且非负的数，避免计时计算得到无效结果。</summary>
        private static bool ValidSeconds(double seconds)
        {
            return seconds >= 0 && !double.IsNaN(seconds) && !double.IsInfinity(seconds);
        }

        /// <summary>判断该阵营是否为黑方或白方，只有持棋方有可索引的棋钟。</summary>
        private static bool ValidSide(GoSide side)
        {
            return side == GoSide.Black || side == GoSide.White;
        }
    }
}
