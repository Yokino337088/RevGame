using System;
using System.Linq;
using System.Reflection;
using RevGame.Pvp;
using RevGame.Pvp.Duel;

/// <summary>用固定毫秒和真实服务封帧验证技巧输入。Unity 触点入口另由隔离 GM 验收。</summary>
internal static class DuelCommandChecks
{
    // 只在离线夹具控制本地时钟、封帧重试与隔离权威，不增加生产注入接口。
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>CI 的服务入口执行全套方向向量、消费边界及真实本机封帧。</summary>
    internal static void Run()
    {
        for (int number = 1; number <= 26; number++)
        {
            string id = $"A{number:00}";
            Require(DuelCommandVectors.TryRun(id, out string expected, out string actual) && actual == expected,
                $"{id} 预期 {expected}，实际 {actual}");
        }
        for (int number = 1; number <= 10; number++)
        {
            string id = $"B{number:00}";
            Require(DuelCommandVectors.TryRun(id, out string expected, out string actual) && actual == expected,
                $"{id} 预期 {expected}，实际 {actual}");
        }
        CheckDirections();
        CheckLocalQueue();
        CheckInputStream();
        CheckServiceLatch();
        Console.WriteLine("DUEL_COMMAND_PASS A01-A26, B01-B10, quantization, device ownership, repeat, queue, v11 transport, local service");
    }

    /// <summary>验证真实扇区边界、键盘冲突、事件重投和独立来源不会组成半串。</summary>
    private static void CheckDirections()
    {
        Require(DuelMotionRecognizer.Quantize(0, -299, 5) == 5 && DuelMotionRecognizer.Quantize(0, -300, 5) == 2, "进入死区包含等号");
        Require(DuelMotionRecognizer.Quantize(173, -173, 3) == 3 && DuelMotionRecognizer.Quantize(0, -180, 3) == 5,
            "回中死区与方向保持");
        Require(DuelMotionRecognizer.Quantize(1000, -414, 5) == 6 && DuelMotionRecognizer.Quantize(1000, -415, 5) == 3,
            "整数扇区边界");
        var motion = new DuelMotionRecognizer();
        var opponent = new DuelMotionRecognizer();
        Feed(motion, 0, 2);
        Feed(motion, 20, 3, DuelInputSource.Keyboard);
        Feed(motion, 40, 6, DuelInputSource.Keyboard);
        Require(Press(motion, 50).Slot == DuelRequestSlot.Jab, "两设备的半串不能连接");
        Feed(motion, 50, 5);
        Feed(motion, 51, 2);
        Feed(motion, 52, 3);
        Feed(opponent, 53, 6);
        Require(Press(opponent, 60).Slot == DuelRequestSlot.Jab, "两席的半串不能连接");
        // 键盘归中不会夺取仍在进行的触摸方向串，触摸再进入前方才能完成自己的手势。
        Feed(motion, 61, 5, DuelInputSource.Keyboard);
        Feed(motion, 62, 6);
        DuelResolvedPress first = Press(motion, 63);
        Require(first.Slot == DuelRequestSlot.Raven && !motion.ResolvePress(DuelInputSource.Touch, DuelPhysicalButton.Jab,
            false, first.Sequence, 0, out _) && Press(motion, 63).Slot == DuelRequestSlot.Jab,
            "重复采集号被拒绝，同毫秒独立按下有效");

        Feed(motion, 65, 2);
        Feed(motion, 70, 3);
        Feed(motion, 75, 6);
        Require(!Feed(motion, 175, 6) && Press(motion, 176).Slot == DuelRequestSlot.Jab, "持续保持不刷新尾键");
        Feed(motion, 180, 2);
        Feed(motion, 190, 3);
        Feed(motion, 200, 6);
        Require(motion.Synchronize(1, 1, 199) == DuelCommandReason.ClockReset && Press(motion, 201).Slot == DuelRequestSlot.Jab,
            "单调时钟回退切断旧序列");

        motion.Reset(release: true);
        for (int i = 0; i < 61; i++)
        {
            Feed(motion, 300 + i, i % 2 == 0 ? 4 : 6);
        }
        Feed(motion, 361, 2);
        Feed(motion, 362, 3);
        Feed(motion, 363, 6);
        Require(motion.Overwritten == 32 && Press(motion, 364).Slot == DuelRequestSlot.Raven, "回卷时覆盖最老记录，最新尾串仍有效");

        Feed(motion, 390, 2, DuelInputSource.Keyboard);
        Feed(motion, 400, 3, DuelInputSource.Keyboard);
        Feed(motion, 405, 6, DuelInputSource.Keyboard);
        motion.FeedDirection(DuelInputSource.Keyboard, 0, 0, true, 0, out _, out DuelCommandReason reason);
        Require(reason == DuelCommandReason.OpposedKeys && Press(motion, 410).Slot == DuelRequestSlot.Jab, "相反键方向分隔");

        Feed(motion, 420, 2);
        Feed(motion, 430, 3);
        Feed(motion, 440, 6);
        DuelResolvedPress jump = Press(motion, 445, jump: true);
        Require(jump.Jump && jump.Slot == DuelRequestSlot.Jab && jump.Rule == DuelMotionRule.Direct &&
            ((int)jump.Slot << 2 | DuelCorePipe.Jump) == 36, "同批跳攻交直按加跳位");

        Feed(motion, 450, 2);
        Feed(motion, 465, 3);
        Feed(motion, 475, 6);
        motion.Synchronize(2, 1, 476);
        Require(!DuelCommandVectors.FeedWorld(motion, DuelInputSource.Touch, 6) &&
            motion.ResolvePress(DuelInputSource.Touch, DuelPhysicalButton.Jab, false, motion.NextSequence(), 0, out var interrupted) &&
            interrupted.Slot == DuelRequestSlot.Jab, "换代后继续保持的方向不能伪造新样本");

        // 专用绕回必须在第一圈末尾至第二圈起始合计 130 毫秒内。
        motion.Synchronize(1, 1, 480);
        Feed(motion, 480, 2);
        Feed(motion, 500, 3);
        Feed(motion, 520, 6);
        Feed(motion, 581, 3);
        Feed(motion, 651, 2);
        Feed(motion, 671, 3);
        Feed(motion, 691, 6);
        Require(Press(motion, 711).Slot == DuelRequestSlot.Raven, "允许的绕回超时只保留合法短尾串");
    }

