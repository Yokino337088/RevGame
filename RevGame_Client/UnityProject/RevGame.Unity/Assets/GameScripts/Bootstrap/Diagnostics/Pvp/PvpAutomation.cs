#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Flow;
using RevGame.Pvp.Networking;
using Revolution;
using UnityEngine;

namespace RevGame.Pvp
{
    /// <summary>
    /// 九路围棋的开发态窄入口。MCP 发现的是这些明确注册的能力，不反射任意服务方法。
    /// 玩家按钮与测试共用 Service / GameFlow，查询不推进棋局；网络夹具另有 owner，失败也能独立收回。
    /// </summary>
    public static partial class PvpAutomation
    {
        /// <summary>保存所有者，供诊断用例读取。</summary>
        private static readonly object Owner = new object();
        /// <summary>保存 KCP 对手，供诊断用例读取。</summary>
        private static PvpKcpOpponentCheck _kcpOpponent;
        /// <summary>保存检查所有者，供诊断用例读取。</summary>
        private static readonly object CheckOwner = new object();
        /// <summary>保存游戏检查所有者，供诊断用例读取。</summary>
        private static readonly object GameCheckOwner = new object();
        /// <summary>空状态使用的固定文字或标识。</summary>
        private const string Empty = "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";
        /// <summary>保存局域网检查，供诊断用例读取。</summary>
        private static LanTransportChecks _lanCheck;
        /// <summary>跟踪诊断用例的检查正在运行是否成立。</summary>
        private static bool _checkRunning;
        /// <summary>跟踪诊断用例的检查已取消是否成立。</summary>
        private static bool _checkCancelled;
        /// <summary>保存检查错误，供诊断用例读取。</summary>
        private static string _checkError = string.Empty;
        /// <summary>保存局域网游戏检查，供诊断用例读取。</summary>
        private static PvpLanGameChecks _lanGameCheck;
        /// <summary>跟踪诊断用例的游戏检查正在运行是否成立。</summary>
        private static bool _gameCheckRunning;
        /// <summary>跟踪诊断用例的游戏检查已取消是否成立。</summary>
        private static bool _gameCheckCancelled;
        /// <summary>保存游戏检查错误，供诊断用例读取。</summary>
        private static string _gameCheckError = string.Empty;

        /// <summary>供诊断用例执行业务操作和读取状态的服务引用。</summary>
        private static PvpService Service
        {
            get
            {
                return RevServices.GetRequired<PvpService>();
            }
        }

        /// <summary>提供诊断用例中流程的当前值。</summary>
        private static GameFlow Flow
        {
            get
            {
                return RevServices.GetRequired<GameFlow>();
            }
        }

