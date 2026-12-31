using System;

namespace RevGame.Pvp.Duel
{
    /// <summary>联机每席一个发送队列。按钮按采集顺序等待，新方向只在真正发包时采样。</summary>
    internal sealed class DuelInputStream
    {
        // 服务器模式每席保留十六个待封口按钮，方向不占用槽位。
        internal const int Width = 16;
        // 兼容单整数发送的局域网路径。
        internal const int LegacyWidth = 5;
        // 单调方向序号独立于按钮确认窗口。
        private int _motion;
        // 环形计时记录只用于诊断，不能参与战斗逻辑。
        private readonly long[] _sentAt = new long[32];
        // 最近一次累计确认中最晚发出的按钮耗时。
        internal long AckMs { get; private set; }
        // 首次发出时的按钮排队毫秒数。
        internal long QueueMs { get; private set; }
        // 统计按钮无法取得序号的次数。
        internal int FullCount { get; private set; }

        // 接收确认只减少重复上行，正式确认和历史释放仍以同号权威帧为准。
        internal int ReceivedThrough { get; private set; }
        // 收到较早的推送时不能倒退本席接收上界。
        internal void ObserveReceipt(int received)
        {
            if (received > ReceivedThrough && received <= Last)
            {
                ReceivedThrough = received;
            }
        }

        // 最近一百二十八次按键的主线程排队和已封确认耗时，统计时才复制排序。
        private readonly long[] _queueTime = new long[128];
        // 同一批回执包含多次输入时逐个记账。
        private readonly long[] _confirmTime = new long[128];
        // 排队采样总数。
        private int _queuedSamples;
        // 已确认采样总数。
        private int _confirmedSamples;

        // 仅供按需诊断，不在每个渲染帧分配。
        internal long P95(bool confirmation)
        {
            int count = Math.Min(_queueTime.Length, confirmation ? _confirmedSamples : _queuedSamples);
            if (count == 0)
            {
                return 0;
            }
            var sorted = new long[count];
            Array.Copy(confirmation ? _confirmTime : _queueTime, sorted, count);
            Array.Sort(sorted);
            return sorted[(count * 95 + 99) / 100 - 1];
        }

        // 不重置发送时间，未确认的按钮仍能计算耗时。
        internal void ResetStats()
        {
            FullCount = Dropped = 0;
            AckMs = QueueMs = 0;
            _queuedSamples = _confirmedSamples = 0;
        }

        // 每个字只含按钮。零按钮时也能发方向，两个标记字支持重发完整未确认区间。
        internal void PrepareLive(DuelRequest request, int input, long now)
        {
            bool add = (input & ~3) != 0 && Pending < Width;
            if (!add && (input & ~3) != 0)
            {
                FullCount++;
            }
            request.motionStamp = (++_motion << 2) | (input & 3);
            request.inputFrame = Last + (add ? 1 : 0);
            request.buttonsA = request.buttonsB = 1;
            int start = Math.Max(_acked, ReceivedThrough);
            for (int i = request.inputFrame - start - 1; i >= 0; i--)
            {
                int id = start + 1 + i;
                var saved = _sent[id % Width];
                int word = id > Last ? input & ~3 : now > saved.Until ? Skip : saved.Input;
                if (i < 8)
                {
                    request.buttonsA = (request.buttonsA << 6) | word;
                }
                else
                {
                    request.buttonsB = (request.buttonsB << 6) | word;
                }
            }
        }
        // 非法方向和招式组合，专门表示此序号已过期，不允许送入原生内核。
        internal const int Skip = 63;
        // 一秒上限只管还未被权威接纳的按钮，不续期已接纳招式。
        private const int LifetimeMs = 1000;
        // 未送按钮独立排队，同一采样的跳跃与招式保留在一个六位字中。
        private readonly (int Buttons, long Until)[] _queue = new (int, long)[16];
        // 尚未封口确认的原始输入，按绝对序号取模。
        private readonly (int Input, long Until)[] _sent = new (int, long)[Width];
        // 队首索引，只有首次上行成功或明确过期才前移。
        private int _head;
        // 已经从同帧回执确认的最大序号。
        private int _acked;
        // 本地等待首次发送的按钮数。
        internal int Count { get; private set; }
        // 最近一次成功上行的新序号，重发不会增加。
        internal int Last { get; private set; }
        // 正在等待封帧确认的输入数。
        internal int Pending => Last - _acked;
        // 首次发包前写入原始剩余期限，重启不会给旧按钮重新计时。
        internal long HeadUntil => Count == 0 ? 0 : _queue[_head].Until;
        // 因过期或容量不足未能首次送出的按钮数。
        internal int Dropped { get; private set; }
        // 发送包中额外携带的历史字数量。
        internal int Copies { get; private set; }

