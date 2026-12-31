using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using Fantasy;
using RevGame.Pvp;
using RevGame.Pvp.Networking;

/// <summary>命令行回归入口，链接正式九路围棋服务和规则；各项检查使用自己的隔离棋局。</summary>
internal static class Program
{
    private static int _checks;
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>按命令运行隔离检查，默认等待凭据与服务回归完成。断言失败时以非零退出。</summary>
    private static async Task Main(string[] options)
    {
        if (options.Length == 1 && options[0] == "--tactical-benchmark")
        {
            TacticalSearchChecks.Benchmark();
            return;
        }
        if (options.Length == 1 && options[0] == "--tactical")
        {
            TacticalSearchChecks.Run();
            return;
        }
        if (options.Length == 1 && options[0] == "--identity")
        {
            CheckMatchIdentity();
            Console.WriteLine("PASS: " + _checks + " online identity assertions.");
            return;
        }
        if (options.Length == 1 && options[0] == "--delta")
        {
            CheckServerDelta();
            Console.WriteLine("PASS: " + _checks + " online delta assertions.");
            return;
        }
        if (options.Length == 1 && options[0] == "--rating")
        {
            CheckLocalRating();
            Console.WriteLine("PASS: " + _checks + " local rating assertions.");
            return;
        }
        CheckQueueRecovery();
        DuelCommandChecks.Run();
        await AgentChecks.Run();
        TacticalSearchChecks.Run();
        CheckButtonPersistence();
        // 使用测试进程的内存偏好和真实 Windows 凭据保护，检查重启记录能读回且可清除。
        var ticket = new ColdDuel { token = new string('A', 64), endpoint = "127.0.0.1:24279",
            room = "isolated", side = 1, saved = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            fingerprint = RevGame.Pvp.Duel.DuelAuthority.NetworkFingerprint };
        try
        {
            RevGame.Pvp.Agent.PvpAgentSettingsStore.DuelRecord("save", UnityEngine.JsonUtility.ToJson(ticket));
            Check(PvpService.ReadColdDuel()?.room == ticket.room, "冷启动独立凭据槽可读");
        }
        finally
        {
            RevGame.Pvp.Agent.PvpAgentSettingsStore.DuelRecord("clear");
        }
        Check(PvpService.ReadColdDuel() == null, "明确退房后凭据已清除");
        CheckExpansionThinking();
        CheckExpansionDirectionClicks();
        PvpService service = Local();
        ExpireTurn(service);
        Check(service.Submit(GoAction.Play, 4, 4), "expired click accepted as terminal action");
        Check(service.Core.Phase == GoPhase.Finished && service.Core.EndReason == GoEndReason.Timeout, "expired click becomes timeout");
        Check(service.Core.GetStone(4, 4) == GoSide.Empty && service.Moves[0].kind == (int)GoAction.Timeout, "expired move never lands");
        service = Local();
        ExpireTurn(service);
        service.Poll();
        Check(service.Core.Phase == GoPhase.Finished && service.Core.Winner == GoSide.White, "poll submits own timeout without click");
        service = Local();
        ulong before = service.Core.StateHash;
        Check(!service.Submit(GoAction.Timeout) && service.Core.StateHash == before, "premature timeout rejected");

        GoCore candidate = service.Core.Clone();
        candidate.TryPlay(4, 4, out _);
        PvpMove overdue = new PvpMove { sequence = 1, side = 1, kind = 1, x = 4, y = 4, elapsedMs = 3000,
            before = service.Core.StateHash.ToString(), after = candidate.StateHash.ToString() };
        object[] args = { overdue, null };
        bool accepted = (bool)typeof(PvpService).GetMethod("ApplyMove", Private).Invoke(service, args);
        Check(!accepted && service.Core.StateHash == before && service.Moves.Count == 0, "remote overdue move rejected atomically");
        Check(((string)args[1]).Contains("超时"), "remote overdue rejection gives reason");
        Check(service.ClockText(GoSide.Black).StartsWith("00:01"), "remote rejected time not consumed");

        service = new PvpService();
        service.Begin(new PvpConfig());
        service.StartServer("127.0.0.1:20000", "test");
        GoRelayState state = new GoRelayState { Phase = "playing", RoomId = "fixture", CoreVersion = PvpService.ProtocolVersion,
            RulesJson = "test-config", MySide = 1, BlackName = "A", WhiteName = "B" };
        FantasyGoTransport.Latest.Push(state);
        double started = (double)typeof(PvpService).GetField("_turnStarted", Private).GetValue(service);
        FantasyGoTransport.Latest.Push(state);
        Check((double)typeof(PvpService).GetField("_turnStarted", Private).GetValue(service) == started, "duplicate server state does not reset clock");
        Check(service.Submit(GoAction.Play, 4, 4) && !service.CanAct, "pending command locks action");
        FantasyGoTransport.Latest.Push(state);
        Check(!service.CanAct && service.Core.Sequence == 0, "older push cannot unlock unacknowledged command");
        Check(service.Status != "服务器已连接" && !service.ShouldShowStatusNotice, "重复快照不覆盖待回执状态或触发已连接横幅");
        FantasyGoTransport.Latest.Reject("retry");
        Check(service.Connected && service.CanAct && service.Core.Sequence == 0, "business rejection unlocks without disconnecting or mutating board");
        service.StartServer("127.0.0.1:20000", "test");
        FantasyGoTransport.Latest.Push(state);
        Check((double)typeof(PvpService).GetField("_turnStarted", Private).GetValue(service) == started, "same-history reconnect preserves running thinking time");
        Check(!service.Invite("missing") && !service.ReplyInvitation(true), "invitation API reports rejection honestly");
        service = Local();
        Check(service.Submit(GoAction.Pass) && service.Submit(GoAction.Pass), "double pass enters scoring");
        candidate = service.Core.Clone();
        candidate.TryApply(GoAction.ConfirmScore, GoSide.Black, -1, -1, out _);
        PvpMove confirmation = new PvpMove { sequence = candidate.Sequence, side = 1, kind = (int)GoAction.ConfirmScore,
            x = -1, y = -1, elapsedMs = 100, before = service.Core.StateHash.ToString(), after = candidate.StateHash.ToString() };
        before = service.Core.StateHash;
        args = new object[] { confirmation, null };
        accepted = (bool)typeof(PvpService).GetMethod("ApplyMove", Private).Invoke(service, args);
        Check(!accepted && service.Core.StateHash == before && service.Moves.Count == 2, "scoring cannot inject elapsed time or mutate history on rejection");
        confirmation.elapsedMs = 0;
        args = new object[] { confirmation, null };
        Check((bool)typeof(PvpService).GetMethod("ApplyMove", Private).Invoke(service, args), "zero-time remote confirmation accepted");
        Check(service.Submit(GoAction.ConfirmScore) && service.Core.Phase == GoPhase.Finished, "second confirmation finishes game");
        service = Local();
        service.StartComputer();
        Check(service.IsComputerGame && service.MySide == GoSide.Black, "computer game owns white seat");
        Check(service.Submit(GoAction.Play, 4, 4), "human black move accepted");
        Check(!service.Submit(GoAction.Play, 3, 3) && service.Core.Sequence == 1, "human cannot move for computer");
        typeof(PvpService).GetField("_computerAt", Private).SetValue(service, 0d);
        service.Poll();
        Check(service.ComputerPreviewPoint >= 0 && service.Core.Sequence == 1, "preview announces a move without recording it early");
        FinishComputerPreview(service);
        Check(service.Core.Sequence == 2 && service.Core.Turn == GoSide.Black, "computer uses real rule entry for legal reply");
        service.StartComputer();
        Check(service.Submit(GoAction.Pass), "human can propose scoring");
        typeof(PvpService).GetField("_computerAt", Private).SetValue(service, 0d);
        service.Poll();
        Check(service.Core.Phase == GoPhase.Finished && service.Core.Winner == GoSide.White, "computer match automatically finishes on double pass");
        Check(!service.Submit(GoAction.ConfirmScore), "automatic scoring does not accept a redundant confirmation");
        service.StartLocal();
        Check(!service.IsComputerGame, "switching local mode clears computer lifetime");
        Console.WriteLine("PASS: " + _checks + " service timing/state assertions. Unity, JSON and sockets are not covered by this harness.");
    }

