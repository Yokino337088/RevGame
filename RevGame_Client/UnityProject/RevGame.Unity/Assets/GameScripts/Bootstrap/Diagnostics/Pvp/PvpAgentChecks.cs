#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.IO;
using System.Collections.Generic;
using Revolution;
using UnityEngine;
using RevGame.Pvp.Agent;
namespace RevGame.Pvp
{
/// <summary>为对战 AI 助手提供开发态的触发入口与状态断言。</summary>
internal static class PvpAgentChecks
{
    /// <summary>独立加密槽，测试只写假 Key 并且不会碰玩家设置。</summary>
    private const string StorageCheckSlot = "RevGame.DeepSeek.IsolatedStorageCheck.v1";

    /// <summary>只用于存储验收的假 Key，测试结果不得包含其内容。</summary>
    private const string FixtureKey = "revgame-storage-check-not-an-api-key";

    /// <summary>写入隔离记录并覆盖一次，Android 从旧文件迁移，成功后留给下次启动验证。</summary>
    public static async RevTask<object> PrepareStorageCheck(RevCancellationToken token)
    {
        await PvpAgentSettingsStore.Clear(StorageCheckSlot);
        try
        {
            var settings = new PvpAgentSettings();
            bool migrated = false;
#if UNITY_ANDROID && !UNITY_EDITOR
            string legacy = PvpAgentSettingsStore.LegacyAndroidPath(StorageCheckSlot);
            File.WriteAllText(legacy, JsonUtility.ToJson(new LegacyAndroidFixture()));
            File.WriteAllText(legacy + ".tmp", FixtureKey);
            settings = await PvpAgentSettingsStore.Load(StorageCheckSlot);
            Assert(settings.Ready && settings.Key == FixtureKey && settings.Model == "previous-fixture", "Android 旧配置恢复");
            Assert(!File.Exists(legacy) && !File.Exists(legacy + ".tmp"), "迁移后删除正式与临时明文");
            migrated = true;
#else
            Assert(settings.TrySet(FixtureKey, "previous-fixture", true, out _), "旧测试配置有效");
            await PvpAgentSettingsStore.Save(settings, StorageCheckSlot);
#endif
            Assert(settings.TrySet(FixtureKey, "deepseek-flash", true, out _), "更新后的测试配置有效");
            await PvpAgentSettingsStore.Save(settings, StorageCheckSlot);
#if !UNITY_WEBGL || UNITY_EDITOR
            string stored = PlayerPrefs.GetString(StorageCheckSlot, "");
            Assert(stored.Length > 0 && !System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(stored)).Contains(FixtureKey),
                "原生槽只持久化密文");
#endif
            if (token.IsCancelled)
            {
                throw new OperationCanceledException();
            }

            return new Dictionary<string, object> { ["prepared"] = true, ["migrated"] = migrated };
        }
        catch
        {
            await PvpAgentSettingsStore.Clear(StorageCheckSlot);
            throw;
        }
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    /// <summary>用旧 Android 版本的字段格式生成一份隔离的明文测试记录。</summary>
    [Serializable]
    private sealed class LegacyAndroidFixture
    {
        /// <summary>模拟旧文件的配置版本。</summary>
        public int version = 1;

        /// <summary>用于断言迁移的假 Key。</summary>
        public string key = FixtureKey;

        /// <summary>替换前可核对的旧模型。</summary>
        public string model = "previous-fixture";

        /// <summary>已有云端授权需要在迁移中保留。</summary>
        public bool enabled = true;
    }
#endif

    /// <summary>重新读取隔离槽并核对替换后的结果。原生端再篡改密文确认认证失败，最后总是清除。</summary>
    public static async RevTask<object> VerifyStorageCheck(RevCancellationToken token)
    {
        bool rejected = false;
        try
        {
            var loaded = await PvpAgentSettingsStore.Load(StorageCheckSlot);
            Assert(loaded.Key == FixtureKey && loaded.Model == "deepseek-flash" && loaded.Enabled, "重新加载恢复 Key、模型和授权");
#if !UNITY_WEBGL || UNITY_EDITOR
            byte[] ciphertext = Convert.FromBase64String(PlayerPrefs.GetString(StorageCheckSlot));
            ciphertext[ciphertext.Length - 1] ^= 1;
            PlayerPrefs.SetString(StorageCheckSlot, Convert.ToBase64String(ciphertext));
            PlayerPrefs.Save();
            try
            {
                await PvpAgentSettingsStore.Load(StorageCheckSlot);
            }
            catch (Exception)
            {
                rejected = true;
            }

            Assert(rejected, "被篡改的密文必须拒绝读取");
#endif
            if (token.IsCancelled)
            {
                throw new OperationCanceledException();
            }
        }
        finally
        {
            await PvpAgentSettingsStore.Clear(StorageCheckSlot);
        }

        var cleared = await PvpAgentSettingsStore.Load(StorageCheckSlot);
        Assert(!cleared.Enabled && string.IsNullOrEmpty(cleared.Key), "清除后重新加载不能恢复 Key");
        return new Dictionary<string, object> { ["passed"] = true, ["cleaned"] = true, ["tamperRejected"] = rejected };
    }

