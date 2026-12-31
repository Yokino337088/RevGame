using System;
using RevGame.Pvp.Duel;

namespace RevGame.Pvp
{
    /// <summary>本机决斗的方向采样来源。按在触屏上的攻击可以收尾键盘手势，反之亦然。</summary>
    internal enum DuelInputSource
    {
        // 当前没有设备持有方向串。
        None,
        // 键盘在一次 Update 合并方向电平。
        Keyboard,
        // 左杆方向和右手按键都来自触屏或鼠标事件。
        Touch
    }

    /// <summary>HUD 和键盘共用的物理按键身份，与线路请求槽各自演进。</summary>
    internal enum DuelPhysicalButton
    {
        // 此次采样没有攻击或跳跃边沿。
        None,
        // J 或普攻按钮，可作为三个方向指令的收尾。
        Jab,
        // K 或鸦袭按钮。
        Raven,
        // L 或掠羽按钮。
        Sweep,
        // I 或鸦宴按钮。
        Feast,
        // 触屏独立跳跃，键盘同批次跳跃另外合并。
        Jump
    }

    /// <summary>v10 已有的线路攻击槽。二、三段普攻依然由核心从槽 1 派生。</summary>
    internal enum DuelRequestSlot
    {
        // 请求字无攻击，仍可带方向或跳跃。
        None = 0,
        // 普攻请求。
        Jab = 1,
        // 鸦袭请求。
        Raven = 2,
        // 鸦宴请求。
        Feast = 3,
        // 掠羽请求。
        Sweep = 4,
        // 二段踢命中后请求沉踢。
        SinkKick = DuelCorePipe.SinkKickRequest,
        // 中立或旋踢后请求挑羽。
        RisingFeather = DuelCorePipe.RisingFeatherRequest
    }

    /// <summary>本机手势版本内的规则编号，诊断用编号不进入封帧。</summary>
    internal enum DuelMotionRule
    {
        // 直按动作，或普攻没有完整方向串。
        Direct,
        // 236J。
        M01,
        // 214J。
        M02,
        // 236236J，包含规定的返回路径。
        M03,
        // 二段踢确认起手后，重新输入下再按 J。
        B05,
        // 技巧模式的 623K。
        B06,
        // 两种模式共有的简化挑羽 2K。
        B06Down
    }

    /// <summary>方向串的分隔与诊断原因。权限、能量和实际命中仍由业务观察。</summary>
    internal enum DuelCommandReason
    {
        // 此事件没有附加原因。
        None,
        // 权威确认该席已经转身。
        FacingChanged,
        // 最近的非中立方向换了设备。
        DeviceChanged,
        // 键盘左右同时按住。
        OpposedKeys,
        // 摇杆进入上、左上或右上。
        Upward,
        // 此次跳跃先消费方向历史。
        Jump,
        // 时钟倒退，旧方向时间不能继续比较。
        ClockReset,
        // 本机这一席受到权威命中。
        Hit,
        // 失焦、关闭控件或离开本局。
        ControlsCleared,
        // 重连期间废弃旧物理输入。
        Recovering,
        // 当前没有可操作席位或已切换对局。
        InvalidContext,
        // 同一边沿已处理。
        Duplicate,
        // 同一键盘采样批次内优先级更低的攻击键。
        SimultaneousSuppressed
    }

