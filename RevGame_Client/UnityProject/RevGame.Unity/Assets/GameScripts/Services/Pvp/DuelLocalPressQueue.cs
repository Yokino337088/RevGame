using RevGame.Pvp.Duel;

namespace RevGame.Pvp
{
    /// <summary>本机技巧模式的两格攻击缓冲。PvpService 按目标逻辑帧取用，跳跃走已有的独立通道。</summary>
    internal sealed class DuelLocalPressQueue
    {
        // 包括等待资格的队首。同槽的多个真实边沿可分别占位。
        internal const int Capacity = 2;
        // 按下后的四个逻辑帧有效，截止帧仍可交给核心。
        internal const int ValidFrames = 4;

        /// <summary>保存待执行攻击及它的最后一个有效目标帧。</summary>
        private readonly struct Entry
        {
            // 从物理边沿已经解析完毕的攻击请求。
            internal readonly DuelResolvedPress Press;
            // 允许移交给服务意图锁存的最后一个逻辑帧。
            internal readonly int ValidThrough;

            /// <summary>用接纳时的确认帧计算一次期限。后续等待不会推迟此期限。</summary>
            internal Entry(DuelResolvedPress press)
            {
                Press = press;
                ValidThrough = press.Frame + ValidFrames;
            }
        }

        // 环随服务首次启用技巧模式时分配。Poll 不分配。
        private readonly Entry[] _entries = new Entry[Capacity];
        // 只有已锁存、已过期或被清理的攻击才从该位置移走。
        private int _head;
        // 当前尚未锁存的攻击数。
        internal int Count { get; private set; }
        // 开发回执可查尚未锁存的攻击槽。空队列为零。
        internal int HeadAction => Count == 0 ? 0 : (int)_entries[_head].Press.Slot;

        /// <summary>调用方先回收过期队首。满时拒绝最新按下，原有两项顺序保持。</summary>
        internal bool TryEnqueue(DuelResolvedPress press)
        {
            if (Count == Capacity)
            {
                return false;
            }
            _entries[(_head + Count) % Capacity] = new Entry(press);
            Count++;
            return true;
        }

        /// <summary>按下次待构造的逻辑帧检查过期。只在目标帧超过期限时删除。</summary>
        internal bool TryExpire(int next, out DuelResolvedPress press)
        {
            if (Count > 0 && next > _entries[_head].ValidThrough)
            {
                press = Pop();
                return true;
            }
            press = default;
            return false;
        }

        /// <summary>由服务在构造新一帧时调用。只转交队首，能量与实际起手归原生核心。</summary>
        internal bool TryTake(DuelSnapshot snapshot, bool black, out DuelResolvedPress press)
        {
            if (Count > 0 && snapshot.CanTakeAction(black, (int)_entries[_head].Press.Slot))
            {
                press = Pop();
                return true;
            }
            press = default;
            return false;
        }

        /// <summary>原二段踢被打断、错过取消资格或已经换招后，消费失效的沉踢并让后续输入继续。</summary>
        internal bool TryDiscardInterrupted(DuelSnapshot snapshot, bool black, out DuelResolvedPress press)
        {
            if (Count > 0 && !PvpService.DuelPressContextIsCurrent(snapshot, black, _entries[_head].Press))
            {
                press = Pop();
                return true;
            }
            press = default;
            return false;
        }

        /// <summary>受击或离场丢弃未锁存的请求，当前帧的稳定意图归服务持有。</summary>
        internal void Clear()
        {
            _head = Count = 0;
        }

        /// <summary>移走队首一次，给下一次观察留下后续攻击。</summary>
        private DuelResolvedPress Pop()
        {
            DuelResolvedPress press = _entries[_head].Press;
            _head = (_head + 1) % Capacity;
            Count--;
            return press;
        }
    }
}