    /// <summary>复位隔离存储，即使取消测试也完成对测试槽的删除。</summary>
    public static async RevTask<object> ClearStorageCheck(RevCancellationToken token)
    {
        await PvpAgentSettingsStore.Clear(StorageCheckSlot);
        return new Dictionary<string, object> { ["cleaned"] = true };
    }

    /// <summary>开发态固定策略，只有测试能力可安装；正式包通过预编译排除整个类型。</summary>
    public static void Install(PvpService service)
    {
        service.AnalysisRequestFactory = null;
        service.ConfigureAgent("development-fixture-not-a-real-key", "fixture", true);
        service.AgentRequestFactory = (_, position) => new Response
        {
            Content = position.Prompt.Contains("阶段=Scoring") ? "{\"actionId\":\"confirm\"}" : "{\"actionId\":\"pass\"}"
        };
    }

    /// <summary>执行安装长游戏，处理本次诊断用例操作。</summary>
    public static void InstallLongGame(PvpService service)
    {
        service.AnalysisRequestFactory = null;
        service.ConfigureAgent("development-fixture-not-a-real-key", "fixture", true);
        service.AgentRequestFactory = (_, position) =>
        {
            string action = "pass";
            if (position.Prompt.Contains("阶段=Scoring"))
            {
                action = "confirm";
            }
            else if (service.Core.Phase == GoPhase.Expanding)
            {
                action = "skip_expansion";
            }
            else if (!service.Core.PlacementLimitReached)
            {
                // 只选生产代码列出的合法候选，落满共享预算后由规则直接结算。
                if (position.TryGetAction(0, out var first))
                {
                    action = first.Id;
                }
            }
            return new Response { Content = "{\"actionId\":\"" + action + "\"}" };
        };
    }

    /// <summary>恢复当前诊断用例。</summary>
    public static void Restore(PvpService service)
    {
        service.ConfigureAgent("", "deepseek-flash", false);
        service.AgentRequestFactory = DeepSeekGoRequest.Start;
        service.AnalysisRequestFactory = DeepSeekGoRequest.StartAnalysis;
    }

    /// <summary>扩张建议复验只替换隔离局的请求边界。正式解析和棋盘、鸦鸦显示沿正常入口执行。</summary>
    internal static void InstallExpansionAdvice(PvpService service)
    {
        service.AgentRequestFactory = (_, _) => new Response { Content = "{\"actionId\":\"expand_30_0\"}" };
        service.ConfigureAgent("expansion-advice-fixture-not-a-real-key", "fixture", true);
    }

    /// <summary>固定白方与建议响应，真实候选、提交、回合和计分仍由正式代码处理。</summary>
    public static void InstallPresentation(PvpService service, bool rejectHint)
    {
        service.AnalysisRequestFactory = null;
        service.ConfigureAgent("presentation-fixture-not-a-real-key", "fixture", true);
        string[] white = { "play_0_0", "play_7_7", "play_8_7", "play_7_8", "play_7_6", "play_8_6", "play_8_5" };
        service.AgentRequestFactory = (_, position) =>
        {
            if (position.Prompt.Contains("阶段=Scoring"))
            {
                return new Response { Content = "{\"actionId\":\"confirm\"}" };
            }
            if (position.Prompt.Contains("这是给玩家的落子建议"))
            {
                return new Response { Content = rejectHint ? "{\"actionIndex\":999}" : "{\"actionId\":\"play_6_6\"}" };
            }
            int number = service.Core.MoveNumber / 2;
            string action = service.Core.ConsecutivePasses > 0 || number >= white.Length ? "pass" : white[number];
            return new Response { Content = "{\"actionId\":\"" + action + "\"}" };
        };
    }