    // 离线夹具仅推进预告截止时间，真实 Poll 仍必须走合法落子和计时入口。
    internal static void FinishComputerPreview(PvpService service)
    {
        typeof(PvpService).GetField("_previewDue", Private).SetValue(service, 0d);
        service.Poll();
    }

    /// <summary>断线后只补一次丢失的排队，已取消或仍在队列时禁止重复发起。</summary>
    private static void CheckQueueRecovery()
    {
        foreach (string scenario in new[] { "idle", "queued", "cancel" })
        {
            using var service = new PvpService();
            service.Begin(new PvpConfig());
            service.StartServer("127.0.0.1:20000", "重连验收");
            var first = FantasyGoTransport.Latest;
            first.Push(new GoRelayState { Phase = "idle" });
            service.Match();
            first.Push(new GoRelayState { Phase = "queued" });
            if (scenario == "cancel")
            {
                service.Match();
            }
            first.DropConnection();
            service.Poll();
            var next = FantasyGoTransport.Latest;
            Check(next != first && next.SubmittedToken == first.ResumeToken, "排队断线后恢复原身份");
            var reply = new GoRelayState { Phase = scenario == "queued" ? "queued" : "idle" };
            next.Push(reply);
            next.Push(reply);
            Check(next.MatchStarts == (scenario == "idle" ? 1 : 0), "恢复排队次数 " + scenario);
        }
    }

