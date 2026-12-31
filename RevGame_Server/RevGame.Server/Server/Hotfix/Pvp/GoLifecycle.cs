using Fantasy.Async;
using Fantasy.Entitas.Interface;
using Fantasy.Event;
using Fantasy.Platform.Net;

namespace Fantasy;

/// <summary>Gate 根场景管理大厅，GoBattle 根场景独立执行棋局规则。</summary>
public sealed class OnCreateScene_InitializeGoLobby : AsyncEventSystem<OnCreateScene>
{
    /// <summary>框架创建 Scene 时按根场景类型挂载业务组件，并建立 Gate 可分配的节点索引。</summary>
    protected override async FTask Handler(OnCreateScene value)
    {
        var scene = value.Scene;
        // 只在根场景装配大厅或对局组件，子场景不重复接管该职责。
        if (scene.SceneRuntimeType == SceneRuntimeType.Root)
        {
            if (scene.SceneType == SceneType.Gate)
            {
                var lobby = scene.AddComponent<GoLobbyComponent>(false);
                if (DuelGateway.Live != null)
                {
                    DuelGateway.Live.Dispatch = scene.ThreadSynchronizationContext.Post;
                }
                // 固定拓扑按 World 隔离。配置中的 Address 可路由到其它进程，使 Battle 可与 Gate 分开部署。
                var workers = SceneConfigData.Instance.GetSceneBySceneType(SceneType.GoBattle);
                foreach (var worker in workers.Where(worker => worker.WorldConfigId == scene.SceneConfig.WorldConfigId).OrderBy(worker => worker.Id))
                {
                    if (worker.ProcessConfigId == scene.SceneConfig.ProcessConfigId)
                    {
                        lobby.WorkerLoads.Add(worker.Address, 0);
                    }
                    else
                    {
                        // 根场景启动回调不能等待另一 Scene。下一轮再建链，成功后才允许分配房间。
                        FTask.OnceTimer(scene, 1, () => WarmWorker(lobby, worker.Address).Coroutine());
                    }
                }
                DuelStorage.Restore(lobby, workers.Where(w => w.WorldConfigId == scene.SceneConfig.WorldConfigId)
                    .Select(w => w.Address).ToHashSet());
                // 下一轮撤销旧连接，不在根场景的创建栈上向其他场景发消息。
                FTask.OnceTimer(scene, 1, () =>
                {
                    foreach (var room in lobby.Rooms.Values)
                    {
                        if (room.DurableDuel && lobby.WorkerLoads.ContainsKey(room.WorkerAddress))
                        {
                            if (room.Black?.Connection == null)
                            {
                                room.Black?.InvalidateDuelSeat();
                            }
                            if (room.White?.Connection == null)
                            {
                                room.White?.InvalidateDuelSeat();
                            }
                        }
                    }
                });
                Log.Info($"[PVP/大厅] 围棋大厅已就绪 Battle节点={lobby.WorkerLoads.Count}");
            }
            else if (scene.SceneType == SceneType.GoBattle)
            {
                // 规则棋盘归 GoBattle 自己的场景组件所有，Gate 通过消息访问。
                scene.AddComponent<GoBattleComponent>(false);
                Log.Info($"[PVP/节点] 围棋对局节点已就绪 地址={scene.Address}");
            }
        }
        await FTask.CompletedTask;
    }

    /// <summary>把首次 TCP 建链放在房间分配前，成功后由 Fantasy 缓存该 Address 的会话。</summary>
    private static async FTask WarmWorker(GoLobbyComponent lobby, long address)
    {
        if (lobby.IsDisposed || lobby.Closing)
        {
            return;
        }
        long runtimeId = lobby.RuntimeId;
        try
        {
            using var reply = await lobby.Scene.Call(address, G2B_GoBattleReadyRequest.Create());
            if (lobby.RuntimeId != runtimeId || lobby.Closing)
            {
                return;
            }
            if (reply is B2G_GoBattleReadyResponse { ErrorCode: 0 })
            {
                var restored = lobby.Rooms.Values.Where(r => r.WorkerAddress == address && !r.WorkerReleased).ToArray();
                lobby.WorkerLoads.Add(address, restored.Length);
                foreach (var room in restored)
                {
                    if (room.Black?.Connection == null)
                    {
                        room.Black?.InvalidateDuelSeat();
                    }
                    if (room.White?.Connection == null)
                    {
                        room.White?.InvalidateDuelSeat();
                    }
                }
                Log.Info($"[PVP/节点] Battle 内网就绪 节点={address} 可分配节点数={lobby.WorkerLoads.Count}");
                return;
            }
        }
        catch (Exception error)
        {
            Log.Warning($"[PVP/节点] 内网预连接失败 节点={address} 类型={error.GetType().Name}");
        }
        if (lobby.RuntimeId == runtimeId && !lobby.Closing)
        {
            FTask.OnceTimer(lobby.Scene, 1000, () => WarmWorker(lobby, address).Coroutine());
        }
    }
}

/// <summary>大厅组件创建时注册周期任务。由 Fantasy 生命周期自动调用。</summary>
public sealed class GoLobbyComponentAwakeSystem : AwakeSystem<GoLobbyComponent>
{
    /// <summary>在组件所属 Scene 注册每秒扫尾一次的计时器。</summary>
    protected override void Awake(GoLobbyComponent self)
    {
        // 定时清理过期连接，并复查等待已放宽的匹配；落子只在收到操作时计算。
        self.SweepTimer = FTask.RepeatedTimer(self.Scene, 1000, self.Sweep);
    }
}