    /// <summary>检查包容截止帧、拒绝最新与队首阻塞。相同请求槽按各自边沿占用两格。</summary>
    private static void CheckLocalQueue()
    {
        var queue = new DuelLocalPressQueue();
        var motion = new DuelMotionRecognizer();
        DuelResolvedPress jab = Press(motion, 0, frame: 65);
        DuelResolvedPress second = Press(motion, 1, frame: 65);
        DuelResolvedPress raven = Press(motion, 2, button: DuelPhysicalButton.Raven, frame: 65);
        Require(queue.TryEnqueue(jab) && queue.TryEnqueue(second) && !queue.TryEnqueue(raven) && queue.Count == 2,
            "容量两格，同槽不折叠，保留先到的两次按下");
        Require(!queue.TryExpire(69, out _) && !queue.TryTake(new DuelSnapshot(), true, out _), "截止帧前等资格");
        Require(queue.TryTake(new DuelSnapshot { FirstOptions = 1 }, true, out var found) && found.Sequence == jab.Sequence,
            "即使在最后有效帧也可移交队首");
        Require(queue.TryExpire(70, out found) && found.Sequence == second.Sequence && queue.Count == 0,
            "同样过早按下的第三脚过期，不能拖到 73 自动补招");
        Require(queue.TryEnqueue(Press(motion, 3, button: DuelPhysicalButton.Raven, frame: 100)) &&
            queue.TryEnqueue(Press(motion, 4, frame: 100)) &&
            !queue.TryTake(new DuelSnapshot { FirstOptions = 1 }, true, out _), "后继资格开也不可越过阻塞队首");
        queue.Clear();
        Require(queue.Count == 0, "队列硬清理");

        // 已解析的沉踢绑定当前二段踢。原动作中断时丢弃，下一条正常攻击仍可移交。
        var branch = new DuelResolvedPress(1, 1, 152, 0, 0, DuelInputSource.Touch, DuelInputSource.Touch,
            DuelPhysicalButton.Jab, DuelRequestSlot.SinkKick, false, DuelMotionRule.B05, 150);
        DuelSnapshot secondKick = new DuelSnapshot { Frame = 152, FirstAction = 5, FirstAge = 2, FirstHealth = 300 };
        Require(queue.TryEnqueue(branch) && queue.TryEnqueue(Press(motion, 5, frame: 152)) &&
            !queue.TryDiscardInterrupted(secondKick, true, out _), "有效二段踢的提前沉踢保留在本机队首");
        secondKick.FirstAction = 0;
        secondKick.FirstOptions = DuelConfig.GroundedNeutralOptions;
        Require(queue.TryDiscardInterrupted(secondKick, true, out var discarded) && discarded.OriginFrame == 150 &&
            queue.TryTake(secondKick, true, out var following) && following.Slot == DuelRequestSlot.Jab,
            "二段踢上下文失效只移除派生请求");
    }

