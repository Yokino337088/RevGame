using System.Diagnostics;
using Fantasy.Async;
using Fantasy.Entitas;
using Fantasy.Entitas.Interface;
using Fantasy.Network.Interface;
using RevGame.Pvp;
using RevGame.Pvp.Duel;

namespace Fantasy;

/// <summary>Battle 从自己的权威棋盘检查资格，并交还一次决斗交换结果。</summary>
public sealed class G2B_GoDuelRequestHandler : AddressRPC<Scene, G2B_GoDuelRequest, B2G_GoDuelResponse>
{
    /// <summary>在房间所属线程操作原生实例，将完整帧结果交给 Gate 回复。</summary>
    protected override async FTask Run(Scene scene, G2B_GoDuelRequest request, B2G_GoDuelResponse response, Action reply)
    {
        await FTask.CompletedTask;
        var battle = scene.GetComponent<GoBattleComponent>();
        // 生成的内网回包只清除 State 引用。嵌套对象跟随回包回收，避免从消息池借出却没有归还入口。
        var state = new G2C_GoDuelResponse();
        response.State = state;
        if (battle == null || battle.IsDisposed || request.Side is < 1 or > 2)
        {
            state.ErrorCode = 30;
            state.Reason = "决斗节点或席位无效。";
            return;
        }
        var pending = battle.ExchangeDuel(request, state);
        if (pending != null && !await pending)
        {
            // 失败时替换整份结果，避免把未刷盘的帧、回执或就绪状态交给 Gate。
            response.State = new G2C_GoDuelResponse { ErrorCode = 33, Reason = "决斗存储暂不可用。" };
        }
    }
}

/// <summary>接收 Gate 转发的连接变更，旧连接的输入不能跨越就绪屏障。</summary>
public sealed class G2B_GoDuelSeatChangedHandler : Address<Scene, G2B_GoDuelSeatChanged>
{
    /// <summary>仅接纳更新的座位代际，同一代的重复通知不再清理已就绪的输入。</summary>
    protected override async FTask Run(Scene scene, G2B_GoDuelSeatChanged message)
    {
        await FTask.CompletedTask;
        var battle = scene.GetComponent<GoBattleComponent>();
        if (battle != null && message.Side is 1 or 2 && battle.Duels.TryGetValue(message.RoomId, out var duel) &&
            message.SeatEpoch > duel.SeatEpochs[message.Side - 1])
        {
            duel.AcceptEpoch(message.Side, message.SeatEpoch);
            if (!duel.Failed && duel.Commits != null)
            {
                battle.QueueCommit(duel, Environment.TickCount64);
            }
            battle.RemoveActiveDuel(duel);
        }
    }
}

/// <summary>同 World 的 Gate 在分配房间前检查 Battle 的业务组件和内网通信。</summary>
public sealed class G2B_GoBattleReadyRequestHandler : AddressRPC<Scene, G2B_GoBattleReadyRequest, B2G_GoBattleReadyResponse>
{
    /// <summary>只有权威组件已装配且存活时，Gate 才能分配新房间。</summary>
    protected override async FTask Run(Scene scene, G2B_GoBattleReadyRequest request, B2G_GoBattleReadyResponse response, Action reply)
    {
        await FTask.CompletedTask;
        if (scene.GetComponent<GoBattleComponent>() is not { IsDisposed: false })
        {
            response.ErrorCode = 1;
        }
    }
}

/// <summary>房间删除和 Scene 销毁都通过同一个场景归还原生决斗实例。</summary>
public sealed class GoBattleDuelDestroySystem : DestroySystem<GoBattleDuel>
{
    /// <summary>从所属 Battle 释放原生实例，历史随本局一起销毁。</summary>
    protected override void Destroy(GoBattleDuel self)
    {
        self.Commits?.Dispose();
        self.Commits = null;
        GoBattleComponentSystem.CompleteWaiters(self, false);
        self.RecoveryMask = 0;
        // 日志失败或退房时丢弃尚未发布的消息，旧席位不能继承推送权限。
        self.Pushes.Clear();
        self.PushGate = self.LastSealAt = 0;
        Array.Clear(self.CompactUntil);
        self.Authority?.Dispose();
        self.Authority = null!;
    }
}