/// <summary>大厅组件销毁时停止接收与排队，释放尚未发送的批次。</summary>
public sealed class GoLobbyComponentDestroySystem : DestroySystem<GoLobbyComponent>
{
    /// <summary>先停止计时，再唤醒等待发送的操作，最后清空索引。</summary>
    protected override void Destroy(GoLobbyComponent self)
    {
        // 先标记停机，防止后续回调继续把大厅当成可写状态。
        self.Closing = true;
        DuelGateway.Live?.Dispose();
        // 计时器归所属 Scene 管理，销毁时用保存的句柄取消。
        FTask.RemoveTimer(self.Scene, ref self.SweepTimer);
        self.Waiting.Clear();
        self.WorkerLoads.Clear();
        foreach (var batch in self.PendingBattleSteps.Values)
        {
            foreach (var item in batch)
            {
                // 这些输入还在待发队列中，取消时需归还输入并用空结果唤醒等待者。
                item.Input.Dispose();
                item.Completion.SetResult(null);
            }
        }
        self.PendingBattleSteps.Clear();
        // 房间与玩家的 Entity 生命周期由框架管理，这里清掉组件自己的查找索引。
        self.Rooms.Clear();
        self.Players.Clear();
    }
}

/// <summary>Session 解绑时只把仍由该连接持有的玩家标为断线。</summary>
public sealed class GoSessionComponentDestroySystem : DestroySystem<GoSessionComponent>
{
    /// <summary>清空会话绑定与协商能力，必要时通知大厅开始重连保留。</summary>
    protected override void Destroy(GoSessionComponent self)
    {
        if (self.Parent is Fantasy.Network.Session owner)
        {
            DuelGateway.Live?.Revoke(owner);
        }
        var player = self.Player;
        self.Player = null;
        self.SupportsDelta = false;
        self.DuelFingerprint = 0;
        self.DuelReadTicket = "";
        self.DuelReadRoom = 0;
        self.ProbeOwner = self.ProbeRoom = self.ProbeUntil = 0;
        // 重连可能已把玩家绑定到新 Session。旧连接的销毁回调不能覆盖新状态。
        if (player == null || player.IsDisposed || player.Connection != self.Parent)
        {
            return;
        }
        var lobby = self.Scene.GetComponent<GoLobbyComponent>();
        if (lobby != null && !lobby.IsDisposed)
        {
            lobby.Disconnected(player);
        }
    }
}

/// <summary>匿名玩家回收时重置其会话、匹配和棋力数据。</summary>
public sealed class GoPlayerEntityDestroySystem : DestroySystem<GoPlayerEntity>
{
    /// <summary>清除本次身份留下的引用、令牌和计数，让池化对象从干净状态复用。</summary>
    protected override void Destroy(GoPlayerEntity self)
    {
        self.Connection = null;
        self.Room = null;
        // 身份字段只属于本次连接生命周期，尤其是恢复令牌不能带到下一位玩家。
        self.Token = "";
        self.Nickname = "";
        self.LogNickname = "";
        self.RulesJson = "";
        self.MatchKind = "";
        // 时间窗、队列节点和限流计数从默认状态开始，避免复用后提前过期。
        self.DisconnectedAt = 0;
        self.NextChatTick = 0;
        self.QueuedAt = 0;
        self.WaitingNode = null;
        self.QueuedForCurrentDuel = false;
        self.LastRequestAt = 0;
        self.RequestCount = 0;
        self.Side = 0;
        self.ReconnectWindowMs = 0;
        self.MatchWindowMs = 0;
        self.Komi = 0;
        self.QueuedRating = 0;
    }
}

/// <summary>房间释放后归还棋谱消息和决斗资源，并清空座位与节点状态。</summary>
public sealed class GoRoomEntityDestroySystem : DestroySystem<GoRoomEntity>
{
    /// <summary>按资源所有权归还命令对象与决斗实例，再重置房间字段供复用。</summary>
    protected override void Destroy(GoRoomEntity self)
    {
        // 棋谱保存了池化消息的深复制，每条都要归还后再清空列表。
        foreach (var command in self.Commands)
        {
            command.Return();
        }
        self.Commands.Clear();
        self.Black = null;
        self.White = null;
        self.RoomId = "";
        self.BlackName = "";
        self.WhiteName = "";
        self.RetentionWindowMs = 0;
        // 复用时必须重新分配节点、计算负载和结算，不能继承上一局的标志。
        self.WorkerAddress = 0;
        self.WorkerReleased = false;
        self.Finished = false;
        self.BlackExpectedResult = 0;
        self.RatingFinalized = false;
        self.BlackRatingDelta = 0;
        self.DuelId = "";
        self.DurableDuel = false;
        self.DuelOpening = false;
        self.DuelOpeningInFlight = false;
        Array.Clear(self.DuelSeatEpochs);
        Array.Clear(self.DuelRequestsInFlight);
        self.StepPending = false;
        self.StartedAt = 0;
        self.ClosedAt = 0;
        self.CloseReason = "";
        // 下一次开房仍从黑方先行开始。
        self.NextSide = 1;
    }
}