    private static void CheckLocalRating()
    {
        const string key = "RevGame.Pvp.OnlineRating.v1";
        const string endpoint = "127.0.0.1:20000";
        var config = new PvpConfig();
        string room = Guid.NewGuid().ToString("N");
        using var service = new PvpService();
        service.Begin(config);
        service.StartServer(endpoint, "棋力验收");
        var transport = FantasyGoTransport.Latest;
        service.Match();
        Check(transport.SubmittedRating == 1500, "首次从本机读取初始分");

        var state = new GoRelayState { Phase = "playing", RoomId = room, CoreVersion = PvpService.ProtocolVersion,
            RulesJson = config.RulesJson, MySide = 1, RatingFinalized = true, RatingDelta = -16 };
        transport.Push(state);
        Check(!UnityEngine.PlayerPrefs.HasKey(key), "未完成棋局不能提前记分");
        var core = GoCore.CreateMatch(config.komiHalfPoints);
        string previous = core.StateHash.ToString();
        Check(core.TryApply(GoAction.Resign, GoSide.Black, -1, -1, out _), "生成可重放认输");
        state.Commands.Add(new GoRelayCommand { Sequence = 1, Side = 1, Kind = (int)GoAction.Resign,
            X = -1, Y = -1, PreviousHash = previous, ResultHash = core.StateHash.ToString() });
        transport.Push(state);
        transport.Push(state);
        Check(UnityEngine.PlayerPrefs.GetString(key) == "1484|" + room, "有效终局写入本机且重复包只记一次");

        using var reopened = new PvpService();
        reopened.Begin(config);
        reopened.StartServer(endpoint, "棋力验收");
        reopened.Match();
        Check(FantasyGoTransport.Latest.SubmittedRating == 1484, "新服务实例使用本机档案发起匹配");
        FantasyGoTransport.Latest.Push(state);
        Check(UnityEngine.PlayerPrefs.GetString(key) == "1484|" + room, "新服务实例重收同局终局仍幂等");
        UnityEngine.PlayerPrefs.DeleteKey(key);
    }