    /// <summary>两格限制只约束尚未编号的按钮，先清过期且不改已编号重发或经典调用者容量。</summary>
    private static void CheckInputStream()
    {
        var stream = new DuelInputStream();
        Require(stream.TryPush(4, 0, 2) && stream.TryPush(8, 10, 2) && !stream.TryPush(16, 20, 2),
            "待发两格拒绝新按键");
        Require(stream.Peek(1000) == 4 && stream.TryPush(12, 1001, 2) && stream.Peek(1001) == 8,
            "过期先清理，保留较新的按钮头");
        var packet = new DuelRequest();
        stream.PrepareLive(packet, 8, 1001);
        Require(stream.Commit(packet.inputFrame, 8, 1001), "首次交给传输时取得原序号");
        stream.ClearButtons();
        stream.PrepareLive(packet, 0, 1002);
        Require(packet.inputFrame == 1 && packet.buttonsA == (1 << 6 | 8) && stream.Pending == 1,
            "未编号清理不撤销重发窗口");
        stream.Confirm(1, 1002);
        Require(DuelInputStream.LegacyWidth == 5 && DuelInputStream.Width == 16 && stream.Pending == 0,
            "经典窗口和确认格式兼容");
        for (int i = 0; i <= DuelInputStream.Width; i++)
        {
            stream.Push(4, 1002);
        }
        Require(stream.Count == DuelInputStream.Width, "经典按压保持原容量");
    }

    /// <summary>从真实人机选角建立服务和原生副本，按固定时钟封帧，验证重复 Poll、移动及受击清理。</summary>
    private static void CheckServiceLatch()
    {
        using var service = new PvpService();
        service.Begin(new PvpConfig());
        service.StartComputer();
        Require(service.OpenComputerDuelSelection(), "经典局正常建立");
        Require(!service.DuelUsesTechnique, "新局默认经典");
        bool earlier = PvpService.DuelTechniquePreference;
        try
        {
            PvpService.SetDuelTechniquePreference(true);
            Require(!service.DuelUsesTechnique, "进行中的局保持开局经典方案");
            service.StartComputer();
            Require(service.OpenComputerDuelSelection() && service.DuelUsesTechnique, "下一局使用玩家保存的方案");
        }
        finally
        {
            PvpService.SetDuelTechniquePreference(earlier);
        }
        service.StartComputer();
        Require(service.OpenComputerDuelSelection(technique: true), "技巧局创建真实本机原生权威");
        Require(service.DuelUsesTechnique && !service.TryArmDuelTechnique(), "模式随本局冻结");
        var authority = (DuelAuthority)typeof(PvpService).GetField("_duelAuthority", Private).GetValue(service);
        foreach (int side in new[] { 1, 2 })
        {
            authority.Exchange(side, Request(DuelAuthority.PrepVisible), 0);
        }
        foreach (int side in new[] { 1, 2 })
        {
            authority.Exchange(side, Request(DuelAuthority.PrepLock, (int)DuelRole.Yaya), 0);
        }
        authority.Exchange(1, Request(DuelAuthority.PrepLoad, 100), 0);
        var loaded = authority.Exchange(2, Request(DuelAuthority.PrepLoad, 100), 0);
        Require(loaded.preparation?.phase == DuelPrepPhase.Released, "合法选角和预加载释放");
        Invoke(service, "AcceptDuelReply", loaded);
        service.MarkDuelSceneReady();
        authority.Exchange(2, Request(DuelAuthority.Ready), 0);
        Invoke(service, "AcceptDuelReply", authority.Exchange(1, Request(DuelAuthority.Ready), 0));
        Require(service.DuelBothReady && service.DuelSnapshot.Frame == 0, "两席真实就绪");

        var motion = new DuelMotionRecognizer();
        // 保留中间帧的真实相向移动，后续受击才可由合法输入产生。
        for (int frame = 1; frame <= 16; frame++)
        {
            Step(service, authority, frame <= 10 ? 2 : 0, frame <= 10 ? 1 : 0);
        }
        DuelResolvedPress jab = Press(motion, 0, service.DuelCommandEpoch, frame: 16);
        Require(service.TrySubmitDuelPress(jab) == DuelCommandSubmission.LocalBuffered &&
            service.TrySubmitDuelPress(jab) == DuelCommandSubmission.Duplicate, "服务也拒绝同一按下的重复提交");
        Require(service.TrySubmitDuelPress(Press(motion, 1, service.DuelCommandEpoch, frame: 16)) == DuelCommandSubmission.LocalBuffered,
            "同槽第二次边沿可等待");
        service.SetDuelInput(1, 0);
        Invoke(service, "LatchLocalDuelIntent", service.DuelSnapshot, 17);
        int locked = service.DuelLastIntentForCheck;
        service.SetDuelInput(-1, 0);
        Invoke(service, "LatchLocalDuelIntent", service.DuelSnapshot, 17);
        Require(locked == 6 && service.DuelLastIntentForCheck == locked && service.DuelQueuedAttackForCheck == 1 &&
            service.DuelCommandsTrace.Read(32).Count(x => x.Stage == DuelCommandStage.Locked) == 1,
            "同帧重试复用当前移动和一次出队");

        // 开始交手后白方先命中，第二个本机攻击在硬直期间被清理。
        Step(service, authority, locked, 4);
        for (int frame = 18; frame <= 20; frame++)
        {
            Step(service, authority, 0, 0);
        }
        Require(service.DuelSnapshot.SecondHit > 0 && service.DuelCommandEpoch != jab.Epoch && service.DuelQueuedAttackForCheck == 0 &&
            service.DuelCommandsTrace.Read(32).Any(x => x.Stage == DuelCommandStage.Reset && x.Reason == DuelCommandReason.Hit),
            "实际权威受击切断未消耗方向和本机攻击");
        Require(service.TrySubmitDuelPress(jab) == DuelCommandSubmission.Rejected, "旧代次不能因上下文恢复而回到队列");
        Invoke(service, "LatchLocalDuelIntent", service.DuelSnapshot, 21);
        Require(DuelCorePipe.ReadActionInput(service.DuelLastIntentForCheck) == 0, "受击后没有残留攻击");
        service.StartComputer();
        Require(!service.DuelUsesTechnique && service.DuelId.Length == 0, "新一局不继承训练模式");
    }

