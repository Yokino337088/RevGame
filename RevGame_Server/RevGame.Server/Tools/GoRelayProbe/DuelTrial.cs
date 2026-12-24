using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Fantasy.Async;
using RevGame.Pvp.Duel;

namespace Fantasy;

/// <summary>只在探针中通过当前 Fantasy 版本的只读属性采样 KCP，不修改内核或访问私有原生布局。</summary>
internal sealed class LinkVitals
{
    // 每连接只解析一次托管对象和属性，连接销毁后不再读取。
    private readonly object _engine;
    // 缓存数值属性访问入口。
    private readonly Dictionary<string, PropertyInfo> _fields;
    // 连续发现乱序积压的起点。
    private long _since = -1;
    // 当前最早缺口的传输序号。
    private long _missing;
    // 最近采样的传输层计时与队列峰值。
    internal long Srtt, Rto, Timeout, SendQueue, SendBuffer, ReceiveQueue, ReceiveBuffer, MaxBlock;
    // 用于扣除握手阶段的超时重传。
    private readonly long _base;

    // 显式检查绑定，不允许探针静默报告全零指标。
    internal LinkVitals(GoLoadPeer peer)
    {
        _engine = peer.Network.GetType().GetField("_kcp", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(peer.Network)
            ?? throw new InvalidOperationException("Fantasy KCP 适配器改变");
        _fields = _engine.GetType().GetProperties().ToDictionary(x => x.Name);
        _base = Read("Transmissions");
    }

    // 只读取 KCP 包装类公开的计数器。
    private long Read(string key) => Convert.ToInt64(_fields[key].GetValue(_engine));

    // 乱序接收缓冲非空且连续序号未动，得到队头等待的采样下界。
    internal void Observe(long now)
    {
        if (!Convert.ToBoolean(_fields["IsSet"].GetValue(_engine)))
        {
            throw new InvalidOperationException("采样期间连接已销毁");
        }
        Srtt = Read("RxSrtt");
        Rto = Read("RxRto");
        Timeout = Read("Transmissions") - _base;
        SendQueue = Math.Max(SendQueue, Read("SendQueueCount"));
        SendBuffer = Math.Max(SendBuffer, Read("SendBufferCount"));
        ReceiveQueue = Math.Max(ReceiveQueue, Read("ReceiveQueueCount"));
        long buffered = Read("ReceiveBufferCount");
        ReceiveBuffer = Math.Max(ReceiveBuffer, buffered);
        long next = Read("ReceiveNext");
        if (buffered == 0 || _missing != next)
        {
            _since = -1;
        }
        if (buffered > 0)
        {
            _missing = next;
            if (_since < 0)
            {
                _since = now;
            }
            MaxBlock = Math.Max(MaxBlock, now - _since);
        }
    }
}

/// <summary>一席试验，接收实时数据和可靠补帧两路输入，按相同按钮号统计。</summary>
internal sealed class DuelTrial : IDisposable
{
    // 复用两席共同时间轴。
    internal readonly Stopwatch Clock;
    // 所属控制会话。
    internal readonly GoLoadPeer Peer;
    // 独立 KCP 的可选会话。
    internal GoLoadPeer Extra;
    // 生产使用的鉴权、探测和回退逻辑。
    internal DuelRealtime Live;
    // 当前承载战斗数据的 KCP 统计，UDP 模式只采控制链。
    internal LinkVitals Vitals;
    // 已接受历史及两路冲突检查。
    internal readonly Dictionary<int, int> History = new();
    // 首次实际发送时刻。
    internal readonly double[] Sent = new double[256];
    // 同一台 Linux Runner 使用单调时钟对齐发出、Gate 接收、封帧和本机确认。
    internal readonly long[] SendStamp = new long[256];
    // 与操作序号逐一对应，不能把帧号当按钮编号。
    internal readonly List<long> AckStamp = new();
    // 按序记录每次确认对应的真实时间，首项为序号一。
    internal readonly List<double> Ack = new();
    // 从计划采集时刻到确认的时间。
    internal readonly List<double> EndToEnd = new();
    // 从计划采集时刻到首次发送的时间。
    internal readonly List<double> Queued = new();
    // 连续帧推进间隔。
    internal readonly List<double> Gap = new();
    // 在途数与峰值。
    internal int Pending, Peak;
    // 达到 RPC 限额时未发送的采样数。
    internal int Blocked;
    // 最新可连续执行的帧号。
    internal int Through;
    // 实时发包和可靠回退分别计数。
    internal int Direct, Reliable;
    // 已经发出的最大按钮编号。
    internal int Last;
    // 不能只等本席确认，双方共同历史必须包含两个末次按钮所在的权威帧。
    internal int LatestActionFrame;
    // 只保留第一个失败供主循环抛出。
    internal Exception Error;
    // 上次连续历史前进时刻。
    private double _progress;
    // 选择性补洞的可靠兜底计时。
    private long _readAfter;
    // 开始注入后才使用这一批统计。
    internal long Origin;