    private static void CheckServerDelta()
    {
        using var service = new PvpService();
        var config = new PvpConfig();
        service.Begin(config);
        service.StartServer("127.0.0.1:20000", "增量验收");
        var transport = FantasyGoTransport.Latest;
        var expected = GoCore.CreateMatch(config.komiHalfPoints);
        GoRelayCommand Move(int x)
        {
            var side = expected.Turn;
            string before = expected.StateHash.ToString();
            Check(expected.TryApply(GoAction.Play, side, x, 0, out _), "生成一手合法棋谱");
            return new GoRelayCommand { Sequence = expected.Sequence, Side = (int)side, Kind = (int)GoAction.Play,
                X = x, Y = 0, PreviousHash = before, ResultHash = expected.StateHash.ToString() };
        }
        void Push(int baseSequence, params GoRelayCommand[] commands)
        {
            var state = new GoRelayState { Phase = "playing", RoomId = "delta-fixture", CoreVersion = PvpService.ProtocolVersion,
                RulesJson = config.RulesJson, MySide = 1, BaseSequence = baseSequence };
            state.Commands.AddRange(commands);
            transport.Push(state);
        }

        var first = Move(0);
        var second = Move(1);
        var third = Move(2);
        var fourth = Move(3);
        Push(0, first);
        Push(2, third);
        service.Poll();
        service.Poll();
        Check(service.Core.Sequence == 1 && !service.CanAct && transport.SyncCalls == 1,
            "收到跳号增量时保留旧盘、锁定操作并限频请求全量");
        Push(0, first, second, third);
        Check(service.Core.Sequence == 3 && service.CanAct, "完整棋谱补齐缺口后解锁");
        Push(3, fourth);
        Check(service.Core.Sequence == 4 && service.Core.StateHash == expected.StateHash, "连续增量只应用一手且指纹正确");
        Push(3, fourth);
        Check(service.Core.Sequence == 4 && service.Moves.Count == 4, "重复增量幂等");
        fourth.ResultHash = "0";
        Push(3, fourth);
        Check(!service.Connected && service.Core.StateHash == expected.StateHash, "篡改历史的重复包被拒绝且棋盘不变");
    }

    private static void CheckMatchIdentity()
    {
        const string endpoint = "127.0.0.1:20000";
        using var service = new PvpService();
        var config = new PvpConfig();
        service.Begin(config);
        service.StartServer(endpoint, "同一棋友");
        var transport = FantasyGoTransport.Latest;
        Check(transport.SubmittedToken == "", "首次匹配不带旧令牌");
        transport.Push(new GoRelayState { Phase = "idle", RoomId = "" });
        service.LeaveRoom();
        // 保留真实退局流程，测试只把完成退局的最早时刻移到当前帧。
        typeof(PvpService).GetField("_leaveEarliest", Private).SetValue(service, 0d);
        service.Poll();
        service.Begin(config);
        service.StartServer(endpoint, "同一棋友");
        transport = FantasyGoTransport.Latest;
        Check(transport.SubmittedToken == "test-token" && transport.AllowsNewIdentity, "退局重入复用棋力令牌，过期可申请新身份");
        transport.Push(new GoRelayState { Phase = "playing", RoomId = "fixture", CoreVersion = PvpService.ProtocolVersion,
            RulesJson = config.RulesJson, MySide = 1 });
        service.StartServer(endpoint, "同一棋友");
        transport = FantasyGoTransport.Latest;
        Check(transport.SubmittedToken == "test-token" && !transport.AllowsNewIdentity, "正在恢复房间时保留明确的令牌失效结果");
        service.Begin(config);
        service.StartServer(endpoint, "新棋友");
        Check(FantasyGoTransport.Latest.SubmittedToken == "", "不同昵称不借用其他身份");
        service.StartServer("127.0.0.1:20001", "同一棋友");
        Check(FantasyGoTransport.Latest.SubmittedToken == "", "不同服务器不接收旧令牌");
    }