    /// <summary>一次入环的方向变化。绝对方向用于核对设备，匹配使用进入时的相对方向。</summary>
    internal readonly struct DuelMotionSample
    {
        // 由本席识别器发出的递增采集号。
        internal readonly long Sequence;
        // 本局单调毫秒。
        internal readonly long TimeMs;
        // 样本进入时最后确认的逻辑帧。
        internal readonly int Frame;
        // 本机输入代次，分隔失焦、受击和重连。
        internal readonly long Epoch;
        // 进入时的确认朝向，1 向右，-1 向左。
        internal readonly int Facing;
        // 键盘或左杆。
        internal readonly DuelInputSource Source;
        // 屏幕方向，按小键盘方位编号。
        internal readonly int World;
        // 按进入时朝向换算的小键盘方向。
        internal readonly int Relative;

        /// <summary>捕获本次方向变化的原始数据，仅保存值，不持有设备或战斗世界。</summary>
        internal DuelMotionSample(long sequence, long timeMs, int frame, long epoch, int facing, DuelInputSource source, int world)
        {
            Sequence = sequence;
            TimeMs = timeMs;
            Frame = frame;
            Epoch = epoch;
            Facing = facing;
            Source = source;
            World = world;
            // 左向只对调每一行的首尾两列，中列及行号保持原值。
            int column = (world - 1) % 3;
            Relative = facing == 1 ? world : world + 2 * (1 - column);
        }
    }

    /// <summary>操作者的一次边沿与匹配结果。每个结果至多提交一个请求槽，可附带同批次跳跃。</summary>
    internal readonly struct DuelResolvedPress
    {
        // 本机一次边沿的采集号。零保留给没有物理事件身份的旧调用者。
        internal readonly long Sequence;
        // 匹配当时所属的采集代次。
        internal readonly long Epoch;
        // 最后确认帧。实际交给核心的帧在服务稍后确定。
        internal readonly int Frame;
        // 按下时间，本局单调毫秒。
        internal readonly long TimeMs;
        // 首个匹配方向的时间，直按时等于按下时间。
        internal readonly long StartedMs;
        // 末键来自键盘或触屏。
        internal readonly DuelInputSource Source;
        // 完整方向串所属设备，直按时为空。
        internal readonly DuelInputSource DirectionSource;
        // 实际按下的物理键。
        internal readonly DuelPhysicalButton Button;
        // 转成 v10 输入字前的攻击槽。
        internal readonly DuelRequestSlot Slot;
        // 跳跃可随本次唯一的攻击请求，也可单发。
        internal readonly bool Jump;
        // 命中的手势编号或直按。
        internal readonly DuelMotionRule Rule;
        // 沉踢所依附的二段踢起手帧。其它输入不使用此字段。
        internal readonly int OriginFrame;

        /// <summary>构造一次可提交给服务的映射结果，同时保留原始按键供 HUD 和诊断使用。</summary>
        internal DuelResolvedPress(long sequence, long epoch, int frame, long timeMs, long startedMs, DuelInputSource source,
            DuelInputSource directionSource, DuelPhysicalButton button, DuelRequestSlot slot, bool jump, DuelMotionRule rule,
            int originFrame = 0)
        {
            Sequence = sequence;
            Epoch = epoch;
            Frame = frame;
            TimeMs = timeMs;
            StartedMs = startedMs;
            Source = source;
            DirectionSource = directionSource;
            Button = button;
            Slot = slot;
            Jump = jump;
            Rule = rule;
            OriginFrame = originFrame;
        }
    }

    /// <summary>一次只识别本席输入。视图持有两路定长历史，调用方提供已确认朝向及本局单调时间。</summary>
    internal sealed class DuelMotionRecognizer
    {
        // 可查询的本机输入规则版本，与核心版本无关。
        internal const int RuleVersion = 2;
        // 每路最多保留的方向变化数。
        internal const int HistoryCapacity = 32;
        // 方向历史的时间上限，单位毫秒。
        private const int HistoryMs = 600;
        // 包含中途回中和尾部松杆，恰好 45 毫秒仍有效。
        private const int NeutralMs = 45;
        // 方向的最后一次进入到攻击边沿的最大毫秒数。
        private const int TailMs = 100;
        // 两个必要方向之间最多间隔的毫秒数。
        private const int DirectionGapMs = 130;
        // 键盘离散轴及摇杆归一化轴的最大绝对值。
        internal const int AxisScale = 1000;
        // 从中间带进入方向的最小偏转半径，以千分之一半径表示。
        private const int EnterRadius = 300;
        // 小于等于该半径归中。
        private const int ReleaseRadius = 180;
        // tan(22.5°) 的千分比，用整数保留边界等号。
        private const int SectorSlope = 414;
        // 世界小键盘方向的中心。
        private const int Neutral = 5;