    // 绑定真实房间，准备期历史从原推送承接。
    internal DuelTrial(GoLoadPeer peer, Stopwatch clock)
    {
        Peer = peer;
        Clock = clock;
        peer.Trial = this;
        foreach (var row in peer.PushedFrames)
        {
            History[row.Key] = row.Value;
        }
    }

    // 正式推送解码后与 RPC 落入相同绝对帧号的槽。
    internal void Push(DuelReply reply, int gap, int lag)
    {
        Receive(reply.afterFrame, reply.frames, reply.inputAckFrame, reply.inputAckSequence);
    }

    // 同号帧禁止冲突。确认只取已收到的权威末帧，最终还会和服务器独立历史逐帧比对。
    internal void Receive(int after, IList<int> rows, int ackFrame, int sequence)
    {
        double now = Clock.Elapsed.TotalMilliseconds - Origin;
        for (int i = 0; i < rows.Count; i++)
        {
            int frame = after + i + 1;
            if (History.TryGetValue(frame, out int value) && value != rows[i])
            {
                Error = new InvalidOperationException("实时帧冲突");
            }
            History[frame] = rows[i];
        }
        int before = Through;
        while (History.ContainsKey(Through + 1))
        {
            Through++;
        }
        if (Through > before && Origin > 0)
        {
            Gap.Add(now - _progress);
            _progress = now;
        }
        if (ackFrame > 0)
        {
            if (sequence > Last)
            {
                Error = new InvalidOperationException("回执超前");
                return;
            }
            while (Ack.Count < sequence)
            {
                int id = Ack.Count + 1;
                LatestActionFrame = ackFrame;
                AckStamp.Add(Stopwatch.GetTimestamp());
                Ack.Add(now - Sent[id]);
                EndToEnd.Add(now - (id - 1) * 1200);
            }
        }
    }

    // 每次 Tick 只提交一次新方向；未确认跳跃随相邻包跨时刻冗余，可靠对照同样携带这些操作。
    internal void Send(int tick, int actions)
    {
        int mask = 0;
        for (int i = 0; i < 32; i++)
        {
            if (History.ContainsKey(Through + i + 1))
            {
                mask |= 1 << i;
            }
        }
        Live?.Observe(Through, mask);
        long now = Clock.ElapsedMilliseconds;
        bool viaStream = Live?.Active == true;
        if (!viaStream && Pending >= 15)
        {
            Blocked++;
            return;
        }
        int last = Math.Min(actions, tick / 24 + 1);
        if (last - Ack.Count > 16)
        {
            throw new InvalidOperationException("按钮积压超出十六槽");
        }
        for (int i = Last + 1; i <= last; i++)
        {
            SendStamp[i] = Stopwatch.GetTimestamp();
            Sent[i] = Clock.Elapsed.TotalMilliseconds - Origin;
            Queued.Add(Sent[i] - (i - 1) * 1200);
        }
        Last = last;
        long first = 1, second = 1;
        for (int id = last; id > Ack.Count; id--)
        {
            if (id - Ack.Count <= 8)
            {
                first = (first << 6) | DuelCorePipe.Jump;
            }
            else
            {
                second = (second << 6) | DuelCorePipe.Jump;
            }
        }
        int stamp = ((tick + 1) << 2) | ((tick / 8) % 3);
        if (viaStream && Live.TrySend(stamp, last, first, second, now))
        {
            Direct++;
            if (mask != 0 && now - Origin - _progress > 180 && now >= _readAfter && Pending < 15)
            {
                _readAfter = now + 250;
                Exchange(DuelAuthority.Read, 0, 0, 0, 0).Coroutine();
            }
            return;
        }
        Reliable++;
        Exchange(DuelAuthority.Input, stamp, last, first, second).Coroutine();
    }

