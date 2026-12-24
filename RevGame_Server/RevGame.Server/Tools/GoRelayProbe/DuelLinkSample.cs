using System.Diagnostics;
using System.Text.Json;
using Fantasy.Async;
using RevGame.Pvp.Duel;

namespace Fantasy;

/// <summary>每席独立收集同一时钟下的请求、推送和连续帧。只保存值，不保留池化对象。</summary>
internal sealed class DuelLinkSample
{
    // 基线只使用原完整回执，候选版本允许稳定推送时精简。
    internal bool Candidate;
    // 两席共用起跑时间。
    internal Stopwatch Clock;
    // 独立统计每次请求的往返时间。
    internal readonly List<double> Rpc = new();
    // 记录连续上界前进之间的间隔。
    internal readonly List<double> Gaps = new();
    // 从发出首次跳跃到收到已封口确认。
    internal readonly List<double> Confirm = new();
    // 序号一到五的实际发送时刻。
    internal readonly double[] Sent = new double[6];
    // 日志等待只在候选协议中可见。
    internal readonly List<double> Commit = new();
    // 保存两路数据的并集，重叠内容必须逐字相同。
    internal readonly Dictionary<int, int> Frames = new();
    // 每种来源的帧字总数包含重叠部分。
    internal int Rows;
    // 当前未回包数。
    internal int Pending;
    // 发送额度用完的采样次数。
    internal int Blocked;
    // 最后一次收到有效推送的时间。
    internal long LastPush = -1000;
    // 主动推送次数。
    internal int Pushes;
    // 连续可读上界。
    internal int Through;
    // 记录首个异步失败交还主流程。
    internal Exception Error;
    // 最近一次连续帧前进时刻。
    private double _progress;
    // 已计入确认耗时的最高序号。
    private int _acked;

    // 推送和请求可能交错或重复到达，任何相同帧内容差异都必须失败。
    internal void Receive(G2C_GoDuelResponse state, G2C_DuelPush push)
    {
        double now = Clock.Elapsed.TotalMilliseconds;
        if (push != null)
        {
            LastPush = Clock.ElapsedMilliseconds;
            Pushes++;
            Commit.Add(push.CommitMs);
        }
        for (int i = 0; i < state.Frames.Count; i++)
        {
            int frame = state.AfterFrame + i + 1;
            if (Frames.TryGetValue(frame, out int old) && old != state.Frames[i])
            {
                Error = new InvalidOperationException("推送与历史冲突");
            }
            Frames[frame] = state.Frames[i];
            Rows++;
        }
        int previous = Through;
        while (Frames.ContainsKey(Through + 1))
        {
            Through++;
        }
        if (Through > previous)
        {
            Gaps.Add(now - _progress);
            _progress = now;
        }
        if (state.InputAckFrame > 0)
        {
            while (_acked < state.InputAckSequence)
            {
                Confirm.Add(now - Sent[++_acked]);
            }
        }
    }