        /// <summary>方向规则由预定义方向串、收尾键及唯一的线路请求组成。</summary>
        private readonly struct Rule
        {
            // 固定诊断编号。
            internal readonly DuelMotionRule Id;
            // 从第一个必要方向到末键的最大时间，单位毫秒。
            internal readonly int TotalMs;
            // 实际观察到的方向按先后排列。
            internal readonly string Path;
            // 唯一输出的现有请求槽。
            internal readonly DuelRequestSlot Slot;
            // 直接比较物理收尾键，长短指令只在同一按键内竞争。
            internal readonly DuelPhysicalButton Button;

            /// <summary>装配内置规则，构造时检查输入串和 v10 槽范围。</summary>
            internal Rule(DuelMotionRule id, string path, int totalMs, DuelRequestSlot slot, DuelPhysicalButton button = DuelPhysicalButton.Jab)
            {
                if (string.IsNullOrEmpty(path) || totalMs <= 0 || totalMs > HistoryMs ||
                    (int)slot < 1 || (int)slot > DuelCorePipe.MaxActionInput || id == DuelMotionRule.Direct)
                {
                    throw new ArgumentException("决斗方向指令的路径、时间或请求槽无效。");
                }
                foreach (char direction in path)
                {
                    if (direction < '1' || direction > '6' || direction == '5')
                    {
                        throw new ArgumentException("决斗方向指令含有无效方向。");
                    }
                }
                Id = id;
                TotalMs = totalMs;
                Path = path;
                Slot = slot;
                Button = button;
            }
        }

        // 次序固定为最长指令、严格路径、规则编号。同一 ID 的第二条路径是唯一允许的绕回。
        private static readonly Rule[] Rules =
        {
            new Rule(DuelMotionRule.M03, "236236", 520, DuelRequestSlot.Feast),
            new Rule(DuelMotionRule.M03, "2363236", 520, DuelRequestSlot.Feast),
            new Rule(DuelMotionRule.M01, "236", 300, DuelRequestSlot.Raven),
            new Rule(DuelMotionRule.M02, "214", 300, DuelRequestSlot.Sweep),
            new Rule(DuelMotionRule.B06, "623", 320, DuelRequestSlot.RisingFeather, DuelPhysicalButton.Raven)
        };
        // 两种控制方案均提供这两个明确的下压入口，使用相同的末键宽限。
        private static readonly Rule SinkKick = new Rule(DuelMotionRule.B05, "2", 100, DuelRequestSlot.SinkKick);
        // 短入口同样使用实际进入下方向的时间。
        private static readonly Rule RisingFeatherDown = new Rule(DuelMotionRule.B06Down, "2", 100, DuelRequestSlot.RisingFeather, DuelPhysicalButton.Raven);

        /// <summary>启动时检查方向表。严格规则 ID 和路径唯一，M03 只容许一条同槽绕回。</summary>
        static DuelMotionRecognizer()
        {
            for (int i = 0; i < Rules.Length; i++)
            {
                for (int earlier = 0; earlier < i; earlier++)
                {
                    Rule current = Rules[i];
                    Rule prior = Rules[earlier];
                    bool returnPath = current.Id == DuelMotionRule.M03 && current.Path == "2363236" &&
                        prior.Path == "236236" && current.Slot == prior.Slot && current.TotalMs == prior.TotalMs;
                    if ((current.Path == prior.Path && current.Button == prior.Button) || (current.Id == prior.Id && !returnPath))
                    {
                        throw new InvalidOperationException("决斗方向指令的编号或匹配路径重复。");
                    }
                }
            }
        }

