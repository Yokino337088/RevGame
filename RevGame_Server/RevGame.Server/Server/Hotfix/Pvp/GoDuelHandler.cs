using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using RevGame.Pvp.Duel;

namespace Fantasy;

/// <summary>Gate 校验会话和座位，按房间的固定 Address 转发。决斗状态和时间均归 Battle。</summary>
public sealed class C2G_GoDuelRequestHandler : MessageRPC<C2G_GoDuelRequest, G2C_GoDuelResponse>
{
    /// <summary>向固定 Battle 发出当前席位的请求，回包时重新核对房间和连接身份。</summary>
    protected override async FTask Run(Session session, C2G_GoDuelRequest request, G2C_GoDuelResponse response, Action reply)
    {
        await Exchange(session, request, response);
    }

    /// <summary>实时数据报和可靠 RPC 共用已握手版本、身份、席位及限流门禁。辅链校验票据所属的主链。</summary>
    internal static async FTask Exchange(Session session, C2G_GoDuelRequest request, G2C_GoDuelResponse response)
    {
        var lobby = session.Scene.GetComponent<GoLobbyComponent>();
        var player = lobby.Player(session);
        // 辅链只允许限定长度的历史读取，不登录、不绑定座位，也不能替主连接提交输入或对账。
        long candidateId = session.RuntimeId;
        Session owner = session;
        string key = request.RoomId;
        if (player == null && request.Operation == DuelAuthority.ReadRange && request.InputFrame == 0 &&
            request.HashFrame == 0 && request.Hash == 0 && key is { Length: > 0 and <= 160 })
        {
            int split = key.IndexOf('|');
            if (split > 0 && lobby.Rooms.TryGetValue(key[..split], out var target))
            {
                string ticket = key[(split + 1)..];
                player = Reader(target.Black, target.RuntimeId, ticket) ?? Reader(target.White, target.RuntimeId, ticket);
                if (player?.Connection != null)
                {
                    owner = player.Connection;
                    key = target.RoomId;
                }
            }
        }
        var room = player?.Room;
        if (player == null || room == null || room.RoomId != key || room.ClosedAt != 0 ||
            request.Fingerprint != DuelAuthority.NetworkFingerprint || !owner.SupportsCurrentDuel() ||
            !GoLobbyComponentSystem.RateAllowed(player))
        {
            response.ErrorCode = 30;
            response.Reason = "决斗房间、会话或规则版本无效。";
            return;
        }
        int side = player.Side;
        if ((side != 1 || room.Black != player) && (side != 2 || room.White != player))
        {
            response.ErrorCode = 30;
            response.Reason = "决斗座位无效。";
            return;
        }
        bool opening = request.Operation is DuelAuthority.Challenge or DuelAuthority.TestChallenge;
        bool creating = opening && room.DuelId.Length == 0;
        if (room.WorkerReleased || (creating && (room.Finished || room.StepPending || room.DuelOpeningInFlight || !room.HasDuelPeers())) ||
            (!creating && room.DuelId.Length == 0))
        {
            response.ErrorCode = 31;
            response.Reason = "当前房间尚未进入决斗或无法发起挑战。";
            return;
        }
        int seat = side - 1;
        if (room.DuelRequestsInFlight[seat] >= 16)
        {
            response.ErrorCode = 30;
            response.Reason = "决斗请求过多。";
            return;
        }
        long roomId = room.RuntimeId;
        long epoch = room.DuelSeatEpochs[seat];
        // 同一席可以重连，只有原房间同一局面才能接管已经创建的权威结果。
        int boardSequence = room.Commands.Count;
        long worker = room.WorkerAddress;
        string roomKey = room.RoomId;
        room.DuelRequestsInFlight[seat]++;
        if (creating)
        {
            // 在发出挑战前冻结围棋。节点没回包时可能已创建，保留冻结并允许挑战重试。
            room.DuelOpening = true;
            room.DuelOpeningInFlight = true;
        }
        try
        {
            var route = G2B_GoDuelRequest.Create();
            route.RoomId = roomKey;
            route.Side = side;
            route.SeatEpoch = epoch;
            route.BoardSequence = boardSequence;
            route.Operation = request.Operation;
            route.AfterFrame = request.AfterFrame;
            route.InputFrame = request.InputFrame;
            route.Input = request.Input;
            route.MotionStamp = request.MotionStamp;
            route.ButtonsA = request.ButtonsA;
            route.ButtonsB = request.ButtonsB;
            route.PushHealthy = request.PushHealthy;
            route.GateAddress = lobby.Scene.Address;
            route.HashFrame = request.HashFrame;
            route.Hash = request.Hash;
            using var answer = await lobby.Scene.Call(worker, route);
#if DEBUG
            // 只在本机显式演练时挂起已拿到权威结果的请求，让另一个真实 KCP 连接接管同一席。
            if (creating && request.Operation == DuelAuthority.TestChallenge && Environment.GetEnvironmentVariable("REVGO_DELAY_DUEL_REPLY") == "1")
            {
                Log.Info($"[DuelRace] held id={roomKey} epoch={epoch}");
                await lobby.Scene.TimerComponent.Net.WaitAsync(1800);
                Log.Info($"[DuelRace] resumed sameRoom={room.RuntimeId == roomId} replaced={room.RuntimeId == roomId && room.DuelSeatEpochs[seat] != epoch}");
            }
#endif

            if (lobby.Closing || room.RuntimeId != roomId || room.ClosedAt != 0 ||
                room.RoomId != roomKey || room.WorkerAddress != worker || room.WorkerReleased ||
                room.Commands.Count != boardSequence)
            {
                response.ErrorCode = 30;
                response.Reason = "决斗房间已关闭。";
                return;
            }
            if (answer is not B2G_GoDuelResponse result || result.ErrorCode != 0 || result.State == null)
            {
                response.ErrorCode = 33;
                response.Reason = "决斗节点暂时不可用。";
                return;
            }
            var state = result.State;
            // 权威创建结果属于原房间。旧连接无权继续操作，但新连接必须能同步到同一决斗。
            bool ownsSeat = room.DuelSeatEpochs[seat] == epoch && lobby.Player(owner) == player;
            if (creating)
            {
                if (!room.DuelOpeningInFlight || (room.DuelId.Length != 0 && room.DuelId != state.DuelId))
                {
                    response.ErrorCode = 30;
                    response.Reason = "决斗创建请求已被替换。";
                    return;
                }
                room.DuelOpening = false;
                if (state.DuelId.Length != 0)
                {
                    room.DuelId = state.DuelId;
                    lobby.Broadcast(room);
                }
            }
            // 广播可能触发断开，再次确认当前收件人。
            if (!ownsSeat || room.DuelSeatEpochs[seat] != epoch || lobby.Player(owner) != player)
            {
                response.ErrorCode = 30;
                response.Reason = "决斗连接已被替换。";
                return;
            }
            if (state.Result != 0)
            {
                room.Finished = true;
                DuelStorage.Retire(room);
            }
            if (state.ReadyMask == 3 && state.Result == 0 && !room.DurableDuel)
            {
                // 房间令牌索引和棋谱也持久化以后，才向客户端确认开局。
                DuelStorage.Save(room);
            }
            CopyReply(state, response);
            // 候选读通原局才可申请连续交接。它仍无权提交输入，身份由后续握手独立验证。
            if (session != owner && !session.IsDisposed && session.RuntimeId == candidateId &&
                request.Input == 1 && state.ReadyMask == 3 && state.Result == 0 && state.ErrorCode == 0)
            {
                var candidate = session.GetOrAddComponent<GoSessionComponent>();
                candidate.ProbeOwner = owner.RuntimeId;
                candidate.ProbeRoom = roomId;
                candidate.ProbeUntil = Environment.TickCount64 + 2000;
                response.Reason = "route-v1";
            }
            // 仅在主链就绪成功时借用成功回复的空原因字段发放随机票据，不发送身份恢复令牌。
            if ((request.Operation == DuelAuthority.Ready || request.Operation == DuelAuthority.Resume) && response.ErrorCode == 0 && (response.ReadyMask & (1 << seat)) != 0)
            {
                var binding = session.GetComponent<GoSessionComponent>();
                if (binding.DuelReadRoom != roomId || binding.DuelReadTicket.Length == 0)
                {
                    binding.DuelReadRoom = roomId;
                    binding.DuelReadTicket = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
                }
                response.Reason = binding.DuelReadTicket;
                response.RealtimeGrant = DuelGateway.Live?.Grant(session, roomKey, epoch) ?? "";
            }
        }
        catch (Exception error)
        {
            Log.Warning($"[PVP/决斗] 节点请求失败 类型={error.GetType().Name}");
            response.ErrorCode = 33;
            response.Reason = "决斗节点暂时不可用。";
        }
        finally
        {
            if (room.RuntimeId == roomId)
            {
                room.DuelRequestsInFlight[seat]--;
                if (creating)
                {
                    room.DuelOpeningInFlight = false;
                }
            }
            // 关房可能发生在创建回包之前。用原始路由补发幂等清理，避免晚到的创建留下原生实例。
            if (creating && !lobby.Closing && (room.RuntimeId != roomId || room.ClosedAt != 0))
            {
                lobby.Scene.Send(worker, new G2B_CloseGoRoom { RoomId = roomKey });
            }
        }
    }

