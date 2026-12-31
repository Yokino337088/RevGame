using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Fantasy.Async;
using Fantasy.Entitas;
using Fantasy.Event;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Fantasy.PacketParser.Interface;
using Fantasy.Scheduler;
using RevGame.Pvp;
using RevGame.Pvp.Duel;

namespace Fantasy;

/// <summary>探针单独启动一个 Fantasy Scene，使用框架真实 KCP、序列化和 RPC。不会进入生产服务器的程序集。</summary>
public sealed class OnCreateScene_RunGoLoadProbe : AsyncEventSystem<OnCreateScene>
{
    protected override async FTask Handler(OnCreateScene value)
    {
        if (value.Scene.SceneRuntimeType == SceneRuntimeType.Root &&
            Environment.GetEnvironmentVariable("REVGO_LOAD_ENDPOINT") is { Length: > 0 } endpoint)
        {
            GoKcpLoadProbe.Run(value.Scene, endpoint).Coroutine();
        }
        await FTask.CompletedTask;
    }
}

/// <summary>挂在探针自己的客户端 Session 上。收到推送只记数量和最后一手，不能把消息池里的状态对象保存下来。</summary>
public sealed class GoLoadPeer : Entity
{
    // 按会话保存推送中的整帧输入值，独立于 RPC 拉取的历史，消息归池后仍可对照。
    internal readonly Dictionary<int, int> PushedFrames = new();
    // 只统计推送与读取都实际覆盖的帧。
    internal int ComparedFrames;
    // 混合对局反复发送同一个跳跃，只有第一次能进入权威帧。
    internal int JumpFrames;
    // 仅在弱网对照阶段收集本席的回执和统计。
    internal DuelLinkSample Sample;
    // 仅在三模式探针中绑定样本，授权不打印。
    internal DuelTrial Trial;
    // 房间就绪后由主会话发放的临时授权。
    internal string Grant;
    // 在两席共同历史上检查本席推送，不能用推送本身替代读回验收。
    internal void ComparePush(int frame, int packed)
    {
        if (PushedFrames.TryGetValue(frame, out int pushed))
        {
            if (pushed != packed)
            {
                throw new InvalidOperationException($"决斗推送与读取第{frame}帧不一致");
            }
            ComparedFrames++;
        }
    }

    public AClientNetwork Network;
    public Session Session;
    public bool Connected;
    public bool Failed;
    public string Rules = "";
    public string Kind = "";
    public string Token = "";
    public string Room = "";
    public int Side;
    public int LastPushSequence;
    public long PushedCommandRows;
    public int SeenSequence;
    public string SeenHash = "";
    public bool InvalidHistory;
    public Dictionary<long, FTask<IResponse>> Pending;

    /// <summary>探针独立拼接每个座位收到的棋谱，记录缺手、乱序或指纹断链。</summary>
    public void Observe(GoRelayState state)
    {
        if (state.Commands.Count == 0)
        {
            return;
        }
        int next = SeenSequence + 1;
        if (state.BaseSequence > SeenSequence || (state.BaseSequence > 0 &&
            (state.Commands.Count != 1 || state.Commands[0].Sequence != state.BaseSequence + 1)))
        {
            InvalidHistory = true;
            return;
        }
        for (int i = SeenSequence - state.BaseSequence; i < state.Commands.Count; i++)
        {
            var command = state.Commands[i];
            if (command.Sequence != next || (SeenSequence > 0 && command.PreviousHash != SeenHash))
            {
                InvalidHistory = true;
                return;
            }
            SeenSequence = next++;
            SeenHash = command.ResultHash;
        }
    }
}

/// <summary>Net 包没有启用客户端回包分发。仅在探针进程接收本协议的回包，收发仍走原生 Fantasy KCP。</summary>
internal sealed class GoLoadClientScheduler(Scene scene) : ANetworkMessageScheduler(scene)
{
    // 主动消息没有待完成的请求，按协议号分流后再处理 RPC。
    public override async FTask Scheduler(Session session, APackInfo packet)
    {
        var peer = session.GetComponent<GoLoadPeer>();
        using (packet)
        {
            if (packet.ProtocolCode == OuterOpcode.G2C_GoState)
            {
                using var message = (G2C_GoState)packet.Deserialize(typeof(G2C_GoState));
                if (peer != null && message.State != null && message.State.RoomId == peer.Room)
                {
                    peer.Observe(message.State);
                    peer.LastPushSequence = Math.Max(peer.LastPushSequence, message.State.BaseSequence + message.State.Commands.Count);
                    peer.PushedCommandRows += message.State.Commands.Count;
                }
                return;
            }
            if (packet.ProtocolCode == OuterOpcode.G2C_DuelStream)
            {
                using var stream = (G2C_DuelStream)packet.Deserialize(typeof(G2C_DuelStream));
                if (peer?.Trial?.Live != null)
                {
                    peer.Trial.Live.Receive(stream.Data, stream.Data.Length, peer.Trial.Clock.ElapsedMilliseconds);
                }
                return;
            }
            if (packet.ProtocolCode == OuterOpcode.G2C_DuelPush)
            {
                using var push = (G2C_DuelPush)packet.Deserialize(typeof(G2C_DuelPush));
                var state = push.State;
                if (peer == null || state == null || state.DuelId != peer.Room || state.AfterFrame < 0 ||
                    state.Frames.Count is < 1 or > 3 || state.InputAckFrame != state.AfterFrame + state.Frames.Count)
                {
                    throw new InvalidOperationException("决斗推送房间、尾帧或回执错误");
                }
                for (int i = 0; i < state.Frames.Count; i++)
                {
                    int frame = state.AfterFrame + i + 1;
                    if (peer.PushedFrames.TryGetValue(frame, out int previous) && previous != state.Frames[i])
                    {
                        throw new InvalidOperationException($"决斗重复推送第{frame}帧内容冲突");
                    }
                    peer.PushedFrames[frame] = state.Frames[i];
                }
                peer.Sample?.Receive(state, push);
                peer.Trial?.Receive(state.AfterFrame, state.Frames, state.InputAckFrame, state.InputAckSequence);
                return;
            }
            Type type = packet.ProtocolCode switch
            {
                OuterOpcode.G2C_GoHelloResponse => typeof(G2C_GoHelloResponse),
                OuterOpcode.G2C_GoMatchResponse => typeof(G2C_GoMatchResponse),
                OuterOpcode.G2C_GoCommandResponse => typeof(G2C_GoCommandResponse),
                OuterOpcode.G2C_GoSyncResponse => typeof(G2C_GoSyncResponse),
                OuterOpcode.G2C_GoLeaveResponse => typeof(G2C_GoLeaveResponse),
                OuterOpcode.G2C_GoHeartbeatResponse => typeof(G2C_GoHeartbeatResponse),
                OuterOpcode.G2C_GoDuelResponse => typeof(G2C_GoDuelResponse),
                _ => throw new InvalidOperationException("探针收到未预期的协议号 " + packet.ProtocolCode)
            };
            var response = (IResponse)packet.Deserialize(type);
            if (peer != null && peer.Pending.Remove(packet.RpcId, out var completion))
            {
                completion.SetResult(response);
            }
            else
            {
                (response as IDisposable)?.Dispose();
            }
        }
        await FTask.CompletedTask;
    }
}

internal static partial class GoKcpLoadProbe
{
    /// <summary>探针为普通计时动作写入的模拟用时，单位为毫秒。</summary>
    private const int SampleClockMs = 100;

    // 这个 Fantasy.Net 版本只对 Unity 公开客户端入口。探针按锁定版本绑定一次工厂，
    // 其余操作走真实 KCP 和 Session。生产大厅不依赖这个反射适配。
    private static readonly Func<Scene, NetworkProtocolType, NetworkTarget, bool, AClientNetwork> CreateClient =
        typeof(Scene).Assembly.GetType("Fantasy.Network.NetworkProtocolFactory", true)
            .GetMethod("CreateClient")!.CreateDelegate<Func<Scene, NetworkProtocolType, NetworkTarget, bool, AClientNetwork>>();
    private static readonly Action<ANetwork, ANetworkMessageScheduler> SetScheduler =
        typeof(ANetwork).GetProperty(nameof(ANetwork.NetworkMessageScheduler))!.GetSetMethod(true)!
            .CreateDelegate<Action<ANetwork, ANetworkMessageScheduler>>();
    private static readonly FieldInfo PendingRpcField =
        typeof(Session).GetField("RequestCallback", BindingFlags.Instance | BindingFlags.NonPublic)!;

