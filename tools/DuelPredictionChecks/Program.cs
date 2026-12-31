using System;
using System.Collections.Generic;
using RevGame.Pvp.Duel;

// Windows 离线回归。使用真实权威、回放副本和预测沙盒，显式调度延迟输入与补帧，便于复现每一步。
internal static class Program
{
    // 整帧确认前后的位移差、隐藏状态恢复与回执边界都要通过，任意失败使进程非零退出。
    private static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--weak-network")
        {
            CheckDatagram();
            CheckAdaptiveMotion();
            CheckWideButtons();
            CheckLocalStartup();
            foreach (var profile in new[] { (50, 5, 0, 0), (150, 20, 1, 0), (250, 40, 2, 0),
                (350, 80, 3, 0), (500, 100, 5, 0), (250, 40, 2, 1000), (250, 40, 2, 2000), (250, 40, 2, 3000) })
            {
                CheckWeakNetwork(profile.Item1, profile.Item2, profile.Item3, profile.Item4);
            }
            return;
        }
        CheckGroupedDurability();
        CheckServerJournal();
        CheckSnapshotRecovery(12000);
        CheckSnapshotRecovery(12007);
        CheckColdStart();
        CheckResumeBoundary();
        CheckOrderedInputs();
        CheckRangeRepair();
        CheckReceiveWindow();
        CheckNetworkPacing();
        CheckImmediateDisplay();
        CheckLateJumpAndRollback();
        CheckPendingAttackReceipt();
        CheckLongCatchUpAndReconnect();
        CheckJournalOverflow();
        CheckComboBranches();
        CheckCommandComboFrames();
        CheckBranchMailbox();
        CheckDuelVersionBoundary();
        CheckRavenMark();
        CheckComputerCombo();
        CheckLocalCadence();
        CheckLocalFrameAllocations();
        Console.WriteLine("DUEL_PREDICTION_PASS groupedDurability, serverJournal, snapshotRecovery, coldStart, resumeBoundary, orderedInputs, receiveWindow, networkPacing, immediateDisplay, lateJump, rollback, anchorHash, bufferedAttack, duplicate, catchUp, staleAnchor, reconnect, journalOverflow, blackAndWhite, computerCombo");
    }

    /// <summary>阻塞磁盘时继续接纳下一组，只发布已刷盘的序号。用真实文件复核失败后保留的边界。</summary>
    private static void CheckGroupedDurability()
    {
        const string id = "grouped-durability";
        string path = System.IO.Path.GetTempFileName();
        System.IO.File.Delete(path);
        try
        {
            using var world = new DuelAuthority(id);
            ReadyBoth(world);
            long[] epochs = { 2, 2 };
            var journal = DuelAuthority.Journal.Create(path, world, epochs);
            var writes = new List<(byte[] Record, System.Threading.Tasks.TaskCompletionSource<bool> Completion)>();
            using (var group = new DuelCommitGroup(journal, 0, record =>
            {
                var completion = new System.Threading.Tasks.TaskCompletionSource<bool>();
                writes.Add((record, completion));
                return completion.Task;
            }))
            {
                int jump = (1 << DuelCorePipe.InputBits) | DuelCorePipe.Jump;
                Exchange(world, 1, DuelAuthority.Input, 40, sequence: 1, packed: jump);
                group.Dirty(40);
                world.AdvanceNetwork(50);
                group.Dirty(50);
                group.Poll(world, epochs, 54);
                Check(writes.Count == 0 && group.Latest == 1, "输入与随后的封帧应归入同一组");
                // 通知只能唤醒所属场景，不能直接把未检查的版本标为成功。
                using var completed = new System.Threading.ManualResetEventSlim();
                group.Poll(world, epochs, 55, completed.Set);
                Check(writes.Count == 1 && group.Durable == 0, "写盘任务开始时不得发布帧和回执");

                int attack = (jump << DuelCorePipe.InputBits) | 4;
                Exchange(world, 1, DuelAuthority.Input, 60, 1, 2, attack);
                group.Dirty(60);
                world.AdvanceNetwork(100);
                group.Dirty(100);
                group.Poll(world, epochs, 100);
                Check(writes.Count == 1 && group.DurableFrame == 0 && group.Latest == 2,
                    "上一组阻塞时只收集下一组，不能并行写同一个文件");
                CheckPeerJournalDuringStall(path + ".peer", epochs);
                Check(group.Durable == 0, "其他房间刷盘不得提前打开当前房间的发布边界");

                journal.WriteAsync(writes[0].Record).GetAwaiter().GetResult();
                writes[0].Completion.SetResult(true);
                Check(completed.Wait(2000) && group.Durable == 0, "写完须发通知并等待场景确认");
                group.Poll(world, epochs, 101);
                Check(group.Durable == 1 && group.DurableFrame == 1 && group.Pending && writes.Count == 2,
                    "第一组已发布，第二组隐含的攻击仍须等它自己的刷盘结果");
                writes[1].Completion.SetException(new System.IO.IOException("磁盘写入失败夹具"));
                bool failed = false;
                try
                {
                    group.Poll(world, epochs, 102);
                }
                catch (System.IO.IOException)
                {
                    failed = true;
                }
                Check(failed && group.Durable == 1 && group.DurableFrame == 1, "写入失败不得发布第二组");
            }
            using var reopened = DuelAuthority.Journal.Open(path, id, epochs, out var replica);
            using (replica)
            {
                var frames = Exchange(replica, 1, DuelAuthority.Read, 200);
                Check(replica.Frame == 1 && frames.frames[0] == DuelCorePipe.Jump,
                    "重启只保留已刷盘的跳跃和对应状态");
            }
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    /// <summary>第一局的写入尚未放行时，另一局可以实际提交自己的第一帧。</summary>
    private static void CheckPeerJournalDuringStall(string path, long[] epochs)
    {
        try
        {
            using var peer = new DuelAuthority("peer-journal");
            ReadyBoth(peer);
            var journal = DuelAuthority.Journal.Create(path, peer, epochs);
            System.Threading.Tasks.Task disk = null;
            using var group = new DuelCommitGroup(journal, 0, bytes => disk = journal.WriteAsync(bytes));
            peer.AdvanceNetwork(50);
            group.Dirty(50);
            group.Poll(peer, epochs, 65);
            Check(disk != null, "另一房间应有自己的写盘任务");
            disk.GetAwaiter().GetResult();
            group.Poll(peer, epochs, 66);
            Check(group.Durable == 1 && group.DurableFrame == 1, "慢房间不能阻止正常房间发布");
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    /// <summary>完全释放原生世界后从磁盘恢复检查点和尾段，核对重复回执、半条写入和坏记录。</summary>
    private static void CheckServerJournal()
    {
        const string id = "server-recovery";
        string path = System.IO.Path.GetTempFileName();
        System.IO.File.Delete(path);
        try
        {
            long[] epochs = { 7, 9 };
            int hash;
            int jump = (1 << DuelCorePipe.InputBits) | DuelCorePipe.Jump;
            int attack = (jump << DuelCorePipe.InputBits) | 4;
            using (var original = new DuelAuthority(id))
            {
                ReadyBoth(original);
                using var journal = DuelAuthority.Journal.Create(path, original, epochs);
                Exchange(original, 1, DuelAuthority.Input, 1, sequence: 1, packed: jump);
                journal.Commit(original, epochs);
                for (int frame = 1; frame <= 59; frame++)
                {
                    original.AdvanceNetwork(frame * DuelConfig.FrameMs);
                    journal.Commit(original, epochs);
                }
                hash = original.Snapshot.Hash;
                Exchange(original, 1, DuelAuthority.Input, 2951, 59, 2, attack);
                journal.Commit(original, epochs);
            }
            // 写入长度字段的一部分，模拟进程在追加开头被终止。
            long valid = new System.IO.FileInfo(path).Length;
            using (var tail = new System.IO.FileStream(path, System.IO.FileMode.Append))
            {
                tail.Write(new byte[] { 42, 0, 0 });
            }
            long[] restored = new long[2];
            using (var log = DuelAuthority.Journal.Open(path, id, restored, out var world))
            using (world)
            {
                Check(new System.IO.FileInfo(path).Length == valid && restored[0] == 7 && restored[1] == 9,
                    "半条日志回退到完整记录并保留代次");
                world.AdvanceNetwork(5000);
                Check(world.Frame == 59 && world.Snapshot.Hash == hash, "恢复后不按停机时间补空帧");
                for (int seat = 1; seat <= 2; seat++)
                {
                    var reply = world.Exchange(seat, new DuelRequest { operation = DuelAuthority.Resume,
                        fingerprint = DuelAuthority.NetworkFingerprint, afterFrame = 59, hash = hash,
                        inputFrame = seat == 1 ? 2 : 0 }, 5000);
                    Check(reply.error.Length == 0 && reply.readyMask == (seat == 1 ? 1 : 3), "双方逐席确认原世界");
                }
                Exchange(world, 1, DuelAuthority.Input, 5001, 59, 2, attack);
                world.AdvanceNetwork(5100);
                log.Commit(world, restored);
                var result = Exchange(world, 1, DuelAuthority.Read, 5100);
                Check(result.frames.Length == 61 && result.frames[0] == DuelCorePipe.Jump &&
                    result.frames[59] == 4 && result.frames[60] == 0 && result.inputAckSequence == 2,
                    "旧跳跃不重放，已落盘攻击只封一次");
                using var baseline = new DuelCorePipe(id);
                world.CaptureReplay().ReplayInto(baseline);
                Check(world.Snapshot.Hash == baseline.Snapshot.Hash, "重启后与从零复算结果一致");
            }
            // 完整写入后再篡改摘要，不允许像半条尾记录一样截断并继续。
            byte[] corrupted = System.IO.File.ReadAllBytes(path);
            corrupted[^1] ^= 1;
            System.IO.File.WriteAllBytes(path, corrupted);
            try
            {
                using var log = DuelAuthority.Journal.Open(path, id, restored, out var unexpected);
                unexpected.Dispose();
                throw new InvalidOperationException("损坏的战斗日志不得恢复");
            }
            catch (System.IO.InvalidDataException)
            {
                Check(new System.IO.FileInfo(path).Length == corrupted.Length, "损坏日志原样保留");
            }
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    /// <summary>模拟十分钟长局。跨过检查点的跳跃必须保留垂直速度，恢复后下一次周期对账仍能通过。</summary>
    private static void CheckSnapshotRecovery(int target)
    {
        const string id = "long-snapshot";
        using var authority = new DuelAuthority(id);
        ReadyBoth(authority);
        for (int i = 1; i <= target; i++)
        {
            if (i == 11999)
            {
                Exchange(authority, 1, DuelAuthority.Input, (i - 1) * DuelConfig.FrameMs, i - 1, 1,
                    (1 << DuelCorePipe.InputBits) | DuelCorePipe.Jump | 2);
            }
            authority.AdvanceNetwork(i * DuelConfig.FrameMs);
        }
        int now = target * DuelConfig.FrameMs;
        authority.DisconnectNetworkSeat(1);
        var reply = Exchange(authority, 1, DuelAuthority.SnapshotStart, now);
        // 破坏摘要和跨局种子时必须拒绝；原权威和下一次重试保持可用。
        reply.frames[^1] ^= 1;
        ExpectSnapshotRejected(reply);
        reply.frames[^1] ^= 1;
        reply.id = "wrong-world";
        ExpectSnapshotRejected(reply);
        reply.id = id;
        using var restored = DuelRecoverySnapshot.Restore(reply, out int anchor, out int packed);
        Check(anchor == 12000 && restored.Snapshot.Frame == target && restored.Snapshot.Hash == authority.Snapshot.Hash &&
            target - anchor < DuelRecoverySnapshot.Interval, "全量与尾段必须到达相同世界");
        var display = new DuelPlayback();
        display.Restore(restored.Snapshot);
        Check(display.Sample(0, true, out var first, out _, out _) && first.Frame == target &&
            first.FirstHit == 0 && first.SecondHit == 0, "重建首屏不能访问缺失前驱或重复命中");
        var confirm = new DuelRequest { operation = DuelAuthority.Resume, fingerprint = DuelAuthority.NetworkFingerprint,
            input = 1, inputFrame = 1, hashFrame = target, afterFrame = target, hash = restored.Snapshot.Hash ^ 1 };
        Check(authority.Exchange(1, confirm, now).error.Length > 0, "错误快照末帧不得开钟");
        confirm.hash = restored.Snapshot.Hash;
        Check(authority.Exchange(1, confirm, now).readyMask == 3, "快照核对后恢复就绪");
        var archive = Exchange(authority, 1, DuelAuthority.ArchivePage, now, target - 2, packed: 2);
        Check(archive.frames.Length == 8 + DuelRecoverySnapshot.DigestWords && DuelRecoverySnapshot.ValidDigest(archive.frames) &&
            archive.frames[4] == packed && archive.frames[5] == restored.Snapshot.Hash,
            "录像前缀边界必须与恢复世界一致");
        for (int i = target + 1; i <= 12040; i++)
        {
            authority.AdvanceNetwork(i * DuelConfig.FrameMs);
            var next = Exchange(authority, 1, DuelAuthority.Read, i * DuelConfig.FrameMs, i - 1);
            restored.Append(i, next.frames[0]);
            Check(restored.Snapshot.Hash == authority.Snapshot.Hash, "恢复后的隐藏状态不能分叉");
        }
        var audit = authority.Exchange(1, new DuelRequest { operation = DuelAuthority.Read,
            fingerprint = DuelAuthority.NetworkFingerprint, afterFrame = 12040, hashFrame = 12040,
            hash = restored.Snapshot.Hash }, 12040 * DuelConfig.FrameMs);
        Check(audit.hashAckFrame == 12040 && audit.hashMismatchFrame == 0, "恢复后直接核对下一个采样点");
        Console.WriteLine($"SNAPSHOT target={target} anchor={anchor} delta={target - anchor} bytes={reply.frames.Length * 4}");
    }

    /// <summary>损坏或错局的恢复材料不能生成可供接管的原生句柄。</summary>
    private static void ExpectSnapshotRejected(DuelReply reply)
    {
        try
        {
            using var unexpected = DuelRecoverySnapshot.Restore(reply, out _, out _);
        }
        catch (System.IO.InvalidDataException)
        {
            return;
        }
        throw new InvalidOperationException("错误快照被接纳");
    }

    /// <summary>丢弃原客户端的内存。新内核从帧零复算，验证已收到未封口、已封口和过期输入。</summary>
    private static void CheckColdStart()
    {
        const string id = "cold-start";
        using var authority = new DuelAuthority(id);
        ReadyBoth(authority);
        int jump = (1 << DuelCorePipe.InputBits) | DuelCorePipe.Jump;
        Exchange(authority, 1, DuelAuthority.Input, 1, sequence: 1, packed: jump);
        for (int frame = 1; frame <= 70; frame++)
        {
            authority.AdvanceNetwork(frame * DuelConfig.FrameMs);
        }
        // 第二次输入已经进权威队列但没封帧。第三次只写到本地，模拟启动耗时已超过按钮期限。
        Exchange(authority, 1, DuelAuthority.Input, 3501, sequence: 2, packed: (jump << DuelCorePipe.InputBits) | 4);
        authority.DisconnectNetworkSeat(1);
        authority.DisconnectNetworkSeat(1);
        var meta = Exchange(authority, 1, DuelAuthority.ColdStart, 3600);
        Check(meta.inputAckSequence == 1 && meta.pendingActionSequence == 2 &&
            meta.preparation.phase == DuelPrepPhase.Released, "冷启动不能把收到当成封口");
        var fresh = new DuelInputStream();
        fresh.Restore(meta.inputAckSequence, meta.pendingActionSequence, new int[16] { 0, 1, 2, 3, 0,0,0,0,0,0,0,0,0,0,0,0 },
            new int[16] { 0, 32, 4, 8, 0,0,0,0,0,0,0,0,0,0,0,0 }, new long[16] { 0, 10, 20, 30, 0,0,0,0,0,0,0,0,0,0,0,0 }, 5000, 0);
        Check(fresh.Last == 2 && fresh.Pending == 1, "已收攻击保序，过期未送招式不能重放");
        using var core = new DuelCorePipe(id, meta.preparation.black, meta.preparation.white);
        for (int i = 0; i < 3; i++)
        {
            var part = authority.Exchange(1, new DuelRequest { operation = DuelAuthority.Resume,
                fingerprint = DuelAuthority.NetworkFingerprint, afterFrame = core.Snapshot.Frame,
                hash = i == 0 ? 0 : core.Snapshot.Hash, input = 1, inputFrame = 2 }, 3700);
            Check(part.error.Length == 0 && part.readyMask == (i == 2 ? 3 : 2), "冷启动按已执行帧分批核验");
            foreach (int packed in part.frames)
            {
                core.Append(core.Snapshot.Frame + 1, packed);
            }
        }
        Check(core.Snapshot.Hash == authority.Snapshot.Hash, "新内核从零恢复到冻结世界");
        var packet = new DuelRequest();
        fresh.Prepare(packet, 0, 1);
        Exchange(authority, 1, DuelAuthority.Input, 3701, 70, packet.inputFrame, packet.input);
        authority.AdvanceNetwork(3800);
        var tail = Exchange(authority, 1, DuelAuthority.Read, 3800, 70);
        Check(tail.frames.Length == 2 && tail.frames[0] == 4 && tail.frames[1] == 0,
            "已收未封的攻击应执行一次，旧跳跃不重放");
    }

    /// <summary>从第 1 帧恢复到第 70 帧，跨两份历史确认；验证回执丢失和未封口的第二次输入。</summary>
    private static void CheckResumeBoundary()
    {
        const string id = "resume-boundary";
        using var authority = new DuelAuthority(id);
        using var client = new DuelCorePipe(id);
        ReadyBoth(authority);
        var sender = new DuelInputStream();
        var packet = new DuelRequest();
        sender.Push(DuelCorePipe.Jump, 0);
        sender.Prepare(packet, sender.Peek(0), 0);
        sender.Commit(1, DuelCorePipe.Jump, 0);
        Exchange(authority, 1, DuelAuthority.Input, 0, sequence: 1, packed: packet.input);
        authority.AdvanceNetwork(50);
        var first = Exchange(authority, 1, DuelAuthority.Read, 50);
        client.Append(1, first.frames[0]);
        for (int i = 2; i <= 70; i++)
        {
            authority.AdvanceNetwork(i * DuelConfig.FrameMs);
        }
        // 第二次点按送到服务器，但在下一次封帧之前连接被替换。
        sender.Push(4, 3500);
        sender.Prepare(packet, 4, 3500);
        sender.Commit(2, 4, 3500);
        Exchange(authority, 1, DuelAuthority.Input, 3500, sequence: 2, packed: packet.input);
        authority.DisconnectNetworkSeat(1);
        authority.DisconnectNetworkSeat(1);
        var request = new DuelRequest { operation = DuelAuthority.Resume, fingerprint = DuelAuthority.NetworkFingerprint,
            afterFrame = 1, hash = client.Snapshot.Hash ^ 1, inputFrame = 2 };
        Check(authority.Exchange(1, request, 3510).error.Length > 0, "错误世界不得恢复");
        request.hash = client.Snapshot.Hash;
        request.input = 2;
        Check(authority.Exchange(1, request, 3510).error.Length > 0, "不能确认尚未封帧的输入");
        request.input = 0;
        var window = new DuelFrameWindow();
        window.Reset(1);
        Check(window.RequestAfter(1) == 1 && window.MissingFrame == 0, "放弃旧连接未执行槽，保留执行边界");
        for (int batch = 0; batch < 2; batch++)
        {
            var part = authority.Exchange(1, request, 3520);
            Check(part.error.Length == 0 && part.readyMask == 2 && part.inputAckFrame == 0 &&
                part.frames.Length == (batch == 0 ? 64 : 5), "分批补帧不能提前确认输入和就绪");
            foreach (int packed in part.frames)
            {
                client.Append(client.Snapshot.Frame + 1, packed);
            }
            request.afterFrame = client.Snapshot.Frame;
            request.hash = client.Snapshot.Hash;
        }
        authority.AdvanceNetwork(3600);
        Check(authority.Frame == 70 && client.Snapshot.Hash == authority.Snapshot.Hash, "恢复末帧等待同号指纹");
        var resumed = authority.Exchange(1, request, 3600);
        Check(resumed.readyMask == 3 && resumed.inputAckSequence == 1 && resumed.inputAckFrame == 70,
            "只确认已经封帧的第一次操作");
        sender.Confirm(resumed.inputAckSequence);
        sender.Prepare(packet, 0, 3601);
        Exchange(authority, 1, DuelAuthority.Input, 3601, 70, packet.inputFrame, packet.input);
        Exchange(authority, 1, DuelAuthority.Input, 3602, 70, packet.inputFrame, packet.input);
        authority.AdvanceNetwork(3700);
        var tail = Exchange(authority, 1, DuelAuthority.Read, 3700, 70);
        Check(tail.frames.Length == 2 && tail.frames[0] == 4 && tail.frames[1] == 0 &&
            tail.inputAckSequence == 3, "第二次操作只执行一次，不重复跳跃");
        foreach (int packed in tail.frames)
        {
            client.Append(client.Snapshot.Frame + 1, packed);
        }
        Check(client.Snapshot.Hash == authority.Snapshot.Hash, "恢复后继续同帧对账");
    }

    /// <summary>模拟旧链丢包、新链携带旧输入、重复回执和连续点按，核对实际封口次序。</summary>
    private static void CheckOrderedInputs()
    {
        var sender = new DuelInputStream();
        var receiver = new DuelOrderedInputs();
        DuelInputMailbox mailbox = default;
        var request = new DuelRequest();
        sender.Push(4, 0);
        sender.Push(8, 1);
        sender.Push(DuelCorePipe.Jump, 2);
        // 队列背压不提交，尝试两次仍然是同一序号。
        sender.Prepare(request, sender.Peek(3), 3);
        Check(request.inputFrame == 1 && sender.Count == 3 && sender.Last == 0, "上行失败保留队首");
        for (int i = 1; i <= DuelInputStream.LegacyWidth; i++)
        {
            int input = sender.Peek(i + 3);
            sender.Prepare(request, input, i + 3);
            Check(sender.Commit(request.inputFrame, input, i + 3), "首次提交必须保留原序号");
        }
        // 仅最后一包到达。满窗时不能为同一个按键分配新序号。
        int wire = request.input;
        sender.Prepare(request, 2, 100);
        Check(request.input == wire && !sender.Commit(request.inputFrame, 2, 100), "满窗不得改写旧输入");
        Check(receiver.Offer(ref mailbox, 5, wire, 0) && receiver.Offer(ref mailbox, 5, wire, 0),
            "重复包必须幂等");
        Check(!receiver.Offer(ref mailbox, 5, wire ^ 1, 0), "同序号不同内容不能覆盖");
        var state = new DuelSnapshot { FirstOptions = 0 };
        Check(receiver.Take(ref mailbox, state, true) == 0 && mailbox.ActionSequence == 1 && mailbox.Sequence == 1,
            "第二招不得覆盖等待中的第一招");
        state.FirstOptions = 15;
        state.Frame++;
        Check(receiver.Take(ref mailbox, state, true) == 4, "第一招先进入封帧");
        state.Frame++;
        Check(receiver.Take(ref mailbox, state, true) == 8, "第二招随后进入封帧");
        state.Frame++;
        Check(receiver.Take(ref mailbox, state, true) == DuelCorePipe.Jump && mailbox.Sequence == 5, "跳跃只消费一次");
        sender.Confirm(5);
        sender.Confirm(2);
        Check(sender.Pending == 0 && receiver.Offer(ref mailbox, 5, wire, 4) &&
            receiver.Take(ref mailbox, state, true) == 0, "迟到旧包不得重放任何按钮");
        sender.Push(4, 200);
        sender.Prepare(request, sender.Peek(200), 200);
        sender.Commit(6, 4, 200);
        sender.Prepare(request, 0, 1300);
        Check(receiver.Offer(ref mailbox, 7, request.input, 5) && receiver.Take(ref mailbox, state, true) == 0 &&
            mailbox.Sequence == 7, "过期序号只补缺口，不执行旧攻击");
    }

    /// <summary>先送第 3 和 6 帧，检查独立缺段、有限回复以及输入确认。</summary>
    private static void CheckRangeRepair()
    {
        using var authority = new DuelAuthority("ranges");
        ReadyBoth(authority);
        for (int i = 1; i <= 6; i++)
        {
            authority.AdvanceNetwork(i * DuelConfig.FrameMs);
        }
        var window = new DuelFrameWindow();
        var history = Array.Empty<DuelReplayFrame>();
        window.Offer(Exchange(authority, 1, DuelAuthority.ReadRange, 300, 2, packed: 1), 0, history);
        window.Offer(Exchange(authority, 1, DuelAuthority.ReadRange, 300, 5, packed: 1), 0, history);
        var read = new DuelRequest { operation = DuelAuthority.Read };
        Check(window.SelectRange(read, 1) && read.afterFrame == 3 && read.input == 2, "轮转跳过已收第 3 帧");
        var part = Exchange(authority, 1, read.operation, 300, read.afterFrame, packed: read.input);
        Check(part.frames.Length == 2 && part.inputAckFrame == 0, "缺段不能携带未来回执");
        window.Offer(part, 0, history);
        var input = new DuelRequest { operation = DuelAuthority.Input };
        Check(window.SelectRange(input, 0) && input.afterFrame == 0, "正常输入优先补首段");
        var first = Exchange(authority, 1, input.operation, 300, sequence: 1, packed: 2);
        Check(first.frames.Length == 2 && window.Offer(first, 0, history) && window.ContiguousThrough == 6,
            "补两个缺段后恢复全部六帧");
        authority.AdvanceNetwork(350);
        Check(Exchange(authority, 1, DuelAuthority.Read, 350, 6).inputAckSequence == 1, "分段回复不丢上行");
    }

    /// <summary>故意把同一权威的两批历史倒序送达。补洞后按预算续跑，跨过取模边界并逐帧对账。</summary>
    private static void CheckReceiveWindow()
    {
        const string id = "duel-window";
        using var authority = new DuelAuthority(id);
        using var replica = new DuelCorePipe(id);
        ReadyBoth(authority);
        using var baseline = new DuelCorePipe(id);
        var window = new DuelFrameWindow();
        var pacing = new DuelNetworkPacing();
        int update = 1;
        var history = new List<DuelReplayFrame>();
        for (int round = 0; round < 2; round++)
        {
            int start = authority.Frame;
            // 先送一帧非零方向，确保跨轮校验包含真实移动。
            Exchange(authority, 1, DuelAuthority.Input, start * DuelConfig.FrameMs, start, round + 1, round + 1);
            for (int i = 0; i < DuelAuthority.MaxBatch * 2; i++)
            {
                authority.AdvanceNetwork((authority.Frame + 1) * DuelConfig.FrameMs);
            }
            int now = authority.Frame * DuelConfig.FrameMs;
            var early = Exchange(authority, 1, DuelAuthority.Read, now, start + DuelAuthority.MaxBatch);
            var gap = Exchange(authority, 1, DuelAuthority.Read, now, start);
            Check(window.Offer(early, start, history) && window.Offer(early, start, history) &&
                window.HighestSeen == authority.Frame && !window.TryPeek(start, out _), "后半批重复到达不能越过缺口");
            Check(!window.Offer(new DuelReply { afterFrame = authority.Frame, frames = new[] { 0 } }, start, history) &&
                window.OutsideWindow == round + 1, "超过窗口不能覆盖最早的待收槽");
            Check(window.MissingFrame == start + 1 && window.RequestAfter(start) == start, "请求不能越过缺口");
            Check(window.Offer(gap, start, history) && window.ContiguousThrough == authority.Frame &&
                window.MissingFrame == 0 && window.RequestAfter(start) == start + DuelAuthority.MaxBatch,
                "满窗时给下一批预留容量，积压不能误报缺包");
            DuelReply tail = null;
            DuelReplay replay = authority.CaptureReplay();
            int firstUpdate = ++update;
            while (window.TryPeek(replica.Snapshot.Frame, out int packed))
            {
                // 同一画面的第二次收包不能绕开预算。下一轮无需新包就能继续同一槽。
                if (!pacing.CanStep(update))
                {
                    Check(!pacing.CanStep(update) && window.TryPeek(replica.Snapshot.Frame, out int next) && next == packed,
                        "让出时仍保留下一帧");
                    update++;
                }
                Check(pacing.CanStep(update), "新一轮必须有首步额度");
                replica.Append(replica.Snapshot.Frame + 1, packed);
                history.Add(new DuelReplayFrame(packed, replica.Snapshot));
                tail = window.Commit(replica.Snapshot.Frame);
                pacing.Charge(0);
                replay.Step(baseline);
                Check(replica.Snapshot.Hash == baseline.Snapshot.Hash && replica.Snapshot.FirstHit == baseline.Snapshot.FirstHit &&
                    replica.Snapshot.SecondHit == baseline.Snapshot.SecondHit, "追帧与逐步录像结果不一致");
            }
            Check(update - firstUpdate + 1 == 2 * DuelAuthority.MaxBatch / DuelNetworkPacing.MaxSteps,
                "仅步数触顶时整窗按预算分轮消费");
            if (round == 0)
            {
                Check(pacing.YieldCount == update - firstUpdate, "多回调共享同一轮让出计数");
            }
            Check(history.Count == authority.Frame && replica.Snapshot.Hash == authority.Snapshot.Hash &&
                tail?.inputAckFrame == authority.Frame && tail.inputAckSequence == round + 1, "分轮追到权威末帧并取回对应回执");
            Check(window.Offer(early, authority.Frame, history) && !window.TryPeek(authority.Frame, out _), "历史重复不再执行");
        }

        // 一条坏输入或冲突不能让同包合法前缀提前入窗。清理后帧号从一重新使用。
        ExpectRejected(window, history, history.Count - 1, history[^1].Packed ^ DuelCorePipe.Jump);
        window.Reset();
        history.Clear();
        ExpectRejected(window, history, 0, 0, DuelCorePipe.NoDamageFrame);
        ExpectRejected(window, history, 0, 0, 3);
        ExpectRejected(window, history, int.MaxValue, 0);
        window.Offer(new DuelReply { afterFrame = 1, frames = new[] { 1 } }, 0, history);
        ExpectRejected(window, history, 0, 0, 2);
        Check(!window.TryPeek(0, out _), "非法包和冲突包不能留下前缀");
        window.Reset();
        Check(window.HighestSeen == 0 && window.OutsideWindow == 0 && !window.TryPeek(1, out _), "换局不残留帧和计数");
        window.Offer(new DuelReply(), 0, history);
        Check(!window.TryPeek(0, out _), "空回复不产生逻辑帧");
        window.Offer(new DuelReply { frames = new[] { 0 } }, 0, history);
        Check(window.TryPeek(0, out int empty) && empty == 0, "首个显式空操作帧立即开放");
    }

    /// <summary>使用手动单调时刻复现短抖动、长断流、补洞与回执，脱离实际设备帧率。</summary>
    private static void CheckNetworkPacing()
    {
        var pacing = new DuelNetworkPacing();
        Check(pacing.CanStep(1), "首帧不能等待");
        pacing.Charge(DuelNetworkPacing.BudgetTicks);
        Check(!pacing.CanStep(1) && pacing.CanStep(2), "耗时先触顶也必须让出");

        // 两次正常进度间隔 90 毫秒，偏差 40 的八分之一进入估计。
        pacing.Observe(0, 1);
        pacing.Observe(90, 2);
        pacing.Sent(new DuelRequest { operation = DuelAuthority.Input, input = 1 }, 180, false, false);
        // 心跳刚发出时，松手与新点按允许提前。模拟队列拒绝，只有确认提交才消耗额度。
        Check(!pacing.CanSendEarly(181, 1) && pacing.CanSendEarly(181, 0) &&
            pacing.CanSendEarly(182, 1 | DuelCorePipe.Jump), "新动作可提前，持续方向不抢发");
        pacing.MarkEarly(182);
        Check(!pacing.CanSendEarly(281, 2) && pacing.CanSendEarly(282, 2) &&
            pacing.EarlyInputs == 1, "提前输入冷却到期");
        pacing.Observe(199, 2);
        Check(pacing.JitterMs == 5 && !pacing.Blocked, "抖动调整阻塞门槛");
        pacing.Observe(200, 2);
        Check(pacing.Blocked && pacing.DeferHeartbeat(200, 1) && !pacing.DeferHeartbeat(200, 2) &&
            !pacing.DeferHeartbeat(200, 1 | DuelCorePipe.Jump) && !pacing.DeferHeartbeat(280, 1), "只合并未变方向的重复心跳");
        pacing.Sent(new DuelRequest { operation = DuelAuthority.Input }, 5100, false, false);
        pacing.Observe(5300, 2);
        Check(pacing.DeferHeartbeat(5300, 0) && !pacing.DeferHeartbeat(5600, 0), "长断流空闲心跳退避有界");
        pacing.Observe(5600, 66);
        Check(!pacing.Blocked && pacing.JitterMs == 5, "批量恢复不能污染正常到包估计");

        // 满批无回执时可预取。先到的空回执应保留到最后一步，不能被旧历史覆盖。
        var window = new DuelFrameWindow();
        var empty = Array.Empty<DuelReplayFrame>();
        var batch = new DuelReply { frames = new int[DuelAuthority.MaxBatch] };
        window.Offer(batch, 0, empty);
        Check(pacing.NeedsRead(window, 0, 5600), "满批后应主动续取");
        pacing.Sent(new DuelRequest { afterFrame = window.RequestAfter(0) }, 5600, true, true);
        Check(!pacing.NeedsRead(window, 0, 5700) && pacing.RepairReads == 1, "同一缺口不重复抢发");
        var receipt = new DuelReply { afterFrame = DuelAuthority.MaxBatch, inputAckFrame = DuelAuthority.MaxBatch };
        window.Offer(receipt, 0, empty);
        window.Offer(batch, 0, empty);
        Check(!window.MoreHistory, "重复历史不能撤回末帧回执");
        for (int frame = 1; frame < DuelAuthority.MaxBatch; frame++)
        {
            Check(window.Commit(frame) == null, "回执不能提前确认");
        }
        Check(window.Commit(DuelAuthority.MaxBatch) == receipt, "预取回执留给原生末帧");

        // 抖动只允许给持续地面移动多留四分之一步，攻击与转向不能继承这个余量。
        var display = new DuelPlayback();
        display.Record(default);
        display.Sample(0, true, out _, out _, out _);
        display.Record(new DuelSnapshot { Frame = 1, FirstX = 100 });
        display.Sample(.05f, true, out _, out _, out _);
        display.Record(new DuelSnapshot { Frame = 2, FirstX = 200 }, 100);
        display.Sample(.05f, true, out var view, out var pose, out _);
        Check(view.Frame == 2 && Math.Abs(pose.FirstX - 180) < .01f, "抖动平滑有界且离散帧直通");
        display.Record(new DuelSnapshot { Frame = 3, FirstX = 50, FirstAction = 1 }, 100);
        display.Sample(.05f, true, out view, out pose, out _);
        Check(view.FirstAction == 1 && pose.FirstX == 50, "转向与出招回到正常时长");
    }

    /// <summary>拒绝协议错误与正常的超窗重取分开验证，避免把静默丢弃判成冲突检测成功。</summary>
    private static void ExpectRejected(DuelFrameWindow window, List<DuelReplayFrame> history, int after, params int[] frames)
    {
        try
        {
            window.Offer(new DuelReply { afterFrame = after, frames = frames }, history.Count, history);
        }
        catch (InvalidOperationException)
        {
            return;
        }
        throw new InvalidOperationException("决斗窗口未拒绝错误输入");
    }

    /// <summary>同一快照在联机立即发布离散状态，离线沿用相邻插值。延时只影响绘制坐标。</summary>
    private static void CheckImmediateDisplay()
    {
        var display = new DuelPlayback();
        display.Record(default);
        display.Sample(0, true, out _, out _, out _);
        display.Record(new DuelSnapshot { Frame = 1, FirstX = 100, FirstHit = 15, SecondHealth = 285 });
        Check(display.Sample(.025f, true, out var view, out var pose, out _) && view.Frame == 1 &&
            view.FirstHit == 15 && view.SecondHealth == 285 && Math.Abs(pose.FirstX - 50) < .01f,
            "半步时命中已确认，只有坐标在过渡");
        display.Record(new DuelSnapshot { Frame = 2, FirstX = -50 });
        display.Sample(0, true, out view, out pose, out _);
        Check(view.Frame == 2 && Math.Abs(pose.FirstX - 50) < .01f && pose.FirstMove == -1, "提前转向从实际位置接续");
        display.Sample(1, true, out view, out pose, out _);
        Check(view.Frame == 2 && pose.FirstX == -50 && display.Get(1).FirstX == 100, "断包停止在目标，历史保持原样");
        for (int i = 3; i <= 40; i++)
        {
            display.Record(new DuelSnapshot { Frame = i, FirstX = i });
        }
        display.Sample(0, true, out view, out pose, out _);
        Check(view.Frame == 40 && pose.FirstX == 40, "长追帧不重播过期画面");
        display.Record(new DuelSnapshot { Frame = 41, Result = 1, FirstX = 77 });
        display.Sample(0, true, out view, out pose, out _);
        Check(view.Result == 1 && pose.FirstX == 77, "终局立即对齐");
        display.Reset();
        Check(display.SampledFrame == -1 && !display.Sample(0, true, out _, out _, out _), "离场清除显示状态");
        display.Record(default);
        display.Record(new DuelSnapshot { Frame = 1 });
        Check(display.Sample(0, false, out view, out _, out _) && view.Frame == 0, "人机和录像保留原播放起点");
    }

    // 用非 50 毫秒整数倍的渲染轮询覆盖本地封帧节拍，并模拟一次主线程长停顿。
    private static void CheckLocalCadence()
    {
        using var authority = new DuelAuthority("local-cadence", networked: false);
        ReadyBoth(authority, networked: false);
        var request = new DuelRequest { fingerprint = DuelConfig.Fingerprint, operation = DuelAuthority.Input };
        for (long now = 0; now < 1000; now += 22)
        {
            if (!authority.LocalFrameDue(now))
            {
                continue;
            }
            request.afterFrame = authority.Frame;
            request.inputFrame = authority.Frame + 1;
            authority.Exchange(1, request, now);
            authority.Exchange(2, request, now);
        }
        Check(authority.Frame == 20, "22ms 渲染轮询的一秒内仍封 20 帧");
        request.afterFrame = authority.Frame;
        request.inputFrame = authority.Frame + 1;
        authority.Exchange(1, request, 1300);
        authority.Exchange(2, request, 1300);
        Check(authority.Frame == 21 && !authority.LocalFrameDue(1349) && authority.LocalFrameDue(1350),
            "长停顿后只补一帧并从现在恢复正常节拍");
        Console.WriteLine("DUEL_LOCAL_CADENCE_PASS 20 frames per second at 22ms polling; no stall burst");
    }

    // 跳跃在本机预览时尚未到权威。恢复至实际空帧，再重演仍未确认的同一个点按。
    private static void CheckLateJumpAndRollback()
    {
        const string id = "prediction-late-jump";
        using var authority = new DuelAuthority(id);
        using var replica = new DuelCorePipe(id);
        using var prediction = new DuelPrediction(id, black: true);
        ReadyBoth(authority);
        authority.AdvanceNetwork(50);
        Apply(replica, prediction, Exchange(authority, 1, DuelAuthority.Read, 50));
        int firstHash = replica.Snapshot.Hash;

        int jumpRight = DuelCorePipe.Jump | 2;
        Check(prediction.TrySample(jumpRight, 0, out var early) && early.Y > 0 && early.X > replica.Snapshot.FirstX,
            "本机在跳跃发出前立即使用原生试算位移");
        prediction.RecordSent(1, jumpRight);
        Check(replica.Snapshot.Frame == 1 && replica.Snapshot.Hash == firstHash && replica.Snapshot.FirstY == 0,
            "预测没有污染已确认原生副本");

        authority.AdvanceNetwork(100);
        Apply(replica, prediction, Exchange(authority, 1, DuelAuthority.Read, 100, after: 1));
        Check(prediction.RollbackCount == 1 && prediction.MotionCorrections == 1 && prediction.PendingCount == 1,
            "同号空帧触发回滚，未确认点按保留");
        Check(prediction.TrySample(2, 0, out var replayed) && replayed.Y > 0,
            "回滚从完整检查点重演尚未确认的跳跃");

        // 权威刚收包尚未封口。旧帧回执和重复请求都不能让这个跳跃执行第二次。
        var staged = Exchange(authority, 1, DuelAuthority.Input, 125, after: 2, sequence: 1, packed: jumpRight);
        Check(staged.inputAckFrame == 2 && staged.inputAckSequence == 0 && staged.frames.Length == 0,
            "收包不等于权威确认");
        authority.AdvanceNetwork(150);
        var confirmed = Exchange(authority, 1, DuelAuthority.Input, 160, after: 2, sequence: 1, packed: jumpRight);
        Apply(replica, prediction, confirmed);
        Check(confirmed.inputAckSequence == 1 && prediction.PendingCount == 0 && replica.Snapshot.FirstY > 0,
            "仅封口回执裁剪输入");
        Check(!prediction.Rebase(replica, staged, 0) && prediction.AnchorFrame == 3, "旧回执不可把预测基线拉回");
        Check(prediction.TrySample(2, 0, out var flying) && flying.Y > replica.Snapshot.FirstY,
            "检查点保留垂直速度，可在空中按原生物理续算");

        authority.AdvanceNetwork(200);
        var next = Exchange(authority, 1, DuelAuthority.Read, 200, after: 3);
        Apply(replica, prediction, next);
        Check((next.frames[0] & DuelCorePipe.Jump) == 0 && replica.Snapshot.Hash == authority.Snapshot.Hash &&
            prediction.RollbackCount == 1, "重复包不重跳，空中重演与下一权威整帧一致");
    }

    // 攻击等恢复期时，更新的方向回执不能误清旧招式。超期帧由权威决定。
    private static void CheckPendingAttackReceipt()
    {
        const string id = "prediction-action-mailbox";
        using var authority = new DuelAuthority(id);
        using var replica = new DuelCorePipe(id);
        using var prediction = new DuelPrediction(id, black: false);
        ReadyBoth(authority);
        Exchange(authority, 2, DuelAuthority.Input, 10, sequence: 1, packed: 4);
        authority.AdvanceNetwork(50);
        Apply(replica, prediction, Exchange(authority, 2, DuelAuthority.Read, 50));
        Check(replica.Snapshot.SecondAction == 1, "白方第一记普攻实际执行");

        prediction.RecordSent(2, 4);
        prediction.RecordSent(3, 0);
        prediction.PauseMotion();
        Check(prediction.PendingCount == 2 && !prediction.TrySample(0, .05f, out _),
            "弱网仅暂停显示，保留未确认点按供后续同帧回执核对");
        Exchange(authority, 2, DuelAuthority.Input, 60, sequence: 2, packed: 4);
        Exchange(authority, 2, DuelAuthority.Input, 70, sequence: 3);
        authority.AdvanceNetwork(100);
        var buffered = Exchange(authority, 2, DuelAuthority.Read, 100, after: 1);
        Apply(replica, prediction, buffered);
        Check(buffered.inputAckSequence == 3 && buffered.pendingActionSequence == 2 &&
            buffered.pendingActionUntil == 5 && prediction.PendingCount == 1,
            "新方向已确认，保留权威仍在等待的旧攻击序号");
        for (int frame = 3; frame <= 6; frame++)
        {
            authority.AdvanceNetwork(frame * DuelConfig.FrameMs);
        }
        var expired = Exchange(authority, 2, DuelAuthority.Read, 300, after: 2);
        Apply(replica, prediction, expired);
        Check(expired.pendingActionSequence == 0 && prediction.PendingCount == 0,
            "过早的攻击由权威过期，预测不能延长寿命");
    }

    // 在超过单包 64 帧的历史上，只有最后一包携带回执。断线后不继续外推，重连后可以用新序号。
    private static void CheckLongCatchUpAndReconnect()
    {
        const string id = "prediction-catchup";
        using var authority = new DuelAuthority(id);
        using var replica = new DuelCorePipe(id);
        using var prediction = new DuelPrediction(id, black: false);
        ReadyBoth(authority);
        for (int frame = 1; frame <= 70; frame++)
        {
            authority.AdvanceNetwork(frame * DuelConfig.FrameMs);
        }
        var older = Exchange(authority, 2, DuelAuthority.Read, 3500);
        Apply(replica, prediction, older);
        Check(older.frames.Length == 64 && older.inputAckFrame == 0 &&
            !prediction.TrySample(1, 0, out _), "补帧落后时不打开预测");
        Apply(replica, prediction, Exchange(authority, 2, DuelAuthority.Read, 3500, after: 64));
        Check(prediction.TrySample(1, 0, out var white) && white.X < replica.Snapshot.SecondX,
            "追到连续上界后只预测本机白方");

        authority.DisconnectNetworkSeat(2);
        prediction.Suspend();
        authority.AdvanceNetwork(3800);
        Check(authority.Frame == 70 && !prediction.TrySample(2, .25f, out _), "断线暂停并清除旧轨迹");
        var stale = Exchange(authority, 2, DuelAuthority.Read, 3800, after: 70);
        Check(!prediction.Rebase(replica, stale, 0) && !prediction.TrySample(2, 0, out _),
            "同帧旧回执不能让暂停的预测重新运行");
        Exchange(authority, 2, DuelAuthority.Ready, 3800, after: 70);
        authority.AdvanceNetwork(3850);
        Apply(replica, prediction, Exchange(authority, 2, DuelAuthority.Read, 3850, after: 70));
        Check(prediction.TrySample(2, 0, out white) && white.X > replica.Snapshot.SecondX &&
            replica.Snapshot.Hash == authority.Snapshot.Hash, "重连从新锚点恢复白方预测");
    }

    // 可靠队列积压超过日志容量时暂停预测，直到权威水位覆盖丢失部分才恢复。
    private static void CheckJournalOverflow()
    {
        const string id = "prediction-journal-cap";
        using var authority = new DuelAuthority(id);
        using var replica = new DuelCorePipe(id);
        using var prediction = new DuelPrediction(id, black: true);
        ReadyBoth(authority);
        authority.AdvanceNetwork(50);
        Apply(replica, prediction, Exchange(authority, 1, DuelAuthority.Read, 50));
        const int queued = 40;
        for (int sequence = 1; sequence <= queued; sequence++)
        {
            prediction.RecordSent(sequence, 2);
        }
        Check(!prediction.TrySample(2, 0, out _) && prediction.PendingCount < queued, "超限不靠丢失的输入猜未来");
        Exchange(authority, 1, DuelAuthority.Input, 75, after: 1, sequence: queued, packed: 2);
        authority.AdvanceNetwork(100);
        Apply(replica, prediction, Exchange(authority, 1, DuelAuthority.Read, 100, after: 1));
        Check(prediction.PendingCount == 0 && prediction.TrySample(2, 0, out _), "权威确认覆盖积压后恢复预测");
    }

    // 双方同时施印时各自持有独立倒计时。检查最后一个有效帧和首个过期帧的伤害边界。
    private static void CheckRavenMark()
    {
        foreach (int offset in new[] { -1, 0 })
        {
            using var pipe = new DuelCorePipe("raven-mark-" + offset);
            // 两边各前进六步，等到能量足够后同时施法。
            for (int i = 0; i < 60; i++)
            {
                pipe.Append(pipe.Snapshot.Frame + 1, i < 6 ? 2 | (1 << DuelCorePipe.InputBits) : 0);
            }
            int both = 1 | (1 << DuelCorePipe.InputBits);
            pipe.Append(pipe.Snapshot.Frame + 1, (2 << 2) * both);
            for (int i = 0; i < DuelConfig.ActionHitFrame(2); i++)
            {
                pipe.Append(pipe.Snapshot.Frame + 1, 0);
            }
            Check(pipe.Snapshot.FirstMark == DuelConfig.RavenMarkFrames &&
                pipe.Snapshot.SecondMark == DuelConfig.RavenMarkFrames, "互击双方独立施印");
            int fire = pipe.Snapshot.Frame + DuelConfig.RavenMarkFrames + offset - DuelConfig.ActionHitFrame(4);
            while (pipe.Snapshot.Frame < fire - 1)
            {
                pipe.Append(pipe.Snapshot.Frame + 1, 0);
            }
            pipe.Append(fire, (4 << 2) * both);
            for (int i = 0; i < DuelConfig.ActionHitFrame(4); i++)
            {
                Check(pipe.Snapshot.FirstY == 0 && pipe.Snapshot.SecondY == 0, "横扫全程贴地");
                pipe.Append(pipe.Snapshot.Frame + 1, 0);
            }
            int expected = 18 + (offset < 0 ? DuelConfig.RavenBonus : 0);
            Check(pipe.Snapshot.FirstHit == expected && pipe.Snapshot.SecondHit == expected &&
                pipe.Snapshot.FirstMark == 0 && pipe.Snapshot.SecondMark == 0, "最后一帧引爆，过期仅结算基础伤害");
        }
    }

    // 用真实原生句柄执行多段普攻与两种技能路线，验证命中、硬直、能量和恢复后的接续资格。
    private static void CheckComboBranches()
    {
        const string id = "duel-combo-branches";
        using var core = new DuelCorePipe(id);
        using var restored = new DuelCorePipe(id);
        for (int i = 0; i < 64; i++)
        {
            int approach = i < 10 ? 2 | (1 << DuelCorePipe.InputBits) : 0;
            core.Append(core.Snapshot.Frame + 1, approach);
        }
        StartComboStep(core, 1, 1);
        WaitComboLink(core, 1);
        Check(core.Snapshot.FirstCombo == 1 && core.Snapshot.SecondStun > 0 && core.Snapshot.SecondOptions == 0,
            "首击确认后开放续招并锁定受击方");
        StartComboStep(core, 1, 5);
        WaitComboLink(core, 1);
        StartComboStep(core, 1, 6);
        WaitComboLink(core, 2);
        Check(restored.TryRestoreCheckpoint(core.SaveCheckpoint()) && restored.Snapshot.Hash == core.Snapshot.Hash,
            "连招资格、命中数和硬直完整进入检查点");
        StartComboStep(core, 2, 2);
        WaitComboLink(core, 4);
        StartComboStep(core, 4, 4);
        Check(core.Snapshot.FirstY == 0 && core.Snapshot.SecondMark > 0, "掠羽在地面起手，鸦印尚未消耗");
        using var marked = new DuelCorePipe(id);
        Check(marked.TryRestoreCheckpoint(core.SaveCheckpoint()) && marked.Snapshot.SecondMark == core.Snapshot.SecondMark, "鸦印检查点恢复");
        WaitComboLink(core, 3);
        while (marked.Snapshot.Frame < core.Snapshot.Frame)
        {
            marked.Append(marked.Snapshot.Frame + 1, 0);
        }
        Check(core.Snapshot.FirstY == 0 && marked.Snapshot.Hash == core.Snapshot.Hash && core.Snapshot.SecondMark == 0,
            "地面斩击消耗鸦印，恢复分支的高度与伤害保持一致");
        Check(!core.Snapshot.CanTakeAction(true, 2), "同一个技能在同一连段内不能循环取消");
        StartComboStep(core, 3, 3);
        for (int i = 0; i < 7; i++)
        {
            core.Append(core.Snapshot.Frame + 1, 0);
        }
        Check(core.Snapshot.FirstCombo == 6 && core.Snapshot.SecondHealth == DuelConfig.Health - 97 - DuelConfig.RavenBonus,
            "普攻三段、两个技能和大招全部产生权威伤害");

        StartComboStep(restored, 4, 4);
        WaitComboLink(restored, 2);
        StartComboStep(restored, 2, 2);
        WaitComboLink(restored, 3);
        StartComboStep(restored, 3, 3);
        Check(restored.Snapshot.FirstCombo == 5, "恢复同一开招窗口后可选择技能二接技能一");
        for (int i = 0; i < DuelConfig.ActionHitFrame(3); i++)
        {
            restored.Append(restored.Snapshot.Frame + 1, 0);
        }
        Check(restored.Snapshot.FirstCombo == 6 && restored.Snapshot.SecondHealth == 203 && restored.Snapshot.SecondMark == 52,
            "逆序六连完成后保留 52 帧鸦印，生命恰好 203");

        using var whiff = new DuelCorePipe("duel-combo-whiff");
        StartComboStep(whiff, 1, 1);
        WaitComboLink(whiff, 1);
        Check(!whiff.Snapshot.CanTakeAction(true, 2), "空挥后只开放普攻接段");
        StartComboStep(whiff, 1, 5);
        WaitComboLink(whiff, 1);
        StartComboStep(whiff, 1, 6);
        for (int i = 0; i < DuelConfig.ActionHitFrame(6); i++)
        {
            whiff.Append(whiff.Snapshot.Frame + 1, 0);
        }
        Check(whiff.Snapshot.FirstCombo == 0 && whiff.Snapshot.SecondHealth == DuelConfig.Health &&
            !whiff.Snapshot.CanTakeAction(true, 1), "三段空挥保持零命中且不能提前重新起手");
        Console.WriteLine("DUEL_COMBO_PASS threeNormals, bothSkillOrders, ultimate, hitStun, threeWhiffs, checkpoint");
    }

    /// <summary>用 v11 核心跑两条旧六连和两条新派生，逐帧校对双席镜像、录像与检查点。</summary>
    private static void CheckCommandComboFrames()
    {
        Check(DuelConfig.CoreProtocol == 11 && DuelCorePipe.ValidInput(20) && DuelCorePipe.ValidInput(24) &&
            DuelCorePipe.ValidInput(20 | DuelCorePipe.Jump) && DuelCorePipe.ValidInput(24 | DuelCorePipe.Jump) &&
            !DuelCorePipe.ValidInput(28) && !DuelCorePipe.ValidInput(DuelInputStream.Skip) && !DuelCorePipe.ValidInput(3),
            "v11 六位字新增 5/6，请求 7、传输跳过标记和冲突方向仍非法");
        (string Id, int[] Starts, int[] Slots, int[] Actions, int[] Hits, int[] Damage, int Health, int Mark)[] routes =
        {
            (Id: "G01", Starts: new[] { 65, 69, 73, 78, 83, 89 }, Slots: new[] { 1, 1, 1, 2, 4, 3 },
                Actions: new[] { 1, 5, 6, 2, 4, 3 }, Hits: new[] { 68, 72, 77, 82, 88, 96 },
                Damage: new[] { 9, 10, 13, 15, 28, 32 }, Health: 193, Mark: 0),
            (Id: "G02", Starts: new[] { 65, 69, 73, 78, 84, 89 }, Slots: new[] { 1, 1, 1, 4, 2, 3 },
                Actions: new[] { 1, 5, 6, 4, 2, 3 }, Hits: new[] { 68, 72, 77, 83, 88, 96 },
                Damage: new[] { 9, 10, 13, 18, 15, 32 }, Health: 203, Mark: 52),
            (Id: "G03", Starts: new[] { 65, 69, 73, 77, 83, 88 }, Slots: new[] { 1, 1, 5, 4, 2, 3 },
                Actions: new[] { 1, 5, 7, 4, 2, 3 }, Hits: new[] { 68, 72, 76, 82, 87, 95 },
                Damage: new[] { 9, 10, 11, 18, 15, 32 }, Health: 205, Mark: 52),
            (Id: "G04", Starts: new[] { 65, 69, 73, 78, 83 }, Slots: new[] { 1, 1, 1, 6, 3 },
                Actions: new[] { 1, 5, 6, 8, 3 }, Hits: new[] { 68, 72, 77, 81, 90 },
                Damage: new[] { 9, 10, 13, 17, 32 }, Health: 219, Mark: 0)
        };
        foreach (var route in routes)
        {
            CheckCommandComboRoute(route.Id + "-black", true, route.Starts, route.Slots, route.Actions, route.Hits,
                route.Damage, route.Health, route.Mark);
            CheckCommandComboRoute(route.Id + "-white", false, route.Starts, route.Slots, route.Actions, route.Hits,
                route.Damage, route.Health, route.Mark);
        }
        Console.WriteLine("DUEL_COMMAND_V11_PASS G01-G04, both seats, exact hits, replay, five checkpoints");
    }

    /// <summary>逐步写合法输入。取消和防守方真实硬直均由核心确认，前一击命中只用于核算下一击间隔。</summary>
    private static void CheckCommandComboRoute(string id, bool black, int[] starts, int[] slots, int[] actions,
        int[] hits, int[] damage, int expectedHealth, int expectedMark)
    {
        using var core = new DuelCorePipe(id);
        var checkpoints = new[] { 77, 82, 83, 88, 89 };
        var log = new DuelReplayFrame[hits[^1]];
        var saved = new byte[checkpoints.Length][];
        int start = 0;
        int hit = 0;
        int nextCheckpoint = 0;
        int previousHit = 0;
        int previousStun = 0;
        for (int frame = 1; frame <= log.Length; frame++)
        {
            bool starting = start < starts.Length && frame == starts[start];
            int packed = frame <= 10 ? 2 | (1 << DuelCorePipe.InputBits) : 0;
            if (starting)
            {
                packed = slots[start] << (2 + (black ? 0 : DuelCorePipe.InputBits));
            }
            core.Append(frame, packed);
            DuelSnapshot snapshot = core.Snapshot;
            log[frame - 1] = new DuelReplayFrame(packed, snapshot);
            int action = black ? snapshot.FirstAction : snapshot.SecondAction;
            if (starting)
            {
                Check(action == actions[start] && (black ? snapshot.FirstAge : snapshot.SecondAge) == 0,
                    $"{id} 第 {frame} 帧由请求字进入预期动作");
                start++;
            }
            int impact = black ? snapshot.FirstHit : snapshot.SecondHit;
            if (hit < hits.Length && frame == hits[hit])
            {
                Check(action == actions[hit] && impact == damage[hit], $"{id} 第 {frame} 帧的命中与伤害");
                Check(hit == 0 || frame <= previousHit + previousStun, $"{id} 下次命中仍在对手真实硬直内");
                previousHit = frame;
                previousStun = black ? snapshot.SecondStun : snapshot.FirstStun;
                hit++;
            }
            else
            {
                Check(impact == 0, $"{id} 无额外命中");
            }
            if (nextCheckpoint < checkpoints.Length && frame == checkpoints[nextCheckpoint])
            {
                saved[nextCheckpoint++] = core.SaveCheckpoint();
            }
        }
        DuelSnapshot end = core.Snapshot;
        Check(start == starts.Length && hit == hits.Length && (black ? end.FirstCombo : end.SecondCombo) == hits.Length &&
            (black ? end.SecondHealth : end.FirstHealth) == expectedHealth &&
            (black ? end.SecondMark : end.FirstMark) == expectedMark, $"{id} 终帧伤害和印记");
        var replay = DuelReplay.Deserialize(new DuelReplay(id, log, DuelRole.Yaya, DuelRole.Yaya).Serialize());
        using var restored = new DuelCorePipe(id);
        replay.ReplayInto(restored);
        Check(restored.Snapshot.Hash == end.Hash, $"{id} 正常录像重演一致");
        for (int i = 0; i < saved.Length; i++)
        {
            Check(restored.TryRestoreCheckpoint(saved[i]) && restored.Snapshot.Frame == checkpoints[i],
                $"{id} 从第 {checkpoints[i]} 帧恢复");
            replay.ReplayInto(restored);
            Check(restored.Snapshot.Hash == end.Hash, $"{id} 恢复后逐帧指纹和两席命中一致");
        }
    }

    /// <summary>用原生实际二段踢的快照验证网络邮箱、早按、悬空或空挥清理、预测与回执。</summary>
    private static void CheckBranchMailbox()
    {
        const int sinkKick = DuelCorePipe.SinkKickRequest << 2;
        const int risingFeather = DuelCorePipe.RisingFeatherRequest << 2;
        using (var airborne = new DuelCorePipe("duel-v11-jump"))
        {
            airborne.Append(1, sinkKick);
            Check(airborne.Snapshot.FirstAction == 0 && !airborne.Snapshot.CanTakeAction(true, DuelCorePipe.SinkKickRequest),
                "中立沉踢可以经过线路但不能起手");
            airborne.Append(2, risingFeather | DuelCorePipe.Jump);
            Check(airborne.Snapshot.FirstY > 0 && airborne.Snapshot.FirstAction == 0,
                "挑羽与跳跃同字时仅执行合法起跳");
            airborne.Append(3, risingFeather);
            Check(airborne.Snapshot.FirstAction == 0 &&
                !airborne.Snapshot.CanTakeAction(true, DuelCorePipe.RisingFeatherRequest), "空中不能启动挑羽");
        }

        foreach (bool hits in new[] { true, false })
        {
            string id = hits ? "duel-v11-mailbox-hit" : "duel-v11-mailbox-whiff";
            using var authority = new DuelAuthority(id);
            using var replica = new DuelCorePipe(id);
            using var prediction = new DuelPrediction(id, black: true);
            ReadyBoth(authority);
            var sender = new DuelInputStream();
            var packet = new DuelRequest { operation = DuelAuthority.Input, fingerprint = DuelAuthority.NetworkFingerprint };
            var sent = new List<int>();
            for (int frame = 1; frame <= 73; frame++)
            {
                long now = frame * DuelConfig.FrameMs;
                bool approach = hits && frame <= 10;
                int buttons = frame == 65 || frame == 69 || (frame == 72 && !hits) ? 4 : frame == 70 ? sinkKick : 0;
                if (buttons != 0)
                {
                    sender.Push(buttons, now - 1);
                    sent.Add(buttons);
                }
                // 带方向戳和重发记录经过真正的有序邮箱。副本按实际六位字重演。
                packet.afterFrame = replica.Snapshot.Frame;
                int own = sender.Peek(now - 1) | (approach ? 2 : 0);
                sender.PrepareLive(packet, own, now - 1);
                var receipt = authority.Exchange(1, packet, now - 1);
                Check(receipt.error.Length == 0, "真实权威接纳 v11 按钮与方向戳");
                if (sender.Commit(packet.inputFrame, own & ~3, now - 1))
                {
                    prediction.RecordSent(packet.inputFrame, own & ~3);
                }
                if (approach)
                {
                    Exchange(authority, 2, DuelAuthority.Input, now - 1, authority.Frame, frame, 1);
                }
                authority.AdvanceNetwork(now);
                DuelReply reply = Exchange(authority, 1, DuelAuthority.Read, now, replica.Snapshot.Frame);
                Apply(replica, prediction, reply);
                sender.Confirm(reply.inputAckSequence, now);
                sender.ObserveReceipt(reply.receivedSequence);
                Check(replica.Snapshot.Hash == authority.Snapshot.Hash && reply.frames.Length == 1,
                    "每个实际封口帧和预测锚点同号确认");
                if (frame is 70 or 71)
                {
                    Check(reply.pendingActionSequence == 3 && reply.pendingActionUntil == 73 && prediction.PendingCount == 1,
                        "沉踢等待真实二段命中，回执保留原始截止帧");
                }
                if (frame == 72 && hits)
                {
                    Check(replica.Snapshot.FirstHit == 10 && replica.Snapshot.CanTakeAction(true, DuelCorePipe.SinkKickRequest),
                        "原生二段踢命中后开放沉踢请求");
                    Check(prediction.TrySample(0, 0, out _) && prediction.PreviewAction == DuelCorePipe.SinkKickAction,
                        "预测用相同邮箱规则在下一帧启动沉踢");
                }
                if (frame == 73)
                {
                    Check(reply.pendingActionSequence == 0 && prediction.PendingCount == 0 &&
                        DuelCorePipe.ReadActionInput(reply.frames[0]) == (hits ? DuelCorePipe.SinkKickRequest : 1) &&
                        replica.Snapshot.FirstAction == (hits ? DuelCorePipe.SinkKickAction : 6),
                        "命中直接派生沉踢，空挥清掉队首并接纳下一次普攻");
                }
            }
            Check(sent.Count == (hits ? 3 : 4), "短路线向权威提交的按钮次数正确");
        }
        DuelInputMailbox box = default;
        box.Stage(1, risingFeather | DuelCorePipe.Jump, 3);
        var ready = new DuelSnapshot { Frame = 3, FirstHealth = 300, FirstOptions = DuelConfig.GroundedNeutralOptions };
        Check(box.Take(ready, true) == DuelCorePipe.Jump && box.ActionSequence == 0 && box.Take(ready, true) == 0,
            "跳跃与新招同字在邮箱只消费一次，绝不延后发动");
    }

    /// <summary>见证 v10 录像保持原格式且命中明确拒绝，旧指纹不能让权威推进请求或留下已接纳序号。</summary>
    private static void CheckDuelVersionBoundary()
    {
        const int previousRules = 472509436;
        int previousNetwork = previousRules ^ 0x78000000 ^ DuelConfig.PickDurationMs;
        using var authority = new DuelAuthority("duel-v11-upgrade");
        ReadyBoth(authority);
        var denied = authority.Exchange(1, new DuelRequest
        {
            operation = DuelAuthority.Input, fingerprint = previousNetwork, inputFrame = 1, input = 24
        }, 1);
        Check(denied.error.Length != 0 && authority.Frame == 0, "旧网络指纹无权接管新版本权威");
        authority.AdvanceNetwork(50);
        var receipt = Exchange(authority, 1, DuelAuthority.Read, 50);
        Check(receipt.inputAckSequence == 0 && receipt.frames[0] == 0, "拒绝输入未推进已接管序号");

        byte[] original = authority.CaptureReplay().Serialize();
        byte[] old = (byte[])original.Clone();
        // 保留正确的 FNV 摘要，精确验证历史版本头触发的不兼容错误。
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(old.AsSpan(8, 4), 10);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(old.AsSpan(12, 4), previousRules);
        uint checksum = 2166136261U;
        for (int i = 0; i < old.Length - 4; i++)
        {
            checksum = unchecked((checksum ^ old[i]) * 16777619U);
        }
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(old.AsSpan(old.Length - 4), checksum);
        try
        {
            DuelReplay.Deserialize(old);
            throw new InvalidOperationException("旧版录像不应当进入现行核心。");
        }
        catch (DuelReplayRulesMismatchException error)
        {
            Check(error.Message.Contains("v10", StringComparison.Ordinal) && error.Message.Contains("v11", StringComparison.Ordinal),
                "完整旧档给出源版本和本机版本");
        }
        Check(DuelReplay.Deserialize(original).FrameCount == 1, "相同格式的 v11 录像正常载入");
    }

    // 以实战的原生权威和完整输入路径跑到终局，验证机器人出招、终局一致和回放材料。
    private static void CheckComputerCombo()
    {
        const string id = "computer-combo";
        using var authority = new DuelAuthority(id, networked: false);
        using var replica = new DuelCorePipe(id);
        var computer = new DuelComputerBrain();
        Check(!authority.TrySealLocalFrame(0, 0, 0, out _), "本地双输入仍需双 Ready");
        ReadyBoth(authority, networked: false);
        Check(authority.Snapshot.FirstHealth == 300 && authority.Snapshot.SecondHealth == 300, "原生和 HUD 双方初始生命均为 300");
        var actions = new List<int>();
        for (int frame = 1; frame <= 700 && authority.Snapshot.Result == 0; frame++)
        {
            int input = computer.Choose(authority.Snapshot, yaya: true);
            Check(input == computer.Choose(authority.Snapshot, yaya: true), "同帧读取不会重复推进电脑连招");
            Check(authority.TrySealLocalFrame(0, input, frame * DuelConfig.FrameMs, out int packed), "双方输入一次封口");
            replica.Append(frame, packed);
            DuelSnapshot result = authority.Snapshot;
            Check(result.Hash == replica.Snapshot.Hash, "相同完整帧得到相同权威指纹");
            if (result.SecondAction != 0 && result.SecondAge == 0)
            {
                actions.Add(result.SecondAction);
            }
        }
        Check(actions.Count > 7 && actions[0] == 1 && actions[1] == 5 && actions[2] == 2 && actions[3] == 3 &&
            actions.Contains(4) && actions.Contains(DuelCorePipe.SinkKickAction) && actions.Contains(DuelCorePipe.RisingFeatherAction),
            "电脑保留前两轮旧连招，后续也经真实授权起手沉踢与挑羽");
        Check(authority.Snapshot.Result == 2 && authority.Snapshot.FirstHealth == 0, "300 生命的人机局仍能正常终局");
        Check(!authority.TrySealLocalFrame(0, 0, (authority.Frame + 1) * DuelConfig.FrameMs, out _), "终局之后停止封帧");
        Console.WriteLine("COMPUTER_DUEL " + authority.Frame + " frames, actions " + string.Join(",", actions));
    }

    // 同样的空输入、帧数和原生线程，比较本机整帧与逐席交换的托管分配，不涉及渲染。
    private static void CheckLocalFrameAllocations()
    {
        const int frames = 400;
        MeasureLocalFrames(8, direct: false);
        MeasureLocalFrames(8, direct: true);
        var legacy = MeasureLocalFrames(frames, direct: false);
        var direct = MeasureLocalFrames(frames, direct: true);
        Check(direct.hash == legacy.hash && direct.bytes < legacy.bytes, "本机整帧减少分配且原生结果一致");
        Console.WriteLine($"DUEL_ALLOC {frames} frames, seat exchanges {legacy.bytes} B, full frames {direct.bytes} B");
    }

    private static (int hash, long bytes) MeasureLocalFrames(int frames, bool direct)
    {
        using var authority = new DuelAuthority("local-allocation", networked: false);
        ReadyBoth(authority, networked: false);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 1; frame <= frames; frame++)
        {
            long now = frame * DuelConfig.FrameMs;
            if (direct)
            {
                Check(authority.TrySealLocalFrame(0, 0, now, out _), "本机直交按固定节拍封帧");
            }
            else
            {
                authority.Exchange(2, new DuelRequest
                {
                    operation = DuelAuthority.Input, fingerprint = DuelConfig.Fingerprint, afterFrame = frame - 1, inputFrame = frame
                }, now);
                authority.Exchange(1, new DuelRequest
                {
                    operation = DuelAuthority.Input, fingerprint = DuelConfig.Fingerprint, afterFrame = frame - 1, inputFrame = frame
                }, now);
                Check(authority.Frame == frame, "逐席交换按同一节拍封帧");
            }
        }
        return (authority.Snapshot.Hash, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // 送一个正式动作槽。普攻二三段由原生解析产生，测试不注入内部动作号。
    private static void StartComboStep(DuelCorePipe core, int slot, int expected)
    {
        core.Append(core.Snapshot.Frame + 1, slot << 2);
        Check(core.Snapshot.FirstAction == expected && core.Snapshot.FirstAge == 0, "原生接受正确的后继动作");
    }

    // 只走有界空帧，等原生开放该输入槽，跨过完整恢复仍未连上则失败。
    private static void WaitComboLink(DuelCorePipe core, int slot)
    {
        int action = core.Snapshot.FirstAction;
        int duration = DuelConfig.ActionDuration(action);
        for (int waited = 0; waited < duration && !core.Snapshot.CanTakeAction(true, slot); waited++)
        {
            core.Append(core.Snapshot.Frame + 1, 0);
        }
        Check(core.Snapshot.FirstAction == action && core.Snapshot.FirstAge < duration &&
            core.Snapshot.CanTakeAction(true, slot), "后继槽在当前动作恢复完之前开放");
    }

    // 复用服务的顺序：先执行完整连续历史，再提交与当前快照同号的回执。
    private static void Apply(DuelCorePipe replica, DuelPrediction prediction, DuelReply reply)
    {
        for (int i = 0; i < reply.frames.Length; i++)
        {
            replica.Append(reply.afterFrame + i + 1, reply.frames[i]);
        }
        prediction.Rebase(replica, reply, reply.frames.Length > 0 ? reply.frames[^1] : 0);
    }

    // 先确认旧角色无法锁席，再走双鸦鸦的正式确认、加载和就绪协议。
    private static void ReadyBoth(DuelAuthority authority, bool networked = true)
    {
        Exchange(authority, 1, DuelAuthority.PrepVisible, 0, networked: networked);
        Exchange(authority, 2, DuelAuthority.PrepVisible, 0, networked: networked);
        DuelReply retiredRole = Exchange(authority, 1, DuelAuthority.PrepLock, 0, packed: (int)DuelRole.Ember, networked: networked);
        Check(retiredRole.preparation is { phase: DuelPrepPhase.Choosing, locked: 0, black: DuelRole.Yaya, white: DuelRole.Yaya },
            "旧角色编号不能改变默认阵容或锁定席位");
        Exchange(authority, 1, DuelAuthority.PrepLock, 0, packed: (int)DuelRole.Yaya, networked: networked);
        Exchange(authority, 2, DuelAuthority.PrepLock, 0, packed: (int)DuelRole.Yaya, networked: networked);
        Exchange(authority, 1, DuelAuthority.PrepLoad, 0, packed: 100, networked: networked);
        Exchange(authority, 2, DuelAuthority.PrepLoad, 0, packed: 100, networked: networked);
        Exchange(authority, 1, DuelAuthority.Ready, 0, networked: networked);
        Check(Exchange(authority, 2, DuelAuthority.Ready, 0, networked: networked).readyMask == 3,
            "两席经选角和加载后均已就绪");
    }

    // 用同一套正式协议构造请求，时间为测试指定的单调毫秒，不依赖电脑调度。
    private static DuelReply Exchange(DuelAuthority authority, int side, int operation, long now, int after = 0, int sequence = 0, int packed = 0, bool networked = true)
    {
        DuelReply reply = authority.Exchange(side, new DuelRequest
        {
            operation = operation, fingerprint = networked ? DuelAuthority.NetworkFingerprint : DuelConfig.Fingerprint,
            afterFrame = after, inputFrame = sequence, input = packed
        }, now);
        Check(string.IsNullOrEmpty(reply.error), "权威拒绝了验收请求：" + reply.error);
        return reply;
    }

    // 只验证端到端认证、重复拒绝和乱序边界，不需要实际网络。
    private static void CheckDatagram()
    {
        string grant = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(40));
        using var client = new DuelWire(grant, false);
        using var server = new DuelWire(grant, true);
        var first = client.Seal(2, new[] { 41, 42 });
        var second = client.Seal(2, new[] { 43 });
        Span<int> words = stackalloc int[32];
        Check(server.Open(second, second.Length, words, out byte kind, out int count) &&
            count == 1 && kind == 2 && words[0] == 43 && server.Holes == 1, "后到的序号必须能先入窗");
        Check(server.Open(first, first.Length, words, out _, out _) && !server.Newest && server.Holes == 0 &&
            !server.Open(first, first.Length, words, out _, out _), "乱序补洞且不能重放");
        var damaged = client.Seal(2, new[] { 5 });
        damaged[16] ^= 1;
        Check(!server.Open(damaged, damaged.Length, words, out _, out _) &&
            !client.Open(second, second.Length, words, out _, out _), "损坏与方向错误必须拒绝");
        var window = new DuelFrameWindow();
        window.Offer(new DuelReply { afterFrame = 1, frames = new[] { 0, 0 } }, 0, Array.Empty<DuelReplayFrame>());
        Check(window.SelectiveMask == 6 && window.ContiguousThrough == 0, "位图不能越过缺失的首帧");
        Console.WriteLine("DUEL_DATAGRAM_PASS reorder, duplicate, damaged, direction, selectiveAck");
    }

    // 连续方向有自己的确认时间线；精简回包不放行逻辑，推送中断必须能用原读取补回。
    private static void CheckAdaptiveMotion()
    {
        const string id = "motion-receipt";
        using var authority = new DuelAuthority(id);
        using var core = new DuelCorePipe(id);
        using var prediction = new DuelPrediction(id, true);
        ReadyBoth(authority);
        var stream = new DuelInputStream();
        for (int i = 1; i <= 6; i++)
        {
            var request = new DuelRequest { operation = DuelAuthority.Input, fingerprint = DuelAuthority.NetworkFingerprint,
                pushHealthy = true, afterFrame = 0 };
            stream.PrepareLive(request, i % 3, i * 50 - 5);
            prediction.RecordDirection(request.motionStamp);
            var ack = authority.Exchange(1, request, i * 50 - 5);
            Check(string.IsNullOrEmpty(ack.error) && ack.frames.Length == 0 && ack.inputAckFrame == 0, "轻回包错误放行");
            authority.AdvanceNetwork(i * 50);
            var tail = authority.PushTail(0, true);
            Check(tail.frames.Length == 1 && tail.motionFrame == i && tail.motionStamp == request.motionStamp,
                "方向应用帧或序号不一致");
            Apply(core, prediction, tail);
            Check(prediction.DirectionAck == i && prediction.DirectionCount == 0 && core.Snapshot.Hash == authority.Snapshot.Hash,
                "方向历史未按已执行帧裁剪");
        }
        var history = Exchange(authority, 1, DuelAuthority.Read, 310);
        Check(history.frames.Length == 6 && authority.PushTail(0).frames.Length == 3, "推送退化后的历史不可补齐");
        for (int i = 7; i <= 80; i++)
        {
            prediction.RecordDirection(i << 2);
        }
        Check(prediction.DirectionCount == 64, "方向时间线未受限");
        prediction.ConfirmDirection(new DuelReply { motionStamp = 70 << 2, motionFrame = 7 }, 6);
        Check(prediction.DirectionAck == 6, "未来回执裁剪了当前方向");
        prediction.Suspend();
        Check(prediction.DirectionCount == 0 && prediction.DirectionAck == 0, "失焦未清除预测时间线");
        Console.WriteLine("DUEL_MOTION_PASS thin, fallback, frameAck, boundedHistory, suspend");
    }

    // 预测可以立刻给出起手，不能在权威确认以前改动对手血量或本机动作。
    private static void CheckLocalStartup()
    {
        const string id = "weak-preview";
        using var authority = new DuelAuthority(id);
        using var core = new DuelCorePipe(id);
        using var prediction = new DuelPrediction(id, true);
        ReadyBoth(authority);
        authority.AdvanceNetwork(50);
        Apply(core, prediction, authority.PushTail(0));
        int hash = core.Snapshot.Hash;
        prediction.SetLead(10);
        Check(prediction.TrySample(4, 0, out _) && prediction.PreviewAction == 1 &&
            core.Snapshot.FirstAction == 0 && core.Snapshot.Hash == hash, "起手预演污染权威状态");
        prediction.TrySample(0, 1, out _);
        Check(prediction.Exhausted && core.Snapshot.Hash == hash, "停止收包时不能无限预测");
        prediction.PauseMotion();
        Check(!prediction.TrySample(0, 0, out _), "停机后仍在显示过期预测");
    }

    // 末包单独到达时必须能重建两个半窗，满窗松手不等待按钮确认。
    private static void CheckWideButtons()
    {
        var sender = new DuelInputStream();
        var receiver = new DuelOrderedInputs();
        var box = new DuelInputMailbox();
        var request = new DuelRequest();
        for (int i = 0; i < 16; i++)
        {
            sender.Push(DuelCorePipe.Jump, i);
            sender.PrepareLive(request, DuelCorePipe.Jump | 2, i);
            Check(sender.Commit(request.inputFrame, DuelCorePipe.Jump, i), "按钮入窗失败");
        }
        var stop = new DuelRequest();
        sender.Push(4, 17);
        sender.PrepareLive(stop, 4, 17);
        Check(receiver.Accept(ref box, stop, 0) && receiver.Accept(ref box, request, 0) &&
            receiver.Received == 16 && sender.Count == 1 && sender.FullCount == 1, "满窗冗余或方向乱序错误");
        for (int i = 0; i < 16; i++)
        {
            int word = receiver.Take(ref box, new DuelSnapshot { Frame = i }, true);
            Check(word == DuelCorePipe.Jump && box.Sequence == i + 1, "按钮重复、漏序或方向回退");
        }
        Check(receiver.Take(ref box, new DuelSnapshot { Frame = 16 }, true) == 0, "重复包多执行一次跳跃");
        sender.ObserveReceipt(16);
        sender.PrepareLive(stop, sender.Peek(799), 799);
        Check(stop.buttonsA == 1 && stop.buttonsB == 1 && sender.Pending == 16 &&
            receiver.Accept(ref box, stop, 17), "已接收只停冗余，不能替代封帧确认");
        sender.Confirm(16, 800);
        sender.PrepareLive(stop, sender.Peek(800), 800);
        Check(stop.inputFrame == 17 && sender.Commit(17, 4, 800), "满窗后的操作未释放");
    }

    // 可复现的虚拟时钟按双向延迟投递生产请求、回包与主动帧。断网期间服务端继续封帧。
    private static void CheckWeakNetwork(int rtt, int jitter, int loss, int outage)
    {
        string id = $"weak-{rtt}-{outage}";
        using var authority = new DuelAuthority(id);
        ReadyBoth(authority);
        using var black = new DuelCorePipe(id);
        using var white = new DuelCorePipe(id);
        using var first = new DuelPrediction(id, true);
        using var second = new DuelPrediction(id, false);
        var cores = new[] { black, white };
        var predictions = new[] { first, second };
        var inputs = new[] { new DuelInputStream(), new DuelInputStream() };
        var windows = new[] { new DuelFrameWindow(), new DuelFrameWindow() };
        var logs = new[] { new List<DuelReplayFrame>(), new List<DuelReplayFrame>() };
        var hashes = new List<int> { authority.Snapshot.Hash };
        var jumpCounts = new int[2];
        var up = new PriorityQueue<(int Seat, DuelRequest Packet), int>();
        var down = new PriorityQueue<(int Seat, DuelReply Packet), int>();
        var rng = new Random(rtt + outage);
        int now = 0;
        // 两个方向分别抽样，丢包不会为权威端伪造空输入。
        int Arrival()
        {
            return now + Math.Max(1, rtt / 2 + rng.Next(-jitter, jitter + 1));
        }
        // 同一批次偶尔重复投递，覆盖旧回执迟到。
        void Deliver(int seat, DuelReply packet)
        {
            if (now < 2000 + outage && now >= 2000 || rng.Next(100) < loss)
            {
                return;
            }
            down.Enqueue((seat, packet), Arrival());
            if (rng.Next(10) == 0)
            {
                down.Enqueue((seat, packet), Arrival() + 80);
            }
        }
        // 只按连续帧消费，每次提交立即与同号权威 Hash 比较。
        void Consume(int seat, DuelReply packet)
        {
            inputs[seat].ObserveReceipt(packet.receivedSequence);
            var log = logs[seat];
            var window = windows[seat];
            var core = cores[seat];
            window.Offer(packet, log.Count, log);
            while (window.TryPeek(log.Count, out int packed))
            {
                core.Append(log.Count + 1, packed);
                log.Add(new DuelReplayFrame(packed, core.Snapshot));
                if (((packed >> (seat * DuelCorePipe.InputBits)) & DuelCorePipe.Jump) != 0)
                {
                    jumpCounts[seat]++;
                }
                Check(core.Snapshot.Hash == hashes[log.Count], $"{id} 席位{seat} 第{log.Count}帧分歧");
                var receipt = window.Commit(log.Count);
                if (receipt != null && receipt.inputAckFrame == log.Count)
                {
                    inputs[seat].Confirm(receipt.inputAckSequence, now);
                    predictions[seat].Rebase(core, receipt, packed);
                }
            }
        }
        for (now = 0; now <= 12000; now += 5)
        {
            bool offline = now >= 2000 && now < 2000 + outage;
            if (now % 50 == 0 && now < 10000)
            {
                for (int seat = 0; seat < 2; seat++)
                {
                    var sender = inputs[seat];
                    if (now < 8000 && now % 400 == seat * 50)
                    {
                        sender.Push(now % 800 < 100 ? DuelCorePipe.Jump : 4, now);
                    }
                    var request = new DuelRequest { operation = DuelAuthority.Input,
                        fingerprint = DuelAuthority.NetworkFingerprint, afterFrame = logs[seat].Count };
                    int button = sender.Peek(now);
                    int direction = (now / 500 + seat) % 3;
                    sender.PrepareLive(request, button | direction, now);
                    if (sender.Commit(request.inputFrame, button, now))
                    {
                        predictions[seat].RecordSent(request.inputFrame, button);
                    }
                    if (!offline && rng.Next(100) >= loss)
                    {
                        up.Enqueue((seat, request), Arrival());
                    }
                    predictions[seat].SetLead(Math.Clamp(rtt / 50 + 1, 3, 10));
                    predictions[seat].TrySample(direction, .05f, out _);
                }
            }
            while (up.TryPeek(out _, out int arrival) && arrival <= now)
            {
                var item = up.Dequeue();
                if (!offline)
                {
                    var reply = authority.Exchange(item.Seat + 1, item.Packet, now);
                    Check(string.IsNullOrEmpty(reply.error), id + reply.error);
                    Deliver(item.Seat, reply);
                }
            }
            if (now > 0 && now <= 10500 && now % 50 == 0)
            {
                authority.AdvanceNetwork(now);
                Check(authority.Frame == hashes.Count, "服务端封帧停滞");
                hashes.Add(authority.Snapshot.Hash);
                Deliver(0, authority.PushTail(0));
                Deliver(1, authority.PushTail(1));
            }
            while (down.TryPeek(out _, out int due) && due <= now)
            {
                var item = down.Dequeue();
                if (!offline)
                {
                    Consume(item.Seat, item.Packet);
                }
            }
        }
        for (int seat = 0; seat < 2; seat++)
        {
            // 每席发送十次跳跃。断网时过期允许跳过，但绝不能因重复包多跳。
            Check(jumpCounts[seat] <= 10 && (outage != 0 || jumpCounts[seat] == 10), "跳跃漏发或重复执行");
            Check(logs[seat].Count >= 190 && inputs[seat].Pending == 0, "正常网络恢复后仍有积压");
            Consume(seat, Exchange(authority, seat + 1, DuelAuthority.Read, now, logs[seat].Count));
            Check(logs[seat].Count == authority.Frame && cores[seat].Snapshot.Hash == authority.Snapshot.Hash, "最终补洞失败");
        }
        Console.WriteLine($"DUEL_WEAK_PASS RTT={rtt} jitter={jitter} loss={loss}% outage={outage} frames={authority.Frame}");
    }

    // 失败保留具体契约说明，方便从首个错误回溯到对应的时间与帧号。
    private static void Check(bool condition, string detail)
    {
        if (!condition)
        {
            throw new InvalidOperationException(detail);
        }
    }
}