/// <summary>在 Battle 线程执行挑战、输入与补帧。单 Scene 只在存在可封帧房间时持有一个计时器。</summary>
internal static class GoBattleComponentSystem
{
    /// <summary>创建或读取决斗。返回等待句柄时，回包只能在所属日志刷盘成功后发布。</summary>
    public static FTask<bool>? ExchangeDuel(this GoBattleComponent battle, G2B_GoDuelRequest request, G2C_GoDuelResponse response)
    {
        bool test = request.Operation == DuelAuthority.TestChallenge;
        bool opening = request.Operation == DuelAuthority.Challenge || test;
        battle.Duels.TryGetValue(request.RoomId, out var duel);
        long now = NowMilliseconds();
        try
        {
            // 重启后按原房间延迟装载，避免启动阶段为所有离线房间分配原生实例。
            if (duel == null && !opening)
            {
                string path = DuelStorage.FileFor(battle.Scene.Address, request.RoomId, ".wal");
                if (File.Exists(path))
                {
                    duel = Entity.Create<GoBattleDuel>(battle.Scene, false, false);
                    try
                    {
                        var journal = DuelAuthority.Journal.Open(path, request.RoomId, duel.SeatEpochs, out var restored);
                        duel.Authority = restored;
                        duel.Commits = new DuelCommitGroup(journal, restored.Frame);
                        duel.RecoveryMask = restored.Stopped ? 0 : 3;
                        battle.Duels.Add(request.RoomId, duel);
                    }
                    catch
                    {
                        duel.Dispose();
                        duel = null;
                        throw;
                    }
                }
            }
            if (duel == null)
            {
                if (!opening || !battle.CanChallenge(request, test))
                {
                    response.ErrorCode = 31;
                    response.Reason = "当前局面不满足决斗条件。";
                    return null;
                }
                // 先初始化原生实例，成功后才登记 Entity；挑战重发查到的是同一权威。
                var authority = new DuelAuthority(request.RoomId, now: now);
                duel = Entity.Create<GoBattleDuel>(battle.Scene, false, false);
                duel.Authority = authority;
                battle.Duels.Add(request.RoomId, duel);
            }
            response.DuelId = duel.Authority.Id;
            bool newerSeat = request.SeatEpoch > duel.SeatEpochs[request.Side - 1];
            if (duel.Failed || !duel.AcceptEpoch(request.Side, request.SeatEpoch))
            {
                response.ErrorCode = 30;
                response.Reason = "决斗已停止或连接已被替换。";
                return null;
            }
            // 方向本身只存于易失邮箱。新按钮、换席、对账和封帧仍走落盘屏障。
            bool motionOnly = request.Operation == DuelAuthority.Input && request.MotionStamp > 0 &&
                duel.Authority.IsMotionOnly(request.Side - 1, request.InputFrame);
            if (duel.Commits != null && (newerSeat || request.HashFrame != 0 || (!motionOnly && request.Operation == DuelAuthority.Input) ||
                request.Operation is
                DuelAuthority.Resume or DuelAuthority.SnapshotStart or DuelAuthority.ColdStart or DuelAuthority.Ready ||
                request.Operation > DuelAuthority.RangeInputBase))
            {
                battle.QueueCommit(duel, Environment.TickCount64);
            }
            // Battle 单独重启时，旧 Gate 的心跳仍然会到达。只在新连接核对过状态后接纳操作。
            int bit = 1 << (request.Side - 1);
            if ((duel.RecoveryMask & bit) != 0 &&
                request.Operation is not (DuelAuthority.Resume or DuelAuthority.ColdStart or DuelAuthority.SnapshotStart))
            {
                response.ReadyMask = DuelAuthority.ServerRestored;
                return RequireCommit(duel);
            }
            var result = duel.Authority.Exchange(request.Side, new DuelRequest
            {
                operation = opening ? DuelAuthority.Read : request.Operation, fingerprint = DuelAuthority.NetworkFingerprint,
                afterFrame = request.AfterFrame, inputFrame = request.InputFrame, input = request.Input,
                pushHealthy = request.PushHealthy, motionStamp = request.MotionStamp, buttonsA = request.ButtonsA, buttonsB = request.ButtonsB,
                hashFrame = request.HashFrame, hash = request.Hash
            }, now);
            if (!string.IsNullOrEmpty(result.error))
            {
                response.ErrorCode = 32;
                response.Reason = result.error;
                return null;
            }
            duel.PushGate = request.GateAddress;
            if (request.Operation == DuelAuthority.Input || request.Operation > DuelAuthority.RangeInputBase || newerSeat)
            {
                duel.CompactUntil[request.Side - 1] = !newerSeat && request.PushHealthy &&
                    request.Operation == DuelAuthority.Input ? Environment.TickCount64 + 200 : 0;
            }
            if (request.Operation == DuelAuthority.Resume && (result.readyMask & bit) != 0)
            {
                duel.RecoveryMask &= ~bit;
            }
            // 第一份日志的基线与开战回执使用相同的发布条件。打开新文件后由后台写入。
            if (duel.Commits == null && result.readyMask == 3)
            {
                var journal = DuelAuthority.Journal.Start(DuelStorage.FileFor(battle.Scene.Address, request.RoomId, ".wal"));
                duel.Commits = new DuelCommitGroup(journal, 0);
                battle.QueueCommit(duel, Environment.TickCount64);
            }
            if (duel.Authority.Stopped || result.readyMask != 3)
            {
                battle.RemoveActiveDuel(duel);
            }
            else if ((request.Operation == DuelAuthority.Ready || request.Operation == DuelAuthority.Resume) && !battle.ActiveDuels.Contains(duel))
            {
                battle.ActiveDuels.Add(duel);
                battle.EnsureDuelTimer();
            }
            WriteState(response, result);
            // 纯方向的空应答不含确认、帧或对账结果。权威发布仍只来自已提交版本。
            if (motionOnly && !newerSeat && request.PushHealthy && request.HashFrame == 0 &&
                result.readyMask == 3 && result.frames.Length == 0 && result.inputAckFrame == 0 &&
                result.result == 0 && result.hashMatchedFrame == 0 && result.hashMismatchFrame == 0)
            {
                return null;
            }
            return RequireCommit(duel);
        }
        catch (Exception error)
        {
            if (duel != null)
            {
                duel.Failed = true;
                battle.RemoveActiveDuel(duel);
            }
            Log.Error($"[PVP/决斗] 房间={request.RoomId} 权威处理失败：{error.Message}");
            response.ErrorCode = 33;
            response.Reason = "决斗内核不可用。";
            return null;
        }
    }