    public static async FTask Run(Scene scene, string endpoint)
    {
        try
        {
            await RunLoad(scene, endpoint);
            Environment.Exit(0);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Environment.Exit(1);
        }
    }

    /// <summary>按运行模式执行实际 KCP 用例。出包在混合验证前增加一轮独立的扩张棋钟检查。</summary>
    private static async FTask RunLoad(Scene scene, string endpoint)
    {
        if (Environment.GetEnvironmentVariable("REVGO_EXPANSION_PROBE") == "1")
        {
            await RunExpansion(scene, endpoint);
            return;
        }
        if (Environment.GetEnvironmentVariable("REVGO_DUEL_PROBE") == "1")
        {
            await RunDuel(scene, endpoint);
            return;
        }
        if (Environment.GetEnvironmentVariable("REVGO_VERIFY_EXPANSION_CLOCK") == "1")
        {
            await RunExpansion(scene, endpoint);
        }
        if (Environment.GetEnvironmentVariable("REVGO_VERIFY_DUEL_VERSION") == "1")
        {
            await CheckDuelMatchVersions(scene, endpoint);
        }
        int players = ReadCount("REVGO_LOAD_PLAYERS", 1000);
        int buckets = ReadCount("REVGO_LOAD_BUCKETS", 100);
        int turns = ReadCount("REVGO_LOAD_TURNS", 30);
        int duelRooms = int.TryParse(Environment.GetEnvironmentVariable("REVGO_LOAD_DUEL_ROOMS"), out int selected) ? selected : 0;
        Check(players <= 1024 && players % (2 * buckets) == 0 && turns <= GoCore.MatchPlacementLimit, "人数须能给每个测试桶分配偶数席位，手数最多68");
        Check(duelRooms >= 0 && duelRooms < players / 2, "混合压测至少保留一个围棋房间");
        await scene.TimerComponent.Net.WaitAsync(250);
        var peers = new GoLoadPeer[players];
        var timer = Stopwatch.StartNew();
        // 锁定版本会为每个 Socket 探测缓冲区。分批建连并保活，避免探针创建后续连接时首批空闲超时。
        // 连接和登录准备好后，匹配仍是所有玩家一次并发发起。
        const int connectBatchSize = 8;
        double lastKeepAlive = 0;
        for (int start = 0; start < players; start += connectBatchSize)
        {
            int end = Math.Min(start + connectBatchSize, players);
            for (int i = start; i < end; i++)
            {
                int bucket = i % buckets;
                string kind = bucket % 2 == 0 ? "rookie" : "advanced";
                // 两个场次可有相同 RulesJson，验证必须同时按场次与规则分桶。
                string rules = $"{{\"komiHalfPoints\":15,\"reconnectWindowSeconds\":90,\"matchTimeoutSeconds\":60,\"loadBucket\":{bucket / 2}}}";
                // 弱网代理每个席位一个本地端口，正常回归仍直连。
                string target = Environment.GetEnvironmentVariable("REVGO_BENCH") == null ? endpoint : $"127.0.0.1:{22001 + i}";
                peers[i] = Connect(scene, target, rules, kind);
            }
            await Phase(peers[start..end], async peer =>
            {
                await WaitConnected(scene, peer);
                await Hello(peer);
            });
            if (timer.Elapsed.TotalSeconds - lastKeepAlive >= 2)
            {
                await Phase(peers[..end], Heartbeat);
                lastKeepAlive = timer.Elapsed.TotalSeconds;
            }
        }
        double connectMs = timer.Elapsed.TotalMilliseconds;
        var firstPeer = peers[0];
        using (var first = (G2C_GoMatchResponse)await firstPeer.Session.Call(new C2G_GoMatchRequest()))
        {
            Check(first.ErrorCode == 0 && first.State.Phase == "queued", "首位玩家进入等待");
        }
        using (var repeated = (G2C_GoMatchResponse)await firstPeer.Session.Call(new C2G_GoMatchRequest()))
        {
            Check(repeated.ErrorCode == 0 && repeated.State.Phase == "queued", "重复匹配仍只有原排队状态");
        }
        using (var canceled = (G2C_GoMatchResponse)await firstPeer.Session.Call(new C2G_GoMatchRequest { Cancel = true }))
        {
            Check(canceled.ErrorCode == 0 && canceled.State.Phase == "idle", "取消匹配已摘除队列节点");
        }

        double matchMs = await Phase(peers, async peer =>
        {
            using var result = (G2C_GoMatchResponse)await peer.Session.Call(new C2G_GoMatchRequest());
            Check(result.ErrorCode == 0, "匹配被拒绝 " + result.ErrorCode);
        });
        await Phase(peers, ReadRoom);
        var rooms = peers.GroupBy(peer => peer.Room).ToArray();
        Check(rooms.Length == players / 2 && rooms.All(room => room.Key.Length > 0 && room.Count() == 2
              && room.Sum(peer => peer.Side) == 3 && room.All(peer => peer.Kind == room.First().Kind && peer.Rules == room.First().Rules)),
              "所有匹配均形成唯一的同场次同规则双人房");
        if (duelRooms > 0)
        {
            await RunMixed(scene, peers, rooms.Select(room => room.ToArray()).ToArray(), duelRooms, turns, matchMs);
            return;
        }

        // 测试棋谱所有桶使用同一份贴目，逐波提交同一手合法着法。每局只有当前执棋的一侧发请求。
        var black = peers.Where(peer => peer.Side == 1).ToArray();
        var white = peers.Where(peer => peer.Side == 2).ToArray();
        var board = GoCore.CreateMatch(15);
        int passes = turns == GoCore.MatchPlacementLimit ? 0 : 2;
        int expectedRows = (turns + passes + 8) * rooms.Length;
        var samples = new List<double>(expectedRows);
        string tracePath = Environment.GetEnvironmentVariable("REVGO_LOAD_TRACE");
        var trace = tracePath == null ? null : new List<string>(expectedRows);
        long responseRows = 0;
        for (int i = 1; board.Phase != GoPhase.Finished; i++)
        {
            var command = board.PlacementCount < turns ? NextLegalMove(board) : NextPass(board);
            await Phase(command.Side == 1 ? black : white, async peer =>
            {
                long started = Stopwatch.GetTimestamp();
                using var result = (G2C_GoCommandResponse)await peer.Session.Call(new C2G_GoCommandRequest
                {
                    RoomId = peer.Room,
                    Command = command.DeepCopy()
                });
                long received = Stopwatch.GetTimestamp();
                Check(result.ErrorCode == 0 && result.State?.Commands.Count == 1 &&
                      result.State.BaseSequence == command.Sequence - 1 &&
                      result.State.Commands[0].ResultHash == command.ResultHash, $"第 {command.Sequence} 手增量确认、序号或指纹异常");
                peer.Observe(result.State);
                samples.Add(Stopwatch.GetElapsedTime(started, received).TotalMilliseconds);
                trace?.Add($"{peer.Room},{command.Sequence},{started},{received}");
                responseRows += result.State.Commands.Count;
            });
            if (i % 10 == 0)
            {
                await Phase(peers, Heartbeat);
            }
            // 避免测试把客户端每秒限流当成服务容量上限，同时每波依旧有500局一起落子。
            await scene.TimerComponent.Net.WaitAsync(90);
        }
        int totalRounds = board.Sequence;
        await scene.TimerComponent.Net.WaitAsync(300);
        Check(board.Phase == GoPhase.Finished && peers.All(peer => peer.LastPushSequence >= (peer.Side == (int)board.Turn ? totalRounds : totalRounds - 1)),
            "所有对局完成自动计分，对手推送全部到齐");
        Check(peers.All(peer => !peer.InvalidHistory && peer.SeenSequence == totalRounds && peer.SeenHash == board.StateHash.ToString()),
            "所有座位拼接出的棋谱连续且与终局指纹一致");
        long pushRows = peers.Sum(peer => peer.PushedCommandRows);

        var previous = peers[0];
        string roomId = previous.Room;
        string token = previous.Token;
        string rulesJson = previous.Rules;
        string matchKind = previous.Kind;
        previous.Network.Dispose();
        var resumed = Connect(scene, endpoint, rulesJson, matchKind);
        await WaitConnected(scene, resumed);
        await Hello(resumed, token);
        await ReadRoom(resumed, totalRounds, board.StateHash.ToString());
        Check(resumed.Room == roomId && resumed.Token == token, "满载时换真实 Socket 可恢复原房间和棋谱");
        peers[0] = resumed;

        await Phase(peers, async peer =>
        {
            using var result = (G2C_GoLeaveResponse)await peer.Session.Call(new C2G_GoLeaveRequest());
            Check(result.ErrorCode == 0 && result.State.RoomId == "", "房间离席");
        });
        await Phase(peers, async peer =>
        {
            using var result = (G2C_GoSyncResponse)await peer.Session.Call(new C2G_GoSyncRequest());
            Check(result.ErrorCode == 0 && result.State.Phase == "idle" && result.State.Commands.Count == 0, "所有房间离席后状态为空");
            peer.Network.Dispose();
        });
        samples.Sort();
        if (trace != null)
        {
            File.WriteAllLines(tracePath, trace);
        }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            players, buckets, rooms = rooms.Length, turns, scoringCommandsPerRoom = passes, commands = samples.Count, connectMs, matchMs,
            p50Ms = Percentile(samples, .50), p95Ms = Percentile(samples, .95), p99Ms = Percentile(samples, .99),
            responseRows, pushRows, reconnect = true, cleanup = true
        }));
    }

    /// <summary>混合负载先走满第 50 手，再在固定波次并发提交围棋和两席决斗请求。</summary>
    private static async FTask RunMixed(Scene scene, GoLoadPeer[] peers, GoLoadPeer[][] rooms, int duelCount, int turns, double matchMs)
    {
        Check(turns * 2 >= DuelConfig.HashSampleFrames, "混合测试的固定输入至少覆盖一个周期指纹");
        var duel = rooms.Take(duelCount).SelectMany(room => room).ToArray();
        var duelBlack = duel.Where(peer => peer.Side == 1).ToArray();
        var duelWhite = duel.Where(peer => peer.Side == 2).ToArray();
        var chess = rooms.Skip(duelCount).SelectMany(room => room).ToArray();
        var chessBlack = chess.Where(peer => peer.Side == 1).ToArray();
        var chessWhite = chess.Where(peer => peer.Side == 2).ToArray();
        var go = GoCore.CreateMatch(15);
        var goLatency = new List<double>();
        var duelLatency = new List<double>();
        var duelGap = new List<double>();
        var trace = new List<string>();
        var lastReplyAt = new Dictionary<GoLoadPeer, long>();
        var replay = new Dictionary<GoLoadPeer, DuelCorePipe>();
        var hashes = new Dictionary<GoLoadPeer, SortedDictionary<int, int>>();
        try
        {
            for (int move = 0; move < GoCore.DuelForecastMove / 2; move++)
            {
                await PlayWave(duelBlack, NextPass(go), false);
                if (go.Phase == GoPhase.Expanding)
                {
                    await PlayWave(duelWhite, NextPass(go), false);
                    continue;
                }
                string before = go.StateHash.ToString();
                Check(go.TryPlay(move % 9, move / 9, out _), "固定劣势棋谱合法");
                await PlayWave(duelWhite, BuildCommand(go, GoSide.White, GoAction.Play, move % 9, move / 9, before, clockMs: 0), false);
                await scene.TimerComponent.Net.WaitAsync(120);
            }
            await DuelWave(duelBlack, DuelAuthority.Challenge);
            await DuelWave(duel, DuelAuthority.PrepVisible);
            await DuelWave(duel, DuelAuthority.PrepLock, input: (int)DuelRole.Yaya);
            await DuelWave(duel, DuelAuthority.PrepLoad, input: 100);
            await DuelWave(duel, DuelAuthority.Ready);
            if (Environment.GetEnvironmentVariable("REVGO_BENCH") is { } mode)
            {
                if (mode is "primary" or "dual" or "udp")
                {
                    await RunTrial(scene, mode, peers, duel);
                }
                else
                {
                    await Benchmark(scene, mode, peers, duel, replay);
                }
                return;
            }
            go = GoCore.CreateMatch(15);
            for (int tick = 1; go.Phase != GoPhase.Finished || (tick & 1) == 0; tick++)
            {
                long start = Stopwatch.GetTimestamp();
                var inputs = DuelWave(duel, DuelAuthority.Input, inputSequence: tick, input: 0);
                if ((tick & 1) != 0)
                {
                    var command = go.PlacementCount < turns ? NextLegalMove(go) : NextPass(go);
                    await PlayWave(command.Side == 1 ? chessBlack : chessWhite, command, true);
                }
                await inputs;
                int remain = DuelConfig.FrameMs - (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (remain > 0)
                {
                    await scene.TimerComponent.Net.WaitAsync(remain);
                }
            }
            int chessTurns = go.Sequence;
            // 拉齐连续历史，验证所有房间双方至少有一个可与权威核对的周期样本。
            await DuelWave(duel, DuelAuthority.Read);
            var hashesByRoom = duel.GroupBy(peer => peer.Room);
            foreach (var room in hashesByRoom)
            {
                var seats = room.OrderBy(peer => peer.Side).ToArray();
                Check(hashes[seats[0]].TryGetValue(DuelConfig.HashSampleFrames, out int hash) &&
                    hashes[seats[1]].TryGetValue(DuelConfig.HashSampleFrames, out int other) && hash == other, "混合每房双席首个周期帧一致");
            }
            await Phase(duel, async peer =>
            {
                using var ack = await AskDuel(peer, DuelAuthority.Read, replay[peer].Snapshot.Frame,
                    hashFrame: DuelConfig.HashSampleFrames, hash: hashes[peer][DuelConfig.HashSampleFrames]);
                Check(ack.ErrorCode == 0 && ack.HashAckFrame == DuelConfig.HashSampleFrames && ack.HashMismatchFrame == 0, "Battle 接纳真实周期样本");
            });
            await Phase(duel, async peer =>
            {
                using var ack = await AskDuel(peer, DuelAuthority.Read, replay[peer].Snapshot.Frame);
                Check(ack.HashMatchedFrame == DuelConfig.HashSampleFrames, "双方取得共同确认帧");
            });
            // 两个席位都必须实际收到推送，并且只封入一次本席跳跃。
            Check(duel.All(peer => peer.ComparedFrames > 0 && peer.JumpFrames == 1),
                "混合对局缺少推送对照或同号跳跃执行次数错误");
            Console.WriteLine($"GO_KCP_MIXED_PUSH_PASS seats={duel.Length} minCompared={duel.Min(peer => peer.ComparedFrames)} jumpsPerSeat=1");
            Check(go.Phase == GoPhase.Finished && chess.All(peer => !peer.InvalidHistory && peer.SeenSequence == chessTurns &&
                peer.SeenHash == go.StateHash.ToString()), "所有围棋席收到同一终局");
            await Phase(peers, async peer =>
            {
                using var leave = (G2C_GoLeaveResponse)await peer.Session.Call(new C2G_GoLeaveRequest());
                Check(leave.ErrorCode == 0 && leave.State.RoomId == "", "混合房间逐席离场");
                peer.Network.Dispose();
            });
            string tracePath = Environment.GetEnvironmentVariable("REVGO_LOAD_TRACE");
            if (!string.IsNullOrEmpty(tracePath))
            {
                File.WriteAllLines(tracePath, trace);
            }
            Console.WriteLine(JsonSerializer.Serialize(new { players = peers.Length, goRooms = rooms.Length - duelCount, duelRooms = duelCount,
                matchMs, goOps = goLatency.Count, duelOps = duelLatency.Count, go = Quantiles(goLatency),
                duel = Quantiles(duelLatency), duelPollGap = Quantiles(duelGap), minDuelFrames = replay.Values.Min(pipe => pipe.Snapshot.Frame),
                hashCheckedRooms = duelCount, cleanup = true }));
        }
        finally
        {
            foreach (var pipe in replay.Values)
            {
                pipe.Dispose();
            }
            foreach (var peer in peers)
            {
                if (!peer.IsDisposed)
                {
                    peer.Network.Dispose();
                }
            }
        }

        async FTask PlayWave(GoLoadPeer[] seats, GoRelayCommand move, bool measured)
        {
            await Phase(seats, async peer =>
            {
                long sent = Stopwatch.GetTimestamp();
                using var result = (G2C_GoCommandResponse)await peer.Session.Call(new C2G_GoCommandRequest { RoomId = peer.Room, Command = move.DeepCopy() });
                long received = Stopwatch.GetTimestamp();
                Check(result.ErrorCode == 0 && result.State.Commands.Count == 1 &&
                    result.State.Commands[0].ResultHash == move.ResultHash && result.State.Commands[0].ElapsedMs == move.ElapsedMs,
                    "混合围棋确认 " + move.Sequence + " " + result.Reason);
                peer.Observe(result.State);
                if (measured)
                {
                    goLatency.Add(Stopwatch.GetElapsedTime(sent, received).TotalMilliseconds);
                }
                trace.Add($"{peer.Room},{move.Sequence},{sent},{received}");
            });
        }

        // 混合对局以不同方向采样号重发同一按钮，回包独立推进原生副本。
        async FTask<double> DuelWave(GoLoadPeer[] seats, int operation, int inputSequence = 0, int input = 0)
        {
            return await Phase(seats, async peer =>
            {
                replay.TryGetValue(peer, out var pipe);
                int after = pipe?.Snapshot.Frame ?? 0;
                long sent = Stopwatch.GetTimestamp();
                using var response = await AskDuel(peer, operation, after, inputSequence, input,
                    repeatJump: operation == DuelAuthority.Input);
                long received = Stopwatch.GetTimestamp();
                Check(response.ErrorCode == 0 && !string.IsNullOrEmpty(response.DuelId), "混合决斗操作 " + operation + " " + response.Reason);
                if (operation == DuelAuthority.Input)
                {
                    duelLatency.Add(Stopwatch.GetElapsedTime(sent, received).TotalMilliseconds);
                    if (lastReplyAt.TryGetValue(peer, out long last))
                    {
                        duelGap.Add(Stopwatch.GetElapsedTime(last, received).TotalMilliseconds);
                    }
                    lastReplyAt[peer] = received;
                }
                if (operation == DuelAuthority.Ready)
                {
                    peer.Grant = response.RealtimeGrant;
                    pipe = new DuelCorePipe(response.DuelId, DuelRole.Yaya, DuelRole.Yaya);
                    replay.Add(peer, pipe);
                    hashes.Add(peer, new SortedDictionary<int, int>());
                }
                if (pipe != null)
                {
                    Check(response.AfterFrame == after && response.Frames.Count <= 64 && response.Result == 0, "混合决斗保持连续且未终局");
                    foreach (int packed in response.Frames)
                    {
                        int next = pipe.Snapshot.Frame + 1;
                        peer.ComparePush(next, packed);
                        int local = peer.Side == 1 ? packed : packed >> DuelCorePipe.InputBits;
                        if ((local & DuelCorePipe.Jump) != 0)
                        {
                            peer.JumpFrames++;
                        }
                        pipe.Append(next, packed);
                        if (next % DuelConfig.HashSampleFrames == 0)
                        {
                            hashes[peer].Add(next, pipe.Snapshot.Hash);
                        }
                    }
                }
            });
        }
    }

    /// <summary>用实际 KCP 双席验证扩张零用时、非法命令拒绝、重复请求和第 15 手恢复。</summary>
    private static async FTask RunExpansion(Scene scene, string endpoint)
    {
        const string rules = "{\"komiHalfPoints\":15,\"reconnectWindowSeconds\":90,\"matchTimeoutSeconds\":60}";
        GoLoadPeer first = Connect(scene, endpoint, rules, "rookie");
        GoLoadPeer second = Connect(scene, endpoint, rules, "rookie");
        GoCore board = GoCore.CreateMatch(15);
        try
        {
            foreach (var peer in new[] { first, second })
            {
                await WaitConnected(scene, peer);
                await Hello(peer);
                using var match = (G2C_GoMatchResponse)await peer.Session.Call(new C2G_GoMatchRequest());
                Check(match.ErrorCode == 0, "扩张探针完成双席配对");
            }
            await ReadRoom(first);
            await ReadRoom(second);
            Check(first.Room == second.Room && first.Side != second.Side, "扩张探针使用同一真实房间的两个席位");

            foreach (int point in new[] { 30, 31, 40, 39, 11, 60, 12, 61, 20, 69, 21, 70 })
            {
                await Commit(GoAction.Play, point % GoCore.BoardSize, point / GoCore.BoardSize);
            }
            Check(board.MoveNumber == 12 && board.Phase == GoPhase.Expanding, "第 13 手进入扩张");

            GoLoadPeer black = first.Side == 1 ? first : second;
            string before = board.StateHash.ToString();
            using (var rejected = (G2C_GoCommandResponse)await black.Session.Call(new C2G_GoCommandRequest
            {
                RoomId = black.Room,
                Command = new GoRelayCommand
                {
                    Sequence = 13, Side = black.Side, Kind = (int)GoAction.Play, X = 8, Y = 0,
                    PreviousHash = before, ResultHash = before, Payload = ""
                }
            }))
            {
                Check(rejected.ErrorCode != 0, "Battle 拒绝扩张阶段的普通落子");
            }
            await ReadRoom(black, 12, before);
            await RejectClockTime(black, GoAction.Expand, 30, 0);
            await RejectClockTime(black, GoAction.SkipExpansion, -1, -1);

            await Commit(GoAction.Expand, 30, 0, retry: true);
            Check(board.BlackCaptures == 2 && board.PlacementCount == 12, "黑方吞噬两子且不触发普通落子计数");
            await Commit(GoAction.Expand, 60, 0);
            Check(board.MoveNumber == 14 && board.Phase == GoPhase.Playing && board.LargeStoneOriginAt(70) == 60,
                "白方融合后第 15 手恢复落子");
            await Commit(GoAction.Play, 8, 0);
            foreach (var peer in new[] { first, second })
            {
                await ReadRoom(peer, 15, board.StateHash.ToString());
                Check(!peer.InvalidHistory && peer.SeenSequence == 15 && peer.SeenHash == board.StateHash.ToString(),
                    "双方增量和完整棋谱指纹均一致");
            }
            foreach (var peer in new[] { first, second })
            {
                using var leave = (G2C_GoLeaveResponse)await peer.Session.Call(new C2G_GoLeaveRequest());
                Check(leave.ErrorCode == 0, "扩张房间可正常离场");
            }
            Console.WriteLine("PASS: KCP seats=2, expandHands=13/14, swallowed=2, resumedHand=15, " +
                "expansionElapsedMs=0, nonZeroClockRejected=2, repeatedMoveDeduplicated=true, checkedHash=" + board.StateHash);
        }
        finally
        {
            first.Network.Dispose();
            second.Network.Dispose();
        }

        // 先在副本生成合法动作，再只篡改用时字段，双端棋谱仍应停在原手。
        async FTask RejectClockTime(GoLoadPeer peer, GoAction action, int x, int y)
        {
            string before = board.StateHash.ToString();
            GoCore candidate = board.Clone();
            Check(candidate.TryApply(action, (GoSide)peer.Side, x, y, out _), "用时反例的棋步本身合法");
            var invalid = BuildCommand(candidate, (GoSide)peer.Side, action, x, y, before);
            invalid.ElapsedMs = SampleClockMs;
            using var rejected = (G2C_GoCommandResponse)await peer.Session.Call(
                new C2G_GoCommandRequest { RoomId = peer.Room, Command = invalid });
            Check(rejected.ErrorCode == 17, "Battle 拒绝非零扩张用时 " + action + " " + rejected.Reason);
            await ReadRoom(first, board.Sequence, before);
            await ReadRoom(second, board.Sequence, before);
        }

        // 以与游戏一致的当前棋色和指纹发同一条命令。重复请求必须沿用已确认结果。
        async FTask Commit(GoAction action, int x, int y, bool retry = false)
        {
            GoLoadPeer peer = first.Side == (int)board.Turn ? first : second;
            string before = board.StateHash.ToString();
            Check(board.TryApply(action, (GoSide)peer.Side, x, y, out _), "探针本地棋规接纳 " + action);
            var command = BuildCommand(board, (GoSide)peer.Side, action, x, y, before);
            using var accepted = (G2C_GoCommandResponse)await peer.Session.Call(new C2G_GoCommandRequest
                { RoomId = peer.Room, Command = command.DeepCopy() });
            Check(accepted.ErrorCode == 0 && accepted.State.Commands.Count == 1 &&
                accepted.State.Commands[0].ResultHash == command.ResultHash &&
                accepted.State.Commands[0].ElapsedMs == command.ElapsedMs, "Battle 接纳合法动作 " + action + " " + accepted.Reason);
            peer.Observe(accepted.State);
            if (retry)
            {
                using var repeated = (G2C_GoCommandResponse)await peer.Session.Call(new C2G_GoCommandRequest
                    { RoomId = peer.Room, Command = command.DeepCopy() });
                Check(repeated.ErrorCode == 0, "同一扩张重发仍成功");
                await ReadRoom(peer, board.Sequence, command.ResultHash);
            }
        }
    }

    private static object Quantiles(List<double> samples)
    {
        samples.Sort();
        return new { p50 = Percentile(samples, .50), p95 = Percentile(samples, .95), p99 = Percentile(samples, .99), max = samples[^1] };
    }

    /// <summary>使用实际 KCP 验证新版与历史客户端分别入池。两组最终各自在正常围棋房配对并离场。</summary>
    private static async FTask CheckDuelMatchVersions(Scene scene, string endpoint)
    {
        const string rules = "{\"komiHalfPoints\":15,\"reconnectWindowSeconds\":90,\"matchTimeoutSeconds\":60,\"duelVersionProbe\":true}";
        var peers = new[]
        {
            Connect(scene, endpoint, rules, "rookie"), Connect(scene, endpoint, rules, "rookie"),
            Connect(scene, endpoint, rules, "rookie"), Connect(scene, endpoint, rules, "rookie")
        };
        try
        {
            for (int i = 0; i < peers.Length; i++)
            {
                await WaitConnected(scene, peers[i]);
                int fingerprint = i % 2 == 0 ? DuelAuthority.NetworkFingerprint : PreviousDuelFingerprint;
                using var hello = await HelloRequest(peers[i], "", fingerprint);
                Check(hello.ErrorCode == 0, "当前和历史客户端均能进入围棋大厅");
                using var match = (G2C_GoMatchResponse)await peers[i].Session.Call(new C2G_GoMatchRequest());
                Check(match.ErrorCode == 0 && match.State.Phase == (i < 2 ? "queued" : "playing"),
                    "不同决斗版本分开等待，池内第二人加入后配对");
            }
            foreach (var peer in peers)
            {
                await ReadRoom(peer);
            }
            Check(peers[0].Room == peers[2].Room && peers[1].Room == peers[3].Room && peers[0].Room != peers[1].Room,
                "按握手能力匹配，历史客户端仍能进行围棋");
            foreach (var peer in peers)
            {
                using var leave = (G2C_GoLeaveResponse)await peer.Session.Call(new C2G_GoLeaveRequest());
                Check(leave.ErrorCode == 0 && leave.State.RoomId == "", "版本探针逐席离场");
            }
            Console.WriteLine("GO_KCP_DUEL_VERSION_PASS v11-current, v10-board-only, separate matchmaking");
        }
        finally
        {
            foreach (var peer in peers)
            {
                if (!peer.IsDisposed)
                {
                    peer.Network.Dispose();
                }
            }
        }
    }

    // 2026-12 的 v10 配置和选角窗。独立回归用这个原指纹模拟上一版握手。
    private const int PreviousDuelFingerprint = 472509436 ^ 0x78000000 ^ 15000;

    /// <summary>经真实 KCP 走到中局，验证挑战、版本隔离、就绪屏障、双端对账与离场。</summary>
    private static async FTask RunDuel(Scene scene, string endpoint)
    {
        const string rules = "{\"komiHalfPoints\":15,\"reconnectWindowSeconds\":90,\"matchTimeoutSeconds\":60}";
        var first = Connect(scene, endpoint, rules, "rookie");
        var second = Connect(scene, endpoint, rules, "rookie");
        GoLoadPeer restored = null;
        try
        {
            await WaitConnected(scene, first);
            await WaitConnected(scene, second);
            await Hello(first);
            await Hello(second);
            using (var pending = (G2C_GoMatchResponse)await first.Session.Call(new C2G_GoMatchRequest()))
            {
                Check(pending.ErrorCode == 0, "决斗探针首席匹配");
            }
            using (var paired = (G2C_GoMatchResponse)await second.Session.Call(new C2G_GoMatchRequest()))
            {
                Check(paired.ErrorCode == 0, "决斗探针两席匹配");
            }
            await ReadRoom(first);
            await ReadRoom(second);
            Check(first.Room == second.Room, "两席在同一原围棋房间");
            var black = first.Side == 1 ? first : second;
            var white = first.Side == 2 ? first : second;
            using (var denied = await AskDuel(black, DuelAuthority.Challenge))
            {
                Check(denied.ErrorCode != 0, "开局时禁止挑战");
            }
            var go = GoCore.CreateMatch(15);
            string testSeat = Environment.GetEnvironmentVariable("REVGO_DUEL_TEST_PROBE");
            bool force = testSeat == "black" || testSeat == "white";
            if (!force)
            {
                for (int i = 0; i < GoCore.DuelForecastMove / 2; i++)
                {
                    await GoStep(black, GoAction.Pass, -1, -1);
                    if (go.MoveNumber == GoCore.DuelForecastMove - 1)
                    {
                        using var beforeThreshold = await AskDuel(black, DuelAuthority.Challenge);
                        Check(beforeThreshold.ErrorCode != 0, "第 49 手不允许挑战");
                    }
                    await GoStep(white, GoAction.Play, i % 9, i / 9);
                    await scene.TimerComponent.Net.WaitAsync(80);
                }
                using var leading = await AskDuel(white, DuelAuthority.Challenge);
                Check(leading.ErrorCode != 0, "第 50 手领先方不能强制切换");
            }
            string duelId;
            // 同一探针可分别从两席验证开发入口，测试分支不提交任何棋步。
            var requester = testSeat == "white" ? white : black;
            // 测试模式使用第二条 KCP 连接替换发起人的会话，覆盖创建结果迟到的窗口。
            if (Environment.GetEnvironmentVariable("REVGO_DUEL_SWAP") == "1")
            {
                Check(testSeat == "black", "换连接注入须指定黑方测试席");
                string originalRoom = requester.Room;
                string savedToken = requester.Token;
                int seat = requester.Side;
                restored = Connect(scene, endpoint, rules, "rookie");
                await WaitConnected(scene, restored);
                SubmitBeforeReplacement(requester, force ? DuelAuthority.TestChallenge : DuelAuthority.Challenge).Coroutine();
                await scene.TimerComponent.Net.WaitAsync(400);
                await Hello(restored, savedToken);
                await ReadRoom(restored, go.Sequence, go.StateHash.ToString());
                Check(restored.Room == originalRoom && restored.Side == seat, "重连时原房间和座位不变");
                await scene.TimerComponent.Net.WaitAsync(2100);
                using var state = (G2C_GoSyncResponse)await restored.Session.Call(new C2G_GoSyncRequest());
                using var other = (G2C_GoSyncResponse)await white.Session.Call(new C2G_GoSyncRequest());
                using var replay = await AskDuel(restored, force ? DuelAuthority.TestChallenge : DuelAuthority.Challenge);
                Console.WriteLine($"DUEL_SWAP room={originalRoom} seat={seat} sync={state.State.DuelId} peer={other.State.DuelId} retry={replay.DuelId} result={replay.ErrorCode}");
                Check(!string.IsNullOrEmpty(state.State.DuelId) && state.State.DuelId == other.State.DuelId &&
                    replay.ErrorCode == 0 && replay.DuelId == state.State.DuelId, "接管两端一致且重试未重复创建");
                return;
            }

            using (var open = await AskDuel(requester, force ? DuelAuthority.TestChallenge : DuelAuthority.Challenge))
            {
                Check(open.ErrorCode == 0 && !string.IsNullOrEmpty(open.DuelId), force ? "空棋盘测试决斗" : "第 50 手劣势方单方发起决斗");
                duelId = open.DuelId;
            }
            using (var retry = await AskDuel(requester, force ? DuelAuthority.TestChallenge : DuelAuthority.Challenge))
            {
                Check(retry.ErrorCode == 0 && retry.DuelId == duelId, "重复挑战沿用同一个权威决斗");
            }
            // 广播已建立决斗后，用独立旧版连接尝试接管真实黑席。原连接须继续持有房间。
            var mismatched = Connect(scene, endpoint, rules, "rookie");
            try
            {
                await WaitConnected(scene, mismatched);
                using var denied = await HelloRequest(mismatched, black.Token, PreviousDuelFingerprint);
                using var kept = await AskDuel(black, DuelAuthority.Read);
                Check(denied.ErrorCode == 4 && kept.ErrorCode == 0 && kept.DuelId == duelId,
                    "旧规则恢复被拒，原座位和权威仍可用");
            }
            finally
            {
                mismatched.Network.Dispose();
            }
            // 真实 KCP 验证双方可以选择相同角色；黑方加载到 100 不能替白方放行。
            using (var visible = await AskDuel(black, DuelAuthority.PrepVisible))
            {
                Check(visible.PrepPhase == (int)DuelPrepPhase.Waiting, "只显示一个选角页不启动计时");
            }
            using (var visible = await AskDuel(white, DuelAuthority.PrepVisible))
            {
                Check(visible.PrepPhase == (int)DuelPrepPhase.Choosing && visible.PrepRemainingMs == DuelConfig.PickDurationMs, "双端显示后给完整选角时间");
            }
            using (var pick = await AskDuel(black, DuelAuthority.PrepPick, input: (int)DuelRole.Yaya))
            {
                Check(pick.BlackRole == (int)DuelRole.Yaya, "黑方预选已接纳");
            }
            using (var read = await AskDuel(white, DuelAuthority.Read))
            {
                Check(read.BlackRole == (int)DuelRole.Yaya && read.PrepLocked == 0, "白方收到黑方预选而非锁定");
            }
            using (var locked = await AskDuel(black, DuelAuthority.PrepLock, input: (int)DuelRole.Yaya))
            {
                Check(locked.PrepLocked == 1 && locked.PrepPhase == (int)DuelPrepPhase.Choosing, "单席锁定仍留在选角");
            }
            using (var locked = await AskDuel(white, DuelAuthority.PrepLock, input: (int)DuelRole.Yaya))
            {
                Check(locked.PrepLocked == 3 && locked.BlackRole == locked.WhiteRole && locked.PrepPhase == (int)DuelPrepPhase.Loading, "镜像角色允许提前锁定");
            }
            using (var loaded = await AskDuel(black, DuelAuthority.PrepLoad, input: 100))
            {
                Check(loaded.BlackLoad == 100 && loaded.WhiteLoad == 0 && loaded.PrepPhase == (int)DuelPrepPhase.Loading, "仅黑方加载不能放行");
            }
            using (var premature = await AskDuel(black, DuelAuthority.Ready))
            {
                Check(premature.ReadyMask == 0 && premature.Frames.Count == 0, "准备未放行的场景就绪被拒绝");
            }
            using (var loaded = await AskDuel(white, DuelAuthority.PrepLoad, input: 100))
            {
                Check(loaded.PrepPhase == (int)DuelPrepPhase.Released && loaded.WhiteLoad == 100, "双方加载完成后放行");
            }
            string readTicket;
            using (var ready = await AskDuel(black, DuelAuthority.Ready))
            {
                readTicket = ready.Reason;
                Check(readTicket?.Length == 64, "主链未取得只读凭据");
                Check(ready.ErrorCode == 0 && ready.DuelId == duelId && ready.ReadyMask == 1 && ready.Frames.Count == 0, "单边就绪不能出帧");
            }
            using (var ready = await AskDuel(white, DuelAuthority.Ready))
            {
                Check(ready.ErrorCode == 0 && ready.DuelId == duelId && ready.ReadyMask == 3 && ready.Frames.Count == 0, "双方就绪后开启权威时钟");
            }
            // 两席都用权威下发的决斗 ID 初始化种子，不能从本机另造 ID。
            using var replicaA = new DuelCorePipe(duelId, DuelRole.Yaya, DuelRole.Yaya);
            using var replicaB = new DuelCorePipe(duelId, DuelRole.Yaya, DuelRole.Yaya);
            int matchedFrame = 0;
            int samples = 0;
            int inputSequence = 1;
            // 单字冗余包的第六位为结束标记，换网后带原序号重发同一包。
            int jumpWord = (1 << DuelCorePipe.InputBits) | 2 | DuelCorePipe.Jump;
            using (var jump = await AskDuel(black, DuelAuthority.Input, inputSequence: inputSequence, input: jumpWord))
            {
                Check(jump.ErrorCode == 0, "首席可独立提交一次跳跃点按");
            }
            // 白方保持沉默，黑方不继续查询。用真实 KCP 读回证明 Battle 定时器能独立封帧。
            await scene.TimerComponent.Net.WaitAsync(5 * DuelConfig.FrameMs);
            using (var silence = await AskDuel(white, DuelAuthority.Read))
            {
                Check(silence.ErrorCode == 0 && silence.Frames.Count >= 4 &&
                    silence.InputAckFrame == silence.AfterFrame + silence.Frames.Count && silence.InputAckSequence == 0 &&
                    silence.Frames.All(packed => (packed >> DuelCorePipe.InputBits) == 0) &&
                    silence.Frames.Count(packed => (packed & DuelCorePipe.Jump) != 0) == 1,
                    "白方没有输入仍按节奏封帧，跳跃只提交一次");
            }
            using (var echoed = await AskDuel(black, DuelAuthority.Read))
            {
                Check(echoed.InputAckFrame == echoed.AfterFrame + echoed.Frames.Count &&
                    echoed.InputAckSequence == inputSequence && echoed.PendingActionSequence == 0,
                    "KCP 下行只回显本席已封口输入序号，跳跃不再待执行");
            }
            // 用独立会话核对补段内容和权限，断开读链不影响主连接。
            string token = black.Token;
            string handoffRoom = black.Room;
            var reader = Connect(scene, endpoint, rules, "rookie");
            try
            {
                await WaitConnected(scene, reader);
                reader.Room = black.Room;
                using var denied = await AskDuel(reader, DuelAuthority.ReadRange, input: 2);
                Check(denied.ErrorCode != 0, "未授权读取必须拒绝");
                reader.Room += "|" + readTicket;
                using var part = await AskDuel(reader, DuelAuthority.ReadRange, afterFrame: 1, input: 2);
                using var original = await AskDuel(black, DuelAuthority.Read);
                Check(part.ErrorCode == 0 && part.AfterFrame == 1 && part.Frames.Count == 2 &&
                    part.Frames.SequenceEqual(original.Frames.Skip(1).Take(2)), "辅链只读第 2、3 帧");
                using var rejected = await AskDuel(reader, DuelAuthority.Input, inputSequence: 2, input: 1);
                Check(rejected.ErrorCode != 0, "只读凭据不能提交意图");
                // 同一候选先读一帧再恢复，不能要求对手等新一轮 Ready。
                using var proof = await AskDuel(reader, DuelAuthority.ReadRange, input: 1);
                Check(proof.ErrorCode == 0 && proof.Reason == "route-v1", "候选取得在线接续资格");
                reader.Room = handoffRoom;
                await Hello(reader, "R1:" + token);
                using var before = await AskDuel(reader, DuelAuthority.Input, inputSequence: inputSequence, input: jumpWord);
                Check(before.ErrorCode == 0, "换网后同序号重发应被幂等接纳");
                await scene.TimerComponent.Net.WaitAsync(3 * DuelConfig.FrameMs);
                using var after = await AskDuel(white, DuelAuthority.Read);
                Check(before.ReadyMask == 3 && before.InputAckSequence == inputSequence &&
                    after.ReadyMask == 3 && after.Frames.Count > before.Frames.Count &&
                    after.Frames.Count(word => (word & DuelCorePipe.Jump) != 0) == 1,
                    "在线换网应保留输入序号并继续封帧");
            }
            finally
            {
                reader.Network.Dispose();
            }
            // 真正换 Socket。另一席的历史必须停住，重连席重新 Ready 后仍从原有帧继续。
            restored = Connect(scene, endpoint, rules, "rookie");
            try
            {
                await WaitConnected(scene, restored);
                // 重启后的新连接必须先证明原房归属，再读取冻结座位；读取元数据不能启动对战。
                await Hello(restored, "C1:" + token + handoffRoom);
                await ReadRoom(restored, go.Sequence, go.StateHash.ToString());
                // 快照必须跨过 Gate 和 Battle 的两次复制，不能误走正常输入窗口。
                using var snapshotReply = await AskDuel(restored, DuelAuthority.SnapshotStart);
                Check(snapshotReply.ErrorCode == 0 && snapshotReply.Frames.Count > 0 &&
                    snapshotReply.PrepPhase == (int)DuelPrepPhase.Released, "网关应原样转发快照与阵容");
                using var cold = await AskDuel(restored, DuelAuthority.ColdStart);
                Check(cold.ErrorCode == 0 && cold.DuelId == duelId && cold.InputAckSequence == inputSequence &&
                    cold.PrepPhase == (int)DuelPrepPhase.Released && cold.Frames.Count == 0, "冷启动恢复原阵容和封口序号");
                Check(restored.Room == handoffRoom && restored.Side == 1, "新会话恢复原决斗所属的房间和席位");
                using var paused = await AskDuel(white, DuelAuthority.Read);
                Check(paused.ReadyMask == 2 && paused.DuelId == duelId, "换连接使权威黑方重新等待 Ready");
                await scene.TimerComponent.Net.WaitAsync(3 * DuelConfig.FrameMs);
                using var stillPaused = await AskDuel(white, DuelAuthority.Read);
                Check(stillPaused.Frames.SequenceEqual(paused.Frames), "断开席位时 Battle 没有继续封帧");
                // 帧零的接续请求只能拿到缺失历史，不得提前放行。错误指纹也不能开启时钟。
                using var partialHistory = await AskDuel(restored, DuelAuthority.Resume, inputSequence: inputSequence);
                Check(partialHistory.ErrorCode == 0 && partialHistory.ReadyMask == 2 &&
                    partialHistory.Frames.SequenceEqual(paused.Frames), "恢复补帧必须保留暂停屏障");
                using var corrupted = await AskDuel(restored, DuelAuthority.Resume, inputSequence: inputSequence, hash: 1);
                Check(corrupted.ErrorCode != 0, "错误恢复指纹必须拒绝");
                // 普通冷启动仍能显式舍弃旧输入流。
                using var reopened = await AskDuel(restored, DuelAuthority.Ready);
                Check(reopened.ReadyMask == 3 && reopened.Frames.SequenceEqual(paused.Frames), "重连接续原来的完整历史");
                black = restored;
                inputSequence = 0;
            }
            catch
            {
                restored.Network.Dispose();
                throw;
            }
            while (replicaA.Snapshot.Result == 0 && replicaA.Snapshot.Frame < 300)
            {
                int previous = replicaA.Snapshot.Frame;
                inputSequence++;
                int blackInput = previous < 14 ? 2 : 4;
                using (var input = await AskDuel(black, DuelAuthority.Input, previous, inputSequence, blackInput))
                {
                    Check(input.ErrorCode == 0, "黑方输入被接纳");
                }
                using (var input = await AskDuel(white, DuelAuthority.Input, previous, inputSequence, previous < 14 ? 1 : 0))
                {
                    Check(input.ErrorCode == 0, "第二席输入被接纳");
                }
                await scene.TimerComponent.Net.WaitAsync(DuelConfig.FrameMs + 5);
                using var a = await AskDuel(black, DuelAuthority.Read, previous);
                using var b = await AskDuel(white, DuelAuthority.Read, previous);
                Check(a.ErrorCode == 0 && b.ErrorCode == 0 && a.DuelId == duelId && b.DuelId == duelId &&
                    a.AfterFrame == previous && b.AfterFrame == previous, "双席收到请求游标之后的历史");
                int commonCount = Math.Min(a.Frames.Count, b.Frames.Count);
                // 不同到达时间可能对应不同的权威上界，只比较共同连续区间。
                for (int i = 0; i < commonCount; i++)
                {
                    int frame = previous + i + 1;
                    Check(a.Frames[i] == b.Frames[i], "同一已封口帧的输入一致");
                    black.ComparePush(frame, a.Frames[i]);
                    white.ComparePush(frame, b.Frames[i]);
                    replicaA.Append(frame, a.Frames[i]);
                    replicaB.Append(frame, b.Frames[i]);
                    if ((a.Frames[i] & DuelCorePipe.Jump) != 0)
                    {
                        Check(replicaA.Snapshot.FirstY > 0 && replicaB.Snapshot.FirstY == replicaA.Snapshot.FirstY,
                            "跳跃经完整帧产生相同的原生高度");
                    }
                    Check(replicaA.Snapshot.Hash == replicaB.Snapshot.Hash,
                        "双 C# 宿主经真实 P/Invoke 逐帧一致");
                    bool finished = replicaA.Snapshot.Result != 0;
                    if (finished)
                    {
                        Check(a.FinalHash == replicaA.Snapshot.Hash && b.FinalHash == replicaB.Snapshot.Hash,
                            "终局回包指纹与两席一致");
                    }
                    if (finished || frame % DuelConfig.HashSampleFrames == 0)
                    {
                        // 完整帧已在两端执行，分别通过真实 RPC 上报同一逻辑帧。
                        using var firstReport = await AskDuel(black, DuelAuthority.Read, frame,
                            hashFrame: frame, hash: replicaA.Snapshot.Hash);
                        Check(firstReport.ErrorCode == 0 && firstReport.HashAckFrame == frame &&
                            firstReport.HashMatchedFrame == matchedFrame && firstReport.HashMismatchFrame == 0,
                            "仅一席上报时共同确认上界不推进");
                        using var secondReport = await AskDuel(white, DuelAuthority.Read, frame,
                            hashFrame: frame, hash: replicaB.Snapshot.Hash);
                        Check(secondReport.ErrorCode == 0 && secondReport.HashAckFrame == frame &&
                            secondReport.HashMatchedFrame == frame && secondReport.HashMismatchFrame == 0,
                            "两席上报后共同确认同一权威帧");
                        using var firstRead = await AskDuel(black, DuelAuthority.Read, frame);
                        Check(firstRead.ErrorCode == 0 && firstRead.HashMatchedFrame == frame &&
                            firstRead.HashAckFrame == 0 && firstRead.HashMismatchFrame == 0,
                            "首席再次读取可获得共同确认上界");
                        matchedFrame = frame;
                        samples++;
                    }
                }
            }
            Check(replicaA.Snapshot.Result == 1 && matchedFrame == replicaA.Snapshot.Frame && samples >= 2,
                "黑方决斗获胜且周期样本与终局都已确认");
            Check(black.ComparedFrames > 0 && white.ComparedFrames > 0, "两席均应收到与 RPC 历史一致的主动推送");
            Console.WriteLine($"GO_KCP_PUSH_PASS black={black.ComparedFrames} white={white.ComparedFrames}");
            using (var replay = await AskDuel(white, DuelAuthority.Read, 0))
            {
                Check(replay.Frames.Count > 0 && replay.Frames.Count <= 64, "按连续窗口拉取已提交历史");
            }
            using var leaveA = (G2C_GoLeaveResponse)await black.Session.Call(new C2G_GoLeaveRequest());
            using var leaveB = (G2C_GoLeaveResponse)await white.Session.Call(new C2G_GoLeaveRequest());
            Check(leaveA.ErrorCode == 0 && leaveB.ErrorCode == 0, "决斗房间退出清理");
            Console.WriteLine($"GO_KCP_DUEL_PASS frame={replicaA.Snapshot.Frame} hash={replicaA.Snapshot.Hash} samples={samples} matchedFrame={matchedFrame} testSeat={testSeat ?? "none"} goMoves={go.MoveNumber}");

            // 探针本地先校验棋步和指纹，再经真实房间 RPC 提交同一棋步。
            async FTask GoStep(GoLoadPeer peer, GoAction action, int x, int y)
            {
                if (go.Phase == GoPhase.Expanding)
                {
                    // 本用例固定比较第 50 手战局，扩张手保持轮次但不扰动用于挑战的劣势棋型。
                    action = GoAction.SkipExpansion;
                    x = y = -1;
                }
                string before = go.StateHash.ToString();
                Check(go.TryApply(action, (GoSide)peer.Side, x, y, out _), "探针围棋动作合法");
                using var result = (G2C_GoCommandResponse)await peer.Session.Call(new C2G_GoCommandRequest
                {
                    RoomId = peer.Room,
                    Command = BuildCommand(go, (GoSide)peer.Side, action, x, y, before, clockMs: 0)
                });
                Check(result.ErrorCode == 0, "服务端接受实际围棋动作");
            }
        }
        finally
        {
            if (restored is { IsDisposed: false })
            {
                restored.Network.Dispose();
            }
            if (!first.IsDisposed)
            {
                first.Network.Dispose();
            }
            if (!second.IsDisposed)
            {
                second.Network.Dispose();
            }
        }
    }

    // 向真实 KCP 连接发送一次决斗请求。样本为 0 时只携带游标和意图。
    /// <summary>旧连接可能被服务器关闭。最终以新连接与对手的权威状态判定，旧连接异常只记录类型。</summary>
    private static async FTask SubmitBeforeReplacement(GoLoadPeer peer, int operation)
    {
        try
        {
            using var response = await AskDuel(peer, operation);
            Console.WriteLine($"DUEL_OLD result={response.ErrorCode}");
        }
        catch (Exception error)
        {
            Console.WriteLine($"DUEL_OLD disconnected={error.GetType().Name}");
        }
    }


    // 混合对局按正式六位字格式携带一个跳跃和空的第二组，其他探针继续覆盖原单字输入。
    private static async FTask<G2C_GoDuelResponse> AskDuel(GoLoadPeer peer, int operation, int afterFrame = 0, int inputSequence = 0, int input = 0, int hashFrame = 0, int hash = 0, bool repeatJump = false)
    {
        return (G2C_GoDuelResponse)await peer.Session.Call(new C2G_GoDuelRequest
        {
            RoomId = peer.Room, Operation = operation, Fingerprint = DuelAuthority.NetworkFingerprint,
            AfterFrame = afterFrame, InputFrame = repeatJump ? 1 : inputSequence, Input = input, HashFrame = hashFrame, Hash = hash,
            MotionStamp = repeatJump ? inputSequence << 2 : 0,
            ButtonsA = repeatJump ? (1 << DuelCorePipe.InputBits) | DuelCorePipe.Jump : 0,
            ButtonsB = repeatJump ? 1 : 0
        });
    }

    private static GoLoadPeer Connect(Scene scene, string endpoint, string rules, string kind)
    {
        var network = CreateClient(scene, NetworkProtocolType.KCP, NetworkTarget.Outer, false);
        SetScheduler(network, new GoLoadClientScheduler(scene));
        GoLoadPeer peer = null;
        bool failed = false;
        bool connected = false;
        var session = network.Connect(endpoint, () =>
        {
            connected = true;
            if (peer != null)
            {
                peer.Connected = true;
            }
        }, () =>
        {
            failed = true;
            if (peer != null)
            {
                peer.Failed = true;
            }
        }, null, false, 15000);
        peer = session.AddComponent<GoLoadPeer>(false);
        peer.Session = session;
        peer.Network = network;
        peer.Pending = (Dictionary<long, FTask<IResponse>>)PendingRpcField.GetValue(session)!;
        peer.Rules = rules;
        peer.Kind = kind;
        peer.Connected = connected;
        peer.Failed = failed;
        return peer;
    }

    private static async FTask WaitConnected(Scene scene, GoLoadPeer peer)
    {
        var timer = Stopwatch.StartNew();
        while (!peer.Connected && !peer.Failed && timer.Elapsed.TotalSeconds < 16)
        {
            await scene.TimerComponent.Net.WaitAsync(10);
        }
        Check(peer.Connected && !peer.Failed, "KCP握手未完成");
    }

    /// <summary>正常探针的匿名握手。恢复成功后留存服务端本次令牌。</summary>
    private static async FTask Hello(GoLoadPeer peer, string token = "")
    {
        using var result = await HelloRequest(peer, token, DuelAuthority.NetworkFingerprint);
        Check(result.ErrorCode == 0 && !string.IsNullOrEmpty(result.Token), "匿名握手或恢复失败 " + result.ErrorCode);
        peer.Token = result.Token;
    }

    /// <summary>发送实际外网握手。回归可传入上一版决斗指纹，调用方负责释放响应。</summary>
    private static async FTask<G2C_GoHelloResponse> HelloRequest(GoLoadPeer peer, string token, int duelFingerprint)
    {
        return (G2C_GoHelloResponse)await peer.Session.Call(new C2G_GoHelloRequest
        {
            CoreVersion = GoCore.MatchProtocolVersion,
            Nickname = "并发探针",
            MatchKind = peer.Kind,
            RulesJson = peer.Rules,
            ResumeToken = token,
            SupportsDelta = true,
            DuelFingerprint = duelFingerprint
        });
    }

    private static async FTask ReadRoom(GoLoadPeer peer)
    {
        await ReadRoom(peer, 0, "");
    }

    private static async FTask ReadRoom(GoLoadPeer peer, int turns, string hash)
    {
        using var result = (G2C_GoSyncResponse)await peer.Session.Call(new C2G_GoSyncRequest());
        var state = result.State;
        Check(result.ErrorCode == 0 && state?.Phase == "playing" && state.Commands.Count == turns &&
              (turns == 0 || state.Commands[^1].ResultHash == hash), "房间状态或历史不正确");
        peer.Room = state.RoomId;
        peer.Side = state.MySide;
        Check(peer.Side == 1 || peer.Side == 2, "座位无效");
    }

    private static async FTask Heartbeat(GoLoadPeer peer)
    {
        using var result = (G2C_GoHeartbeatResponse)await peer.Session.Call(new C2G_GoHeartbeatRequest());
        Check(result.ErrorCode == 0, "心跳失败");
    }

    private static async FTask<double> Phase(GoLoadPeer[] peers, Func<GoLoadPeer, FTask> action)
    {
        var timer = Stopwatch.StartNew();
        var pending = new List<FTask<Exception>>(peers.Length);
        foreach (var peer in peers)
        {
            pending.Add(Observe(peer));
        }
        var errors = await FTask.WaitAll(pending);
        var failure = errors.FirstOrDefault(error => error != null);
        if (failure != null)
        {
            throw new InvalidOperationException("并发批次失败", failure);
        }
        return timer.Elapsed.TotalMilliseconds;

        async FTask<Exception> Observe(GoLoadPeer peer)
        {
            try
            {
                await action(peer);
                return null;
            }
            catch (Exception error)
            {
                return error;
            }
        }
    }

    /// <summary>压测沿用固定落点序列。扩张阶段明确跳过，不把新占点混进原落子负载。</summary>
    private static GoRelayCommand NextLegalMove(GoCore board)
    {
        if (board.Phase == GoPhase.Expanding)
        {
            return NextPass(board);
        }
        string before = board.StateHash.ToString();
        var side = board.Turn;
        for (int i = 0; i < GoCore.PointCount; i++)
        {
            int x = (i * 17) % GoCore.PointCount % GoCore.BoardSize;
            int y = (i * 17) % GoCore.PointCount / GoCore.BoardSize;
            if (board.TryPlay(x, y, out _))
            {
                return BuildCommand(board, side, GoAction.Play, x, y, before);
            }
        }
        throw new InvalidOperationException("测试棋谱已无合法点");
    }

    /// <summary>按当前手型生成正确的停手命令。扩张跳过与普通虚手采用不同动作号。</summary>
    private static GoRelayCommand NextPass(GoCore board)
    {
        string before = board.StateHash.ToString();
        var side = board.Turn;
        GoAction action = board.Phase == GoPhase.Expanding ? GoAction.SkipExpansion : GoAction.Pass;
        Check(board.TryApply(action, side, -1, -1, out _), "测试棋谱可以停手或跳过扩张");
        return BuildCommand(board, side, action, -1, -1, before);
    }

    /// <summary>将已经通过本地棋规的棋步封装为探针命令，用共享时钟分类决定是否携带模拟用时。</summary>
    private static GoRelayCommand BuildCommand(GoCore board, GoSide side, GoAction action, int x, int y, string before, int clockMs = SampleClockMs)
    {
        return new GoRelayCommand
        {
            Sequence = board.Sequence, Side = (int)side, Kind = (int)action, X = x, Y = y,
            ElapsedMs = GoCore.UsesClock(action) ? clockMs : 0,
            PreviousHash = before, ResultHash = board.StateHash.ToString(), Payload = ""
        };
    }

    private static int ReadCount(string name, int fallback)
    {
        return int.TryParse(Environment.GetEnvironmentVariable(name), out int value) && value > 0 ? value : fallback;
    }

    private static double Percentile(List<double> sorted, double quantile)
    {
        return Math.Round(sorted[(int)Math.Ceiling(sorted.Count * quantile) - 1], 2);
    }

    private static void Check(bool passed, string description)
    {
        if (!passed)
        {
            throw new InvalidOperationException(description);
        }
    }
}