    /// <summary>测试仅替换 HTTP 回复，快照、解析、生命周期和 HUD 均走正式路径。</summary>
    internal static void InstallAnalysis(PvpService service, bool malformed, bool baitBoard = false)
    {
        Install(service);
        if (baitBoard)
        {
            // 固定两手白棋，玩家照常落黑棋。该棋谱在第三个黑方回合确有较差的合法候选。
            service.AgentRequestFactory = (_, position) => new Response
            {
                Content = position.Prompt.Contains("这是给玩家的落子建议")
                    ? "{\"actionIndex\":0}"
                    : service.Core.Sequence == 1 ? "{\"actionId\":\"play_7_2\"}"
                    : service.Core.Sequence == 3 ? "{\"actionId\":\"play_4_8\"}" : "{\"actionId\":\"pass\"}"
            };
        }
        service.AnalysisRequestFactory = (_, position) => new Response
        {
            ReadyAt = UnityEngine.Time.realtimeSinceStartup + .55f,
            Content = malformed ? "{\"blackPercent\":120,\"actionIndex\":900,\"focus\":\"defend\"}"
                : "{\"blackPercent\":" + (service.Core.Sequence == 0 ? 35 : 76) + ",\"actionIndex\":0,\"focus\":\"territory\"}"
        };
    }