    /// <summary>发起挑战必须匹配 Gate 已确认的围棋序号，并通过当前权威棋盘的资格判断。</summary>
    private static bool CanChallenge(this GoBattleComponent battle, G2B_GoDuelRequest request, bool test)
    {
#if DEBUG
        if (test && request.BoardSequence == 0 && !battle.Rooms.ContainsKey(request.RoomId))
        {
            return true;
        }
#else
        if (test)
        {
            return false;
        }
#endif
        return battle.Rooms.TryGetValue(request.RoomId, out var room) && room.Board.Sequence == request.BoardSequence &&
            (test ? room.Board.Phase == GoPhase.Playing : DuelEligibility.CanChallenge(room.Board, (GoSide)request.Side));
    }

    /// <summary>发现更换连接时清空权威邮箱。小于该席当前代际的请求由调用方拒绝。</summary>
    public static bool AcceptEpoch(this GoBattleDuel duel, int side, long epoch)
    {
        ref long current = ref duel.SeatEpochs[side - 1];
        if (epoch < current)
        {
            return false;
        }
        if (epoch > current)
        {
            current = epoch;
            duel.Authority.DisconnectNetworkSeat(side);
        }
        return true;
    }

    /// <summary>每轮共用一次单调时钟。50 毫秒逻辑步长与补帧上限由 DuelAuthority 维护。</summary>
    private static void AdvanceDuels(this GoBattleComponent battle)
    {
        long now = NowMilliseconds();
        long diskNow = Environment.TickCount64;
        for (int index = battle.ActiveDuels.Count - 1; index >= 0; index--)
        {
            var duel = battle.ActiveDuels[index];
            try
            {
                int before = duel.Authority.Frame;
                // 磁盘长时间停滞时限制该房间积压，让其他房间照常推进。
                if (duel.Commits == null || before - duel.Commits.DurableFrame >= DuelCommitGroup.FrameLimit)
                {
                    continue;
                }
                duel.Authority.AdvanceNetwork(now);
                if (duel.Authority.Frame != before)
                {
                    battle.QueueCommit(duel, diskNow);
                    if (duel.PushGate != 0)
                    {
                        for (int seat = 0; seat < 2; seat++)
                        {
                            var state = new G2C_GoDuelResponse { DuelId = duel.Authority.Id };
                            bool compact = duel.CompactUntil[seat] > diskNow && duel.Authority.Frame == before + 1;
                            var tail = duel.Authority.PushTail(seat, compact);
                            WriteState(state, tail);
                            var payload = new G2C_DuelPush { State = state, Received = tail.receivedSequence,
                                MotionStamp = tail.motionStamp, MotionFrame = tail.motionFrame, DiskLag = state.InputAckFrame - duel.Commits.DurableFrame,
                                SealGapMs = duel.LastSealAt == 0 ? 0 : (int)(diskNow - duel.LastSealAt) };
                            duel.Pushes.Enqueue((duel.Commits.Latest, diskNow, new B2G_DuelPush { RoomId = duel.Authority.Id,
                                Side = seat + 1, SeatEpoch = duel.SeatEpochs[seat], Payload = payload }));
                        }
                        duel.LastSealAt = diskNow;
                    }
                }
            }
            catch (Exception error)
            {
                duel.Failed = true;
                Log.Error($"[PVP/决斗] 房间={duel.Authority.Id} 权威推进失败：{error.Message}");
            }
            if (duel.Failed || duel.Authority.Stopped)
            {
                battle.ActiveDuels.RemoveAt(index);
            }
        }
        battle.PollCommits(diskNow);
        battle.StopIdleTimer();
    }

