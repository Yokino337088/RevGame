using System;
using System.Collections.Generic;
using RevGame.Pvp.Duel;

// Windows 离线回归。使用真实权威、回放副本和预测沙盒，显式调度延迟输入与补帧，便于复现每一步。
internal static class Program
{
    // 整帧确认前后的位移差、隐藏状态恢复与回执边界都要通过，任意失败使进程非零退出。
    private static void Main()
    {
        CheckReceiveWindow();
        CheckImmediateDisplay();
        CheckLateJumpAndRollback();
        CheckPendingAttackReceipt();
        CheckLongCatchUpAndReconnect();
        CheckJournalOverflow();
        CheckComboBranches();
        CheckComputerCombo();
        CheckLocalCadence();
        CheckLocalFrameAllocations();
        Console.WriteLine("DUEL_PREDICTION_PASS receiveWindow, immediateDisplay, lateJump, rollback, anchorHash, bufferedAttack, duplicate, catchUp, staleAnchor, reconnect, journalOverflow, blackAndWhite, computerCombo");
    }

    /// <summary>故意把同一权威的两批历史倒序送达。补洞后直接执行，逐轮跨过取模边界并对账。</summary>
    private static void CheckReceiveWindow()
    {
        const string id = "duel-window";
        using var authority = new DuelAuthority(id);
        using var replica = new DuelCorePipe(id);
        ReadyBoth(authority);
        var window = new DuelFrameWindow();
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
            Check(window.Offer(gap, start, history), "补洞包必须能进入原窗口");
            DuelReply tail = null;
            while (window.TryPeek(replica.Snapshot.Frame, out int packed))
            {
                replica.Append(replica.Snapshot.Frame + 1, packed);
                history.Add(new DuelReplayFrame(packed, replica.Snapshot));
                tail = window.Commit(replica.Snapshot.Frame);
            }
            Check(history.Count == authority.Frame && replica.Snapshot.Hash == authority.Snapshot.Hash &&
                tail?.inputAckFrame == authority.Frame && tail.inputAckSequence == round + 1, "补齐后一次追到权威末帧并取回对应回执");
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
        const int queued = 30;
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
        Check(core.Snapshot.FirstY > 0, "技能二从地面起手后进入原生空中状态");
        using var airborne = new DuelCorePipe(id);
        Check(airborne.TryRestoreCheckpoint(core.SaveCheckpoint()), "坠枪起手可从空中检查点恢复");
        WaitComboLink(core, 3);
        while (airborne.Snapshot.Frame < core.Snapshot.Frame)
        {
            airborne.Append(airborne.Snapshot.Frame + 1, 0);
        }
        Check(core.Snapshot.FirstY == 0 && airborne.Snapshot.Hash == core.Snapshot.Hash,
            "同一命中帧落地，恢复分支的高度与伤害保持一致");
        Check(!core.Snapshot.CanTakeAction(true, 2), "同一个技能在同一连段内不能循环取消");
        StartComboStep(core, 3, 3);
        for (int i = 0; i < 7; i++)
        {
            core.Append(core.Snapshot.Frame + 1, 0);
        }
        Check(core.Snapshot.FirstCombo == 6 && core.Snapshot.SecondHealth == DuelConfig.Health - 97,
            "普攻三段、两个技能和大招全部产生权威伤害");

        StartComboStep(restored, 4, 4);
        WaitComboLink(restored, 2);
        StartComboStep(restored, 2, 2);
        WaitComboLink(restored, 3);
        StartComboStep(restored, 3, 3);
        Check(restored.Snapshot.FirstCombo == 5, "恢复同一开招窗口后可选择技能二接技能一");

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
            actions.Contains(4), "电脑确认普攻两段、技能一、大招，并在后续连招用到技能二");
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

    // 失败保留具体契约说明，方便从首个错误回溯到对应的时间与帧号。
    private static void Check(bool condition, string detail)
    {
        if (!condition)
        {
            throw new InvalidOperationException(detail);
        }
    }
}