    // 票据只允许读取仍由同一主会话持有的席位，主会话退出后不保留权限。
    private static GoPlayerEntity? Reader(GoPlayerEntity? candidate, long room, string ticket)
    {
        var binding = candidate?.Connection?.GetComponent<GoSessionComponent>();
        return ticket.Length == 64 && binding != null && binding.Player == candidate &&
            binding.DuelReadRoom == room && binding.DuelReadTicket == ticket ? candidate : null;
    }

    /// <summary>复制到外网响应的池化列表，归还内网回包后不会引用旧消息。</summary>
    private static void CopyReply(G2C_GoDuelResponse state, G2C_GoDuelResponse response)
    {
        response.ErrorCode = state.ErrorCode;
        response.Reason = state.Reason;
        response.DuelId = state.DuelId;
        response.ReadyMask = state.ReadyMask;
        response.AfterFrame = state.AfterFrame;
        response.Frames.AddRange(state.Frames);
        response.Result = state.Result;
        response.FinalHash = state.FinalHash;
        response.HashAckFrame = state.HashAckFrame;
        response.HashMatchedFrame = state.HashMatchedFrame;
        response.HashMismatchFrame = state.HashMismatchFrame;
        response.InputAckFrame = state.InputAckFrame;
        response.InputAckSequence = state.InputAckSequence;
        response.PendingActionSequence = state.PendingActionSequence;
        response.PendingActionUntil = state.PendingActionUntil;
        response.PrepRevision = state.PrepRevision;
        response.PrepPhase = state.PrepPhase;
        response.BlackRole = state.BlackRole;
        response.WhiteRole = state.WhiteRole;
        response.PrepLocked = state.PrepLocked;
        response.BlackLoad = state.BlackLoad;
        response.WhiteLoad = state.WhiteLoad;
        response.PrepRemainingMs = state.PrepRemainingMs;
    }
}