    // 只在房间首次有待提交内容时加入队列，等待中的活动或离线房间共用一份定时器。
    internal static void QueueCommit(this GoBattleComponent battle, GoBattleDuel duel, long now)
    {
        if (!duel.Commits!.Pending)
        {
            battle.PendingCommits.Add(duel);
        }
        // 以本 Battle 的活动房间数决定合并期限，已有批次不会反复推迟。
        int rooms = battle.ActiveDuels.Count;
        duel.Commits.Dirty(now, rooms <= 2 ? 0 : rooms <= 8 ? 5 : rooms <= 32 ? 10 : DuelCommitGroup.DelayMs);
        battle.EnsureDuelTimer();
    }

    // 准备好的回包只记录所依赖的最新提交编号，普通读也必须等待同一边界。
    private static FTask<bool>? RequireCommit(GoBattleDuel duel)
    {
        var commits = duel.Commits;
        if (commits == null || !commits.Pending)
        {
            return null;
        }
        var completion = FTask<bool>.Create();
        duel.CommitWaiters.Add((commits.Latest, completion));
        return completion;
    }

    // 只捕获当前场景的投递入口。多房同一轮刷完时合并唤醒，旧代回调不得访问复用后的实体。
    private static Action CreateCommitNotifier(GoBattleComponent battle)
    {
        var context = battle.Scene.ThreadSynchronizationContext;
        long generation = battle.RuntimeId;
        // 后台只竞争这个局部标志，消费前先清零，避免漏掉下一份完成结果。
        int posted = 0;
        // 无论正常还是异常，必须回到 Battle 的同一条提交路径。
        void Collect()
        {
            Interlocked.Exchange(ref posted, 0);
            if (battle.IsDisposed || battle.RuntimeId != generation || battle.PendingCommits.Count == 0)
            {
                return;
            }
            battle.PollCommits(Environment.TickCount64);
            battle.StopIdleTimer();
        }

        // Post 只排队，不在磁盘线程释放玩家等待者。
        return () =>
        {
            if (Interlocked.Exchange(ref posted, 1) == 0)
            {
                context.Post(Collect);
            }
        };
    }