    // 原主会话承载单 KCP 对照、回退输入和超时补段。
    private async FTask Exchange(int operation, int stamp, int last, long first, long second)
    {
        Pending++;
        Peak = Math.Max(Peak, Pending);
        try
        {
            using var result = (G2C_GoDuelResponse)await Peer.Session.Call(new C2G_GoDuelRequest
            {
                RoomId = Peer.Room, Operation = operation, Fingerprint = DuelAuthority.NetworkFingerprint,
                AfterFrame = Through, MotionStamp = stamp, InputFrame = last, ButtonsA = first, ButtonsB = second,
                PushHealthy = Through > 0 && Clock.ElapsedMilliseconds - Origin - _progress < 150
            });
            if (result.ErrorCode != 0 || result.DuelId != Peer.Room)
            {
                throw new InvalidOperationException("控制链输入或补洞失败 " + result.Reason);
            }
            Receive(result.AfterFrame, result.Frames, result.InputAckFrame, result.InputAckSequence);
        }
        catch (Exception error)
        {
            Error ??= error;
        }
        finally
        {
            Pending--;
        }
    }

    // 结束时先切断回调再释放连接。
    public void Dispose()
    {
        Peer.Trial = null;
        Live?.Dispose();
        if (Extra != null && !Extra.IsDisposed)
        {
            Extra.Trial = null;
            Extra.Network.Dispose();
        }
    }
}

/// <summary>三传输对照入口，所有协议共享真实选角、就绪、持久化与帧回放路径。</summary>
internal static partial class GoKcpLoadProbe
{
    // 每席先预热，所有故障只在输入计时段开启。
    private static async FTask RunTrial(Scene scene, string mode, GoLoadPeer[] peers, GoLoadPeer[] duel)
    {
        var clock = Stopwatch.StartNew();
        int actions = int.Parse(Environment.GetEnvironmentVariable("REVGO_ACTIONS") ?? "5");
        var seats = duel.OrderBy(x => x.Side).ToArray();
        using var a = new DuelTrial(seats[0], clock);
        using var b = new DuelTrial(seats[1], clock);
        var pair = new[] { a, b };
        foreach (var trial in pair)
        {
            if (mode != "primary")
            {
                int port = 22005 + Array.IndexOf(peers, trial.Peer);
                var endpoint = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port);
                Action<byte[]> send = null;
                if (mode == "dual")
                {
                    var second = Connect(scene, endpoint.ToString(), "{}", "rookie");
                    trial.Extra = second;
                    second.Trial = trial;
                    await WaitConnected(scene, second);
                    send = data => second.Session.Send(new C2G_DuelStream { Data = data });
                }
                trial.Live = new DuelRealtime(trial.Peer.Room, trial.Peer.Grant, endpoint, trial.Push, send);
            }
            trial.Vitals = new LinkVitals(trial.Extra ?? trial.Peer);
        }
        while (pair.Any(t => t.Live != null && !t.Live.Active))
        {
            Check(clock.ElapsedMilliseconds < 5000, "副链握手失败");
            foreach (var t in pair)
            {
                t.Live.Poll(clock.ElapsedMilliseconds);
            }
            await scene.TimerComponent.Net.WaitAsync(3);
        }
        File.WriteAllText("start.tmp", string.Join(",", seats.Select(peer => Array.IndexOf(peers, peer))));
        File.Move("start.tmp", "active");
        long origin = clock.ElapsedMilliseconds + 20;
        a.Origin = b.Origin = origin;
        int tick = 0;
        int end = actions * 24;
        long heartbeat = origin + 2000;
        long sampleAt = origin;
        while (true)
        {
            long now = clock.ElapsedMilliseconds;
            foreach (var t in pair)
            {
                if (t.Error != null)
                {
                    throw t.Error;
                }
                t.Live?.Poll(now);
                if (now >= sampleAt)
                {
                    t.Vitals.Observe(now);
                }
            }
            if (now >= sampleAt)
            {
                sampleAt = now + 5;
            }
            if (now >= heartbeat)
            {
                heartbeat = now + 2000;
                foreach (var peer in peers)
                {
                    Heartbeat(peer).Coroutine();
                }
            }
            if (now >= origin + tick * 50)
            {
                int required = Math.Max(end - 5, Math.Max(a.LatestActionFrame, b.LatestActionFrame));
                if (tick < end || pair.Any(t => t.Ack.Count != actions || t.Through < required))
                {
                    foreach (var t in pair)
                    {
                        t.Send(tick, actions);
                    }
                }
                else if (pair.All(t => t.Pending == 0))
                {
                    break;
                }
                tick++;
            }
            Check(now - origin < end * 50 + 16000, "实时操作超时");
            await scene.TimerComponent.Net.WaitAsync(2);
        }
        File.Delete("active");
        int common = Math.Min(a.Through, b.Through);
        Check(common >= end - 5, "连续帧未追上");
        int[] jumps = new int[2];
        using var left = new DuelCorePipe(a.Peer.Room);
        using var right = new DuelCorePipe(b.Peer.Room);
        // 双端从同一初始状态独立推进，禁止只比较最终坐标。
        for (int start = 0; start < common; start += 64)
        {
            using var page = await AskDuel(a.Peer, DuelAuthority.Read, start);
            Check(page.ErrorCode == 0 && page.Frames.Count >= Math.Min(64, common - start), "读取对照历史失败");
            for (int i = 0; i < Math.Min(64, common - start); i++)
            {
                int frame = start + i + 1;
                int packed = page.Frames[i];
                Check(a.History[frame] == packed && b.History[frame] == packed, "权威输入分歧");
                left.Append(frame, a.History[frame]);
                right.Append(frame, b.History[frame]);
                Check(left.Snapshot.Hash == right.Snapshot.Hash, "两席原生副本分歧");
                for (int seat = 0; seat < 2; seat++)
                {
                    if (((packed >> (seat * 6)) & DuelCorePipe.Jump) != 0)
                    {
                        jumps[seat]++;
                    }
                }
            }
        }
        Check(jumps.All(n => n == actions),
            $"按钮重复或漏跳 {jumps[0]}/{jumps[1]} 共同上界 {common} 确认帧 {a.LatestActionFrame}/{b.LatestActionFrame}");
        Check(pair.All(t => t.Live == null || t.Direct > 0 && t.Live.Packets > 0), "副链未传输实际业务");
        if (mode == "udp" && Environment.GetEnvironmentVariable("REVGO_TEST_PROFILE") == "fallback")
        {
            Check(b.Live.Fallbacks > 0 && b.Live.Activations > 1 && b.Reliable > 0 && b.Live.Active, "实时链未回退并恢复");
        }
        Console.WriteLine("TRIAL_PASS " + JsonSerializer.Serialize(new
        {
            mode, common, jumps, frequency = Stopwatch.Frequency,
            stamps = pair.Select(t => new { sent = t.SendStamp.Skip(1).Take(actions), ack = t.AckStamp }),
            ack = pair.SelectMany(t => t.Ack), total = pair.SelectMany(t => t.EndToEnd),
            queue = pair.SelectMany(t => t.Queued), gap = pair.SelectMany(t => t.Gap),
            blocked = pair.Sum(t => t.Blocked), direct = pair.Sum(t => t.Direct), reliable = pair.Sum(t => t.Reliable),
            peak = pair.Max(t => t.Peak), repairs = pair.Sum(t => t.Live?.Repairs ?? 0),
            fallbacks = pair.Sum(t => t.Live?.Fallbacks ?? 0), activations = pair.Sum(t => t.Live?.Activations ?? 0),
            hol = pair.Max(t => t.Vitals.MaxBlock), timeouts = pair.Sum(t => t.Vitals.Timeout),
            vitals = pair.Select(t => new { t.Vitals.Srtt, t.Vitals.Rto, t.Vitals.SendBuffer,
                t.Vitals.SendQueue, t.Vitals.ReceiveBuffer, t.Vitals.ReceiveQueue })
        }));
        await Phase(peers, async peer =>
        {
            using var leave = (G2C_GoLeaveResponse)await peer.Session.Call(new C2G_GoLeaveRequest());
            Check(leave.ErrorCode == 0, "离场失败");
        });
    }
}