        // 经典调用继续使用完整待发容量，按钮字与序号策略维持原契约。
        internal void Push(int buttons, long now)
        {
            TryPush(buttons, now, _queue.Length);
        }

        /// <summary>先清过期，再按调用方容量接纳未编号按钮。已编号的发送窗口独立保留。</summary>
        internal bool TryPush(int buttons, long now, int limit)
        {
            Peek(now);
            if (Count >= Math.Min(limit, _queue.Length))
            {
                Dropped++;
                return false;
            }
            _queue[(_head + Count) % _queue.Length] = (buttons, now + LifetimeMs);
            Count++;
            return true;
        }

        // 只查看队首，背压期间仍按最初的采集时刻过期。
        internal int Peek(long now)
        {
            while (Count > 0 && now > _queue[_head].Until)
            {
                Pop();
                Dropped++;
            }
            return Count > 0 ? _queue[_head].Buttons : 0;
        }

        // 移走一个已接单或已过期的按钮。
        private void Pop()
        {
            _head = (_head + 1) % _queue.Length;
            Count--;
        }

        // 低位先放最新输入，向高位追溯到最早未确认序号。满窗时只重发，绝不覆盖。
        internal void Prepare(DuelRequest request, int input, long now)
        {
            int add = Pending < LegacyWidth ? 1 : 0;
            request.inputFrame = Last + add;
            int wire = 1;
            for (int i = 0; i < Pending; i++)
            {
                var saved = _sent[(_acked + 1 + i) % Width];
                wire = (wire << DuelCorePipe.InputBits) | (now > saved.Until ? Skip : saved.Input);
            }
            request.input = add == 0 ? wire : (wire << DuelCorePipe.InputBits) | input;
        }

        // 传输层接单才固化序号。回调可能先确认旧帧，用请求编号识别纯重发。
        internal bool Commit(int sequence, int input, long now)
        {
            Copies += Last - Math.Max(_acked, ReceivedThrough);
            if (sequence <= Last)
            {
                return false;
            }
            bool button = (input & ~3) != 0;
            _sent[sequence % Width] = (input, button ? _queue[_head].Until : now + LifetimeMs);
            _sentAt[sequence % _sentAt.Length] = now;
            Last = sequence;
            if (button)
            {
                QueueMs = now + LifetimeMs - _queue[_head].Until;
                _queueTime[_queuedSamples++ % _queueTime.Length] = QueueMs;
                Pop();
            }
            return true;
        }

        // 回执必须对应已经执行的末帧。旧回包不允许倒退，超前回执不能删掉待发输入。
        internal void Confirm(int sequence, long now = 0)
        {
            if (sequence < 0 || sequence > Last)
            {
                throw new InvalidOperationException("决斗输入确认超出本席发送范围。");
            }
            if (sequence > _acked)
            {
                // 冷恢复缺少原进程的单调发送时间，不能用本次启动时刻补造。
                for (int id = _acked + 1; id <= sequence; id++)
                {
                    long sent = _sentAt[id % _sentAt.Length];
                    if (sent > 0 && now >= sent)
                    {
                        AckMs = now - sent;
                        _confirmTime[_confirmedSamples++ % _confirmTime.Length] = AckMs;
                    }
                }
                _acked = sequence;
                ObserveReceipt(sequence);
            }
        }

