using System;

namespace RevGame.Pvp.Duel
{
    /// <summary>联机每席一个发送队列。按钮按采集顺序等待，新方向只在真正发包时采样。</summary>
    internal sealed class DuelInputStream
    {
        // 五个六位字加一位结束标记仍是正整数，沿用现有传输字段。
        internal const int Width = 5;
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

        // 按单调时间接纳按钮。队满保留前面的操作，不让新招式顶掉旧招式。
        internal void Push(int buttons, long now)
        {
            Peek(now);
            if (Count == _queue.Length)
            {
                Dropped++;
                return;
            }
            _queue[(_head + Count) % _queue.Length] = (buttons, now + LifetimeMs);
            Count++;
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
            int add = Pending < Width ? 1 : 0;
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
            Copies += Pending;
            if (sequence <= Last)
            {
                return false;
            }
            bool button = (input & ~3) != 0;
            _sent[sequence % Width] = (input, button ? _queue[_head].Until : now + LifetimeMs);
            Last = sequence;
            if (button)
            {
                Pop();
            }
            return true;
        }

        // 回执必须对应已经执行的末帧。旧回包不允许倒退，超前回执不能删掉待发输入。
        internal void Confirm(int sequence)
        {
            if (sequence < 0 || sequence > Last)
            {
                throw new InvalidOperationException("决斗输入确认超出本席发送范围。");
            }
            _acked = Math.Max(_acked, sequence);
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

        // 同一帧可合并方向。遇到第二次点按或上一招仍在等待，保留它及其后续序号给下一帧。
        internal int Take(ref DuelInputMailbox mailbox, DuelSnapshot before, bool black)
        {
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
            return mailbox.Take(before, black);
        }
    }
}