    // 只在 Battle 线程查收后台结果。磁盘失败时该房间未发布的回复一律作废。
    private static void PollCommits(this GoBattleComponent battle, long now)
    {
        for (int i = battle.PendingCommits.Count - 1; i >= 0; i--)
        {
            var duel = battle.PendingCommits[i];
            try
            {
                if (!duel.Failed)
                {
                    // 小负载时立即消费完成通知，高负载沿用定时分组以限制遍历次数。
                    Action? notify = battle.PendingCommits.Count <= 8
                        ? (battle.NotifyCommit ??= CreateCommitNotifier(battle)) : null;
                    duel.Commits!.Poll(duel.Authority, duel.SeatEpochs, now, notify);
                    // 先确认日志版本，再释放对应批次。失败时不能泄露未持久化的结果。
                    while (duel.Pushes.TryPeek(out var push) && push.Revision <= duel.Commits.Durable)
                    {
                        duel.Pushes.Dequeue();
                        if (duel.SeatEpochs[push.Message.Side - 1] == push.Message.SeatEpoch)
                        {
                            push.Message.Payload.CommitMs = (int)Math.Clamp(now - push.SealedAt, 0, int.MaxValue);
                            battle.Scene.Send(duel.PushGate, push.Message);
                        }
                    }
                }
            }
            catch (Exception error)
            {
                duel.Failed = true;
                Log.Error($"[PVP/决斗] 房间={duel.Authority.Id} 持久化失败 类型={error.GetType().Name}");
            }
            if (duel.Failed || !duel.Commits!.Pending)
            {
                battle.PendingCommits.RemoveAt(i);
            }
            if (duel.Failed)
            {
                battle.RemoveActiveDuel(duel);
            }
            CompleteWaiters(duel, !duel.Failed);
        }
    }

    // 完成条件按调用方登记的编号检查。退房和场景销毁统一拒绝尚未发布的回复。
    internal static void CompleteWaiters(GoBattleDuel duel, bool success)
    {
        var waiters = duel.CommitWaiters;
        while (waiters.Count > 0 && (!success || waiters[0].Revision <= duel.Commits!.Durable))
        {
            var waiter = waiters[0];
            waiters.RemoveAt(0);
            waiter.Completion.SetResult(success);
        }
    }

    // 保证只有一份逻辑与持久化调度器。启动条件不依赖是否有双方在线。
    private static void EnsureDuelTimer(this GoBattleComponent battle)
    {
        if (battle.DuelTimer == 0)
        {
            battle.DuelTimer = FTask.RepeatedTimer(battle.Scene, 10, battle.AdvanceDuels);
        }
    }

    /// <summary>结束本局的定时推进，房间仍保留连续帧供两席查询。</summary>
    public static void RemoveActiveDuel(this GoBattleComponent battle, GoBattleDuel duel)
    {
        battle.ActiveDuels.Remove(duel);
        battle.StopIdleTimer();
    }

    /// <summary>没有双席就绪的活跃房间时停止 Battle 的推进计时器。</summary>
    private static void StopIdleTimer(this GoBattleComponent battle)
    {
        if (battle.ActiveDuels.Count == 0 && battle.PendingCommits.Count == 0 && battle.DuelTimer != 0)
        {
            FTask.RemoveTimer(battle.Scene, ref battle.DuelTimer);
        }
    }

    /// <summary>将单调时钟换成毫秒，供封帧计算使用，独立于机器日历时间。</summary>
    private static long NowMilliseconds()
    {
        return (long)Stopwatch.GetElapsedTime(0).TotalMilliseconds;
    }

    /// <summary>复制当前游标后的帧、输入回执和对账进度，选角信息仅随准备状态返回。</summary>
    private static void WriteState(G2C_GoDuelResponse response, DuelReply state)
    {
        response.ReadyMask = state.readyMask;
        response.AfterFrame = state.afterFrame;
        response.Frames.AddRange(state.frames);
        response.Result = state.result;
        response.FinalHash = state.finalHash;
        response.HashAckFrame = state.hashAckFrame;
        response.HashMatchedFrame = state.hashMatchedFrame;
        response.HashMismatchFrame = state.hashMismatchFrame;
        response.InputAckFrame = state.inputAckFrame;
        response.InputAckSequence = state.inputAckSequence;
        response.PendingActionSequence = state.pendingActionSequence;
        response.PendingActionUntil = state.pendingActionUntil;
        if (state.preparation is { } prep)
        {
            response.PrepRevision = prep.revision;
            response.PrepPhase = (int)prep.phase;
            response.BlackRole = (int)prep.black;
            response.WhiteRole = (int)prep.white;
            response.PrepLocked = prep.locked;
            response.BlackLoad = prep.blackLoad;
            response.WhiteLoad = prep.whiteLoad;
            response.PrepRemainingMs = prep.remainingMs;
        }
    }
}
