using System;
using Revolution;
using RevGame.Pvp;
using RevGame.Pvp.Agent;

// 仅HTTP边界替身；棋局、权限、时钟、快照和提交均链接生产代码。
namespace RevGame.Pvp.Agent
{
    internal interface IGoAgentRequest : IDisposable
    {
        bool IsDone 
        {
            get;
        }
        string ReadContent();
    }
    internal static class DeepSeekGoRequest
    {
        internal static IGoAgentRequest Start(PvpAgentSettings settings, GoAgentPosition position)
        {
            throw new InvalidOperationException("离线测试禁止访问真实云端");
        }

        internal static IGoAgentRequest StartAnalysis(PvpAgentSettings settings, GoAgentPosition position)
        {
            return Start(settings, position);
        }
    }
}

internal static class AgentChecks
{
    private sealed class Response : IGoAgentRequest
    {
        public bool Done = true, Disposed;
        public string Content = "{\"actionId\":\"pass\"}";
        public bool IsDone => Done;
        public string ReadContent()
        {
            return Content;
        }
        public void Dispose()
        {
            Disposed = true;
        }
    }
    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception("Agent: " + message);
        }
    }
    /// <summary>先验证离线 Windows 凭据存储，再运行隔离棋局与请求断言。</summary>
    public static async RevTask Run()
    {
        await CheckProtectedStorage();
        CheckLegacyProviders();

        var s = new PvpService();
        Assert(!s.Submit(GoAction.Play, 4, 4), "未开局提交返回拒绝，不访问空棋局");
        s.Begin(new PvpConfig());
        s.StartComputer();
        Assert(!s.ConfigureAgent("", "model", true), "缺少Key拒绝启用");
        Assert(s.ConfigureAgent("test-key-not-real", "model", true), "设置可启用");
        Assert(!s.SetAgentControl(true), "人机玩家不可托管");
        int requests = 0;
        var response = new Response();
        s.AgentRequestFactory = (_, position) => { requests++; return response; };
        Assert(s.Submit(GoAction.Pass), "玩家停一手");
        s.Poll();
        Assert(s.Core.Phase == GoPhase.Finished && response.Disposed, "白方 Agent 停一手后自动终局并释放请求");
        Assert(s.Core.Winner == GoSide.White && !s.Submit(GoAction.ConfirmScore), "完整人机自动数子闭环，终局拒绝多余确认");
        s.StartComputer();
        s.Submit(GoAction.Play, 4, 4);
        response = new Response { Done = false };
        s.Poll();
        int count = requests;
        var other = s.AgentSettings.Active.Copy();
        other.id = "second-model";
        other.model = "another";
        s.AgentSettings.Profiles.Add(other);
        Assert(!s.ChooseModel(GoSide.Black, other.id) && s.ChooseModel(GoSide.White, other.id),
            "本地人机只能切换电脑席位");
        Assert(!response.Disposed && s.SeatProfile(GoSide.White).id == other.id &&
            s.AgentSettings.Active.id == "deepseek", "切换不取消当前请求，也不覆盖局外默认模型");
        s.Poll();
        Assert(count == requests, "等待时不重复请求");
        Assert(!s.Submit(GoAction.Play, 3, 3) && s.Core.Sequence == 1, "玩家不可替白方落子");
        s.ConfigureAgent("", "model", false);
        Assert(response.Disposed, "撤销云端授权取消在途请求");
        response.Done = true;
        s.StartLocal();
        s.Poll();
        Assert(s.Core.Sequence == 0, "旧请求不能污染重开棋局");
        s.StartComputer();
        s.ConfigureAgent("test-key-not-real", "model", true);
        response = new Response { Content = "{\"actionId\":\"play_99_99\"}" };
        s.Submit(GoAction.Play, 4, 4);
        s.Poll();
        Assert(s.Core.Sequence == 1, "非法云端动作不提交");
        count = requests;
        s.Poll();
        Assert(s.ComputerPreviewPoint >= 0 && s.Core.Sequence == 1, "失败后的合法落点先预告");
        Program.FinishComputerPreview(s);
        Assert(s.Core.Sequence == 2 && requests == count, "本手本地回退且不重复付费请求");
        var position = GoAgentPosition.Create(s.Core, GoSide.Black);
        ulong hash = s.Core.StateHash;
        Assert(!position.TryReadAction("{\"actionId\":\"play_4_4\"}", out _), "已占落点不在候选中");
        Assert(!position.TryReadAction(" ", out _) && !position.TryReadAction("not-json", out _), "空白和畸形响应被拒绝");
        Assert(s.Core.StateHash == hash && position.Matches(s.Core), "候选生成与解析不改变实盘");
        s.Dispose();
        s = new PvpService();
        s.Begin(new PvpConfig());
        s.StartServer("127.0.0.1:20000", "offline-fixture");
        var state = new Fantasy.GoRelayState { Phase = "playing", RoomId = "fixture", CoreVersion = PvpService.ProtocolVersion,
            RulesJson = s.Config.RulesJson, MySide = 1, BlackName = "B", WhiteName = "W" };
        RevGame.Pvp.Networking.FantasyGoTransport.Latest.Push(state);
        s.ConfigureAgent("test-key-not-real", "model", true);
        response = new Response { Done = false };
        // 匹配服分配的是黑方，不能调用白方或默认配置。
        s.AgentSettings.Profiles.Add(new AgentProfile { id = "server-black", protocol = "Chat", key = "fixture", model = "black-model" });
        Assert(s.AgentSettings.BindSeats("server-black", "deepseek"), "匹配服黑白分席");
        string requestedModel = null;
        s.AgentRequestFactory = (seat, position) =>
        {
            requestedModel = seat.Model;
            return response;
        };
        Assert(!s.ChooseModel(GoSide.White, "deepseek"), "联机不可替对方换模型");
        Assert(s.SetAgentControl(true), "联机自己的座位可托管");
        s.Poll();
        Assert(requestedModel == "black-model", "匹配服本端使用黑方模型");
        Assert(!s.Submit(GoAction.Play, 4, 4), "托管期间人工动作被拒绝");
        RevGame.Pvp.Networking.FantasyGoTransport.Latest.Busy = true;
        s.Poll();
        Assert(!response.Disposed, "心跳Busy不应取消在途模型请求");
        RevGame.Pvp.Networking.FantasyGoTransport.Latest.Busy = false;
        Assert(s.SetAgentControl(false) && response.Disposed, "停止联机托管立即取消请求");
        s.Dispose();
        s = new PvpService();
        s.Begin(new PvpConfig());
        s.StartComputer();
        s.ConfigureAgent("test-key-not-real", "fixture", true);
        response = new Response { Done = false };
        s.AgentRequestFactory = (_, position) => response;
        s.Submit(GoAction.Play, 4, 4);
        s.Poll();
        typeof(PvpService).GetField("_requestStarted", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(s, -120d);
        s.Poll();
        Program.FinishComputerPreview(s);
        Assert(response.Disposed && s.Core.Sequence == 2, "HTTP永不结束也须绝对超时并完成本地合法回退");
        s.Dispose();
        s = new PvpService();
        s.Begin(new PvpConfig());
        s.StartServer("127.0.0.1:20000", "notice-check");
        var synced = new Fantasy.GoRelayState { Phase = "playing", RoomId = "room", CoreVersion = PvpService.ProtocolVersion, RulesJson = s.Config.RulesJson, MySide = 1, BlackName = "B", WhiteName = "W" };
        RevGame.Pvp.Networking.FantasyGoTransport.Latest.Push(synced);
        Assert(!s.ShouldShowStatusNotice, "对局快照不能触发已连接横幅");
        s.ConfigureAgent("fake", "fixture", true);
        s.AgentRequestFactory = (_, position) => throw new GoAgentRequestException("认证失败");
        s.SetAgentControl(true);
        s.Poll();
        Assert(s.AgentLastFailure == "认证失败", "认证失败不能伪装成超时");
        s.Dispose();
        s = new PvpService();
        s.Begin(new PvpConfig());
        s.StartComputer();
        s.ConfigureAgent("fake", "fixture", true);
        int attempts = 0;
        s.AgentRequestFactory = (_, position) => { attempts++; throw new GoAgentRequestException("供应商限流"); };
        for (int round = 0; round < 4; round++)
        {
            bool moved = false;
            for (int point = 0; point < 81 && !moved; point++)
            {
                moved = s.Submit(GoAction.Play, point % 9, point / 9);
            }
            Assert(moved, "黑方须有合法输入");
            s.Poll();
            s.Poll();
            Program.FinishComputerPreview(s);
        }
        Assert(attempts == 3 && s.Core.Sequence == 8, "连续限流后冷却，第4手无需再次等待云端");
        s.Dispose();
        var indexedCore = new GoCore(15);
        var indexed = GoAgentPosition.Create(indexedCore, GoSide.Black);
        Assert(indexed.TryReadAction("{\"actionIndex\":0}", out var picked) && picked.X == 0 && picked.Y == 0, "索引映射到当前合法候选");
        Assert(!indexed.TryReadAction("{\"actionIndex\":82}", out _) && !indexed.TryReadAction("{\"actionIndex\":-1}", out _), "越界索引不能取模或越权落子");
        indexedCore.TryPlay(4, 4, out _);
        indexed = GoAgentPosition.Create(indexedCore, GoSide.White);
        Assert(Array.IndexOf(indexed.CopyActionIds(), "play_4_4") < 0, "当前候选排除已占位置");
        CheckExpansionAgent();
        CheckExpansionAdvice();
        Console.WriteLine("PASS: Agent 人机闭环、权限、取消、单请求、非法输出、本地回退、候选隔离。");
    }

    /// <summary>覆盖玩家第十三手自动建议和电脑第十四手自主扩张，两者的授权与提交分别核对。</summary>
    private static void CheckExpansionAgent()
    {
        using var service = new PvpService();
        service.Begin(new PvpConfig());
        service.StartComputer();
        Assert(service.ConfigureAgent("expansion-fixture", "fixture", true), "假 Key 仅启用固定响应");
        int[] black = { 30, 40, 11, 12, 20, 21 };
        int[] white = { 31, 39, 60, 61, 69, 70 };
        int reply = 0;
        int requestedExpansion = 0;
        int adviceRequests = 0;
        service.AgentRequestFactory = (_, position) =>
        {
            string[] ids = position.CopyActionIds();
            if (position.Prompt.Contains("阶段=Expanding"))
            {
                if (position.Prompt.Contains("这是给玩家的扩张建议"))
                {
                    adviceRequests++;
                    return new Response { Content = "{\"actionId\":\"expand_30_0\"}" };
                }
                Assert(position.Prompt.Contains("/66/") && Array.FindIndex(ids, id => id.StartsWith("play_")) < 0,
                    "扩张请求只带合法扩张与跳过候选");
                requestedExpansion++;
                int expand = Array.IndexOf(ids, "expand_60_0");
                Assert(expand >= 0, "已有四颗普通棋可以融合为大棋");
                return new Response { Content = "{\"actionIndex\":" + expand + "}" };
            }

            int point = white[reply++];
            int legal = Array.IndexOf(ids, "play_" + point % 9 + "_" + point / 9);
            Assert(legal >= 0, "固定白方普通落子属于模型合法候选");
            return new Response { Content = "{\"actionIndex\":" + legal + "}" };
        };
        foreach (int point in black)
        {
            Assert(service.Submit(GoAction.Play, point % 9, point / 9), "黑方按正式入口落子");
            service.Poll();
            Program.FinishComputerPreview(service);
        }

        Program.ExpireTurn(service, 2);
        service.Poll();
        service.Poll();
        Assert(adviceRequests == 1 && service.Core.MoveNumber == 12 && service.ExpansionHint?.Anchor == 30,
            "授权人机局的一手自动建议只发一次，仍等待玩家提交");
        Assert(service.Submit(GoAction.Expand, 30, 0), "第 13 手由玩家扩张");
        service.Poll();
        Assert(requestedExpansion == 1 && service.Core.MoveNumber == 14 && service.Core.PlacementCount == 12
            && service.Core.Phase == GoPhase.Playing && service.Core.LargeStoneOriginAt(70) == 60 &&
            service.Moves[^1].kind == (int)GoAction.Expand, "第 14 手模型选择大棋，第 15 手恢复落子");
    }

    /// <summary>通过真实手动入口验证合法候选、鸦鸦方向、错误回复回退和换手清理。</summary>
    private static void CheckExpansionAdvice()
    {
        using var service = Program.ExpansionFixture();
        Assert(service.ConfigureAgent("expansion-advice-fixture", "fixture", true), "扩张建议用假凭据启用");
        Assert(service.RoomSnapshot.HintLabel == "扩张建议" && service.RoomSnapshot.Allows(PvpRoomAction.Hint),
            "扩张时的房间快照启用建议按钮");
        ulong before = service.Core.StateHash;
        Response pending = null;
        service.AgentRequestFactory = (_, position) =>
        {
            string[] ids = position.CopyActionIds();
            Assert(position.Prompt.Contains("这是给玩家的扩张建议") && Array.IndexOf(ids, "expand_30_0") >= 0 &&
                Array.IndexOf(ids, "skip_expansion") >= 0 &&
                Array.TrueForAll(ids, id => id.StartsWith("expand_", StringComparison.Ordinal) || id == "skip_expansion"),
                "有合法方向时，模型仍可建议跳过扩张");
            return pending = new Response { Content = "{\"actionId\":\"expand_30_0\"}" };
        };
        service.RequestHint();
        Assert(service.HintPending && service.HintSource == "HintExpansionThinking", "手动按钮发起扩张请求");
        service.Poll();
        Assert(service.HintSource == "HintExpansionCloud" && service.ExpansionHint?.Anchor == 30 &&
            service.ExpansionHint?.Origin == 30 && service.ExpansionHintDirection == "右上" && pending.Disposed,
            "云端候选给出正确棋子、2×2 区域和方向");
        Assert(service.Core.StateHash == before && service.Moves.Count == 12 && service.SelectedPoint == -1,
            "建议仅显示，棋谱和玩家的点选保持原值");

        // 即使本地有可扩张方向，也必须按模型的跳过建议显示，不产生本地高亮。
        service.AgentRequestFactory = (_, _) => new Response { Content = "{\"actionId\":\"skip_expansion\"}" };
        service.RequestHint();
        service.Poll();
        Assert(service.HintSource == "HintExpansionSkip" && !service.ExpansionHint.HasValue &&
            service.Core.StateHash == before, "模型自主跳过扩张，保留玩家最终操作权");

        service.AgentRequestFactory = (_, _) => new Response { Content = "{\"actionIndex\":999}" };
        service.RequestHint();
        service.Poll();
        Assert(service.HintSource == "HintExpansionLocal" && service.ExpansionHint.HasValue && service.Core.StateHash == before,
            "非法模型索引回退到同盘面的本地合法建议");

        service.AgentRequestFactory = (_, _) => pending = new Response { Done = false };
        service.RequestHint();
        Assert(service.Submit(GoAction.SkipExpansion) && pending.Disposed, "玩家提交后释放未完成的旧建议");
        pending.Done = true;
        service.Poll();
        Assert(service.ExpansionHint == null && string.IsNullOrEmpty(service.HintSource) && service.Moves.Count == 13,
            "换手后旧回复不能显示高光，也不能替玩家扩张");
    }

    /// <summary>旧本机网关多条配置合并为一张卡，去重仍保留默认模型和两侧绑定。</summary>
    private static void CheckLegacyProviders()
    {
        var profiles = new System.Collections.Generic.List<AgentProfile>();
        foreach (string id in new[] { "one", "two", "duplicate" })
        {
            profiles.Add(new AgentProfile { id = id, protocol = "Responses", url = AgentProfile.LocalGateway,
                model = id == "two" ? "astra" : "sol" });
        }
        profiles.Add(new AgentProfile { id = "remote", protocol = "Chat", url = "https://example.invalid/v1",
            model = "sol", key = "fixture" });
        var settings = new PvpAgentSettings();
        Assert(settings.Select(profiles, "duplicate", out _) && settings.BindSeats("duplicate", "two"), "旧配置可读");
        settings.MergeConnections();
        settings.MergeConnections();
        Assert(settings.Profiles.Count == 3 && settings.BlackId == "one" && settings.WhiteId == "two" &&
            settings.Active.id == "one" && settings.Profiles[1].GroupId == settings.Active.GroupId &&
            settings.Profiles[2].GroupId != settings.Active.GroupId, "重复迁移保持凭据边界、去重和分席");
    }

    /// <summary>等待真实 Windows DPAPI 存储回执，损坏记录必须被拒绝，最后清理独立槽。</summary>
    private static async RevTask CheckProtectedStorage()
    {
        const string slot = "isolated-memory-storage";
        var saved = new PvpAgentSettings();
        Assert(saved.TrySet("fake-storage-test-key", "deepseek-flash", true, out _), "测试授权可保存");
        try
        {
            // 同一供应商两个模型共用连接，分别保留配置标识与黑白选择。
            saved.Active.providerId = "provider";
            saved.Active.displayName = "本机测试连接";
            var second = saved.Active.Copy();
            second.id = "second";
            second.model = "fixture-pro";
            saved.Profiles.Add(second);
            Assert(saved.BindSeats(saved.Active.id, second.id), "保存两个不同的席位");
            // 保存完成后才读取密文和业务配置，覆盖真实加解密的往返过程。
            await PvpAgentSettingsStore.Save(saved, slot);
            string ciphertext = UnityEngine.PlayerPrefs.GetString(slot);
            Assert(!string.IsNullOrEmpty(ciphertext) && !ciphertext.Contains(saved.Key), "本地密文不包含明文Key");
            PvpAgentSettings loaded = await PvpAgentSettingsStore.Load(slot);
            Assert(loaded.Key == saved.Key && loaded.Model == saved.Model && loaded.Enabled, "真实Windows DPAPI往返");

            Assert(loaded.Profiles.Count == 2 && loaded.Seat(loaded.WhiteId)?.Model == second.model &&
                loaded.Profiles[1].GroupId == loaded.Active.GroupId && loaded.Profiles[1].key == saved.Key,
                "连接往返保持模型归属、密钥与白方配置");
            // 损坏密文无法解码时，异步加载抛出异常，由上层决定如何关闭授权。
            UnityEngine.PlayerPrefs.SetString(slot, "bad-record");
            try
            {
                await PvpAgentSettingsStore.Load(slot);
                Assert(false, "损坏存储必须拒绝加载");
            }
            catch (FormatException)
            {
                // 测试记录不是合法 Base64，不能还原任何凭据。
            }
        }
        finally
        {
            await PvpAgentSettingsStore.Clear(slot);
        }

        Assert(!UnityEngine.PlayerPrefs.HasKey(slot) && !(await PvpAgentSettingsStore.Load(slot)).Ready,
            "清除删除本地记录，后续读回关闭状态");
    }
}
