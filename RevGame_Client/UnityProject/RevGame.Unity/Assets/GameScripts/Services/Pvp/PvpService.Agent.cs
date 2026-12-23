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

        // 每个服务只拥有自己的观测列表；上限防长局常驻增长，导出入口不读取设置对象。
        private readonly List<Dictionary<string, object>> _agentTrace = new List<Dictionary<string, object>>();
        /// <summary>对战会话读取的 AI 助手跟踪，由当前实例提供。</summary>
        public IReadOnlyList<Dictionary<string, object>> AgentTrace => _agentTrace;
        /// <summary>执行跟踪 AI 助手，处理本次对战会话操作。</summary>
        private void TraceAgent(string outcome, string reason, string action = "")
        {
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
                ["candidateCount"] = _agentPosition?.ActionCount ?? 0,
                ["protocol"] = AgentSettings.Active.protocol, ["mode"] = AgentSettings.Active.mode,
                ["model"] = AgentSettings.Model, ["host"] = new Uri(AgentSettings.Active.url).Host,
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
            if (enabled && (Mode == PvpConnectionMode.Local || Core == null || Core.Phase == GoPhase.Finished || !AgentSettings.Ready))
            {
                AgentStatus = "托管仅支持联机对局；请先在 Agent 设置保存 Key、模型并授权云端调用";
                return false;
            }
            CancelAgent();
            AgentControlsHumanSeat = enabled;
            AgentStatus = enabled ? "Agent 已接管本方；可随时停止" : "已停止托管，恢复手动落子";
            Revision++;
            return true;
        }

        /// <summary>配置变更必须使在途结果过期，避免使用玩家刚撤销的授权。</summary>
        public bool ConfigureAgent(string key, string model, bool enabled)
        {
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
        internal async RevTask<bool> SaveProfiles(PvpAgentSettings candidate)
        {
            if (AgentStorageBusy)
            {
                return false;
            }
            bool enabled = candidate.Ready;
            AgentStorageBusy = true;
            try
            {
                if (enabled)
                {
                    AgentStatus = "正在加密保存 Key";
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
            _fallbackSequence = -1;
        }

        /// <summary>只从当前已提交棋谱取最近十二手，给模型判断节奏、脱先和局部交换。</summary>
        private GoAgentPosition CreateAgentPosition(GoSide side, bool advice = false, bool analysis = false)
        {
            var history = new StringBuilder(256);
            for (int i = Math.Max(0, _moves.Count - 12); i < _moves.Count; i++)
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
            GoSide side = IsComputerGame ? GoSide.White : MySide;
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
                    _agentRequest = AgentRequestFactory(AgentSettings, _agentPosition);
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