        /// <summary>只在 Bootstrap 的开发态分支调用一次。输入Schema限定枚举、坐标与字符串长度，正式包不保留这些入口。</summary>
        public static void Register()
        {
            const string seats = "{\"type\":\"object\",\"properties\":{\"black\":{\"type\":\"integer\",\"minimum\":1},\"white\":{\"type\":\"integer\",\"minimum\":1}},\"required\":[\"black\",\"white\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("pvp.models-start", "按已存配置序号启动本地模型赛，会消耗两方额度", seats, json =>
            {
                var args = JsonUtility.FromJson<ModelSeats>(json);
                bool accepted = StartModels(args.black, args.white);
                return Result(accepted, Service.AgentStatus);
            }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.models-pause", "暂停本地模型赛", Empty,
                _ => Result(Service.PauseModels(true), Service.AgentStatus), owner: Owner);
            RevRuntimeAutomation.Register("pvp.models-resume", "继续本地模型赛，失败时重试原局面", Empty,
                _ => Result(Service.PauseModels(false), Service.AgentStatus), owner: Owner);
            const string switchSchema = "{\"type\":\"object\",\"properties\":{\"side\":{\"type\":\"integer\",\"enum\":[1,2]},\"number\":{\"type\":\"integer\",\"minimum\":1}},\"required\":[\"side\",\"number\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("pvp.models-switch", "只为当前棋局的指定棋色切换下次请求", switchSchema, json =>
            {
                var input = JsonUtility.FromJson<SeatSwitch>(json);
                bool accepted = SwitchSeat(input.side, input.number);
                return Result(accepted, accepted ? "下次请求生效" : "请核对棋色权限及模型序号");
            }, owner: Owner);
            RevGM.Register("围棋/进入聊天测试局", "从空闲围棋入口开始一局回环联机，结束用 围棋/退出聊天测试局", args =>
            {
                var result = (Dictionary<string, object>)BeginLanGameCheck(visibleDuel: true, chatPreview: true);
                return (bool)result["accepted"] ? "正在连接回环对手" : result["reason"].ToString();
            });
            RevGM.Register("围棋/发送测试消息", "在聊天测试局发送一行正文，省略正文发送 你好，请多指教！", args =>
                _gameCheckRunning && _lanGameCheck?.ChatPreview == true &&
                Service.SendChat(string.IsNullOrWhiteSpace(args.Text) ? "你好，请多指教！" : args.Text)
                    ? "测试消息已发送" : "未进入聊天测试局、连接尚未就绪或消息无效");
            RevGM.Register("围棋/退出聊天测试局", "关闭回环测试并退出对局", args =>
            {
                if (!_gameCheckRunning || _lanGameCheck?.ChatPreview != true)
                {
                    return "当前没有聊天测试局";
                }
                Cleanup();
                return "聊天测试局已清理";
            });
            RevGM.Register("围棋/发送聊天", "联机局内发送一行消息，例如 围棋/发送聊天 你好", args =>
                Service.SendChat(args.Text) ? "消息已提交" : "未连接、内容无效或发送过快");
            RevGM.Register("围棋/对战背景", "省略查询，0 神殿，1 水墨，2 打开入口，3 收起，4 打开选择", args =>
                RevUI.Get<PvpEntryPanel>()?.ThemeControl(args.Int(0, -1)) ??
                RevUI.Get<PvpPanel>()?.ThemeControl(args.Int(0, -1)) ?? "请先进入玩家对战");
            RevGM.Register("围棋/聊天窗口", "0 收起，1 展开，2 展开或收起本人模型，3 提示气泡，4 切换AI托管，5 决斗测试，默认查询", args =>
                RevUI.Get<PvpPanel>()?.ChatControls(args.Int(0, -1)) ?? "未打开棋盘");
            RevGM.Register("围棋/局内切换", "棋色 1黑 2白，模型配置序号，例如 围棋/局内切换 2 3", args =>
                SwitchSeat(args.Int(0, 0), args.Int(1, 0)) ? "下次请求生效" : "无法切换，请核对棋色和配置");
            RevGM.Register("围棋/结算检查", "查询当前结算、复盘和模型赛按钮，无参数", args =>
                RevUI.Get<PvpPanel>()?.ScoreCardState() ?? "未打开棋盘");
            RevRuntimeAutomation.Register("pvp.score-card", "读取可见结算面板和按钮状态", Empty,
                _ => new Dictionary<string, object> { ["text"] = RevUI.Get<PvpPanel>()?.ScoreCardState() ?? "" }, readOnly: true, owner: Owner);
            RevGM.Register("围棋/战况播报", "读取模型对战当前播报，无参数", args =>
                Service.ModelMatch ? RevUI.Get<PvpPanel>()?.VisibleSpeech ?? "" : "当前不是模型赛");
            RevGM.Register("围棋/模型对战", "黑方配置序号 白方配置序号，使用双方真实额度", args =>
                StartModels(args.Int(0, 0), args.Int(1, 0)) ? "模型对战已启动" : "请检查配置序号及棋局状态");
            RevGM.Register("围棋/模型暂停", "暂停或继续本地模型赛，1 暂停，0 继续", args =>
                Service.PauseModels(args.Int(0, 1) != 0) ? Service.AgentStatus : "当前状态无法操作");
            RevGM.Register("围棋/代理协议检查", "用固定棋局检查三种自定义协议，无参数，无网络", args => CheckAgentProtocols());
            RevGM.Register("围棋/代理切换", "按代理配置列表的序号启用已存模型，例如 围棋/代理切换 1", args =>
            {
                int index = args.Int(0, 0) - 1;
                var list = Service.AgentSettings.Profiles;
                if (index < 0 || index >= list.Count || Service.AgentStorageBusy)
                {
                    throw new RevGMUsageException("请等待存储完成并输入有效配置序号");
                }
                SwitchAgent(list[index].id).Forget();
                return "已请求切换，请用围棋/代理配置列表核对使用状态";
            });
            RevGM.Register("围棋/代理配置列表", "列出配置序号、协议与当前状态，不输出凭据", args =>
            {
                var settings = Service.AgentSettings;
                var rows = new List<string>();
                foreach (var item in settings.Profiles)
                {
                    rows.Add($"{rows.Count + 1} {item.protocol} {(item == settings.Active ? "使用中" : "已保存")}");
                }
                return rows.Count == 0 ? "尚无配置" : string.Join("\\n", rows);
            });
            RevGM.Register("围棋/代理用量", "显示当前授权的输入和输出 Token", args =>
                $"输入 {Service.AgentSettings.InputTokens} 其中缓存 {Service.AgentSettings.CachedTokens} 输出 {Service.AgentSettings.OutputTokens}");
            const string comparison = "{\"type\":\"object\",\"properties\":{\"variant\":{\"type\":\"string\",\"enum\":[\"Tool\",\"JSON\",\"Text\",\"Responses\",\"ResponsesJSON\"]},\"expansion\":{\"type\":\"boolean\"}},\"required\":[\"variant\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("pvp.agent-cost", "当前 Chat 授权的固定棋面单次付费对照，不写配置", comparison,
                json =>
                {
                    var input = JsonUtility.FromJson<CostArgs>(json);
                    return StartCostCheck(input.variant, input.expansion);
                }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.agent-cost-state", "只读对照用量及合法性", Empty, _ => _cost, readOnly: true, owner: Owner);
            RevGM.Register("围棋/模型用量对照", "Tool、JSON、Text、Responses、ResponsesJSON [1测扩张] 单次付费；无参数查结果", args =>
                string.IsNullOrEmpty(args.Str(0)) ? JsonUtility.ToJson(_cost) : StartCostCheck(args.Str(0), args.Int(1, 0) == 1).status);
            RevRuntimeAutomation.Register("pvp.agent-protocol-check", "离线检查多模型协议", Empty,
                _ => Result(true, CheckAgentProtocols()), readOnly: true, owner: Owner);
            RegisterPresentation();
            RegisterRoomSnapshots();
            RegisterUiScale();
            RegisterUiCacheCheck();
            RegisterTutorialChecks();
            RegisterExpansionChecks();
            RevRuntimeAutomation.Register("pvp.agent-storage-prepare", "加密保存并替换隔离槽的假 Key，安卓覆盖旧版迁移；重进后调用 verify", Empty,
                _ => new UiScaleOperation(PvpAgentChecks.PrepareStorageCheck), owner: Owner);
            RevRuntimeAutomation.Register("pvp.agent-storage-verify", "验证独立测试槽跨Play恢复、损坏拒绝与清除，不返回凭据", Empty,
                _ => new UiScaleOperation(PvpAgentChecks.VerifyStorageCheck), owner: Owner);
            RevRuntimeAutomation.Register("pvp.agent-storage-clear", "清除独立测试槽，不修改玩家配置", Empty,
                _ => new UiScaleOperation(PvpAgentChecks.ClearStorageCheck), owner: Owner);
            RevRuntimeAutomation.Register("pvp.agent-schema-check", "仅检查两手示例棋局的实际序列化工具Schema，不发送HTTP，不读取Key", Empty, payload =>
            {
                var core = new GoCore(Service.Config?.komiHalfPoints ?? 13);
                core.TryPlay(GoSide.Black, 4, 4, out _);
                core.TryPlay(GoSide.White, 4, 2, out _);
                var position = Agent.GoAgentPosition.Create(core, GoSide.Black);
                return new Dictionary<string, object> { ["expectedCount"] = position.CopyActionIds().Length,
                    ["wire"] = Agent.DeepSeekGoRequest.InspectWireSchema("deepseek-flash", position) };
            }, readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("pvp.agent-local-reference", "只读计算当前白方棋面的本地首选，供对照云端实际落点", Empty,
                _ => LocalReference(), readOnly: true, owner: Owner);
            RevGM.Register("围棋/本地选点对照", "白方思考期间查询独立试盘的本地首选，无参数", args => LocalReference()["point"].ToString());
            RevRuntimeAutomation.Register("pvp.agent-profiles", "核对实际启用的模型和接口，仅返回站点主机名及模型标识", Empty,
                _ => AgentProfiles(), readOnly: true, owner: Owner);
            RevGM.Register("围棋/代理诊断", "查询当前授权的站点、模型和最近一次失败原因", args =>
                $"{Service.AgentSettings.Active.protocol} · {Service.AgentSettings.Model} · {Service.AgentLastFailure}");
            RevRuntimeAutomation.Register("pvp.agent-trace", "只读导出每手请求耗时/HTTP分类，不返回Key、响应正文或设置对象", Empty,
                _ => new Dictionary<string, object> { ["ready"] = Service.AgentSettings.Ready, ["realTransport"] = Service.AgentRequestFactory.Method.DeclaringType == typeof(Agent.DeepSeekGoRequest), ["records"] = Service.AgentTrace, ["moves"] = Service.Moves }, readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("pvp.agent-live", "使用启动时已解密的本地真实Key开启本方Agent，不安装任何响应替身", Empty,
                _ => Result(Service.SetAgentControl(true), Service.AgentStatus), owner: Owner);
            RevRuntimeAutomation.Register("pvp.agent-fixture", "仅开发态安装固定停一手HTTP替身，联机仍走真实连接；不访问云端", Empty,
                _ => { PvpAgentChecks.Install(Service); return Result(true, "已安装固定响应"); }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.agent-on", "联机自己的座位通过正式入口开启托管", Empty,
                _ => Result(Service.SetAgentControl(true), Service.AgentStatus), owner: Owner);
            RevRuntimeAutomation.Register("pvp.agent-off", "关闭托管并移除测试HTTP替身", Empty,
                _ => { PvpAgentChecks.Restore(Service); return Result(true, "已恢复真实HTTP边界"); }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.computer", "通过正式入口开始人机，玩家只能手动执黑", Empty,
                _ => { Service.StartComputer(); return Result(true, "人机已开始"); }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.agent-check", "隔离棋局验证Agent人机闭环、取消、非法输出与回退，不访问云端或玩家存档", Empty,
                _ => new Dictionary<string, object> { ["passed"] = true, ["text"] = PvpAgentChecks.Run(Service.Config) }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.agent-settings", "打开真实Agent设置面板，不读取或返回Key", Empty,
                _ => { PvpAgentSettingsPanel.OpenSettings(); return Result(true, "已打开设置"); }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.state", "只读九路围棋流程、棋谱指纹、双方状态、设备列表和配置加载状态", Empty, _ => State(), readOnly: true, owner: Owner);
            RegisterDuelAutomation();
            RevRuntimeAutomation.Register("pvp.lan-scroll", "向局域网列表注入原生滚轮事件，验证超出六行仍可滚动", Empty, _ =>
            {
                RevUI.Get<PvpLanPanel>().ScrollForCheck();
                return Result(true, "已发送滚轮事件");
            }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.lan-list-state", "读取局域网ScrollRect真实尺寸和位置", Empty,
                _ => RevUI.Get<PvpLanPanel>().ScrollStateForCheck(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("pvp.notice-check", "播放真实顶部匹配提示，供截图连拍验证DOTween滑入和收回", Empty, _ =>
            {
                PvpNoticePanel.ShowMessage("正在寻找棋友…");
                return Result(true, "已播放真实顶部提示");
            }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.models-kcp-check", "仅在空闲围棋页连接本机回环匹配服；分席使用固定 HTTP 回执，退出用 pvp.test-cleanup", Empty, _ =>
            {
                if (!Ready(out string reason) || Service.Core != null || Service.Connected || Service.Lan != null || Service.ServerHandshakePending)
                {
                    return Result(false, reason.Length == 0 ? "请先退出当前房间" : reason);
                }
                Service.Begin(Service.Config, isolateServerAddress: true);
                Service.SetRookie(true);
                PvpAgentChecks.InstallLongGame(Service);
                PvpLanGameChecks.BindModelSeats(Service);
                return Result(Service.StartServer("127.0.0.1:20000", "分席验收"), Service.Status);
            }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.kcp-long-opponent", "真实KCP独立对手落满68手自动结算，仅开发态", Empty, _ =>
            {
                _kcpOpponent?.Dispose();
                _kcpOpponent = new PvpKcpOpponentCheck(Service.Config.RulesJson, Service.Config.komiHalfPoints, true);
                _kcpOpponent.Start();
                return Result(true, "已启动KCP长局对手");
            }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.kcp-opponent", "独立Fantasy Scene/KCP连接本机UDP20000并自动停一手，仅开发态", Empty, _ =>
            {
                _kcpOpponent?.Dispose();
                _kcpOpponent = new PvpKcpOpponentCheck(Service.Config.RulesJson, Service.Config.komiHalfPoints);
                _kcpOpponent.Start();
                return Result(true, "已启动独立KCP对手");
            }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.kcp-opponent-state", "读取独立KCP对手协议、序号和指纹", Empty,
                _ => _kcpOpponent == null ? (object)new Dictionary<string, object> { ["running"] = false } : _kcpOpponent.State(), readOnly: true, owner: Owner);
#if UNITY_EDITOR
            // 验证真实握手和断线窗口，专用服务未启动时返回失败。
            RevRuntimeAutomation.Register("pvp.late-push", "本机 KCP 断开后重投同一连接的历史握手快照", Empty,
                _ => new FantasyGoTransport.LatePushProbe(), owner: Owner);
#endif

            RevRuntimeAutomation.Register("pvp.drop-socket", "开发态释放当前真实Fantasy Session和Socket，保留棋谱供正式连接入口恢复", Empty,
                _ => Result(FantasyGoTransport.Active != null && FantasyGoTransport.Active.DropSocketForCheck(), "真实Socket断开请求"), owner: Owner);
            RevRuntimeAutomation.Register("pvp.enter", "从大厅经正式GameFlow进入九路围棋；需等待过场完成再操作", Empty, _ =>
            {
                bool accepted = Flow.EnterPvp();
                return Result(accepted, accepted ? string.Empty : Flow.LastError);
            }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.local", "正式入口开始本地双人九路围棋，不访问单机成长或存档", Empty, _ =>
            {
                if (!Ready(out string reason))
                {
                    return Result(false, reason);
                }
                Service.StartLocal();
                return Result(Service.Core != null, Service.Status);
            }, owner: Owner);

            const string actionSchema = "{\"type\":\"object\",\"properties\":{\"kind\":{\"type\":\"string\",\"enum\":[\"Play\",\"Pass\",\"Resign\",\"ToggleDead\",\"ConfirmScore\",\"Resume\",\"Timeout\",\"Disconnect\",\"Expand\",\"SkipExpansion\"]},\"x\":{\"type\":\"integer\",\"minimum\":-1,\"maximum\":80},\"y\":{\"type\":\"integer\",\"minimum\":-1,\"maximum\":8}},\"required\":[\"kind\",\"x\",\"y\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("pvp.action", "提交真实围棋动作；Expand 的 x 为锚点格号、y 为锚点角 0–3；跳过扩张坐标填 -1", actionSchema, json =>
            {
                if (!Ready(out string reason))
                {
                    return Result(false, reason);
                }
                var input = JsonUtility.FromJson<ActionArgs>(json);
                if (!Enum.TryParse(input.kind, out GoAction action))
                {
                    return Result(false, "未知围棋动作");
                }
                bool accepted = Service.Submit(action, input.x, input.y);
                return Result(accepted, accepted ? string.Empty : Service.Status);
            }, owner: Owner);

            const string connectSchema = "{\"type\":\"object\",\"properties\":{\"endpoint\":{\"type\":\"string\",\"maxLength\":260},\"nickname\":{\"type\":\"string\",\"minLength\":1,\"maxLength\":24}},\"required\":[\"endpoint\",\"nickname\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("pvp.connect", "用实际填写的域名或 IP 和端口发起连接，业务接单后等待 connected", connectSchema, json =>
            {
                if (!Ready(out string reason))
                {
                    return Result(false, reason);
                }
                var input = JsonUtility.FromJson<ConnectArgs>(json);
                bool accepted = Service.StartServer(input.endpoint, input.nickname);
                return Result(accepted, accepted ? "已发起连接，请查询 connected 确认结果" : Service.Status);
            }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.match", "与玩家按钮一致：开始匹配，已排队时取消匹配", Empty, _ =>
            {
                if (!Ready(out string reason))
                {
                    return Result(false, reason);
                }
                PvpService.PvpRoomSnapshot room = Service.RoomSnapshot;
                if (!room.Allows(PvpRoomAction.Match))
                {
                    return Result(false, room.DisabledReason(PvpRoomAction.Match));
                }
                Service.Match();
                return Result(true, "已提交匹配请求，请查询queued/roomId确认结果");
            }, owner: Owner);

            const string nicknameSchema = "{\"type\":\"object\",\"properties\":{\"nickname\":{\"type\":\"string\",\"minLength\":1,\"maxLength\":24}},\"required\":[\"nickname\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("pvp.lan", "重新搜索同网设备并切回围棋邀请", nicknameSchema,
                json => SearchLanPeers(json, false), owner: Owner);
            RevRuntimeAutomation.Register("pvp.lan-duel", "重新搜索同网设备并切换为直接决斗邀请", nicknameSchema,
                json => SearchLanPeers(json, true), owner: Owner);
            RevRuntimeAutomation.Register("pvp.lan-listen", "只在当前局域网页启动临时空闲接收，保留本机原授权设置", nicknameSchema, json =>
            {
                if (!Ready(out string reason) || !RevUI.IsOpen<PvpLanPanel>() || Service.Lan?.IsDiscovering == true)
                {
                    return Result(false, string.IsNullOrEmpty(reason) ? "请先打开空闲的局域网页" : reason);
                }
                Service.StartLan(JsonUtility.FromJson<NicknameArgs>(json).nickname, loopbackOnly: false, listenOnly: true);
                return Result(Service.Lan?.IsDiscovering == true, Service.Status);
            }, owner: Owner);
            const string peerSchema = "{\"type\":\"object\",\"properties\":{\"peerid\":{\"type\":\"string\",\"minLength\":32,\"maxLength\":32}},\"required\":[\"peerid\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("pvp.invite", "邀请发现列表中的真实设备，不能直接指定陌生IP", peerSchema, json =>
            {
                if (!Ready(out string reason) || Service.Lan == null)
                {
                    return Result(false, string.IsNullOrEmpty(reason) ? "尚未打开局域网" : reason);
                }
                string peerId = JsonUtility.FromJson<PeerArgs>(json).peerid;
                bool accepted = Service.Invite(peerId);
                return Result(accepted, accepted ? string.Empty : Service.Status);
            }, owner: Owner);
            const string acceptSchema = "{\"type\":\"object\",\"properties\":{\"accept\":{\"type\":\"boolean\"}},\"required\":[\"accept\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("pvp.accept", "通过玩家真实入口接受或拒绝当前局域网邀请", acceptSchema, json =>
            {
                bool accept = JsonUtility.FromJson<AcceptArgs>(json).accept;
                if (Flow.LanInviteVisible)
                {
                    bool handled = Flow.ReplyGlobalInvitation(Service.LobbyLanInvitation, accept);
                    return Result(handled, handled ? string.Empty : "当前邀请已失效");
                }
                if (!Ready(out string reason) || Service.Lan?.IncomingInvitation == null)
                {
                    return Result(false, string.IsNullOrEmpty(reason) ? "没有待处理邀请" : reason);
                }
                bool accepted = Service.ReplyInvitation(accept);
                return Result(accepted, accepted ? string.Empty : Service.Status);
            }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.cancel-invite", "取消本端未完成邀请，连接建立后不会误关闭棋局", Empty, _ =>
            {
                if (!Ready(out string reason) || Service.Lan == null)
                {
                    return Result(false, string.IsNullOrEmpty(reason) ? "尚未打开局域网" : reason);
                }
                Service.Lan.CancelInvitation();
                return Result(true, Service.Lan.Status);
            }, owner: Owner);