    private static PvpService Local()
    {
        PvpService service = new PvpService();
        service.Begin(new PvpConfig());
        service.StartLocal();
        return service;
    }

    /// <summary>模拟选好方向后长考、两席完成扩张，以及普通棋钟重新开始计时。</summary>
    private static void CheckExpansionThinking()
    {
        using var service = ExpansionFixture();
        Check(service.Core.Phase == GoPhase.Expanding && service.Core.MoveNumber == 12, "black expansion begins on hand thirteen");
        string blackClock = service.ClockText(GoSide.Black);
        string whiteClock = service.ClockText(GoSide.White);
        service.SelectPoint(3, 3);
        Check(service.SelectedPoint == 30 && service.ExpansionCornerMask == 15, "four legal regions shown together");
        ulong before = service.Core.StateHash;
        ExpireTurn(service, 120);
        service.Poll();
        Check(service.Core.MoveNumber == 12 && service.Core.StateHash == before &&
            service.SelectedPoint == 30 && service.ExpansionCornerMask == 15,
            "long thinking preserves the pending hand and preview");
        Check(service.ClockText(GoSide.Black) == blackClock && service.ClockText(GoSide.White) == whiteClock,
            "both game clocks stay frozen while the black player thinks");

        // 远端用时字段必须为零，拒绝后可继续提交同一个合法扩张。
        GoCore expanded = service.Core.Clone();
        Check(expanded.TryApply(GoAction.Expand, GoSide.Black, 30, 0, out _), "prepare authoritative expansion hash");
        var nonzeroTime = new PvpMove { sequence = 13, side = (int)GoSide.Black, kind = (int)GoAction.Expand,
            x = 30, y = 0, elapsedMs = 5000, before = before.ToString(), after = expanded.StateHash.ToString() };
        bool accepted = (bool)typeof(PvpService).GetMethod("ApplyMove", Private).Invoke(service, new object[] { nonzeroTime, null });
        Check(!accepted && service.Core.StateHash == before, "expansion cannot inject elapsed clock time");
        service.SelectPoint(4, 4);
        Check(service.Core.MoveNumber == 13 && service.Core.StateHash == expanded.StateHash &&
            service.Moves[12].kind == (int)GoAction.Expand && service.Moves[12].elapsedMs == 0,
            "original selection still confirms with zero clock time");

        ExpireTurn(service, 120);
        service.Poll();
        Check(service.Core.Phase == GoPhase.Expanding && service.Core.MoveNumber == 13 &&
            service.ClockText(GoSide.Black) == blackClock && service.ClockText(GoSide.White) == whiteClock,
            "white also has unlimited thinking time with both clocks frozen");
        Check(service.Submit(GoAction.SkipExpansion) && service.Moves[13].elapsedMs == 0 &&
            service.Core.Phase == GoPhase.Playing && service.Core.MoveNumber == 14,
            "explicit skip resumes ordinary play on hand fifteen");
        ExpireTurn(service, 120);
        service.Poll();
        Check(service.Core.EndReason == GoEndReason.Timeout, "ordinary turns still apply the game clock");
    }

    /// <summary>逐次新开隔离局，检查四个外角、同一共享格的不同半格和锚点自身的色块。</summary>
    private static void CheckExpansionDirectionClicks()
    {
        var clicks = new (int x, int y, float offsetX, float offsetY, int corner)[]
        {
            (4, 4, 0, 0, 0), (2, 4, 0, 0, 1), (4, 2, 0, 0, 2), (2, 2, 0, 0, 3),
            (3, 4, .23f, 0, 0), (3, 4, -.23f, 0, 1),
            (4, 3, 0, .23f, 0), (4, 3, 0, -.23f, 2),
            (3, 3, -.23f, -.23f, 3)
        };
        foreach (var click in clicks)
        {
            using var service = ExpansionFixture();
            service.SelectPoint(3, 3);
            service.SelectPoint(0, 0);
            Check(service.Core.MoveNumber == 12 && service.SelectedPoint == 30, "unlit cell preserves the active anchor");
            service.SelectPoint(click.x, click.y, click.offsetX, click.offsetY);
            Check(service.Core.MoveNumber == 13 && service.Moves[12].kind == (int)GoAction.Expand &&
                service.Moves[12].x == 30 && service.Moves[12].y == click.corner,
                "one region click confirms the expected corner " + click.corner);
        }
    }