    // 按固定时间表产生五次跳跃。迟到时携带遗漏前缀，重发不分配新序号。
    internal async FTask Send(GoLoadPeer peer, int tick)
    {
        Pending++;
        try
        {
            int last = Math.Min(5, 1 + tick / 24);
            long wire = 1;
            double start = Clock.Elapsed.TotalMilliseconds;
            for (int id = last; id > _acked; id--)
            {
                wire = (wire << DuelCorePipe.InputBits) | DuelCorePipe.Jump;
                if (Sent[id] == 0)
                {
                    Sent[id] = start;
                }
            }
            using var reply = (G2C_GoDuelResponse)await peer.Session.Call(new C2G_GoDuelRequest
            {
                RoomId = peer.Room, Fingerprint = DuelAuthority.NetworkFingerprint, Operation = DuelAuthority.Input,
                InputFrame = last, ButtonsA = wire, ButtonsB = 1, AfterFrame = Through,
                MotionStamp = ((tick + 1) << 2) | ((tick / 8) % 3),
                PushHealthy = Candidate && Pushes >= 3 && start - LastPush < 150 && Frames.Count == Through
            });
            if (reply.ErrorCode != 0 || reply.DuelId != peer.Room)
            {
                throw new InvalidOperationException("弱网输入被拒绝 " + reply.Reason);
            }
            Rpc.Add(Clock.Elapsed.TotalMilliseconds - start);
            Receive(reply, null);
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
}

/// <summary>复用正式握手、选角和真实房间，单独驱动可复现的实时操作阶段。</summary>
internal static partial class GoKcpLoadProbe
{
    // 每五十毫秒两席独立送包，禁止让慢席的往返时间控制另一席的输入节奏。
    private static async FTask Benchmark(Scene scene, string mode, GoLoadPeer[] peers, GoLoadPeer[] duel,
        Dictionary<GoLoadPeer, DuelCorePipe> replay)
    {
        var clock = new Stopwatch();
        foreach (var peer in duel)
        {
            peer.Sample = new DuelLinkSample { Candidate = mode == "after", Clock = clock };
            // 就绪回执到达前可能已经封帧。用已到的推送建立前缀，避免第一个精简回执留下旧洞。
            foreach (var row in peer.PushedFrames)
            {
                peer.Sample.Frames[row.Key] = row.Value;
                peer.Sample.Rows++;
            }
        }
        // 文件只在当前 CI 临时目录使用，记录真实席位和代理端口的对应关系。
        File.WriteAllText("start.tmp", string.Join(",", duel.OrderBy(peer => peer.Side).Select(peer => Array.IndexOf(peers, peer))));
        File.Move("start.tmp", "active");
        clock.Start();
        for (int tick = 0; tick < 120; tick++)
        {
            while (clock.ElapsedMilliseconds < tick * 50)
            {
                await scene.TimerComponent.Net.WaitAsync(2);
            }
            foreach (var peer in duel)
            {
                if (peer.Sample.Pending >= 15)
                {
                    peer.Sample.Blocked++;
                    continue;
                }
                peer.Sample.Send(peer, tick).Coroutine();
            }
        }
        while (duel.Any(peer => peer.Sample.Pending != 0) && clock.ElapsedMilliseconds < 18000)
        {
            await scene.TimerComponent.Net.WaitAsync(10);
        }
        File.Delete("active");
        var samples = duel.Select(peer => peer.Sample).ToArray();
        foreach (var peer in duel)
        {
            var sample = peer.Sample;
            peer.Sample = null;
            if (sample.Error != null)
            {
                throw sample.Error;
            }
            Check(sample.Pending == 0 && sample.Pushes > 0 && sample.Confirm.Count == 5, "未收齐推送或五次跳跃回执");
        }
        // 回看共同前缀，独立读取的每个帧字都要与实时路径核对，并逐步比较两个原生世界。
        int common = samples.Min(x => x.Through);
        Check(common >= 100, "断流后连续历史未收敛");
        int[] jumps = new int[2];
        for (int start = 0; start < common; start += 64)
        {
            using var page = await AskDuel(duel[0], DuelAuthority.Read, start);
            int count = Math.Min(64, common - start);
            Check(page.ErrorCode == 0 && page.Frames.Count >= count, "权威回放不足");
            for (int i = 0; i < count; i++)
            {
                int frame = start + i + 1;
                foreach (var peer in duel)
                {
                    int packed = samples[Array.IndexOf(duel, peer)].Frames[frame];
                    Check(packed == page.Frames[i], "实时历史与权威回放分歧");
                    var core = replay[peer];
                    if (core.Snapshot.Frame < frame)
                    {
                        core.Append(frame, packed);
                    }
                    if (((packed >> ((peer.Side - 1) * DuelCorePipe.InputBits)) & DuelCorePipe.Jump) != 0)
                    {
                        jumps[peer.Side - 1]++;
                    }
                }
                Check(replay[duel[0]].Snapshot.Hash == replay[duel[1]].Snapshot.Hash, "弱网双端原生 Hash 分歧");
            }
        }
        Check(jumps.All(n => n == 5), "重复或丢失跳跃");
        await Phase(peers, async peer =>
        {
            using var leave = (G2C_GoLeaveResponse)await peer.Session.Call(new C2G_GoLeaveRequest());
            Check(leave.ErrorCode == 0, "弱网离场失败");
        });
        Console.WriteLine("LINK_PASS " + JsonSerializer.Serialize(new
        {
            mode, common, jumps, rpc = Quantiles(samples.SelectMany(x => x.Rpc).ToList()),
            gap = Quantiles(samples.SelectMany(x => x.Gaps).ToList()),
            ack = Quantiles(samples.SelectMany(x => x.Confirm).ToList()),
            requests = samples.Sum(x => x.Rpc.Count), blocked = samples.Sum(x => x.Blocked),
            duplicate = samples.Sum(x => x.Rows - x.Frames.Count), unique = samples.Sum(x => x.Frames.Count),
            commit = Quantiles(samples.SelectMany(x => x.Commit).ToList())
        }));
    }
}