        // 冷启动由服务器界定已经收到的范围。只补尚未收到且仍有效的按钮，方向不跨进程延续。
        internal void Restore(int confirmed, int received, int[] ids, int[] words, long[] deadlines, long utc, long now)
        {
            if (confirmed < 0 || received < confirmed || received >= int.MaxValue || received - confirmed > Width ||
                ids.Length != Width || words.Length != Width || deadlines.Length != Width)
            {
                throw new InvalidOperationException("决斗恢复输入边界无效。");
            }
            Last = _acked = confirmed;
            ReceivedThrough = received;
            for (int i = 1; i <= Width && confirmed < int.MaxValue - i; i++)
            {
                int id = confirmed + i;
                int slot = id % Width;
                long remain = deadlines[slot] - utc;
                bool live = id > received && ids[slot] == id && remain > 0 && remain <= LifetimeMs &&
                    DuelCorePipe.ValidInput(words[slot]) && (words[slot] & ~3) != 0;
                _sent[slot] = live ? (words[slot], now + remain) : (Skip, now);
                if (id <= received || live)
                {
                    Last = id;
                }
            }
        }

        // 失焦只清未发按钮，已发部分仍须保持原序号直到确认。
        internal void ClearButtons()
        {
            _head = Count = 0;
        }
    }

    /// <summary>权威侧的有序输入。每席独占固定窗口，按原序号还原重叠包，不把重发当作新的操作。</summary>
    internal sealed partial class DuelOrderedInputs
    {
        // 尚未进入邮箱的连续输入，过期标记只填补缺口，不撤销已接纳内容。
        private readonly int[] _words = new int[DuelInputStream.Width];
        // 已收齐的最大序号，可能领先于邮箱已处理的序号。
        private int _received;
        // 本席确定输入格式后不能用单字绕开连续性检查。
        private bool _ordered;

        // 服务器已经连续收到的最后一个序号，可能尚未执行。
        internal int Received => _received;

        // 恢复时只沿用已封口序号。旧连接未封的部分由新链携带原序号补齐。
        internal void Resume(int sequence)
        {
            _received = sequence;
            _ordered = true;
        }

        // 最新方向只在收到更新时续期，不因旧按钮重发而反向。
        private int _motionStamp;
        // 用逻辑帧记录方向的有效期。
        private int _motionFrame;
        // 随本席回执发布，旧格式不会虚构采样号。
        internal int MotionStamp => _motionStamp;
        // 收包后的下一帧才会读取邮箱。
        internal int MotionFrame => _motionStamp == 0 ? 0 : _motionFrame + 1;

        // 席位换代只保留未消费按钮，新连接从自己的方向序号开始。
        internal void ResetMotion()
        {
            _motionStamp = _motionFrame = 0;
        }