    /// <summary>用正常落子准备第 13 手。锚点 (3,3) 的四个方向都可选。</summary>
    internal static PvpService ExpansionFixture()
    {
        var service = Local();
        foreach (int point in new[] { 30, 31, 40, 39, 11, 60, 12, 61, 20, 69, 21, 70 })
        {
            Check(service.Submit(GoAction.Play, point % GoCore.BoardSize, point / GoCore.BoardSize), "prepare expansion through real placement");
        }
        return service;
    }

    /// <summary>仅偏移当前回合的开始时间，真实提交与轮询自行判断是否用时。</summary>
    internal static void ExpireTurn(PvpService service, double seconds = 3)
    {
        // 测试只改变业务使用的“本手开始时间”，不修改棋盘或时钟余额，真实 Submit/Poll 负责判定。
        Stopwatch clock = (Stopwatch)typeof(PvpService).GetField("_clock", Private).GetValue(service);
        typeof(PvpService).GetField("_turnStarted", Private).SetValue(service, clock.Elapsed.TotalSeconds - seconds);
    }

    private static void Check(bool condition, string name)
    {
        _checks++;
        if (!condition)
        {
            throw new InvalidOperationException(name);
        }
    }
    // 在隔离目录验证真实 Windows 保护、后台落盘、同号重试与冷启动读回。
    private static void CheckButtonPersistence()
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("rev-duel-");
        UnityEngine.Application.ButtonDirectory = folder.FullName;
        var ticket = new ColdDuel { token = new string('A', 64), endpoint = "127.0.0.1:24279",
            room = "button-check", batch = Guid.NewGuid().ToString("N"), side = 1,
            saved = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            fingerprint = RevGame.Pvp.Duel.DuelAuthority.NetworkFingerprint };
        try
        {
            RevGame.Pvp.Agent.PvpAgentSettingsStore.DuelRecord("save", UnityEngine.JsonUtility.ToJson(ticket));
            var service = new PvpService();
            typeof(PvpService).GetField("_journal", Private).SetValue(service, ticket);
            typeof(PvpService).GetField("_server", Private).SetValue(service, new FantasyGoTransport());
            var prepare = typeof(PvpService).GetMethod("PrepareButton", Private);
            service.DuelInputs.Push(4, 0);
            // 轮询只读完成标志，绝不在测试线程直接调用后台写入方法。
            bool Ready() => (bool)prepare.Invoke(service, new object[] { 4 });
            Check(!Ready() && System.Threading.SpinWait.SpinUntil(Ready, 5000), "按钮必须在后台保存后才可发送");
            Check(Ready() && ticket.batch != null, "同序号重试必须复用成功记录");
            var restored = PvpService.ReadColdDuel();
            Check(restored?.ids[1] == 1 && restored.words[1] == 4, "确认前闪退应能读回待发按钮");
            Check(!System.IO.File.Exists(System.IO.Path.Combine(folder.FullName, "duel.buttons.bak")), "重试不能写第二次");
            Console.WriteLine("DUEL_BUTTON_SAVE_PASS encrypted, durable, retry, restore");
        }
        finally
        {
            RevGame.Pvp.Agent.PvpAgentSettingsStore.DuelRecord("clear");
            UnityEngine.Application.ButtonDirectory = null;
            folder.Delete(true);
        }
    }
}