        /// <summary>一台设备的定长环。清串仍记住当前电平，避免把保持的方向写成一次新偏转。</summary>
        private sealed class History
        {
            // 按采集顺序倒查，写满只覆盖最早的样本。
            private readonly DuelMotionSample[] _samples = new DuelMotionSample[HistoryCapacity];
            // 下一次写入的数组位置。
            private int _write;
            // 环内可用的方向数，从零至容量上限。
            internal int Count { get; private set; }
            // 该设备当前真实处于的世界扇区。
            internal int Held = Neutral;
            // 键盘冲突只在刚形成时切断另一设备，持续按住不重复切断。
            internal bool Opposed;

            /// <summary>加入一次变化，返回是否覆盖最早记录。</summary>
            internal bool Add(DuelMotionSample sample)
            {
                bool overwritten = Count == _samples.Length;
                _samples[_write] = sample;
                _write = (_write + 1) % _samples.Length;
                if (!overwritten)
                {
                    Count++;
                }
                return overwritten;
            }

            /// <summary>按从新到旧的次序读取。调用方确保偏移小于 Count。</summary>
            internal DuelMotionSample Newest(int offset)
            {
                return _samples[(_write + _samples.Length - 1 - offset) % _samples.Length];
            }

            /// <summary>淘汰超过完整手势时间范围的最老记录。保持电平和最近样本的实际进入时刻。</summary>
            internal void DiscardBefore(long oldestMs)
            {
                while (Count > 0 && Newest(Count - 1).TimeMs < oldestMs)
                {
                    Count--;
                }
            }

            /// <summary>撤销历史，硬中断时也忘掉设备电平及冲突标记。</summary>
            internal void Clear(bool release)
            {
                Count = 0;
                if (release)
                {
                    Held = Neutral;
                    Opposed = false;
                }
            }
        }

        // 两个来源只共享消费边界，环和持有方向各自独立。
        private readonly History _keyboard = new History();
        // 只在左杆的真实触点回调里写入。
        private readonly History _touch = new History();
        // 最近一次有效非中立方向所在的设备。
        private DuelInputSource _active;
        // 已为方向变化和按键发出的最大本机采集号。
        private long _sequence;
        // 最后处理的攻击或跳跃采集号，防止同一个边沿重复派发。
        private long _lastPress;
        // 最近一次采样时间，初始为负以接受零毫秒测试向量。
        private long _lastMs = -1;
        // 当前已确认的世界方向，首次上下文同步前为零。
        private int _facing;
        // 时钟倒退那一条采样的方向可能来自旧派发，只对齐 held，不作为新手势的第一步。
        private bool _rebaseDirection;
        // 当前采集代次，由服务在清理与确认中更新。
        private long _epoch;
        // 本机采样发生的累计环覆盖次数。
        internal int Overwritten { get; private set; }

        /// <summary>在方向和末键入口比对上下文。换边保留 held，已按住的方向须离开后才能重新入串。</summary>
        internal DuelCommandReason Synchronize(long epoch, int facing, long timeMs)
        {
            DuelCommandReason reason = DuelCommandReason.None;
            if (facing != 1 && facing != -1)
            {
                reason = DuelCommandReason.InvalidContext;
            }
            else if (timeMs < _lastMs)
            {
                reason = DuelCommandReason.ClockReset;
            }
            else if (_facing != 0 && _facing != facing)
            {
                reason = DuelCommandReason.FacingChanged;
            }
            if (reason != DuelCommandReason.None || _epoch != epoch)
            {
                Reset(release: false);
            }
            _rebaseDirection = reason == DuelCommandReason.ClockReset;
            _facing = facing;
            _epoch = epoch;
            _lastMs = timeMs;
            return reason;
        }

        /// <summary>清掉双方设备的方向前缀与活动设备。硬中断时同步归中，序号永不回卷。</summary>
        internal void Reset(bool release)
        {
            _active = DuelInputSource.None;
            _keyboard.Clear(release);
            _touch.Clear(release);
        }

        /// <summary>分配下一次物理边沿的身份。重复派发必须沿用原序号。</summary>
        internal long NextSequence()
        {
            return ++_sequence;
        }