    /// <summary>对战 AI 助手检查提交或读取的响应，用于集中传递本次操作的数据。</summary>
    private sealed class Response : IGoAgentRequest
    {
        /// <summary>跟踪诊断用例的已完成是否成立；跟踪诊断用例的已释放是否成立。</summary>
        public bool Done = true, Disposed;
        /// <summary>诊断用例用来判定就绪时刻的时间点。</summary>
        public float ReadyAt;
        /// <summary>保存内容，供诊断用例读取。</summary>
        public string Content = "{\"actionId\":\"pass\"}";
        /// <summary>判断此刻是否处于已完成状态。</summary>
        public bool IsDone => Done && (ReadyAt == 0 || UnityEngine.Time.realtimeSinceStartup >= ReadyAt);
        /// <summary>读取内容。</summary>
        public string ReadContent()
        {
            return Content;
        }
        /// <summary>结束当前实例的使用并收回它持有的资源。</summary>
        public void Dispose()
        {
            Disposed = true;
        }
    }
    /// <summary>执行断言，处理本次诊断用例操作。</summary>
    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception("Agent: " + message);
        }
    }
    /// <summary>完成站位。</summary>
    private static void CompletePlacement(PvpService service)
    {
        // 与本文件原有的HTTP时间夹具一致，只推进表现时限，仍由正式Poll提交合法棋步。
        typeof(PvpService).GetField("_previewDue", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(service, -1d);
        service.Poll();
    }

    /// <summary>在人机实盘走过第 13、14 手，替换 HTTP 回执来验证模型索引、请求内容及实际吞并。</summary>
    internal static object RunExpansion(PvpConfig config)
    {
        using var service = new PvpService();
        service.Begin(config);
        service.StartComputer();
        service.AnalysisRequestFactory = null;
        service.ConfigureAgent("expansion-fixture-not-an-api-key", "fixture", true);
        int[] black = { 30, 40, 11, 12, 20, 21 };
        int[] white = { 31, 39, 60, 61, 69, 70 };
        int replies = 0;
        int expansionRequests = 0;
        service.AgentRequestFactory = (_, position) =>
        {
            int index;
            if (service.Core.Phase == GoPhase.Expanding)
            {
                expansionRequests++;
                string[] ids = position.CopyActionIds();
                index = Array.IndexOf(ids, "expand_60_0");
                string wire = DeepSeekGoRequest.InspectWireBody(position);
                Assert(index >= 0 && wire.Contains("扩张阶段") && wire.Contains("skip_expansion") &&
                    Array.FindIndex(ids, id => id.StartsWith("play_", StringComparison.Ordinal)) < 0,
                    "扩张的实际工具消息只含合法扩张或跳过");
            }
            else
            {
                int point = white[replies++];
                index = Array.IndexOf(position.CopyActionIds(), "play_" + point % GoCore.BoardSize + "_" + point / GoCore.BoardSize);
                Assert(index >= 0, "普通手的固定回复必须在真实候选内");
            }
            return new Response { Content = "{\"actionIndex\":" + index + "}" };
        };

        foreach (int point in black)
        {
            Assert(service.Submit(GoAction.Play, point % GoCore.BoardSize, point / GoCore.BoardSize), "黑方普通落子");
            service.Poll();
            CompletePlacement(service);
        }
        Assert(service.Core.MoveNumber == 12 && service.Submit(GoAction.Expand, 30, 0), "黑方第 13 手吞噬两子");
        service.Poll();
        Assert(expansionRequests == 1 && service.Core.MoveNumber == 14 && service.Core.BlackCaptures == 2 &&
            service.Core.Phase == GoPhase.Playing && service.Core.LargeStoneOriginAt(70) == 60 && service.Core.PlacementCount == 12,
            "模型第 14 手选中融合位置，下一手恢复普通落子");
        return new Dictionary<string, object> { ["passed"] = true, ["expansionRequests"] = expansionRequests,
            ["nextHand"] = service.Core.MoveNumber + 1, ["swallowed"] = service.Core.BlackCaptures, ["whiteOrigin"] = service.Core.LargeStoneOriginAt(70) };
    }

    /// <summary>一气和两气棋块同时出现，确认发给模型的气口与可选提子一致，并且不移动实盘。</summary>
    private static void CheckDecisionPrompt(PvpConfig config)
    {
        var core = new GoCore(config.komiHalfPoints);
        Assert(core.TryPlay(GoSide.Black, 0, 0, out _), "建立左下角黑棋");
        Assert(core.TryPlay(GoSide.White, 1, 0, out _), "白棋叫吃黑棋");
        Assert(core.TryPlay(GoSide.Black, 4, 4, out _), "黑棋脱先");
        ulong hash = core.StateHash;
        var position = GoAgentPosition.Create(core, GoSide.White);
        string wire = DeepSeekGoRequest.InspectWireBody(position);
        Assert(wire.Contains("独立决定") && wire.Contains("对手最强应手") && wire.Contains("顺序与优劣无关"), "提供读棋目标，不限定棋风");
        Assert(wire.Contains("1块(0,0)的气=(0,1)") && wire.Contains("2块(1,0)的气=(2,0)(1,1)"), "实际棋面消息包含双方可核对的气口");
        Assert(wire.Contains("\"strict\":true") && wire.Contains("\"tool_choice\":\"auto\"") &&
            wire.Contains("\"thinking\":{\"type\":\"enabled\"}") && wire.Contains("\"reasoning_effort\":\"low\""),
            "DeepSeek 思考模式使用自动工具选择和严格动作结构");
        position.DirectDecision = true;
        string timed = DeepSeekGoRequest.InspectWireBody(position);
        Assert(timed.Contains("\"thinking\":{\"type\":\"disabled\"}") && timed.Contains("\"max_tokens\":256"),
            "限时直出模式只为落子保留短回复");
        string[] candidates = position.CopyActionIds();
        int capture = Array.IndexOf(candidates, "play_0_1");
        Assert(position.Prompt.Contains(capture + "+1") && position.Prompt.Contains("含贴目黑减白"), "提供提子事实和计分口径");
        Assert(capture >= 0 && position.TryReadAction("{\"actionIndex\":" + capture + "}", out GoAgentAction move)
            && move.X == 0 && move.Y == 1 && core.TryPreview(GoSide.White, move.X, move.Y, out GoPlayResult result)
            && result.CapturedCount == 1, "候选索引能通过正式规则提一子");
        Assert(core.StateHash == hash && position.Matches(core), "提示词和预演不修改棋局");
    }

    /// <summary>真实棋钟和预览链路，独立验证失败暂停、原位重试、换色和请求归属。</summary>
    private static void CheckModelMatch(PvpConfig config)
    {
        using var game = new PvpService();
        game.Begin(config);
        game.ConfigureAgent("fixture", "first", true);
        game.AgentSettings.Profiles.Add(new AgentProfile { id = "other", protocol = "Chat", key = "fixture", model = "second" });
        game.AgentRequestFactory = (_, _) => new Response { Content = "{\"actionIndex\":999}" };
        Assert(game.StartModelMatch("deepseek", "other"), "可启动模型赛");
        game.Poll();
        Assert(game.ModelPaused && game.Core.Sequence == 0 && game.ComputerPreviewPoint < 0, "非法动作暂停，严禁本地代打");
        Assert(!game.Submit(GoAction.Play, 0, 0) && game.PauseModels(false), "拒绝人工干预后原位恢复");
        game.AgentRequestFactory = (seat, _) => new Response
        {
            Content = seat.Model == "first" ? "{\"actionId\":\"play_4_4\"}" : "{\"actionId\":\"play_2_2\"}"
        };
        game.Poll();
        CompletePlacement(game);
        game.Poll();
        game.AgentRequestFactory = (_, _) => new Response();
        CompletePlacement(game);
        Assert(game.CastHand == 2 && game.CastSide == GoSide.White && game.CastModel == "second" &&
            game.SpeechPoint == "C3" && game.SpeechCue == "Play", "按实际白方落点播报，下一手思考不会覆盖台词");
        Assert(game.Core.GetStone(40) == GoSide.Black && game.Core.GetStone(20) == GoSide.White, "两席模型按棋色提交");
        for (int i = 0; i < 3 && game.Core.Phase != GoPhase.Finished; i++)
        {
            game.Poll();
            if (game.ComputerPreviewPoint >= 0)
            {
                CompletePlacement(game);
            }
        }
        Assert(game.SwapModelMatch() && game.BlackName == "second" && game.WhiteName == "first" &&
            game.AgentTrace.Count == 0, "交换黑白后清空上一局请求");
    }

    /// <summary>执行当前诊断用例。</summary>
    public static string Run(PvpConfig config)
    {
        CheckDecisionPrompt(config);
        CheckModelMatch(config);
        var s = new PvpService();
        s.AnalysisRequestFactory = null;
        Assert(!s.Submit(GoAction.Play, 4, 4), "未开局提交返回拒绝，不访问空棋局");
        s.Begin(config);
        s.StartComputer();
        // 天元已占，剩余八十个合法点和停一手，验证模型可选最后一行而非本地前三。
        s.ConfigureAgent("test-key-not-real", "fixture", true);
        s.AgentRequestFactory = (_, options) =>
        {
            Assert(options.ActionCount == 81 && !options.Prompt.Contains("本地试算"), "云端独立查看完整合法棋谱");
            Assert(options.Prompt.Contains("1黑Play(4,4)"), "按正式棋谱传递上一手");
            return new Response { Content = "{\"actionIndex\":79}" };
        };
        s.Submit(GoAction.Play, 4, 4);
        s.Poll();
        Assert(s.ComputerPreviewPoint == 80, "云端选择右下角后必须原位预览");
        CompletePlacement(s);
        Assert(s.Core.GetStone(80) == GoSide.White && s.ComputerLandingPoint == 80, "右下角实际落子与云端一致");
        s.StartComputer();
        Assert(!s.ConfigureAgent("", "model", true), "缺少Key拒绝启用");
        Assert(s.ConfigureAgent("test-key-not-real", "model", true), "设置可启用");
        Assert(!s.SetAgentControl(true), "人机玩家不可托管");
        int requests = 0;
        var response = new Response();
        s.AgentRequestFactory = (_, position) => { requests++; return response; };
        Assert(s.Submit(GoAction.Pass), "玩家停一手");
        s.Poll();
        Assert(s.Core.Phase == GoPhase.Finished && s.Core.EndReason == GoEndReason.Scored && response.Disposed, "人机双停直接结算并释放请求");
        Assert(!s.Submit(GoAction.ConfirmScore) && s.Core.Sequence == 2, "自动计分不再接受确认");
        s.StartComputer();
        s.Submit(GoAction.Play, 4, 4);
        response = new Response { Done = false };
        s.Poll();
        int count = requests;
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
        Assert(s.Core.Sequence == 1 && s.ComputerPreviewPoint >= 0 && requests == count, "本地回退先亮格且不重复付费");
        CompletePlacement(s);
        Assert(s.Core.Sequence == 2, "亮格结束后只提交一次落子");
        var position = GoAgentPosition.Create(s.Core, GoSide.Black);
        ulong hash = s.Core.StateHash;
        Assert(!position.TryReadAction("{\"actionId\":\"play_4_4\"}", out _), "已占落点不在候选中");
        Assert(!position.TryReadAction(" ", out _) && !position.TryReadAction("not-json", out _), "空白和畸形响应被拒绝");
        Assert(s.Core.StateHash == hash && position.Matches(s.Core), "候选生成与解析不改变实盘");
        s.Dispose();
        s = new PvpService();
        s.AnalysisRequestFactory = null;
        s.Begin(config);
        s.StartComputer();
        s.ConfigureAgent("test-key-not-real", "fixture", true);
        response = new Response { Done = false };
        s.AgentRequestFactory = (_, position) => response;
        s.Submit(GoAction.Play, 4, 4);
        s.Poll();
        typeof(PvpService).GetField("_requestStarted", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(s, -120d);
        s.Poll();
        Assert(response.Disposed && s.ComputerPreviewPoint >= 0, "HTTP绝对超时后排入本地应手");
        CompletePlacement(s);
        Assert(s.Core.Sequence == 2, "超时回退完成合法落子");
        s.Dispose();
        return "PASS: Agent 人机闭环、权限、取消、单请求、非法输出、本地回退、候选隔离";
    }
}

}
#endif
