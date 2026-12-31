using Fantasy.Entitas;
using RevGame.Pvp.Duel;
using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Fantasy;

// 按固定节点地址隔离持久目录，不把房间运行编号或套接字当作跨进程身份。
internal static class DuelStorage
{
    /// <summary>持久卷按节点与当前决斗指纹划分。不同版本的房间和 WAL 不会接管、刷新或删除彼此的文件。</summary>
    internal static string DirectoryFor(long address)
    {
        string root = Environment.GetEnvironmentVariable("REVGO_DUEL_STATE_DIR") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RevGame", "Duels");
        string folder = Path.Combine(root, address.ToString(CultureInfo.InvariantCulture),
            "rules-" + DuelAuthority.NetworkFingerprint.ToString("X8", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        return folder;
    }

    // 只接受服务器生成的正式房间号，拒绝路径分隔符。
    internal static string FileFor(long address, string room, string extension)
    {
        if (!Guid.TryParseExact(room, "N", out _))
        {
            throw new InvalidDataException("房间编号无效");
        }
        return Path.Combine(DirectoryFor(address), room + extension);
    }

    // 只保留高熵令牌的单向摘要。未重登席位在内存中也只持有这个索引。
    internal static string Identity(string token)
    {
        return token.StartsWith("#", StringComparison.Ordinal) ? token :
            "#" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    // 两个席位独立的规则和恢复身份；不保存原始令牌。
    private sealed record Seat(string Key, string Name, string Rules, string Kind, long Epoch);

    // 棋谱用于客户端重建原房，战斗历史由独立的战斗节点日志保存。
    private sealed record Room(int Version, string Id, long Worker, long Started, int Next, double Expected,
        Seat Black, Seat White, GoBattleStep[] Moves);

    // 生成与原席位一致的恢复信息，不复用池化协议对象。
    private static Seat Capture(GoPlayerEntity player, long epoch)
    {
        return new Seat(Identity(player.Token), player.Nickname, player.RulesJson, player.MatchKind, epoch);
    }

    // 写入同目录临时文件并刷盘，再切换正式文件。已完成的旧记录在写入失败时仍然有效。
    internal static void Save(GoRoomEntity room)
    {
        if (room.Black == null || room.White == null || room.Finished || room.ClosedAt != 0)
        {
            return;
        }
        var data = new Room(DuelAuthority.NetworkFingerprint, room.RoomId, room.WorkerAddress,
            room.StartedAt, room.NextSide, room.BlackExpectedResult,
            Capture(room.Black, room.DuelSeatEpochs[0]), Capture(room.White, room.DuelSeatEpochs[1]),
            room.Commands.Select(c => new GoBattleStep(c.Sequence, c.Side, c.Kind, c.X, c.Y, c.ElapsedMs,
                c.Payload, c.PreviousHash, c.ResultHash)).ToArray());
        string path = FileFor(room.Scene.Address, room.RoomId, ".room");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(data);
        using (var file = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(SHA256.HashData(bytes));
            file.Write(bytes);
            file.Flush(true);
        }
        File.Move(path + ".tmp", path, true);
        room.DurableDuel = true;
    }

    // 正常离开或终局不再允许新进程恢复此房。场景停机不走这里。
    internal static void Retire(GoRoomEntity room)
    {
        if (room.DurableDuel)
        {
            File.Delete(FileFor(room.Scene.Address, room.RoomId, ".room"));
            room.DurableDuel = false;
        }
    }

    // 只续期双在线房间，掉线期间不能靠定时扫描无限延长保留时间。
    internal static void Refresh(GoLobbyComponent lobby, long now)
    {
        if (now < lobby.NextLeaseRefresh)
        {
            return;
        }
        lobby.NextLeaseRefresh = now + 1000;
        foreach (var room in lobby.Rooms.Values)
        {
            if (room.DurableDuel && room.Black?.Connection != null && room.White?.Connection != null)
            {
                try
                {
                    File.SetLastWriteTimeUtc(FileFor(lobby.Scene.Address, room.RoomId, ".room"), DateTime.UtcNow);
                }
                catch (IOException error)
                {
                    Log.Error($"[决斗恢复] 无法刷新保留时间 {error.GetType().Name}");
                }
            }
        }
    }

    // 创建无连接的席位。重新握手前不允许任何一端代替它发送输入。
    private static GoPlayerEntity Player(GoRoomEntity room, Seat seat, int side, long stamp)
    {
        if (seat.Key.Length != 65 || !seat.Key.StartsWith('#') ||
            !GoLobbyComponentSystem.TryReadRules(seat.Rules, out long reconnect, out long match, out int komi))
        {
            throw new InvalidDataException("决斗席位配置无效");
        }
        var player = Entity.Create<GoPlayerEntity>(room.Scene, false, true);
        player.Token = seat.Key;
        player.Nickname = seat.Name;
        player.LogNickname = new string(seat.Name.Where(c => !char.IsControl(c)).ToArray());
        player.Side = side;
        player.Room = room;
        player.MatchKind = seat.Kind;
        player.RulesJson = seat.Rules;
        player.ReconnectWindowMs = reconnect;
        player.MatchWindowMs = match;
        player.Komi = komi;
        player.DisconnectedAt = stamp;
        return player;
    }

    // 根场景只恢复本节点尚未过期的房间。坏文件隔离，避免一个房间阻塞全部玩家登录。
    internal static void Restore(GoLobbyComponent lobby, HashSet<long> workers)
    {
        foreach (string path in Directory.EnumerateFiles(DirectoryFor(lobby.Scene.Address), "*.room"))
        {
            try
            {
                long stamp = new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeMilliseconds();
                long now = GoLobbyComponentSystem.Now();
                if (stamp > now || now - stamp > 600000 || new FileInfo(path).Length > 16777216)
                {
                    continue;
                }
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length <= 32 || !SHA256.HashData(bytes.AsSpan(32)).AsSpan().SequenceEqual(bytes.AsSpan(0, 32)))
                {
                    throw new InvalidDataException("房间摘要错误");
                }
                Room saved = JsonSerializer.Deserialize<Room>(bytes.AsSpan(32)) ?? throw new InvalidDataException();
                if (saved.Version != DuelAuthority.NetworkFingerprint || Path.GetFileNameWithoutExtension(path) != saved.Id ||
                    !Guid.TryParseExact(saved.Id, "N", out _) || !workers.Contains(saved.Worker) ||
                    saved.Black.Key == saved.White.Key || lobby.Players.ContainsKey(saved.Black.Key) ||
                    lobby.Players.ContainsKey(saved.White.Key) || saved.Moves.Length > GoLobbyComponentSystem.MaxCommands)
                {
                    throw new InvalidDataException("房间版本或节点不匹配");
                }
                if (!GoLobbyComponentSystem.TryReadRules(saved.Black.Rules, out long ttl, out _, out _) || now - stamp >= ttl)
                {
                    continue;
                }
                var room = Entity.Create<GoRoomEntity>(lobby.Scene, false, true);
                room.RoomId = room.DuelId = saved.Id;
                room.WorkerAddress = saved.Worker;
                room.StartedAt = saved.Started;
                room.NextSide = saved.Next;
                room.BlackExpectedResult = saved.Expected;
                room.RetentionWindowMs = ttl;
                room.Black = Player(room, saved.Black, 1, stamp);
                room.White = Player(room, saved.White, 2, stamp);
                room.BlackName = saved.Black.Name;
                room.WhiteName = saved.White.Name;
                room.DurableDuel = true;
                foreach (var c in saved.Moves)
                {
                    room.Commands.Add(new GoRelayCommand { Sequence = c.Sequence, Side = c.Side, Kind = c.Kind,
                        X = c.X, Y = c.Y, ElapsedMs = c.ElapsedMs, Payload = c.Payload,
                        PreviousHash = c.PreviousHash, ResultHash = c.ResultHash });
                }
                // 重新分配比旧请求更大的代次，Gate 单独重启时也能撤销旧连接。
                room.DuelSeatEpochs[0] = Math.Max(saved.Black.Epoch, now * 1000);
                room.DuelSeatEpochs[1] = Math.Max(saved.White.Epoch, now * 1000);
                lobby.Players.Add(room.Black.Token, room.Black);
                lobby.Players.Add(room.White.Token, room.White);
                lobby.Rooms.Add(room.RoomId, room);
                if (lobby.WorkerLoads.ContainsKey(saved.Worker))
                {
                    lobby.WorkerLoads[saved.Worker]++;
                }
                Log.Info($"[决斗恢复] 房间={saved.Id} 等待原席位");
            }
            catch (Exception error)
            {
                Log.Error($"[决斗恢复] 拒绝无效房间 类型={error.GetType().Name}");
            }
        }
    }
}