/// <summary>Gate 只读取认证与连接状态，连接变更以有序内网消息通知房间所有者。</summary>
internal static class GoDuelRoomRules
{
    /// <summary>只有完成当前版本握手的活连接可以匹配新版决斗、发送新输入或接收已封帧。</summary>
    internal static bool SupportsCurrentDuel(this Session? session)
    {
        return session is { IsDisposed: false } &&
            session.GetComponent<GoSessionComponent>()?.DuelFingerprint == DuelAuthority.NetworkFingerprint;
    }

    /// <summary>检查双方当前连接是否都支持这版决斗协议。</summary>
    public static bool HasDuelPeers(this GoRoomEntity room)
    {
        return room.Black?.Connection.SupportsCurrentDuel() == true && room.White?.Connection.SupportsCurrentDuel() == true;
    }

    /// <summary>推进已占座玩家的连接代际，并通知战斗节点清理上一条连接的待封输入。</summary>
    public static void InvalidateDuelSeat(this GoPlayerEntity player)
    {
        var room = player.Room;
        if (room == null || room.ClosedAt != 0 || (!room.DuelOpening && room.DuelId.Length == 0))
        {
            return;
        }
        var message = G2B_GoDuelSeatChanged.Create();
        message.RoomId = room.RoomId;
        message.Side = player.Side;
        message.SeatEpoch = ++room.DuelSeatEpochs[player.Side - 1];
        room.Scene.Send(room.WorkerAddress, message);
    }
}

/// <summary>仅向仍持有该代席位的连接投递已落盘的权威帧。</summary>
public sealed class B2G_DuelPushHandler : Address<Scene, B2G_DuelPush>
{
    // 座位换代和房间销毁都会让途中推送失效。
    protected override async FTask Run(Scene scene, B2G_DuelPush message)
    {
        await FTask.CompletedTask;
        var lobby = scene.GetComponent<GoLobbyComponent>();
        int seat = message.Side - 1;
        if (lobby == null || seat is < 0 or > 1 || !lobby.Rooms.TryGetValue(message.RoomId, out var room) ||
            room.WorkerReleased || room.DuelId != message.Payload.State.DuelId || room.DuelSeatEpochs[seat] != message.SeatEpoch)
        {
            return;
        }
        var player = seat == 0 ? room.Black : room.White;
        if (player?.Connection is { } connection && connection.SupportsCurrentDuel() &&
            lobby.Player(connection) == player && player.Room == room)
        {
            if (DuelGateway.Live?.Push(connection, message.Payload, message.SeatEpoch) != true)
            {
                connection.Send(message.Payload);
            }
        }
    }
}