    /// <summary>在同一确定时间驱动真实本机权威，并从实际封出的完整输入更新服务。</summary>
    private static void Step(PvpService service, DuelAuthority authority, int black, int white)
    {
        int frame = authority.Frame + 1;
        Require(authority.TrySealLocalFrame(black, white, frame * DuelConfig.FrameMs, out int packed), "真实本机封帧 " + frame);
        Invoke(service, "AcceptDuelFrame", frame, packed);
    }

    /// <summary>生成本机正式权限允许的准备请求，无网络和测试伤害输入。</summary>
    private static DuelRequest Request(int operation, int input = 0)
    {
        return new DuelRequest { operation = operation, fingerprint = DuelConfig.Fingerprint, input = input };
    }

    /// <summary>统一调用离线夹具所需的私有生命周期。运行时路径仍由原服务调用。</summary>
    private static object Invoke(PvpService service, string method, params object[] args)
    {
        return typeof(PvpService).GetMethod(method, Private).Invoke(service, args);
    }

    /// <summary>按提供的毫秒放进同一份生产量化器。</summary>
    private static bool Feed(DuelMotionRecognizer motion, long ms, int world, DuelInputSource source = DuelInputSource.Touch)
    {
        motion.Synchronize(1, 1, ms);
        return DuelCommandVectors.FeedWorld(motion, source, world);
    }

    /// <summary>在一条测试时间线上消费一次实际按下，返回原解析值供服务复用。</summary>
    private static DuelResolvedPress Press(DuelMotionRecognizer motion, long ms, long epoch = 1, bool jump = false,
        DuelPhysicalButton button = DuelPhysicalButton.Jab, int frame = 0)
    {
        motion.Synchronize(epoch, 1, ms);
        Require(motion.ResolvePress(DuelInputSource.Touch, button, jump, motion.NextSequence(), frame, out DuelResolvedPress press),
            "固定测试输入可解析");
        return press;
    }

    /// <summary>失败保留第一处偏差并让现有 CI 作业返回失败。</summary>
    private static void Require(bool passed, string reason)
    {
        if (!passed)
        {
            throw new InvalidOperationException("决斗技巧输入：" + reason);
        }
    }
}