        /// <summary>根据整型半径与扇区边界量化世界方向。中间带沿用上一次扇区。</summary>
        internal static int Quantize(int x, int y, int held)
        {
            int lengthSquared = x * x + y * y;
            if (lengthSquared <= ReleaseRadius * ReleaseRadius)
            {
                return Neutral;
            }
            if (lengthSquared < EnterRadius * EnterRadius)
            {
                return held;
            }
            int a = Math.Abs(x);
            int b = Math.Abs(y);
            int horizontal = x < 0 ? -1 : 1;
            int vertical = y < 0 ? -3 : 3;
            if (AxisScale * b <= SectorSlope * a)
            {
                return Neutral + horizontal;
            }
            if (AxisScale * a <= SectorSlope * b)
            {
                return Neutral + vertical;
            }
            return Neutral + horizontal + vertical;
        }

        /// <summary>更新一路输入。仅记录真实变化，重复轮询同一个方向不会续期。</summary>
        internal bool FeedDirection(DuelInputSource source, int x, int y, bool opposed, int frame,
            out DuelMotionSample sample, out DuelCommandReason reason)
        {
            sample = default;
            reason = DuelCommandReason.None;
            if ((_facing != 1 && _facing != -1) || source == DuelInputSource.None)
            {
                return false;
            }
            History history = source == DuelInputSource.Keyboard ? _keyboard : _touch;
            if (opposed)
            {
                if (!history.Opposed)
                {
                    Reset(release: false);
                    history.Held = Neutral;
                    history.Opposed = true;
                    reason = DuelCommandReason.OpposedKeys;
                }
                return false;
            }
            history.Opposed = false;
            int world = Quantize(x, y, history.Held);
            if (_rebaseDirection)
            {
                history.Held = world;
                return false;
            }
            if (world == history.Held)
            {
                return false;
            }
            history.Held = world;
            if (world >= 7)
            {
                Reset(release: false);
                reason = DuelCommandReason.Upward;
                return false;
            }
            if (world != Neutral && _active != source)
            {
                if (_active != DuelInputSource.None)
                {
                    reason = DuelCommandReason.DeviceChanged;
                }
                Reset(release: false);
                _active = source;
            }
            if (_active != source)
            {
                return false;
            }
            sample = new DuelMotionSample(NextSequence(), _lastMs, frame, _epoch, _facing, source, world);
            history.DiscardBefore(_lastMs - HistoryMs);
            if (history.Add(sample))
            {
                Overwritten++;
            }
            return true;
        }

        /// <summary>为一个新按下边沿选择唯一结果。包括直按、跳跃及队列拒绝在内，收尾后方向串都已消费。</summary>
        internal bool ResolvePress(DuelInputSource source, DuelPhysicalButton button, bool jump, long sequence, int frame,
            out DuelResolvedPress press, bool technique = true, int secondKickStarted = -1)
        {
            press = default;
            if (sequence <= _lastPress)
            {
                return false;
            }
            _lastPress = sequence;
            jump |= button == DuelPhysicalButton.Jump;
            DuelRequestSlot slot = DirectSlot(button);
            if (_rebaseDirection || (_facing != 1 && _facing != -1) || (slot == DuelRequestSlot.None && !jump))
            {
                Reset(release: false);
                return false;
            }
            DuelMotionRule matched = DuelMotionRule.Direct;
            DuelInputSource directionSource = DuelInputSource.None;
            long startedMs = _lastMs;
            int originFrame = 0;
            if (!jump && _active != DuelInputSource.None)
            {
                History history = _active == DuelInputSource.Keyboard ? _keyboard : _touch;
                history.DiscardBefore(_lastMs - HistoryMs);
                if (TryResolveMotion(history, button, technique, secondKickStarted, out Rule rule, out startedMs))
                {
                    matched = rule.Id;
                    slot = rule.Slot;
                    directionSource = _active;
                    originFrame = matched == DuelMotionRule.B05 ? secondKickStarted : 0;
                }
            }
            press = new DuelResolvedPress(sequence, _epoch, frame, _lastMs, startedMs, source, directionSource, button, slot, jump, matched, originFrame);
            Reset(release: false);
            return true;
        }

