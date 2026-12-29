#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Endless;
using RevGame.Flow;
using RevGame.Pvp;
using RevGame.Pvp.Networking;
using RevGame.Services;
using Revolution;
using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>补齐运行时测试面板的游戏模式入口。自动化与 GM 共用玩家业务路径和参数校验。</summary>
    public static partial class GameGmCommands
    {
        /// <summary>只允许隔离环境通过测试接口改档，正式玩家从设置面板修改。</summary>
        private static string SetVisualBudget(int quality, int effects, int muted)
        {
            if ((uint)quality > 3 || (uint)effects > 3 || (uint)muted > 15)
            {
                throw new RevGMUsageException("画质、特效取 0～3，关闭项为背景 1、数字 2、震动 4、闪光 8 的和");
            }
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated)
            {
                throw new RevGMUsageException("请在隔离会话中修改表现预算");
            }
            var visual = GameDisplaySettings.Visuals;
            visual.Set(new RevVisualOptions((RevVisualLevel)quality, (RevVisualLevel)effects, (RevVisualMute)muted));
            return $"画质 {visual.Effective.Quality}，特效 {visual.Effective.Effects}，关闭 {visual.Effective.Muted}";
        }

        /// <summary>只读帧内统计。跨帧累计由各自业务持有，退出域后不为诊断保留旧服务。</summary>
        private static object FrameWorkState()
        {
            var scheduler = RevFrameScheduler.Shared;
            var endless = RevServices.Get<EndlessService>();
            var result = new Dictionary<string, object>
            {
                ["trackedFonts"] = RevGame.View.BattleEffectView.TrackedFonts,
                ["watchedEffects"] = RevGame.View.BattleEffectView.WatchedCount,
                ["frame"] = Time.frameCount, ["steps"] = scheduler.Steps, ["spentMs"] = scheduler.SpentMs,
                ["marchUsed"] = endless?.ReusedMarchSlots ?? 0, ["marchRejected"] = endless?.InvalidMarchSlots ?? 0,
                ["marchImmediate"] = endless?.ImmediateMarchSlots ?? 0
            };
            // GM 经常先于 LateUpdate 到达。保留原帧内字段，另外给出最近一次完成派发的帧号与整批数据。
            if (scheduler.LastDispatch is RevFrameScheduler.DispatchSample sample)
            {
                result["dispatchFrame"] = sample.Frame;
                result["offered"] = sample.Offered;
                result["dispatchSteps"] = sample.Steps;
                result["dispatchMs"] = sample.SpentMs;
                result["limitMs"] = sample.LimitMs;
                result["peakBlockMs"] = sample.PeakBlockMs;
                result["missed"] = sample.Missed;
                result["longestWait"] = sample.LongestWait;
                result["invalidated"] = sample.Invalidated;
                result["overruns"] = sample.Overruns;
            }
#if UNITY_EDITOR
            result["volleyHeld"] = EndlessArena.HeldForCheck;
            var battle = RevServices.Get<IBattleService>() as BattleService;
            result["formationPartial"] = battle?.FormationDraft.PartialUses ?? 0;
            result["formationUsed"] = battle?.FormationDraft.Used ?? 0;
            result["formationExpired"] = battle?.FormationDraft.Expired ?? 0;
            result["formationBlocks"] = battle?.FormationDraft.Cost.Blocks ?? 0;
            // 批次、槽位和块数分别报告，缺样时不把零值当作实际分位数。
            result["formationP95Ms"] = battle?.FormationDraft.Cost.P95Ms ?? 0;
            // 同一回合按差值看提前准备、已作废部分与正式入口成本。作废已包含在准备总量内。
            result["formationWorkMs"] = battle?.FormationDraft.Cost.WorkMs ?? 0;
            result["formationDiscardedMs"] = battle?.FormationDraft.Cost.DiscardedMs ?? 0;
            result["formationTailMs"] = battle?.FormationDraft.Cost.TailMs ?? 0;
            result["marchWorkMs"] = endless?.MarchCost.WorkMs ?? 0;
            result["marchDiscardedMs"] = endless?.MarchCost.DiscardedMs ?? 0;
            result["marchTailMs"] = endless?.MarchCost.TailMs ?? 0;
            result["formationRecentFit"] = battle?.FormationDraft.Cost.RecentFit;
            result["marchRecentFit"] = endless?.MarchCost.RecentFit;
            result["formationRisk"] = battle?.FormationDraft.Cost.AtRisk ?? false;
            result["formationProbe"] = battle?.FormationDraft.Cost.Probing ?? false;
            result["formationAcceptedBatches"] = battle?.FormationDraft.Cost.Used ?? 0;
            result["formationDiscardedBatches"] = battle?.FormationDraft.Cost.Discarded ?? 0;
            result["marchP95Ms"] = endless?.MarchCost.P95Ms ?? 0;
            result["marchRisk"] = endless?.MarchCost.AtRisk ?? false;
            result["marchProbe"] = endless?.MarchCost.Probing ?? false;
            result["marchAcceptedBatches"] = endless?.MarchCost.Used ?? 0;
            result["marchDiscardedBatches"] = endless?.MarchCost.Discarded ?? 0;
            result["blockerSteps"] = endless?.BlockerSteps ?? 0;
            result["marchDeferred"] = endless?.MarchCost.Deferred ?? 0;
            result["coverageRows"] = endless?.CoverageCost.Blocks ?? 0;
            var pvp = RevServices.Get<PvpService>();
            result["rankUses"] = pvp?.PreparedRankUses ?? 0;
            result["replayFrames"] = pvp?.PreparedReplayFrames ?? 0;
            result["searchWidth"] = pvp?.SearchWidth ?? 0;
            result["lastSearchNeededTail"] = pvp?.LastSearchNeededTail ?? false;
            result["searchSlices"] = pvp?.SearchSlices ?? 0;
            result["peakMs"] = (pvp?.SearchPeakTicks ?? 0) * 1000d / System.Diagnostics.Stopwatch.Frequency;
            result["totalMs"] = (pvp?.SearchTotalTicks ?? 0) * 1000d / System.Diagnostics.Stopwatch.Frequency;
#endif
            return result;
        }

        /// <summary>登记对战、无尽和测试包诊断指令。所有名称由启动宿主统一注销。</summary>
        private static void RegisterModeCommands()
        {
#if UNITY_EDITOR
            RegisterCommand("性能/首战开始", "隔离大厅开始记录首击，布阵借用上限 -1 不限，停留帧数默认 0", args =>
            {
                if (!RevServices.GetRequired<StoryProgress>().IsIsolated || RevServices.GetRequired<GameFlow>().Screen != GameScreen.Home)
                {
                    throw new RevGMUsageException("仅限隔离大厅");
                }
                return OpeningTrace.Begin(args.Int(0, -1), args.Int(1, 0));
            }, RevGMArg.Int("布阵上限", -1), RevGMArg.Int("停留帧", 0));
            RegisterCommand("性能/首战结果", "查看加载、整备、交火前和首批实际耗时", _ => RevAutomationJson.Write(OpeningTrace.State()));
            RegisterCommand("性能/首战清理", "取消首击记录并清除整备限制", _ =>
            {
                OpeningTrace.Reset();
                return "cleared";
            });
#endif
            RegisterPvpModeCommands();
#if UNITY_EDITOR
            RegisterCommand("性能/齐射画面对照", "在隔离无尽用三对真实弹道核对四个时刻的本体、拖尾、描边与独立退场",
                _ => RevAutomationJson.Write(RevGame.View.BattleEffectView.CompareVolley()));
            RegisterCommand("性能/单核固定输入", "隔离会话测走位、整队、敌潮最近目标和九路建议，返回每次微秒及分配量",
                _ => RevAutomationJson.Write(CpuWorkSamples.Measure()));
#endif
            RegisterCommand("性能/分片状态", "查看当前帧与最近派发的额度、超支、等待、失效、行军复用及编辑器搜索补算",
                _ => RevAutomationJson.Write(FrameWorkState()));
            RegisterEndlessModeCommands();
            RegisterCommand("测试包/开放状态", "读取测试包和 Editor 预览标记、章节、棋种、插画和续篇开放情况", _ => ContentAccessState());
            RegisterCommand("测试包/性能面板", "显示或隐藏游戏内帧率和性能面板", args =>
                InvokeTestAction("game.performance.panel", new Dictionary<string, object> { ["visible"] = args.Bool(0, true) }),
                RevGMArg.Bool("显示", true));
            RegisterCommand("画面/档位保存检查", "临时槽检查双档组合与保存恢复", _ => GameDevicePolicyChecks.CheckVisualSettings());
            RegisterCommand("画面/设置预算", "画质、特效分别为 0 自动、1 低、2 中、3 高，关闭项按位相加", args =>
                SetVisualBudget(args.Int(0), args.Int(1), args.Int(2, 0)), RevGMArg.IntRequired("画质"),
                RevGMArg.IntRequired("特效"), RevGMArg.Int("关闭项", 0));
            RegisterAction("测试包/设备状态", "读取实际设备、战斗画质预算与显示状态", "game.device-optimization.state");
            RegisterAction("测试包/性能状态", "读取开发测试负载和资源交接现状", "game.performance.state");
            RegisterCommand("画面/窗口状态", "读取窗口或屏幕像素、全屏和切换状态", _ => DisplayState());
            RegisterCommand("画面/设置全屏", "在支持的桌面包切换全屏或窗口，稍后查看窗口状态", args =>
            {
                if (!GameDisplaySettings.Available)
                {
                    throw new RevGMUsageException("窗口模式切换只在桌面独立包可用。");
                }
                RevServices.GetRequired<GameDisplaySettings>().SetFullscreen(args.Bool(0, true));
                return DisplayState();
            }, RevGMArg.Bool("全屏", true));
        }

        /// <summary>联机从页面入口完成搜索、邀请和棋局操作。涉及两个设备时使用双方真实回执。</summary>
        private static void RegisterPvpModeCommands()
        {
            RegisterCommand("围棋对战/本地双人", "从大厅或空闲围棋菜单打开本地双人棋盘", _ => OpenPvpMode("Local"));
            RegisterCommand("围棋对战/人机", "从大厅或空闲围棋菜单打开人机棋盘", _ => OpenPvpMode("Computer"));
            RegisterCommand("围棋对战/局域网", "打开局域网发现页面，等待页面交付后可以搜索设备", _ => OpenPvpMode("Lan"));
            RegisterCommand("围棋对战/服务器", "打开服务器连接页面，等待页面交付后可以填写地址", _ => OpenPvpMode("Server"));
            RegisterAction("围棋对战/状态", "查看当前页面、对局阶段、联机状态、棋谱序号和指纹", "pvp.state");
            RegisterCommand("围棋对战/搜索设备", "重新搜索并切回普通围棋邀请", args =>
                SearchLanDevices(args.Str(0, "棋友"), false), RevGMArg.Str("昵称", "棋友"));
            RegisterCommand("围棋对战/决斗模式邀请", "按昵称重新搜索，再用邀请设备发出决斗邀请", args =>
                SearchLanDevices(args.Str(0, "棋友"), true), RevGMArg.Str("昵称", "棋友"));
            RegisterAction("围棋对战/决斗邀请回归", "用隔离双端验证重搜、拒绝重邀和无棋盘开局", "pvp.lan-duel-begin");
            RegisterAction("围棋对战/决斗邀请回归状态", "核对双端决斗指纹、完成和清理状态", "pvp.lan-game-state");
            RegisterCommand("围棋对战/临时接收邀请", "从空闲局域网页开启本次接收，用状态查看桥接是否就绪", args =>
                InvokeTestAction("pvp.lan-listen", new Dictionary<string, object> { ["nickname"] = args.Str(0, "棋友") }),
                RevGMArg.Str("昵称", "棋友"));
            RegisterCommand("围棋对战/附近设备", "列出当前找到的设备和可用于邀请的序号及设备 ID", _ => ListLanDevices());
            RegisterCommand("围棋对战/邀请设备", "用当前设备序号或完整 ID 发起邀请，需对方确认", args =>
                InviteLanDevice(args.Str(0)), RevGMArg.Str("序号或设备ID"));
            RegisterCommand("围棋对战/处理邀请", "接受或拒绝当前局域网来访邀请", args =>
                InvokeTestAction("pvp.accept", new Dictionary<string, object> { ["accept"] = args.Bool(0, true) }),
                RevGMArg.Bool("接受", true));
            RegisterAction("围棋对战/取消邀请", "取消当前待处理邀请，保留搜索会话", "pvp.cancel-invite");
            RegisterAction("围棋对战/联机回归", "在围棋场景启动隔离 UDP/UTP 检查，仅一端主动搜索", "pvp.lan-check-begin");
            RegisterAction("围棋对战/联机回归状态", "查看双端发现、邀请、传输与清理结果", "pvp.lan-check-state");
            RegisterCommand("围棋对战/连接服务器", "用主机名或 IPv4 加端口连真实服务器，之后查连接状态", args =>
                InvokeTestAction("pvp.connect", new Dictionary<string, object> { ["endpoint"] = args.Str(0), ["nickname"] = args.Str(1, "棋友") }),
                RevGMArg.Str("服务器地址"), RevGMArg.Str("昵称", "棋友"));
            RegisterAction("围棋对战/匹配", "已连接时开始匹配，排队中再次执行为取消", "pvp.match");
            RegisterCommand("围棋对战/落点", "提交一手九路棋，横纵坐标从 0 到 8", args =>
                PlayPvpAction("Play", args.Int(0), args.Int(1)), RevGMArg.IntRequired("横坐标"), RevGMArg.IntRequired("纵坐标"));
            RegisterCommand("围棋对战/停一手", "提交当前席位停一手", _ => PlayPvpAction("Pass"));
            RegisterCommand("围棋对战/标记死子", "数子时切换指定棋块的死活标记，坐标从 0 到 8", args =>
                PlayPvpAction("ToggleDead", args.Int(0), args.Int(1)), RevGMArg.IntRequired("横坐标"), RevGMArg.IntRequired("纵坐标"));
            RegisterCommand("围棋对战/确认数子", "确认当前数子结果，按双方规则结算", _ => PlayPvpAction("ConfirmScore"));
            RegisterCommand("围棋对战/恢复落子", "退出数子并根据规则重新开始落子", _ => PlayPvpAction("Resume"));
            RegisterCommand("围棋对战/认输", "用当前席位认输并结算，执行前需确认", _ => PlayPvpAction("Resign"), RevGMFlags.HighRisk);
            RegisterAction("围棋对战/托管调用轨迹", "查看托管请求耗时和返回类别，结果不含凭据", "pvp.agent-trace");
            RegisterAction("围棋对战/关闭托管", "关闭当前席位的托管并移除本局测试替身", "pvp.agent-off");
            RegisterAction("围棋对战/挑战决斗", "按正常劣势条件提交决斗挑战", "pvp.duel-challenge");
            // 隔离训练局通过同一组正式 HUD 输入，验证施印、横扫和引爆。
            RegisterAction("围棋对战/鸦印准备", "接近隔离训练对手并蓄能", "pvp.duel-arcade-prepare");
            RegisterAction("围棋对战/鸦印连招", "依次点击三段普攻、鸦袭、掠羽和鸦宴", "pvp.duel-arcade-combo");
#if UNITY_EDITOR
            RegisterAction("围棋对战/鸦印录制", "在已准备的隔离局点击六连并采集 1920×1080 实际画面", "pvp.duel-arcade-record");
            RegisterAction("围棋对战/鸦印录制状态", "读取实际采帧数、时间轴目录和录制错误", "pvp.duel-arcade-record-state");
#endif
            RegisterAction("围棋对战/鸦印结果", "读取落地、标记和额外伤害结果", "pvp.duel-arcade-state");
            RegisterAction("围棋对战/决斗状态", "查看选角、就绪、帧同步和决斗状态", "pvp.duel-state");
        }

        /// <summary>无尽测试沿用真实阶段和消耗条件，压力命令也能选择后台检查点对照。</summary>
        private static void RegisterEndlessModeCommands()
        {
            RegisterCommand("无尽/选阵背景定帧", "0 麦田、6 荒野、12 浅海、18 荒野、24 麦田，-1 继续", args =>
            {
                var panel = RevUI.Get<EndlessEntryPanel>();
                if (panel == null)
                {
                    throw new RevGMUsageException("请先打开无尽选阵页。");
                }
                float seconds = args.Float(0, -1f);
                panel.PreviewPortal(seconds);
                return seconds < 0 ? "已恢复选阵背景循环" : $"选阵背景停在 {seconds:F2} 秒";
            }, RevGMArg.Float("秒", -1f));
            RegisterCommand("无尽/选阵预览", "在已打开的无尽选阵页选择0～2并读取实际显示的开局与首波建议", args =>
            {
                int index = args.Int(0, 0);
                var panel = RevUI.Get<EndlessEntryPanel>();
                if (panel == null || !panel.IsOpened || index < 0 || index > 2)
                {
                    throw new RevGMUsageException("请先打开无尽选阵页并指定棋阵0～2。");
                }
                panel.Pick(index);
                return panel.FormationPreviewText;
            }, RevGMArg.Int("棋阵", 0));
            RegisterCommand("无尽/选择棋阵测试局", "从大厅开隔离局，棋阵 0 弩雨、1 炎环、2 守眼", args =>
                InvokeTestAction("endless.enter", new Dictionary<string, object> { ["formation"] = args.Int(0) }), RevGMArg.Int("棋阵", 0));
            RegisterAction("无尽/状态", "读取无尽的阶段、时间、手牌、升级、存档与资源摘要", "endless.state");
            RegisterAction("无尽/背景状态", "查询选阵流彩、当前地貌、换景进度和棋格换色", "endless.backdrop");
#if UNITY_EDITOR
            RegisterAction("无尽/换景连拍", "隔离局发放一次领主奖励，按每秒 30 个演出采样点连拍", "endless.crossing-capture");
#endif
#if UNITY_EDITOR || UNITY_ANDROID
            RegisterCommand("无尽/敌潮顶点模式", "隔离局比较 CPU 顶点准备。0 自动、1 主线程、2 并行", args =>
            {
                int mode = args.Int(0);
                if (mode < 0 || mode > 2)
                {
                    throw new RevGMUsageException("顶点模式需要使用 0、1 或 2。");
                }
                return InvokeTestAction("endless.horde-cpu-geometry", new Dictionary<string, object>
                {
                    ["mode"] = mode == 0 ? "auto" : mode == 1 ? "main" : "jobs"
                });
            }, RevGMArg.Int("模式", 0));
            RegisterAction("无尽/敌潮顶点状态", "读取真实网格方块数和并行提交次数", "endless.horde-vertex-state");
#endif
#if UNITY_EDITOR
            RegisterAction("无尽/敌潮顶点测量", "在独立网格对照串行与并行的坐标及提交用时", "endless.horde-geometry-benchmark");
#endif
            RegisterAction("无尽/开始迎战", "从当前整备阶段进入战斗", "endless.start");
            RegisterAction("无尽/暂停或继续", "执行玩家暂停或恢复", "endless.pause");
            RegisterAction("无尽/慢速改阵", "走玩家本分钟的慢速改阵入口", "endless.rearrange");
            RegisterEndlessChoice("无尽/选牌", "选择手牌栏从 0 起的编号", "endless.card");
            RegisterEndlessChoice("无尽/选择升级", "选择当前升级候选从 0 起的编号", "endless.choose");
            RegisterEndlessChoice("无尽/进化", "按编号选择配方，满足条件才消耗核心", "endless.evolve");
            RegisterCommand("无尽/落点", "点击无尽棋盘，横纵坐标从 0 到 8", args =>
                InvokeTestAction("endless.cell", new Dictionary<string, object> { ["x"] = args.Int(0), ["y"] = args.Int(1) }),
                RevGMArg.IntRequired("横坐标"), RevGMArg.IntRequired("纵坐标"));
            RegisterAction("无尽/存档返回", "完整保存当前隔离测试局并返回大厅，可用继续测试局恢复", "endless.save-exit");
            RegisterCommand("无尽/立即结算", "结束当前无尽局并交给正常结算，执行前需确认",
                _ => InvokeTestAction("endless.finish"), RevGMFlags.HighRisk);
            RegisterCommand("无尽/压力生怪", "向隔离测试局提交指定敌人数量，可对照后台内存检查点", args =>
                InvokeTestAction("endless.stress", new Dictionary<string, object>
                {
                    ["enemies"] = args.Int(0),
                    ["backgroundCheckpoints"] = args.Bool(1)
                }), RevGMArg.Int("敌人数", 128), RevGMArg.Bool("后台检查点"));
        }

        /// <summary>复用无尽各选项的既有编号参数。</summary>
        private static void RegisterEndlessChoice(string command, string description, string action)
        {
            RegisterCommand(command, description, args =>
                InvokeTestAction(action, new Dictionary<string, object> { ["index"] = args.Int(0) }), RevGMArg.IntRequired("编号"));
        }

        /// <summary>为无参的业务动作登记 GM 说明。</summary>
        private static void RegisterAction(string command, string description, string action)
        {
            RegisterCommand(command, description, _ => InvokeTestAction(action));
        }

        /// <summary>本地调用已登记的运行期动作，复用参数校验与业务拒绝。跨帧动作由 GM 跟踪完成。</summary>
        private static string InvokeTestAction(string action, Dictionary<string, object> arguments = null, bool confirm = false)
        {
            if (IsTestOperation(action) && _testOperation != null)
            {
                throw new RevGMUsageException("已有跨帧测试，请等待出结果或取消后重试。");
            }
            int errorsBefore = RevRuntimeAutomation.ErrorCount;
            object result = RevRuntimeAutomation.Invoke(action, arguments == null ? "{}" : RevAutomationJson.Write(arguments), confirm);
            if (result is RevRuntimeOperation operation)
            {
                return TrackTestOperation(action, operation, errorsBefore);
            }
            if (result is Dictionary<string, object> fields && fields.TryGetValue("accepted", out object accepted) && accepted is false)
            {
                fields.TryGetValue("reason", out object reason);
                fields.TryGetValue("status", out object status);
                string message = reason as string;
                if (string.IsNullOrEmpty(message))
                {
                    message = status as string;
                }
                throw new RevGMUsageException(string.IsNullOrEmpty(message) ? "当前场景或阶段无法执行。" : message);
            }
            return RevAutomationJson.Write(result);
        }

        /// <summary>开局走玩家菜单和 GameFlow，在活跃棋局或排队时要求先正常退房。</summary>
        private static string OpenPvpMode(string mode)
        {
            var flow = RevServices.GetRequired<GameFlow>();
            if (flow.Screen == GameScreen.Home && flow.EnterPvp(mode))
            {
                return "已接受，等待过场完成后再操作。";
            }
            var panel = RevUI.Get<PvpPanel>();
            var service = RevServices.GetRequired<PvpService>();
            if (flow.Screen == GameScreen.Pvp && !flow.IsGameplayBlocked && panel != null && panel.Menu == "Entry" &&
                service.Core == null && !service.Queued)
            {
                panel.ShowDestination(mode);
                return "已提交模式请求，请查看对战状态。";
            }
            throw new RevGMUsageException("请从大厅或空闲围棋模式菜单选择对战方式。");
        }

        /// <summary>读取正在搜索的设备列表，以玩家看到的当前顺序显示序号。</summary>
        private static IReadOnlyList<LanPeerInfo> ReadLanDevices()
        {
            LanPeerTransport lan = RevServices.GetRequired<PvpService>().Lan;
            if (lan?.IsSearching != true)
            {
                throw new RevGMUsageException("请先在局域网页开始搜索。");
            }
            return lan.Peers;
        }

        /// <summary>两个搜索指令都要求局域网页已打开，只刷新设备，不代替玩家选人。</summary>
        private static string SearchLanDevices(string nickname, bool duel)
        {
            if (!RevUI.IsOpen<PvpLanPanel>())
            {
                throw new RevGMUsageException("请先打开局域网页，等待过场结束。");
            }
            return InvokeTestAction(duel ? "pvp.lan-duel" : "pvp.lan", new Dictionary<string, object> { ["nickname"] = nickname });
        }

        /// <summary>设备名字便于人工辨认，完整 ID 供精确邀请使用。决斗模式标出需要升级的同网端。</summary>
        private static string ListLanDevices()
        {
            IReadOnlyList<LanPeerInfo> peers = ReadLanDevices();
            if (peers.Count == 0)
            {
                return "暂时没有找到同网设备。";
            }
            var lines = new System.Text.StringBuilder();
            bool duel = RevServices.GetRequired<PvpService>().Lan.SearchDuel;
            for (int i = 0; i < peers.Count; i++)
            {
                LanPeerInfo peer = peers[i];
                lines.Append(i + 1).Append("  ").Append(peer.Name).Append("  ·  ").Append(peer.DeviceModel)
                    .Append(peer.Busy ? "  ·  忙碌" : duel && !peer.SupportsDuelInvitation ? "  ·  需升级" :
                        duel ? "  ·  可邀请决斗" : "  ·  可邀请围棋").AppendLine().AppendLine(peer.Id);
            }
            return lines.ToString();
        }

        /// <summary>用当前列表序号或完整 ID 选择设备，实际权限、繁忙和超时由邀请业务检查。</summary>
        private static string InviteLanDevice(string device)
        {
            IReadOnlyList<LanPeerInfo> peers = ReadLanDevices();
            if (int.TryParse(device, out int number))
            {
                if (number < 1 || number > peers.Count)
                {
                    throw new RevGMUsageException("设备序号已变化，请重新查看附近设备。");
                }
                device = peers[number - 1].Id;
            }
            return InvokeTestAction("pvp.invite", new Dictionary<string, object> { ["peerid"] = device });
        }

        /// <summary>九路棋动作走同一命令链。无坐标的动作按规则传入 -1。</summary>
        private static string PlayPvpAction(string kind, int x = -1, int y = -1)
        {
            return InvokeTestAction("pvp.action", new Dictionary<string, object> { ["kind"] = kind, ["x"] = x, ["y"] = y });
        }

        /// <summary>把实际模块的权限和真实通关位一起回传，用于区分开放和存档进度。</summary>
        private static string ContentAccessState()
        {
            var battle = (BattleService)RevServices.GetRequired<IBattleService>();
            var progress = RevServices.GetRequired<YayaMemoryProgress>();
            return RevAutomationJson.Write(new Dictionary<string, object>
            {
                ["testPlayer"] = Consts.IsTestPlayer,
                ["editorPreview"] = Consts.EditorContentOpenByDefault,
                ["openedByDefault"] = Consts.ContentOpenByDefault,
                ["unlockedChapter"] = battle.UnlockedChapter,
                ["unlockedPieceKinds"] = battle.UnlockedPieceKindCountForDevelopment,
                ["configuredPieceKinds"] = battle.ConfiguredPieceKindCountForDevelopment,
                ["unlockedMemories"] = progress.Unlocked,
                ["clearedMemories"] = progress.Cleared,
                ["cottageUnlocked"] = progress.IsCottageStoryUnlocked,
                ["pvpTutorialPrompt"] = RevServices.GetRequired<GameFlow>().ShouldPromptPvpTutorial
            });
        }

        /// <summary>返回实际屏幕尺寸和窗口设置能力。窗口切换还在等待确认时会显示 switching。</summary>
        private static string DisplayState()
        {
            var display = RevServices.GetRequired<GameDisplaySettings>();
            return RevAutomationJson.Write(new Dictionary<string, object>
            {
                ["available"] = GameDisplaySettings.Available, ["width"] = Screen.width, ["height"] = Screen.height,
                ["fullscreen"] = Screen.fullScreen, ["switching"] = display.Switching
            });
        }
    }
}
#endif