            RevRuntimeAutomation.Register("pvp.lan-check-begin", "双端验证围棋拒绝、决斗重搜撤回、切回围棋、握手、分片与清理", Empty, _ => BeginLanCheck(), owner: Owner);
            RevRuntimeAutomation.Register("pvp.lan-check-state", "只读真实局域网传输夹具的完成、断言与清理结果", Empty, _ => LanCheckState(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("pvp.chat-visible", "真实回环双方互发，使用 pvp.test-cleanup 收尾", Empty,
                _ => BeginLanGameCheck(visibleDuel: true, chatPreview: true), owner: Owner);
            RevRuntimeAutomation.Register("pvp.lan-score-visible", "回环双端联机，保留终局供复盘验收，使用 pvp.test-cleanup 收尾", Empty,
                _ => BeginLanGameCheck(true, true, visibleDuel: true), owner: Owner);
            RevRuntimeAutomation.Register("pvp.lan-agent-long", "真实UTP双端Agent落满68手自动结算，验证后半局仍推进，不访问付费API", Empty, _ => BeginLanGameCheck(true, true), owner: Owner);
            RevRuntimeAutomation.Register("pvp.agent-long-fixture", "为本机KCP测试安装68手合法候选策略，仅替换HTTP", Empty,
                _ => { PvpAgentChecks.InstallLongGame(Service); return Result(true, "已安装长局策略"); }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.lan-agent-begin", "真实UTP双端提子后交给Agent自动停一手与数子，HTTP固定响应，不消费Key", Empty, _ => BeginLanGameCheck(true), owner: Owner);
            RevRuntimeAutomation.Register("pvp.lan-game-begin", "两份隔离PvpService真实局域网对弈：发现邀请、版本握手、提子、双停与自动计分，20秒护栏", Empty, _ => BeginLanGameCheck(), owner: Owner);
            RevRuntimeAutomation.Register("pvp.lan-duel-begin", "隔离双端切换搜索、拒绝重邀，直接选角并核对决斗帧", Empty,
                _ => BeginLanGameCheck(duel: true, directInvite: true), owner: Owner);
            RevRuntimeAutomation.Register("pvp.lan-analysis-begin", "真实 UTP 两端验证换手刷新胜率和合法建议，使用固定 HTTP 回复", Empty, _ => BeginLanGameCheck(analysis: true), owner: Owner);
            RevRuntimeAutomation.Register("pvp.lan-game-state", "只读真实局域网业务对局的双端序号、指纹、提子、终局与清理结果", Empty, _ => LanGameCheckState(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("pvp.test-cleanup", "幂等停止测试夹具，并沿正式入口离开当前PvP房间；保留当前场景供后续返回", Empty, _ => Cleanup(), owner: Owner);
            RevRuntimeAutomation.Register("pvp.return", "通过GameFlow返回大厅；成功仅代表接受，必须等待screen=Home且transitioning=false", Empty, _ =>
            {
                if (Flow.Screen == GameScreen.Home && !Flow.IsTransitioning)
                {
                    return Result(true, "已经在大厅");
                }
                bool accepted = Flow.ReturnHome();
                return Result(accepted, accepted ? string.Empty : Flow.LastError);
            }, owner: Owner);
        }

        /// <summary>Bootstrap销毁时对称注销；先清理夹具，再撤掉能力，避免异常退出后静态检查继续占端口。</summary>
        public static void Unregister()
        {
            ReleaseDuelReplayCheck();
            ClearUiScaleChecks();
            StopRoomSnapshotFixture();
            _kcpOpponent?.Dispose();
            _kcpOpponent = null;
            StopLanCheck();
            StopLanGameCheck();
            _lanCheck = null;
            _checkError = string.Empty;
            _checkCancelled = false;
            _lanGameCheck = null;
            _gameCheckError = string.Empty;
            _gameCheckCancelled = false;
            RevGM.Unregister("围棋/局内切换");
            RevGM.Unregister("围棋/结算检查");
            RevGM.Unregister("围棋/战况播报");
            RevGM.Unregister("围棋/模型对战");
            RevGM.Unregister("围棋/模型暂停");
            RevGM.Unregister("围棋/模型用量对照");
            _costRequest?.Dispose();
            _costRequest = null;
            RevGM.Unregister("围棋/代理协议检查");
            RevGM.Unregister("围棋/代理用量");
            RevGM.Unregister("围棋/本地选点对照");
            RevGM.Unregister("围棋/代理诊断");
            RevGM.Unregister("围棋/代理配置列表");
            RevGM.Unregister("围棋/代理切换");
            RevRuntimeAutomation.UnregisterAllOf(Owner);
        }

        /// <summary>返回诊断用例的就绪结果。</summary>
        private static bool Ready(out string reason)
        {
            if (Flow.Screen != GameScreen.Pvp || Flow.IsTransitioning || Service.Config == null)
            {
                reason = "请先进入九路围棋并等待过场与配置加载完成";
                return false;
            }
            reason = string.Empty;
            return true;
        }

        /// <summary>返回诊断用例的结果结果。</summary>
        private static object Result(bool accepted, string reason)
        {
            return new Dictionary<string, object>
            {
                ["accepted"] = accepted,
                ["reason"] = reason ?? string.Empty,
                ["screen"] = Flow.Screen.ToString(),
                ["transitioning"] = Flow.IsTransitioning,
                ["agentControl"] = Service.AgentControlsHumanSeat,
                ["agentStatus"] = Service.AgentStatus,
                ["sequence"] = Service.Core?.Sequence ?? 0,
                ["stateHash"] = Service.Core?.StateHash.ToString() ?? string.Empty,
                ["status"] = Service.Status
            };
        }

        /// <summary>复用玩家的主动搜索入口。来邀待处理或已开局时不能把上次仍在搜索当成本轮成功。</summary>
        private static object SearchLanPeers(string json, bool duel)
        {
            if (!Ready(out string reason) || Service.Connected || Service.Core != null || Service.DuelId.Length != 0 ||
                Service.Lan?.CanSearch == false)
            {
                return Result(false, string.IsNullOrEmpty(reason) ? "请先处理当前邀请或退出对局" : reason);
            }
            string name = JsonUtility.FromJson<NicknameArgs>(json).nickname;
            if (duel)
            {
                Service.StartLanDuel(name);
            }
            else
            {
                Service.StartLan(name);
            }
            bool accepted = Service.Lan?.IsSearching == true && Service.Lan.SearchDuel == duel && Service.Lan.Peers.Count == 0;
            return Result(accepted, accepted ? string.Empty : Service.Status);
        }

        /// <summary>分别读回本机搜索模式、来邀票据和实际开局类型，便于核对交叉邀请及切页后的身份。</summary>
        public static object State()
        {
            PvpService service = Service;
            PvpService.PvpRoomSnapshot room = service.RoomSnapshot;
            GoCore core = service.Core;
            var peers = new List<object>();
            if (service.Lan != null)
            {
                foreach (LanPeerInfo peer in service.Lan.Peers)
                {
                    peers.Add(new Dictionary<string, object>
                    {
                        ["id"] = peer.Id, ["name"] = peer.Name, ["address"] = peer.Address, ["viaBridge"] = peer.ViaBridge,
                        ["controlPort"] = peer.ControlPort, ["busy"] = peer.Busy, ["supportsDuel"] = peer.SupportsDuelInvitation
                    });
                }
            }
            int[] board = new int[GoCore.PointCount];
            int black = 0, white = 0;
            if (core != null)
            {
                for (int point = 0; point < GoCore.PointCount; point++)
                {
                    board[point] = (int)core.GetStone(point);
                    if (board[point] == (int)GoSide.Black)
                    {
                        black++;
                    }
                    else if (board[point] == (int)GoSide.White)
                    {
                        white++;
                    }
                }
            }
            bool tableLoaded = RevDataTableManager.IsLoaded<PvpRuleTable>();
            var territory = new GoBoardAnalysis();
            core?.Analyze(territory);
            int blackTerritory = 0, whiteTerritory = 0;
            for (int i = 0; i < 81; i++)
            {
                if ((int)territory.Territory[i] == 1)
                {
                    blackTerritory++;
                }
                else if ((int)territory.Territory[i] == 2)
                {
                    whiteTerritory++;
                }
            }
            int tableRows = 0;
            if (tableLoaded)
            {
                foreach (var row in RevDataTableManager.Get<PvpRuleTable>().All)
                {
                    tableRows++;
                }
            }
            bool abMode = true;
#if UNITY_EDITOR
            abMode = RevResBootstrap.UseABInEditor;
#endif
            return new Dictionary<string, object>
            {
                ["screen"] = Flow.Screen.ToString(), ["transitioning"] = Flow.IsTransitioning, ["flowError"] = Flow.LastError,
                ["focused"] = UnityEngine.Application.isFocused, ["background"] = UnityEngine.Application.runInBackground, ["agentStatus"] = service.AgentStatus, ["agentControl"] = service.AgentControlsHumanSeat,
                ["mode"] = service.Mode.ToString(), ["phase"] = core?.Phase.ToString() ?? "None", ["turn"] = core?.Turn.ToString() ?? "None",
                ["sequence"] = core?.Sequence ?? 0, ["moveNumber"] = core?.MoveNumber ?? 0, ["stateHash"] = core?.StateHash.ToString() ?? string.Empty,
                // 复用只读状态接口，排查握手、退避和恢复期间的状态，避免暴露身份凭据。
                ["serverRetryCount"] = service.ServerRetryCount, ["handshakePending"] = service.ServerHandshakePending,
                ["positionHash"] = core?.PositionHash.ToString() ?? string.Empty, ["connected"] = service.Connected, ["queued"] = service.Queued,
                ["status"] = service.Status, ["lastNetworkError"] = service.LastNetworkError, ["transport"] = service.Lan == null ? "Fantasy.KCP" : service.Lan.UsesBridge ? "LAN.WebSocket" : "LAN.UDP", ["mySide"] = service.MySide.ToString(), ["roomId"] = service.RoomId,
                ["blackName"] = room.BlackName, ["whiteName"] = room.WhiteName, ["blackStones"] = black, ["whiteStones"] = white,
                ["blackCaptures"] = core?.BlackCaptures ?? 0, ["whiteCaptures"] = core?.WhiteCaptures ?? 0,
                ["blackConfirmed"] = core != null && core.HasConfirmed(GoSide.Black), ["whiteConfirmed"] = core != null && core.HasConfirmed(GoSide.White),
                ["winner"] = core?.Winner.ToString() ?? "None", ["endReason"] = core?.EndReason.ToString() ?? "None",
                ["board"] = board, ["historyCount"] = service.Moves.Count, ["revision"] = service.Revision,
                ["modelMatch"] = service.ModelMatch, ["modelPaused"] = service.ModelPaused,
                ["differenceHalfPoints"] = core?.Score.DifferenceHalfPoints ?? 0,
                ["computer"] = service.IsComputerGame, ["menu"] = RevUI.Get<PvpPanel>()?.Menu ?? "",
                ["blackTerritory"] = blackTerritory, ["whiteTerritory"] = whiteTerritory,
                ["battleVisible"] = RevUI.Get<PvpPanel>()?.BattleVisible ?? false,
                ["boardLayout"] = RevUI.Get<PvpPanel>()?.BoardLayoutSnapshot(),
                ["hintsVisible"] = service.HintsVisible, ["unlimitedHints"] = true, ["selectedPoint"] = service.SelectedPoint,
                ["preview"] = service.PreviewText, ["blackClock"] = service.ClockText(GoSide.Black), ["whiteClock"] = service.ClockText(GoSide.White),
                ["configLoaded"] = service.Config != null, ["tableLoaded"] = tableLoaded, ["tableRows"] = tableRows,
                ["rulesVersion"] = PvpService.ProtocolVersion, ["rulesJson"] = service.Config?.RulesJson ?? string.Empty,
                ["peers"] = peers, ["peerCount"] = peers.Count, ["lanConnected"] = service.Lan?.IsConnected ?? false,
                ["lanDiscovering"] = service.Lan?.IsDiscovering ?? false, ["lanSearching"] = service.Lan?.IsSearching ?? false,
                ["lanSearchDuel"] = service.Lan?.SearchDuel ?? false,
                ["incomingDuel"] = (service.Lan?.IncomingInvitation ?? service.LobbyLanInvitation)?.DuelInvitation ?? false,
                ["lanDuelInvitation"] = service.Lan?.DuelInvitation ?? false,
                ["duelId"] = service.DuelId, ["hasGoBoard"] = core != null,
                ["lanAnnouncementError"] = service.Lan?.AnnouncementError ?? string.Empty, ["lanStatus"] = service.Lan?.Status ?? string.Empty,
                ["lanBridgeReady"] = service.Lan?.BridgeReady ?? false, ["lanBridgePending"] = service.Lan?.BridgePending ?? false,
                ["lanViaBridge"] = service.Lan?.UsesBridge ?? false,
                ["globalLanListening"] = service.LobbyLanListening,
                ["globalLanInviteVisible"] = Flow.LanInviteVisible,
                ["incomingPeerId"] = service.Lan?.IncomingInvitation?.Id ?? service.LobbyLanInvitation?.Id ?? string.Empty,
                ["incomingPeerName"] = service.Lan?.IncomingInvitation?.Name ?? service.LobbyLanInvitation?.Name ?? string.Empty,
                ["pvpDomain"] = RevScope.IsActive(GameDomain.Pvp), ["logicCount"] = RevLogic.Count,
                ["monoCount"] = RevMono.Count, ["abMode"] = abMode
            };
        }

        /// <summary>启动局域网检查。</summary>
        private static object BeginLanCheck()
        {
            if (_checkRunning)
            {
                return Result(false, "局域网传输夹具正在运行，请先等待完成或清理");
            }
            if (!Ready(out string reason))
            {
                return Result(false, reason);
            }
            StopLanCheck();
            _checkCancelled = false;
            _checkError = string.Empty;
            PvpConfig config = Service.Config;
            var options = new LanPeerOptions(config.discoveryPort, config.announceSeconds, config.peerExpirySeconds,
                config.invitationTimeoutSeconds, config.connectTimeoutSeconds);
            _lanCheck = new LanTransportChecks(options);
            if (!_lanCheck.Start(out reason))
            {
                return Result(false, reason);
            }
            // 显式独立 owner，测试完成或被finally取消都只清理自己的更新，不会停止真实PvP服务。
            _checkRunning = RevMono.AddUpdate(TickLanCheck, owner: CheckOwner);
            if (!_checkRunning)
            {
                _checkError = "无法注册局域网传输夹具的逐帧驱动";
                _lanCheck.Dispose();
                return Result(false, _checkError);
            }
            return Result(true, "夹具已启动，请轮询pvp.lan-check-state直到complete=true");
        }

        /// <summary>推进局域网检查。</summary>
        private static void TickLanCheck()
        {
            try
            {
                _lanCheck.Tick();
                if (_lanCheck.Complete)
                {
                    StopLanCheck();
                }
            }
            catch (Exception error)
            {
                // 将失败保存在状态出口；自动化据此失败，不制造无穷错误日志或假装通过。
                _checkError = error.ToString();
                StopLanCheck();
            }
        }

        /// <summary>返回诊断用例的局域网检查状态结果。</summary>
        private static object LanCheckState()
        {
            bool complete = (_lanCheck?.Complete ?? false) || _checkCancelled || !string.IsNullOrEmpty(_checkError);
            return new Dictionary<string, object>
            {
                ["started"] = _lanCheck != null, ["running"] = _checkRunning, ["complete"] = complete,
                ["passed"] = (_lanCheck?.Passed ?? false) && !_checkCancelled && string.IsNullOrEmpty(_checkError),
                ["cancelled"] = _checkCancelled, ["assertions"] = _lanCheck?.Assertions ?? 0,
                ["detail"] = string.IsNullOrEmpty(_checkError) ? _lanCheck?.Detail ?? "尚未运行" : _checkError,
                ["cleaned"] = !_checkRunning, ["monoCount"] = RevMono.Count
            };
        }

        /// <summary>停止局域网检查。</summary>
        private static void StopLanCheck()
        {
            RevMono.RemoveAllOf(CheckOwner);
            _checkRunning = false;
            _lanCheck?.Dispose();
        }

        /// <summary>释放开发态夹具并提交正式退房；后续场景返回由自动化计划等待。</summary>
        private static object Cleanup()
        {
            StopRoomSnapshotFixture();
            _kcpOpponent?.Dispose();
            _kcpOpponent = null;
            if (_checkRunning)
            {
                _checkCancelled = true;
            }
            StopLanCheck();
            if (_gameCheckRunning)
            {
                _gameCheckCancelled = true;
            }
            StopLanGameCheck();
            PvpAgentChecks.Restore(Service);
            if (Flow.Screen == GameScreen.Pvp && !Flow.IsTransitioning)
            {
                Service.LeaveRoom();
            }
            return new Dictionary<string, object>
            {
                ["cleaned"] = true, ["lanCheck"] = LanCheckState(), ["lanGameCheck"] = LanGameCheckState(), ["state"] = State()
            };
        }

        /// <summary>开启真实 UTP 夹具。直接邀请用两份隔离服务，不复用棋盘挑战或开发测试入口。</summary>
        private static object BeginLanGameCheck(bool agents = false, bool longGame = false, bool duel = false, bool duelHashAudit = false, bool duelHashMismatch = false, bool duelTestEntry = false, bool analysis = false, bool visibleDuel = false, bool manualPreparation = false, bool chatPreview = false, bool directInvite = false)
        {
            if (_gameCheckRunning)
            {
                return Result(false, "局域网业务夹具正在运行，请先等待完成或清理");
            }
            if (!Ready(out string reason))
            {
                return Result(false, reason);
            }
            if (visibleDuel && (Service.Core != null || Service.Lan != null || Service.Connected))
            {
                return Result(false, "请从未开局的围棋入口运行预测画面验收。");
            }
            StopLanGameCheck();
            _gameCheckCancelled = false;
            _gameCheckError = string.Empty;
            _lanGameCheck = new PvpLanGameChecks(Service.Config, agents, longGame, duel, duelHashAudit, duelHashMismatch,
                duelTestEntry, analysis, visibleDuel ? Service : null, manualPreparation, directInvite);
            _lanGameCheck.ChatPreview = chatPreview;
            if (!_lanGameCheck.Start(out reason))
            {
                return Result(false, reason);
            }
            _gameCheckRunning = RevMono.AddUpdate(TickLanGameCheck, owner: GameCheckOwner);
            if (!_gameCheckRunning)
            {
                _gameCheckError = "无法注册局域网业务夹具的逐帧驱动";
                _lanGameCheck.Dispose();
                return Result(false, _gameCheckError);
            }
            return Result(true, "真实业务对局已启动，请轮询pvp.lan-game-state");
        }

        /// <summary>推进局域网游戏检查。</summary>
        private static void TickLanGameCheck()
        {
            try
            {
                _lanGameCheck.Tick();
                if (_lanGameCheck.Complete)
                {
                    StopLanGameCheck();
                }
            }
            catch (Exception error)
            {
                _gameCheckError = error.ToString();
                StopLanGameCheck();
            }
        }

        /// <summary>返回诊断用例的局域网游戏检查状态结果。</summary>
        private static object LanGameCheckState()
        {
            return new Dictionary<string, object>
            {
                ["started"] = _lanGameCheck != null, ["running"] = _gameCheckRunning,
                ["complete"] = (_lanGameCheck?.Complete ?? false) || _gameCheckCancelled || !string.IsNullOrEmpty(_gameCheckError),
                ["passed"] = (_lanGameCheck?.Passed ?? false) && !_gameCheckCancelled && string.IsNullOrEmpty(_gameCheckError),
                ["cancelled"] = _gameCheckCancelled, ["assertions"] = _lanGameCheck?.Assertions ?? 0,
                ["detail"] = string.IsNullOrEmpty(_gameCheckError) ? _lanGameCheck?.Detail ?? "尚未运行" : _gameCheckError,
                ["cleaned"] = !_gameCheckRunning && (_lanGameCheck?.Cleaned ?? true),
                ["hostSequence"] = _lanGameCheck?.HostSequence ?? 0, ["guestSequence"] = _lanGameCheck?.GuestSequence ?? 0,
                ["hostHash"] = _lanGameCheck?.HostHash ?? string.Empty, ["guestHash"] = _lanGameCheck?.GuestHash ?? string.Empty,
                ["blackCaptures"] = _lanGameCheck?.BlackCaptures ?? 0, ["winner"] = _lanGameCheck?.Winner ?? string.Empty,
                ["duelHash"] = _lanGameCheck?.DuelHashState(),
                ["monoCount"] = RevMono.Count
            };
        }

        /// <summary>在释放端点之前撤销本夹具的采帧许可，避免下一局的画面混入证据。</summary>
        private static void StopLanGameCheck()
        {
            ClearDuelCommandCheck(stopRoom: false);
#if UNITY_EDITOR
            _recording?.Cancel();
#endif
            RevMono.RemoveAllOf(GameCheckOwner);
            _gameCheckRunning = false;
            _lanGameCheck?.Dispose();
        }

        /// <summary>集中保存操作参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [Serializable]
        private sealed class ActionArgs
        {
            /// <summary>记录操作参数采用的分类，供后续分支选择。</summary>
            public string kind;
            /// <summary>诊断用例使用的 X 轴坐标。</summary>
            public int x;
            /// <summary>诊断用例使用的 Y 轴坐标。</summary>
            public int y;
        }
        /// <summary>集中保存连接参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [Serializable]
        private sealed class ConnectArgs
        {
            /// <summary>保存连接端点，供诊断用例读取。</summary>
            public string endpoint;
            /// <summary>保存昵称，供诊断用例读取。</summary>
            public string nickname;
        }
        /// <summary>集中保存昵称参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [Serializable]
        private sealed class NicknameArgs
        {
            /// <summary>保存昵称，供诊断用例读取。</summary>
            public string nickname;
        }
        /// <summary>集中保存对端参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [Serializable]
        private sealed class PeerArgs
        {
            /// <summary>保存对端标识，供诊断用例读取。</summary>
            public string peerid;
        }
        /// <summary>集中保存接单参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [Serializable]
        private sealed class AcceptArgs
        {
            /// <summary>跟踪诊断用例的接单是否成立。</summary>
            public bool accept;
        }
        /// <summary>复用玩家切换入口，异步提交失败只报告状态。</summary>
        private static async RevTask SwitchAgent(string id)
        {
            if (!await Service.SelectSavedAgent(id))
            {
                RevLog.Warn("切换已保存模型失败", "PvpAgent");
            }
        }

        /// <summary>固定棋面的请求参数和脱敏统计。</summary>
        [Serializable]
        private sealed class CostArgs
        {
            // 预设协议。
            public string variant;
            // 是否使用第十四手扩张棋面。
            public bool expansion;
            // 用量对照状态。
            public string status;
            // 输入、输出、缓存命中和实际字节。
            public long input, output, cached, bytes;
            // 往返秒数。
            public float seconds;
            // 通过棋规核验的动作。
            public string move;
        }

        // 同时最多一条对照请求。
        private static Agent.IGoAgentRequest _costRequest;
        // 结果不包含地址、凭据或模型原文。
        private static CostArgs _cost = new CostArgs { status = "idle" };

        /// <summary>只允许同一已授权站点，完全独立于实盘。</summary>
        private static CostArgs StartCostCheck(string variant, bool expansion)
        {
            var active = Service.AgentSettings;
            if (_costRequest != null || !active.Ready || Agent.AgentProfile.IsTCodex(active.Active.url) || active.Active.protocol != "Chat" ||
                active.Active.exact || Service.Core != null || Array.IndexOf(new[] { "Tool", "JSON", "Text", "Responses", "ResponsesJSON" }, variant) < 0)
            {
                return new CostArgs { status = "请在空闲页面选择 Chat 基址配置并指定有效模式" };
            }
            var snapshot = active.Seat(active.Active.id);
            snapshot.Active.mode = variant;
            if (variant == "Responses" || variant == "ResponsesJSON")
            {
                snapshot.Active.mode = variant == "Responses" ? "Tool" : "JSON";
                snapshot.Active.protocol = "Responses";
            }
            _cost = new CostArgs { variant = variant, expansion = expansion, status = "running" };
            MeasureCost(snapshot, _cost).Forget();
            return _cost;
        }

        /// <summary>以同一白方应手验证真实协议，退出后不再消费回执。</summary>
        private static async RevTask MeasureCost(Agent.PvpAgentSettings snapshot, CostArgs result)
        {
            var board = GoCore.CreateMatch(15);
            board.TryPlay(GoSide.Black, 4, 4, out _);
            string history = "1黑Play(4,4) ";
            if (result.expansion)
            {
                // 固定黑白交替的正式棋谱，便于跨协议逐次比较同一手。
                foreach (int point in new[] { 20, 57, 60, 64, 25, 37, 41, 10, 30, 58, 42 })
                {
                    if (!board.TryPlay(board.Turn, point % 9, point / 9, out _))
                    {
                        result.status = "fixture-error";
                        return;
                    }
                }
                if (!board.TryApply(GoAction.Expand, GoSide.Black, 58, 0, out _))
                {
                    result.status = "fixture-error";
                    return;
                }
                history = "8白Play(5,4) 9黑Play(1,1) 10白Play(3,3) 11黑Play(4,6) 12白Play(6,4) 13黑Expand(58,0) ";
            }
            var position = Agent.GoAgentPosition.Create(board, GoSide.White, history: history);
            float start = Time.realtimeSinceStartup;
            try
            {
                var request = Agent.DeepSeekGoRequest.Start(snapshot, position);
                _costRequest = request;
                while (_costRequest == request && !request.IsDone)
                {
                    await RevTask.Yield();
                }
                if (_costRequest != request)
                {
                    return;
                }
                bool valid = position.TryReadAction(request.ReadContent(), out var move);
                result.move = move?.Id;
                result.status = valid ? "ok" : "invalid";
            }
            catch (Exception error)
            {
                result.status = error is Agent.GoAgentRequestException ? error.Message : "failed";
            }
            finally
            {
                result.seconds = Time.realtimeSinceStartup - start;
                result.input = snapshot.InputTokens;
                result.output = snapshot.OutputTokens;
                result.cached = snapshot.CachedTokens;
                result.bytes = snapshot.RequestBytes;
                if (result == _cost)
                {
                    _costRequest?.Dispose();
                    _costRequest = null;
                }
            }
        }

        /// <summary>只接受座位和本机模型编号，不接受外部凭据。</summary>
        [Serializable]
        private sealed class SeatSwitch
        {
            // 棋色及模型序号。
            public int side, number;
        }

        /// <summary>复用正式的当前对局权限检查。</summary>
        private static bool SwitchSeat(int side, int number)
        {
            var list = Service.AgentSettings.Profiles;
            return (side == 1 || side == 2) && number > 0 && number <= list.Count &&
                Service.ChooseModel((GoSide)side, list[number - 1].id);
        }

        /// <summary>模型赛参数只接受本机配置序号。</summary>
        [Serializable]
        private sealed class ModelSeats
        {
            // 黑方配置，从一开始。
            public int black;
            // 白方配置，从一开始。
            public int white;
        }

        /// <summary>测试不改写玩家默认配置，直接走正式开局。</summary>
        private static bool StartModels(int black, int white)
        {
            var list = Service.AgentSettings.Profiles;
            return Ready(out _) && black > 0 && white > 0 && black <= list.Count && white <= list.Count &&
                Service.StartModelMatch(list[black - 1].id, list[white - 1].id);
        }

        /// <summary>只在诊断调用时对副本试算，结果不进入模型提示词或预览。</summary>
        private static Dictionary<string, object> LocalReference()
        {
            var core = Service.Core;
            if (!Service.IsComputerGame || core == null || core.Phase != GoPhase.Playing || core.Turn != GoSide.White)
            {
                throw new RevGMUsageException("请在本地人机白方落子前查询");
            }
            var board = core.Clone();
            var moves = new GoHint[3];
            var analysis = new GoBoardAnalysis();
            board.Analyze(analysis);
            bool pass = board.ConsecutivePasses > 0 && analysis.Score.Winner == GoSide.White;
            int count = pass ? 0 : new GoTacticalSearch(board).Rank(board, moves, out _);
            var points = new List<string>();
            for (int i = 0; i < count; i++)
            {
                points.Add($"play_{moves[i].X}_{moves[i].Y}");
            }
            return new Dictionary<string, object> { ["baseSequence"] = board.Sequence,
                ["point"] = count == 0 ? "pass" : points[0], ["topThree"] = points };
        }

        /// <summary>只返回核对路由必需的白名单字段，排除密钥、地址路径和请求内容。</summary>
        private static Dictionary<string, object> AgentProfiles()
        {
            var settings = Service.AgentSettings;
            var profiles = new List<Dictionary<string, object>>();
            foreach (var profile in settings.Profiles)
            {
                profiles.Add(new Dictionary<string, object>
                {
                    ["number"] = profiles.Count + 1, ["active"] = settings.Ready && profile.id == settings.Active.id,
                    ["host"] = new Uri(profile.url).Host, ["model"] = profile.model, ["protocol"] = profile.protocol,
                    ["mode"] = profile.mode, ["timeout"] = profile.timeout, ["plainAnalysis"] = profile.plainAnalysis
                });
            }
            return new Dictionary<string, object> { ["profiles"] = profiles };
        }

        /// <summary>使用临时内存配置和固定回执，不访问玩家授权或改动对局。</summary>
        private static string CheckAgentProtocols()
        {
            var position = Agent.GoAgentPosition.Create(new GoCore(Service.Config?.komiHalfPoints ?? 13), GoSide.Black);
            string wire = Agent.DeepSeekGoRequest.InspectWireBody(position);
            string[] protocols = { "Chat", "Responses", "Claude" };
            string[] replies =
            {
                "{\"choices\":[{\"finish_reason\":\"tool_calls\",\"message\":{\"tool_calls\":[{\"type\":\"function\",\"function\":{\"name\":\"choose_go_action\",\"arguments\":\"{\\\"actionIndex\\\":0}\"}}]}}]}",
                "{\"status\":\"completed\",\"output\":[{\"type\":\"function_call\",\"name\":\"choose_go_action\",\"arguments\":\"{\\\"actionIndex\\\":0}\"}]}",
                "{\"stop_reason\":\"tool_use\",\"content\":[{\"type\":\"tool_use\",\"name\":\"choose_go_action\",\"input\":{\"actionIndex\":0}}]}"
            };
            for (int i = 0; i < protocols.Length; i++)
            {
                var profile = new Agent.AgentProfile { id = "fixture", protocol = protocols[i], key = "fixture-only",
                    url = "https://example.invalid/v1", model = "fixture" };
                var settings = new Agent.PvpAgentSettings();
                string body = Agent.AgentWire.Encode(profile, wire, false);
                if (!settings.Select(new List<Agent.AgentProfile> { profile }, profile.id, out _) ||
                    body.Contains(profile.key) || body.Contains("\"thinking\"") ||
                    !position.TryReadAction(Agent.AgentWire.Read(settings, replies[i], false), out _))
                {
                    throw new InvalidOperationException(protocols[i] + "协议检查失败");
                }
            }
            // 校验推理参数只进入支持该能力的官方协议，不把思考块当作棋步。
            var reasoning = new Agent.AgentProfile { id = "thinking", protocol = "Responses", model = "gpt-5",
                url = "https://api.openai.com/v1", key = "fixture" };
            string responses = Agent.AgentWire.Encode(reasoning, wire, false);
            reasoning.protocol = "Chat";
            string chat = Agent.AgentWire.Encode(reasoning, wire, false);
            reasoning.protocol = "Claude";
            reasoning.url = "https://api.anthropic.com/v1";
            reasoning.model = "claude-sonnet-4-6";
            string claude = Agent.AgentWire.Encode(reasoning, wire, false);
            var claudeSettings = new Agent.PvpAgentSettings();
            string final = "{\"stop_reason\":\"end_turn\",\"content\":[{\"type\":\"thinking\",\"thinking\":\"ignored\"},{\"type\":\"text\",\"text\":\"{\\\"actionIndex\\\":0}\"}]}";
            if (!responses.Contains("\"effort\":\"low\"") || !chat.Contains("\"reasoning_effort\":\"low\"") ||
                !claude.Contains("\"adaptive\"") || !claude.Contains("\"type\":\"auto\"") ||
                !claudeSettings.Select(new List<Agent.AgentProfile> { reasoning }, reasoning.id, out _) ||
                !position.TryReadAction(Agent.AgentWire.Read(claudeSettings, final, false), out _))
            {
                throw new InvalidOperationException("推理协议参数或最终落子校验失败");
            }
            // 中转站可把工具结果放进带围栏的正文，必须继续通过本地索引校验。
            var relay = new Agent.PvpAgentSettings();
            var custom = new Agent.AgentProfile { id = "relay", protocol = "Chat", key = "fixture",
                url = "https://example.invalid/v1", model = "fixture" };
            string wrapped = "{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"```json\\n{\\\"actionIndex\\\":0}\\n```\"}}]}";
            if (!relay.Select(new List<Agent.AgentProfile> { custom }, custom.id, out _) ||
                !position.TryReadAction(Agent.AgentWire.Read(relay, wrapped, false), out _))
            {
                throw new InvalidOperationException("中转站响应检查失败");
            }
            // 复现不支持严格结构参数的兼容网关及旧式函数回执，错误工具和越界值必须被拒绝。
            string payload = Agent.AgentWire.Encode(custom, wire, false);
            string legacy = "{\"choices\":[{\"finish_reason\":\"function_call\",\"message\":{\"function_call\":{\"name\":\"choose_go_action\",\"arguments\":{\"actionIndex\":\"0\"}}}}]}";
            if (payload.Contains("\"strict\"") || payload.Contains("\"maximum\"") || !payload.Contains("\"enum\"") ||
                !position.TryReadAction(Agent.AgentWire.Read(relay, legacy, false), out _) ||
                position.TryReadAction(Agent.AgentWire.Read(relay, legacy.Replace("\"0\"", "\"9999\""), false), out _))
            {
                throw new InvalidOperationException("兼容网关工具参数检查失败");
            }
            try
            {
                Agent.AgentWire.Read(relay, legacy.Replace("choose_go_action", "unknown"), false);
                throw new InvalidOperationException("错误工具被接受");
            }
            catch (Agent.GoAgentRequestException)
            {
                // 按预期拒绝未授权工具。
            }
            // 本机网关无密钥，最终事件必须按 Responses 正文解析，并继续检查候选合法性。
            var local = new Agent.AgentProfile { id = "local", url = Agent.AgentProfile.LocalGateway, protocol = "Responses",
                model = "fixture", mode = "Text" };
            var gateway = new Agent.PvpAgentSettings();
            string stream = "data: {\"type\":\"response.output_text.delta\",\"delta\":\"ignore\"}\n\n" +
                "data: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"{\\\"actionIndex\\\":0}\"}]}]}}\n\n";
            if (!gateway.Select(new List<Agent.AgentProfile> { local }, local.id, out _) || !gateway.Ready ||
                !position.TryReadAction(Agent.AgentWire.Read(gateway, Agent.TCodexRequest.Completed(stream), false), out _) ||
                Agent.AgentProfile.IsTCodex("http://127.0.0.1:62020"))
            {
                throw new InvalidOperationException("本机网关协议校验失败");
            }
            return "Chat、Responses、Claude、中转站和本机网关协议通过";
        }

    }
}
#endif