        /// <summary>同一个收尾键先查技巧长串，再查两种方案共有的下压入口。</summary>
        private bool TryResolveMotion(History history, DuelPhysicalButton button, bool technique, int secondKickStarted,
            out Rule matched, out long start)
        {
            if (technique)
            {
                foreach (Rule rule in Rules)
                {
                    if (rule.Button == button && TryMatch(history, rule, 0, out start))
                    {
                        matched = rule;
                        return true;
                    }
                }
            }
            if (button == DuelPhysicalButton.Jab && secondKickStarted >= 0 && TryMatch(history, SinkKick, secondKickStarted, out start))
            {
                matched = SinkKick;
                return true;
            }
            if (button == DuelPhysicalButton.Raven && TryMatch(history, RisingFeatherDown, 0, out start))
            {
                matched = RisingFeatherDown;
                return true;
            }
            matched = default;
            start = _lastMs;
            return false;
        }

        /// <summary>物理键到输入槽的唯一映射。跳跃单独编码，不占用攻击槽。</summary>
        internal static DuelRequestSlot DirectSlot(DuelPhysicalButton button)
        {
            return button switch
            {
                DuelPhysicalButton.Jab => DuelRequestSlot.Jab,
                DuelPhysicalButton.Raven => DuelRequestSlot.Raven,
                DuelPhysicalButton.Sweep => DuelRequestSlot.Sweep,
                DuelPhysicalButton.Feast => DuelRequestSlot.Feast,
                _ => DuelRequestSlot.None
            };
        }

        /// <summary>从最新记录倒查一个连续后缀。仅允许短暂回中和双圈专用的返回斜向。</summary>
        private bool TryMatch(History history, Rule rule, int minimumFrame, out long start)
        {
            start = _lastMs;
            int index = 0;
            if (history.Count == 0)
            {
                return false;
            }
            DuelMotionSample newer = history.Newest(0);
            if (newer.Relative == Neutral)
            {
                if (_lastMs - newer.TimeMs > NeutralMs || ++index == history.Count)
                {
                    return false;
                }
                newer = history.Newest(index);
            }
            if (_lastMs - newer.TimeMs > TailMs || newer.Relative != rule.Path[rule.Path.Length - 1] - '0')
            {
                return false;
            }
            // 从右向左匹配。短回中允许跨过一个中心样本，实际方向之间的时间仍从源样本比较。
            long returnDownMs = 0;
            for (int pathIndex = rule.Path.Length - 2; pathIndex >= 0; pathIndex--)
            {
                if (++index >= history.Count)
                {
                    return false;
                }
                DuelMotionSample older = history.Newest(index);
                if (older.Relative == Neutral)
                {
                    if (newer.TimeMs - older.TimeMs > NeutralMs || ++index >= history.Count)
                    {
                        return false;
                    }
                    older = history.Newest(index);
                }
                if (older.Relative != rule.Path[pathIndex] - '0' || newer.TimeMs - older.TimeMs > DirectionGapMs ||
                    _lastMs - older.TimeMs > HistoryMs)
                {
                    return false;
                }
                // 双圈返回经过 3 时，第一圈的 6 到第二圈的 2 合计仍须在 130 毫秒内。
                if (rule.Path.Length == 7 && pathIndex == 3)
                {
                    returnDownMs = newer.TimeMs;
                }
                if (rule.Path.Length == 7 && pathIndex == 2 && returnDownMs - older.TimeMs > DirectionGapMs)
                {
                    return false;
                }
                newer = older;
            }
            start = newer.TimeMs;
            return newer.Frame >= minimumFrame && _lastMs - start <= rule.TotalMs;
        }
    }
}