        // 先验证完整按钮批次，再一次提交。重复和乱序包只补连续的新序号。
        internal bool Accept(ref DuelInputMailbox mailbox, DuelRequest request, int frame)
        {
            if (request.motionStamp == 0)
            {
                return _motionStamp == 0 && Offer(ref mailbox, request.inputFrame, request.input, frame);
            }
            int last = request.inputFrame;
            if ((!_ordered && mailbox.Sequence != 0) || request.motionStamp < 4 || (request.motionStamp & 3) == 3 || last < 0 || last == int.MaxValue ||
                last - mailbox.Sequence > _words.Length || request.buttonsA < 1 || request.buttonsB < 1)
            {
                return false;
            }
            Span<int> batch = stackalloc int[DuelInputStream.Width];
            int count = 0;
            for (int half = 0; half < 2; half++)
            {
                long bits = half == 0 ? request.buttonsA : request.buttonsB;
                if (half == 1 && count != 8 && bits != 1)
                {
                    return false;
                }
                while (bits > 1 && count < (half + 1) * 8)
                {
                    int word = (int)(bits & 63);
                    if (word != DuelInputStream.Skip && (word == 0 || (word & 3) != 0 || !DuelCorePipe.ValidInput(word)))
                    {
                        return false;
                    }
                    batch[count++] = word;
                    bits >>= 6;
                }
                if (bits != 1)
                {
                    return false;
                }
            }
            int start = last - count;
            if (start < 0 || start > _received)
            {
                return false;
            }
            for (int i = 0; i < count; i++)
            {
                int id = start + i + 1;
                int old = _words[id % _words.Length];
                if (id > mailbox.Sequence && id <= _received && old != batch[i] &&
                    old != DuelInputStream.Skip && batch[i] != DuelInputStream.Skip)
                {
                    return false;
                }
            }
            for (int id = _received + 1; id <= last; id++)
            {
                _words[id % _words.Length] = batch[id - start - 1];
            }
            _ordered = true;
            _received = Math.Max(last, _received);
            if ((request.motionStamp >> 2) > (_motionStamp >> 2))
            {
                _motionStamp = request.motionStamp;
                _motionFrame = frame;
            }
            return true;
        }

        // 检查整包后再落槽。旧工具的单字输入与新窗口在同一席不能混用。
        internal bool Offer(ref DuelInputMailbox mailbox, int last, int wire, int frame)
        {
            if (last < 1 || last == int.MaxValue || wire < 0)
            {
                return false;
            }
            if (wire <= DuelCorePipe.InputMask)
            {
                if (_ordered || !DuelCorePipe.ValidInput(wire))
                {
                    return false;
                }
                mailbox.Stage(last, wire, frame);
                return true;
            }
            if ((!_ordered && mailbox.Sequence != 0) || last - mailbox.Sequence > _words.Length)
            {
                return false;
            }
            int count = 0;
            int bits = wire;
            while (bits > 1 && count < _words.Length)
            {
                int word = bits & DuelCorePipe.InputMask;
                int id = last - count;
                if (id <= 0 || (word != DuelInputStream.Skip && !DuelCorePipe.ValidInput(word)))
                {
                    return false;
                }
                if (id > mailbox.Sequence && id <= _received && word != DuelInputStream.Skip &&
                    _words[id % _words.Length] != DuelInputStream.Skip && _words[id % _words.Length] != word)
                {
                    return false;
                }
                bits >>= DuelCorePipe.InputBits;
                count++;
            }
            if (bits != 1 || last - count > _received)
            {
                return false;
            }
            _ordered = true;
            for (int id = _received + 1; id <= last; id++)
            {
                _words[id % _words.Length] = (wire >> ((last - id) * DuelCorePipe.InputBits)) & DuelCorePipe.InputMask;
            }
            _received = Math.Max(_received, last);
            return true;
        }

        /// <summary>先释放失去上下文的沉踢，再按原顺序接纳至多一个按钮字。合并方向时不会重放已确认输入。</summary>
        internal int Take(ref DuelInputMailbox mailbox, DuelSnapshot before, bool black)
        {
            mailbox.DiscardUnavailableSinkKick(before, black);
            bool used = false;
            while (mailbox.Sequence < _received)
            {
                int next = mailbox.Sequence + 1;
                int word = _words[next % _words.Length];
                if (word == DuelInputStream.Skip)
                {
                    mailbox.Sequence = next;
                    continue;
                }
                if ((word & ~3) != 0)
                {
                    if (used || mailbox.ActionSequence != 0)
                    {
                        break;
                    }
                    used = true;
                }
                mailbox.Stage(next, word, before.Frame);
            }
            if (_motionStamp != 0)
            {
                mailbox.RestoreDirection(_motionStamp & 3, _motionFrame);
            }
            return mailbox.Take(before, black);
        }
    }
}
