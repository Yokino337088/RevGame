using System;
using System.Collections.Generic;
using System.Text;
using RevGame.Pvp.Agent;
using Revolution;

namespace RevGame.Pvp
{
    /// <summary>本部分集中实现对战服务中的 AI 助手相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class PvpService
    {
        /// <summary>当前已授权的配置归常驻服务所有，从各平台的本地密文恢复。</summary>
        public PvpAgentSettings AgentSettings
        {
            get;
            private set;
        } = new PvpAgentSettings();
        /// <summary>跟踪对战会话的 AI 助手控制 HumanSeat 是否成立。</summary>
        public bool AgentControlsHumanSeat
        {
            get;
            private set;
        }
        /// <summary>读取当前 AI 助手状态，由所属对象在状态变化时更新。</summary>
        public string AgentStatus
        {
            get;
            private set;
        } = "Agent 未启用";
        /// <summary>保存 AI 助手请求，供对战会话读取。</summary>
        private IGoAgentRequest _agentRequest;
        /// <summary>保存 AI 助手位置，供对战会话读取。</summary>
        private GoAgentPosition _agentPosition;
        /// <summary>保存 AI 助手代次，供对战会话读取。</summary>
        private int _agentGeneration;
        /// <summary>保存请求代次，供对战会话读取。</summary>
        private int _requestGeneration;
        /// <summary>保存请求阵营，供对战会话读取。</summary>
        private GoSide _requestSide;
        /// <summary>保存请求已开始，供对战会话读取。</summary>
        private double _requestStarted;
        // 工程通信护栏，防平台HTTP超时未回调；不改变导表的对局计时规则。
        private const double DecisionDeadlineSeconds = 60;
        /// <summary>保存决策预算，供对战会话读取。</summary>
        private double _decisionBudget;
        /// <summary>保存连续失败，供对战会话读取。</summary>
        private int _consecutiveFailures;
        /// <summary>对战会话用来判定冷却时间截止的时间点。</summary>
        private double _cooldownUntil;
        /// <summary>读取当前 AI 助手上次失败，由所属对象在状态变化时更新。</summary>
        public string AgentLastFailure
        {
            get;
            private set;
        } = "";
        /// <summary>AI 助手上次，单位为秒。</summary>
        public double AgentLastSeconds
        {
            get;
            private set;
        }

        // 本地模型赛独占双方；联机只解析本机实际分配的席位。
        private PvpAgentSettings _blackAgent, _whiteAgent;
        // 普通人机和联机只覆盖本局对应棋色，始终保留已发请求的独立快照。
        private string _sessionBlack, _sessionWhite;

        /// <summary>本地观战可切两侧，普通人机仅白方，网络房间仅自己的座位。</summary>
        internal bool CanChooseModel(GoSide side)
        {
            if ((side != GoSide.Black && side != GoSide.White) || Core == null || Core.Phase == GoPhase.Finished || ReplayStep >= 0 || _leaving ||
                DuelId.Length != 0 || !AgentSettings.Ready || AgentStorageBusy || Tutorial != null)
            {
                return false;
            }
            return Mode == PvpConnectionMode.Local ? IsComputerGame && (ModelMatch || side == GoSide.White) :
                side == MySide && Connected;
        }

        /// <summary>显示下一次请求实际使用的配置。</summary>
        internal AgentProfile SeatProfile(GoSide side)
        {
            if (ModelMatch)
            {
                return (side == GoSide.Black ? _blackAgent : _whiteAgent).Active;
            }
            string id = side == GoSide.Black ? _sessionBlack : _sessionWhite;
            if (id == null && Mode != PvpConnectionMode.Local)
            {
                id = side == GoSide.Black ? AgentSettings.BlackId : AgentSettings.WhiteId;
            }
            return id == null ? AgentSettings.Active : AgentSettings.Profiles.Find(item => item.id == id) ?? AgentSettings.Active;
        }

        /// <summary>请求或预告仍属于旧模型时，席位卡同时展示正在使用和下手使用的名称。</summary>
        internal AgentProfile CurrentSeat(GoSide side)
        {
            if (side == _requestSide && _actingAgent != null && (_agentRequest != null || ComputerPreviewPoint >= 0))
            {
                return _actingAgent.Active;
            }
            return SeatProfile(side);
        }

        /// <summary>仅切换后续请求的接收方，不取消已付费请求或预览，不写入下局默认值。</summary>
        internal bool ChooseModel(GoSide side, string id)
        {
            if (!CanChooseModel(side))
            {
                return false;
            }
            var next = AgentSettings.Seat(id);
            if (next == null)
            {
                return false;
            }
            if (ModelMatch)
            {
                if (side == GoSide.Black)
                {
                    _blackAgent = next;
                }
                else
                {
                    _whiteAgent = next;
                }
            }
            else if (side == GoSide.Black)
            {
                _sessionBlack = id;
            }
            else
            {
                _sessionWhite = id;
            }
            if (_agentRequest == null && ComputerPreviewPoint < 0)
            {
                UpdateModelNames();
            }
            _consecutiveFailures = 0;
            _cooldownUntil = 0;
            Revision++;
            return true;
        }

        /// <summary>正在思考或预览时保持当前棋手名称，落子完成后再显示新名字。</summary>
        private void UpdateModelNames()
        {
            if (ModelMatch)
            {
                BlackName = _blackAgent.Model;
                WhiteName = _whiteAgent.Model;
            }
        }

        // 本手在发出时固定授权，直至取消或验收完成。
        private PvpAgentSettings _actingAgent;
        // 本地观战可暂停；失败后也停在原局面，禁止本地搜索代打。
        private double _agentPauseStarted;
        // 判断是否正在本地双模型观战。
        public bool ModelMatch => _blackAgent != null && _whiteAgent != null;
        // 控制棋钟与请求恢复。
        public bool ModelPaused { get; private set; }

        /// <summary>保存黑白授权，实际开局和联机托管仍需单独点击。</summary>
        internal async RevTask<bool> SaveAgentSeats(string black, string white)
        {
            if (AgentStorageBusy || ModelMatch || !AgentSettings.Ready)
            {
                return false;
            }
            var next = new PvpAgentSettings();
            if (!next.Select(new List<AgentProfile>(AgentSettings.Profiles), AgentSettings.Active.id, out _) ||
                (black != null || white != null) && !next.BindSeats(black, white))
            {
                return false;
            }
            return await SaveProfiles(next, true);
        }

        /// <summary>与人机共用正式规则和计时。启动前验证两份凭据，不能覆盖进行中的棋局。</summary>
        internal bool StartModelMatch(string black, string white)
        {
            var left = AgentSettings.Seat(black);
            var right = AgentSettings.Seat(white);
            if (Config == null || _disposed || _leaving || AgentStorageBusy || left == null || right == null ||
                (Core != null && (Core.Phase != GoPhase.Finished || Mode != PvpConnectionMode.Local)) ||
                Connected || Queued || Tutorial != null || DuelId.Length != 0)
            {
                AgentStatus = "请先结束当前对局，并配置黑白双方模型";
                return false;
            }
            StartComputer();
            _blackAgent = left;
            _whiteAgent = right;
            MySide = GoSide.Empty;
            AgentControlsHumanSeat = true;
            BlackName = left.Model;
            WhiteName = right.Model;
            AgentStatus = Status = "模型对战 · 黑方先行";
            Revision++;
            return true;
        }

        /// <summary>观战结算后交换黑白开新局，沿用本局选中的两个配置。</summary>
        internal bool SwapModelMatch()
        {
            return ModelMatch && Core?.Phase == GoPhase.Finished &&
                StartModelMatch(_whiteAgent.Active.id, _blackAgent.Active.id);
        }

        /// <summary>模型赛暂停时停止在途请求，恢复时扣除暂停时长，预览继续使用原落点。</summary>
        internal bool PauseModels(bool pause)
        {
            if (!ModelMatch || Core == null || Core.Phase == GoPhase.Finished || ModelPaused == pause)
            {
                return false;
            }
            double now = _clock.Elapsed.TotalSeconds;
            if (pause)
            {
                CancelAgent();
                _agentPauseStarted = now;
            }
            else
            {
                _turnStarted += now - _agentPauseStarted;
            }
            ModelPaused = pause;
            AgentStatus = pause ? "模型对战已暂停" : "模型对战已继续";
            Revision++;
            return true;
        }

        /// <summary>只有联机的己方或模型赛使用颜色绑定，普通人机保留原来的单模型授权。</summary>
        private PvpAgentSettings RequestSeat(GoSide side)
        {
            if (ModelMatch)
            {
                return side == GoSide.Black ? _blackAgent : _whiteAgent;
            }
            return AgentSettings.Seat(SeatProfile(side).id);
        }

        // 每个服务只拥有自己的观测列表；上限防长局常驻增长，导出入口不读取设置对象。
        private readonly List<Dictionary<string, object>> _agentTrace = new List<Dictionary<string, object>>();
        /// <summary>对战会话读取的 AI 助手跟踪，由当前实例提供。</summary>
        public IReadOnlyList<Dictionary<string, object>> AgentTrace => _agentTrace;
        /// <summary>新局独立统计。服务器重连沿用房间标识，保留已确认棋谱和诊断记录。</summary>
        private void ResetAgentRound()
        {
            CancelAgent();
            _sessionBlack = _sessionWhite = null;
            _agentTrace.Clear();
            _consecutiveFailures = 0;
            _cooldownUntil = 0;
            AgentLastFailure = "";
            AgentLastSeconds = 0;
            AgentStatus = AgentSettings.Ready ? "已启用 " + AgentSettings.Model : "Agent 未启用";
        }

        /// <summary>记录实际请求所属的席位和模型，排查串用默认配置或错误回退。</summary>
        private void TraceAgent(string outcome, string reason, string action = "")
        {
            var seat = _actingAgent ?? AgentSettings;
            var metrics = _agentRequest as IGoAgentMetrics;
            metrics?.ObserveProgress();
            if (_agentTrace.Count >= 512)
            {
                _agentTrace.RemoveAt(0);
            }
            _agentTrace.Add(new Dictionary<string, object>
            {
                ["index"] = _agentTrace.Count + 1, ["baseSequence"] = Core?.Sequence ?? 0,
                ["side"] = _requestSide.ToString(), ["outcome"] = outcome, ["reason"] = reason,
                ["action"] = action, ["seconds"] = Math.Max(0, _clock.Elapsed.TotalSeconds - _requestStarted),
                ["bytesSent"] = seat.RequestBytes, ["cachedTokens"] = seat.CachedTokens,
                ["inputTokens"] = seat.InputTokens, ["outputTokens"] = seat.OutputTokens,
                ["directDecision"] = _agentPosition?.DirectDecision ?? false,
                ["candidateCount"] = _agentPosition?.ActionCount ?? 0,
                ["protocol"] = seat.Active.protocol, ["mode"] = seat.Active.mode,
                ["model"] = seat.Model, ["host"] = new Uri(seat.Active.url).Host,
                ["budgetSeconds"] = _decisionBudget, ["httpStatus"] = metrics?.HttpStatus ?? 0,
                ["responseBytes"] = metrics?.ResponseBytes ?? 0, ["sentSchema"] = outcome == "request_failed" ? metrics?.SchemaJson ?? "" : "", ["firstByteSeconds"] = metrics?.FirstByteSeconds ?? -1
            });
        }

        /// <summary>一个时钟预算内只尝试一次；连续失败进入冷却，避免每手都付出完整等待。</summary>
        private void AgentFailure(string reason)
        {
            AgentLastSeconds = Math.Max(0, _clock.Elapsed.TotalSeconds - _requestStarted);
            AgentLastFailure = reason;
            TraceAgent("request_failed", reason);
            if (AgentControlsHumanSeat && Mode != PvpConnectionMode.Local && AgentSettings.BlackId != null)
            {
                // 联机不能暂停对端棋钟。分席请求失败时归还本方操作权，避免本地代下。
                _agentRequest?.Dispose();
                _agentRequest = null;
                SetAgentControl(false);
                AgentStatus = reason + "，请手动落子或重新托管";
                Status = AgentStatus;
                return;
            }
            if (ModelMatch)
            {
                _agentRequest?.Dispose();
                _agentRequest = null;
                PauseModels(true);
                AgentStatus = reason + "，已暂停，请点击继续重试";
                return;
            }
            _consecutiveFailures++;
            if (_consecutiveFailures >= 3)
            {
                _cooldownUntil = _clock.Elapsed.TotalSeconds + 60;
            }
            AgentStatus = reason + "（" + AgentLastSeconds.ToString("F1") + "秒），本手使用本地策略";
            Revolution.RevLog.Warn("Agent 序号=" + Core.Sequence + " 原因=" + reason + " 用时秒=" + AgentLastSeconds.ToString("F1"), "PvpAgent");
            _agentRequest?.Dispose();
            _agentRequest = null;
            SpeakAgent("OpponentFallback");
            _fallbackSequence = Core.Sequence;
            _fallbackSide = _requestSide;
        }
        // 失败仅回退当前一手，下个回合可重新请求。序号避免每帧重复付费重试。
        private int _fallbackSequence = -1;
        /// <summary>保存备用阵营，供对战会话读取。</summary>
        private GoSide _fallbackSide;
        /// <summary>保存 AI 助手请求工厂，供对战会话读取。</summary>
        internal Func<PvpAgentSettings, GoAgentPosition, IGoAgentRequest> AgentRequestFactory = DeepSeekGoRequest.Start;
        /// <summary>对战会话读取的使用云端对手，由当前实例提供。</summary>
        private bool UseCloudOpponent => IsComputerGame && AgentSettings.Enabled;

        /// <summary>只有联机自己的座位可托管；本地人机玩家永远手动，电脑只控制白方。</summary>
        public bool SetAgentControl(bool enabled)
        {
            if (ModelMatch)
            {
                return false;
            }
            if (enabled && (Mode == PvpConnectionMode.Local || Core == null || Core.Phase == GoPhase.Finished || !AgentSettings.Ready))
            {
                AgentStatus = "托管仅支持联机对局；请先在 Agent 设置保存 Key、模型并授权云端调用";
                return false;
            }
            CancelAgent();
            AgentControlsHumanSeat = enabled;
            AgentStatus = enabled ? $"已托管{(MySide == GoSide.Black ? "黑方" : "白方")} · {RequestSeat(MySide).Model}" : "已停止托管，恢复手动落子";
            Revision++;
            return true;
        }

        /// <summary>配置变更必须使在途结果过期，避免使用玩家刚撤销的授权。</summary>
        public bool ConfigureAgent(string key, string model, bool enabled)
        {
            if (ModelMatch)
            {
                return false;
            }
            if (!AgentSettings.TrySet(key, model, enabled, out string reason))
            {
                AgentStatus = reason;
                return false;
            }
            return ApplyAgent(AgentSettings);
        }

        /// <summary>取消旧授权的落子、建议与分析后再切换服务。</summary>
        private bool ApplyAgent(PvpAgentSettings settings)
        {
            CancelAgent();
            AgentSettings = settings;
            bool enabled = settings.Enabled;
            ClearAnalysis();
            _consecutiveFailures = 0;
            _cooldownUntil = 0;
            if (!enabled)
            {
                AgentControlsHumanSeat = false;
            }
            AgentStatus = enabled ? "云端对手已启用；本地人机玩家保持手动" : "云端调用已关闭";
            Revision++;
            return true;
        }

        /// <summary>串行恢复、保存和清除。等待浏览器提交期间，面板避免重复发起操作。</summary>
        internal bool AgentStorageBusy { get; private set; }

        /// <summary>授权先等待密文落盘，撤销先停用运行期授权再删除持久记录。</summary>
        public async RevTask<bool> ConfigureSavedAgent(string key, string model, bool enabled)
        {
            if (AgentStorageBusy)
            {
                return false;
            }

            var candidate = new PvpAgentSettings();
            if (!candidate.TrySet(key, model, enabled, out string reason))
            {
                AgentStatus = reason;
                return false;
            }
            if (enabled)
            {
                var profiles = AgentSettings.Profiles.FindAll(item => item.id != "deepseek");
                profiles.Insert(0, candidate.Active);
                if (!candidate.Select(profiles, "deepseek", out reason))
                {
                    AgentStatus = reason;
                    return false;
                }
            }
            return await SaveProfiles(candidate);
        }

        /// <summary>只切换已保存的标识，避免把编辑框草稿或其他站点的密钥写入授权。</summary>
        internal async RevTask<bool> SelectSavedAgent(string id)
        {
            if (AgentStorageBusy || !AgentSettings.Profiles.Exists(item => item.id == id))
            {
                return false;
            }
            if (AgentSettings.Active.id == id)
            {
                return true;
            }
            var candidate = new PvpAgentSettings();
            if (!candidate.Select(new List<AgentProfile>(AgentSettings.Profiles), id, out string reason))
            {
                AgentStatus = reason;
                return false;
            }
            return await SaveProfiles(candidate);
        }

        /// <summary>持久化成功后切换整份配置，同时取消旧棋局请求。</summary>
        internal async RevTask<bool> SaveProfiles(PvpAgentSettings candidate, bool replaceSeats = false)
        {
            if (AgentStorageBusy)
            {
                return false;
            }
            if (ModelMatch)
            {
                AgentStatus = "请结束模型对战后再修改授权";
                return false;
            }
            if (!replaceSeats)
            {
                candidate.BindSeats(AgentSettings.BlackId, AgentSettings.WhiteId);
            }
            bool enabled = candidate.Ready;
            AgentStorageBusy = true;
            try
            {
                if (enabled)
                {
                    AgentStatus = "正在加密保存 Key";
                    // 只操作候选副本，平台写入失败时当前授权仍完整可用。
                    var isolated = new PvpAgentSettings();
                    if (!isolated.Select(candidate.Profiles.ConvertAll(profile => profile.Copy()), candidate.Active.id, out _))
                    {
                        return false;
                    }
                    isolated.BindSeats(candidate.BlackId, candidate.WhiteId);
                    isolated.MergeConnections();
                    candidate = isolated;
                    await PvpAgentSettingsStore.Save(candidate);
                    ApplyAgent(candidate);
                    AgentStatus = "Key 已加密保存，下次打开自动恢复";
                }
                else
                {
                    ConfigureAgent("", candidate.Model, false);
                    AgentStatus = "云端调用已关闭，正在清除本地 Key";
                    await PvpAgentSettingsStore.Clear();
                    AgentStatus = "云端调用已关闭，本地 Key 已清除";
                }

                return true;
            }
            catch (Exception)
            {
                AgentStatus = enabled
                    ? "无法确认 Key 已加密保存，请检查本地存储后重试"
                    : "本次云端调用已关闭，本地 Key 清除失败，请重试";
                return false;
            }
            finally
            {
                AgentStorageBusy = false;
            }
        }

        /// <summary>启动时恢复平台密文。恢复完成前不启用云端，失败时提示重新保存或清除。</summary>
        public async RevTask RestoreSavedAgent()
        {
            AgentStorageBusy = true;
            try
            {
                PvpAgentSettings restored = await PvpAgentSettingsStore.Load();
                ApplyAgent(restored);
                if (restored.Ready)
                {
                    AgentStatus = "已恢复本地加密的 Agent 配置";
                }
            }
            catch (Exception)
            {
                AgentStatus = "无法恢复本地 Agent 配置，请清除 Key 或重新保存";
            }
            finally
            {
                AgentStorageBusy = false;
            }
        }

        /// <summary>取消 AI 助手。</summary>
        private void CancelAgent()
        {
            CancelHint();
            if (_agentRequest != null)
            {
                TraceAgent("request_cancelled", "状态变化或停止托管");
            }
            _agentGeneration++;
            _agentRequest?.Dispose();
            _agentRequest = null;
            _agentPosition = null;
            _actingAgent = null;
            _fallbackSequence = -1;
        }

        /// <summary>只从当前已提交棋谱取最近六手，给模型判断节奏、脱先和局部交换。</summary>
        private GoAgentPosition CreateAgentPosition(GoSide side, bool advice = false, bool analysis = false)
        {
            var history = new StringBuilder(256);
            for (int i = Math.Max(0, _moves.Count - 6); i < _moves.Count; i++)
            {
                var move = _moves[i];
                var kind = (GoAction)move.kind;
                history.Append(move.sequence).Append(move.side == (int)GoSide.Black ? "黑" : "白").Append(kind);
                if (kind == GoAction.Play || kind == GoAction.ToggleDead || kind == GoAction.Expand)
                {
                    history.Append('(').Append(move.x).Append(',').Append(move.y).Append(')');
                }
                history.Append(' ');
            }
            return GoAgentPosition.Create(Core, side, advice, analysis, history.ToString());
        }

        /// <summary>
        /// 与网络轮询共用PVP域的主线程Tick，不创建线程或另一套异步调度器。
        /// 每手仅一项HTTP操作；退出、切控制方式、同步换盘后，旧结果不能再次进入提交入口。
        /// </summary>
        private void PollAgent()
        {
            GoSide side = ModelMatch && Core != null ? Core.Turn : IsComputerGame ? GoSide.White : MySide;
            bool active = UseCloudOpponent || AgentControlsHumanSeat;
            if (active && Core != null && Core.Phase == GoPhase.Finished)
            {
                AgentStatus = "对局已结束：" + Core.EndReason + "，空格不代表必须继续落子";
            }
            if (!active || Core == null || _leaving || _disposed || (Mode != PvpConnectionMode.Local && !Connected) || Core.Phase == GoPhase.Finished ||
                ((Core.Phase == GoPhase.Playing || Core.Phase == GoPhase.Expanding) && Core.Turn != side) ||
                (Core.Phase == GoPhase.Scoring && Core.HasConfirmed(side)))
            {
                if (_agentRequest != null)
                {
                    CancelAgent();
                }
                return;
            }
            (_agentRequest as IGoAgentMetrics)?.ObserveProgress();
            if (_agentRequest != null && !_agentPosition.Matches(Core))
            {
                CancelAgent();
            }
            if (_agentRequest != null && _clock.Elapsed.TotalSeconds - _requestStarted >= _decisionBudget)
            {
                AgentFailure("达到本手等待预算");
                if (ModelPaused || (!UseCloudOpponent && !AgentControlsHumanSeat))
                {
                    return;
                }
            }
            // Fantasy心跳会短暂设置Busy，不能把传输等待当成撤销授权，否则长思考会被反复取消并计费。
            // 保留同一请求，等传输空闲后再消费响应；只有真正断线/换盘/退出才取消。
            if (!CanAct || ComputerPreviewPoint >= 0)
            {
                return;
            }
            // 联机数子不是轮流落子。若双方同时按同一序号确认，会各自提交第六手并分叉。
            // 自动方固定黑先白后；白方等待已同步的黑方确认，仍允许人工先行确认。
            if (Mode != PvpConnectionMode.Local && Core.Phase == GoPhase.Scoring && side == GoSide.White && !Core.HasConfirmed(GoSide.Black))
            {
                AgentStatus = "双方已停一手，数子阶段：等待黑方确认后白方确认";
                return;
            }
            // 思考照常计时。不能让无响应的网络阻止本地电脑超时结算。
            if (Core.Phase == GoPhase.Playing && _goClock.IsTimedOut(side, _clock.Elapsed.TotalSeconds - _turnStarted))
            {
                CancelAgent();
                SubmitActor(GoAction.Timeout, side);
                return;
            }
            if (_fallbackSequence == Core.Sequence && _fallbackSide == side)
            {
                ApplyAgentFallback(side);
                return;
            }
            try
            {
                if (_agentRequest == null)
                {
                    if (_clock.Elapsed.TotalSeconds < _cooldownUntil)
                    {
                        AgentStatus = "云端连续失败冷却中，使用本地合法策略";
                        SpeakAgent("OpponentFallback");
                        ApplyAgentFallback(side);
                        return;
                    }
                    // 对手和托管均由模型从完整合法棋谱选点。仅在请求失败后才运行本地应手策略。
                    _agentPosition = CreateAgentPosition(side);
                    _requestStarted = _clock.Elapsed.TotalSeconds;
                    // 普通落子要留出提交时间。扩张的棋钟暂停，模型请求仍按自身等待预算回退。
                    _decisionBudget = Core.Phase == GoPhase.Playing
                        ? Math.Min(DecisionDeadlineSeconds, Math.Max(.05, _goClock.PeekRemaining(side, _requestStarted - _turnStarted) * .8))
                        : DecisionDeadlineSeconds;
                    _requestGeneration = _agentGeneration;
                    _requestSide = side;
                    UpdateModelNames();
                    _actingAgent = RequestSeat(side);
                    // 限时赛的 DeepSeek 直接输出动作，不再把整手预算耗在长推理中。
                    _agentPosition.DirectDecision = _actingAgent.Active.protocol == "DeepSeek";
                    _actingAgent.InputTokens = _actingAgent.OutputTokens = _actingAgent.CachedTokens = 0;
                    _agentRequest = AgentRequestFactory(_actingAgent, _agentPosition);
                    AgentStatus = Core.Phase == GoPhase.Expanding ? "Agent 正在选择扩张方向" : "Agent 正在思考（计时继续）";
                    SpeakAgent("OpponentThinking");
                }
                if (!_agentPosition.Matches(Core) || _requestGeneration != _agentGeneration || _requestSide != side)
                {
                    CancelAgent();
                    return;
                }
                if (!_agentRequest.IsDone)
                {
                    return;
                }
                string content = _agentRequest.ReadContent();
                AgentSettings.CachedTokens += _actingAgent.CachedTokens;
                AgentSettings.InputTokens += _actingAgent.InputTokens;
                AgentSettings.OutputTokens += _actingAgent.OutputTokens;
                if (!_agentPosition.TryReadAction(content, out GoAgentAction selected))
                {
                    throw new GoAgentRequestException(_agentPosition.RejectionReason(content));
                }
                TraceAgent("response_valid", "", selected.Id);
                _agentRequest.Dispose();
                _agentRequest = null;
                AgentLastSeconds = _clock.Elapsed.TotalSeconds - _requestStarted;
                AgentLastFailure = "";
                _consecutiveFailures = 0;
                if (IsComputerGame && selected.Kind == GoAction.Play)
                {
                    QueueComputerPlacement(selected.X, selected.Y);
                    AgentStatus = "Agent 已选定落点";
                    return;
                }
                bool accepted = SubmitActor(selected.Kind, side, selected.X, selected.Y);
                AgentStatus = accepted ? "Agent 动作已提交" : "Agent 动作被拒绝：" + Status;
                if (accepted && (selected.Kind == GoAction.Play || selected.Kind == GoAction.Pass))
                {
                    SpeakAgent(selected.Kind == GoAction.Play ? "OpponentPlay" : "OpponentPass", selected.X, selected.Y);
                }
                if (!accepted && Mode != PvpConnectionMode.Local && AgentSettings.BlackId != null)
                {
                    SetAgentControl(false);
                    AgentStatus = "动作未提交，请手动落子或重新托管";
                    Status = AgentStatus;
                    return;
                }
                if (!accepted && ModelMatch)
                {
                    PauseModels(true);
                    AgentStatus = "提交被拒绝，模型对战已暂停";
                    return;
                }
                if (!accepted)
                {
                    _fallbackSequence = Core.Sequence;
                    _fallbackSide = side;
                }
            }
            catch (Exception error)
            {
                // 仅输出受控分类；普通异常正文可能包含供应商响应或请求信息，不能直接进入日志。
                AgentFailure(error is GoAgentRequestException ? error.Message : "请求或响应处理失败");
            }
        }

        /// <summary>云端失败按当前阶段执行本地合法策略，扩张手不会误送普通落子。</summary>
        private void ApplyAgentFallback(GoSide side)
        {
            if (Core.Phase == GoPhase.Expanding)
            {
                ApplyBestExpansion(side);
                return;
            }
            if (Core.Phase == GoPhase.Scoring)
            {
                SubmitActor(GoAction.ConfirmScore, side);
                return;
            }
            if (IsComputerGame)
            {
                QueueBestComputerMove();
                return;
            }
            bool passed = _moves.Count > 0 && _moves[_moves.Count - 1].kind == (int)GoAction.Pass;
            int count = passed ? 0 : Core.GetHints(side, _computerHints);
            SubmitActor(count > 0 ? GoAction.Play : GoAction.Pass, side,
                count > 0 ? _computerHints[0].X : -1, count > 0 ? _computerHints[0].Y : -1);
        }
    }
}
