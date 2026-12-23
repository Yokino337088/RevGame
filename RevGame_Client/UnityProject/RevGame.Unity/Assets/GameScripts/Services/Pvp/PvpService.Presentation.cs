using System;

namespace RevGame.Pvp
{
    /// <summary>本部分集中实现对战服务中的表现相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class PvpService
    {
        /// <summary>保存建议的一组值，由对战会话按索引使用。</summary>
        private readonly GoHint[] _suggestions = new GoHint[3];
        /// <summary>保存建议数量，供对战会话读取。</summary>
        private int _suggestionCount;
        /// <summary>保存回放，供对战会话读取。</summary>
        private GoCore _replay;
        /// <summary>读取当前反馈版本，由所属对象在状态变化时更新。</summary>
        public int FeedbackVersion
        {
            get;
            private set;
        }
        /// <summary>读取当前反馈，由所属对象在状态变化时更新。</summary>
        public string Feedback
        {
            get;
            private set;
        } = "";
        /// <summary>读取当前对话气泡版本，由所属对象在状态变化时更新。</summary>
        public int SpeechVersion
        {
            get;
            private set;
        }
        /// <summary>读取当前对话气泡提示，由所属对象在状态变化时更新。</summary>
        public string SpeechCue
        {
            get;
            private set;
        } = "";
        /// <summary>读取当前对话气泡点位，由所属对象在状态变化时更新。</summary>
        public string SpeechPoint
        {
            get;
            private set;
        } = "";

        /// <summary>记录提示对应的棋谱序号，防止两次快速点按之间没有刷新就读出上一手的确认提示。</summary>
        internal int FeedbackSequence { get; private set; }

        /// <summary>只发布确实发生的对局事件，鼠标移过棋盘不会不断重播弹幕。</summary>
        private void NotifyBoard(string text)
        {
            FeedbackSequence = Core.Sequence;
            Feedback = text;
            FeedbackVersion++;
        }

        // 模型赛只记录提交时的棋手与棋局事实。落子后下一方可能立即发起请求。
        internal string CastModel { get; private set; }
        // 记录最近一次播报的手数。
        internal int CastHand { get; private set; }
        // 执行这手的棋色。
        internal GoSide CastSide { get; private set; }
        // 提子数、落子后气数和己方棋块大小。
        internal int CastCaptured, CastAir, CastSize;
        // 扩张由所选锚点朝哪个方向生长。
        internal string CastDirection { get; private set; }
        // 每局复用分析缓冲，只有提交后才读取气数。
        private GoBoardAnalysis _castBefore, _castAfter;
        // 棋评试提使用独立气口数组，不写实盘。
        private readonly int[] _castLiberties = new int[GoCore.PointCount];

        /// <summary>根据已确认的动作制作播报，绝不为点评额外发起模型请求。</summary>
        private void ReportModelMove(PvpMove move, GoCore before, GoCore after, int captured)
        {
            CastSide = (GoSide)move.side;
            var action = (GoAction)move.kind;
            bool forced = action == GoAction.SkipExpansion && !before.HasLegalExpansion(CastSide);
            CastModel = !forced && _requestSide == CastSide && _actingAgent != null
                ? _actingAgent.Model : SeatProfile(CastSide).model;
            CastHand = before.MoveNumber + 1;
            CastCaptured = captured;
            CastAir = CastSize = 0;
            CastDirection = "";
            SpeechPoint = "";
            if (action == GoAction.Play || action == GoAction.Expand)
            {
                bool expanding = action == GoAction.Expand;
                int point = expanding ? move.x : move.y * GoCore.BoardSize + move.x;
                SpeechPoint = FormatPoint(point % GoCore.BoardSize, point / GoCore.BoardSize);
                _castAfter ??= new GoBoardAnalysis();
                after.Analyze(_castAfter);
                CastAir = _castAfter.Liberties[point];
                if (expanding)
                {
                    CastDirection = move.y switch { 0 => "右上", 1 => "左上", 2 => "右下", _ => "左下" };
                    SpeechCue = CastAir == 1 ? "ExpandRisk" : captured >= 2 && CastAir >= 3 ? "GreatExpand" :
                        captured > 0 ? "Swallow" : "Expand";
                }
                else
                {
                    SpeechCue = JudgePlay(before, after, point);
                }
            }
            else
            {
                SpeechCue = action switch
                {
                    GoAction.SkipExpansion => forced ? "Forced" : "Skip",
                    GoAction.Pass => before.ConsecutivePasses > 0 ? "DoublePass" : "Pass",
                    _ => "Timeout"
                };
            }
            SpeechVersion++;
        }

        /// <summary>局部点评优先核对可执行的反提，再看提子、救棋、叫吃和连接；无确切依据用中性台词。</summary>
        private string JudgePlay(GoCore before, GoCore after, int point)
        {
            if (CastAir == 1 && after.Phase == GoPhase.Playing)
            {
                for (int i = 0; i < GoCore.PointCount; i++)
                {
                    if (_castAfter.Group[i] == _castAfter.Group[point])
                    {
                        CastSize++;
                    }
                }
                if (CastSize >= 2 && CastSize > CastCaptured && after.CopyLiberties(point, _castLiberties) == 1)
                {
                    int reply = _castLiberties[0];
                    if (after.TryPreview(after.Turn, reply % 9, reply / 9, out GoPlayResult result) &&
                        result.CapturedCount >= CastSize)
                    {
                        return "Blunder";
                    }
                }
                return "Risk";
            }
            if (CastCaptured > 0)
            {
                return CastCaptured >= 2 && CastAir >= 3 ? "Brilliant" : "Capture";
            }
            _castBefore ??= new GoBoardAnalysis();
            before.Analyze(_castBefore);
            bool atari = false, connects = false;
            int group = -1;
            for (int i = 0; i < GoCore.PointCount; i++)
            {
                if (Math.Abs(i % 9 - point % 9) + Math.Abs(i / 9 - point / 9) != 1)
                {
                    continue;
                }
                if (before.GetStone(i) == CastSide)
                {
                    if (_castBefore.Liberties[i] == 1 && CastAir >= 3)
                    {
                        return "Save";
                    }
                    connects |= group >= 0 && group != _castBefore.Group[i];
                    group = _castBefore.Group[i];
                }
                else if (after.GetStone(i) == GoCore.Opponent(CastSide) && _castAfter.Liberties[i] == 1)
                {
                    atari = true;
                }
            }
            if (atari && after.Phase == GoPhase.Playing)
            {
                return "Atari";
            }
            if (_castBefore.Eye[point] == 1 && _castBefore.EyeOwner[point] == (byte)CastSide && !connects)
            {
                return "Slow";
            }
            return connects && CastAir >= 3 ? "Connect" : "Play";
        }

        /// <summary>执行 SpeakAI 助手，处理本次对战会话操作。</summary>
        private void SpeakAgent(string cue, int x = -1, int y = -1)
        {
            if (ModelMatch)
            {
                return;
            }
            SpeechCue = cue;
            SpeechPoint = x < 0 ? "" : FormatPoint(x, y);
            SpeechVersion++;
        }

        /// <summary>落点坐标给旁白用。列从左到右 A–H、J，行号从下往上 1–9。</summary>
        internal static string FormatPoint(int x, int y)
        {
            return "ABCDEFGHJ"[x].ToString() + (y + 1);
        }
        /// <summary>读取当前回放步骤，由所属对象在状态变化时更新。</summary>
        public int ReplayStep
        {
            get;
            private set;
        } = -1;
        /// <summary>绘制层共用一条数据入口，练习与复盘均保留各自独立棋盘。</summary>
        public GoCore DisplayCore => Tutorial?.Core ?? _replay ?? Core;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>隔离人机演出验收用的固定棋谱。双方都走正式提交，既不改棋盘字段，也不访问云端。</summary>
        internal bool FillComputerMatchForCheck()
        {
            if (Mode != PvpConnectionMode.Local || !IsComputerGame || Core == null || Core.Sequence != 0)
            {
                return false;
            }
            while (Core.Phase == GoPhase.Playing || Core.Phase == GoPhase.Expanding)
            {
                GoSide side = Core.Turn;
                if (Core.Phase == GoPhase.Expanding)
                {
                    if (!SubmitActor(GoAction.SkipExpansion, side))
                    {
                        return false;
                    }
                    continue;
                }
                int point = 0;
                for (; point < GoCore.PointCount; point++)
                {
                    int x = point % GoCore.BoardSize;
                    int y = point / GoCore.BoardSize;
                    if (Core.GetStone(point) == GoSide.Empty && Core.TryPreview(side, x, y, out _))
                    {
                        if (!SubmitActor(GoAction.Play, side, x, y))
                        {
                            return false;
                        }
                        break;
                    }
                }
                if (point == GoCore.PointCount)
                {
                    return false;
                }
            }
            return Core.PlacementLimitReached && Core.EndReason == GoEndReason.Scored;
        }
#endif
        /// <summary>保存建议的一组值，由对战会话按索引使用。</summary>
        public GoHint[] Suggestions { get { return _suggestions; } }
        /// <summary>提供对战会话中建议数量的当前值。</summary>
        public int SuggestionCount { get { return _suggestionCount; } }
        /// <summary>棋局提交与房间快照共用门禁，关键状态不完整时保留画面并停止提交。</summary>
        public bool CanAct => RoomBlockReason().Length == 0;

        /// <summary>对局普通状态留在HUD，横幅只接收菜单提示和需要玩家处理的异常。</summary>
        public bool ShouldShowStatusNotice
        {
            get
            {
                return Status != "服务器已连接" && (Core == null || Status.StartsWith("连接不可用") || Status.StartsWith("操作未被接受"));
            }
        }

        /// <summary>建议是独立的只读请求。玩家落子、离开或改变授权后取消，绝不代替玩家提交。</summary>
        private Agent.IGoAgentRequest _hintRequest;
        /// <summary>保存提示核心，供对战会话读取。</summary>
        private GoCore _hintCore;
        /// <summary>保存提示位置，供对战会话读取。</summary>
        private Agent.GoAgentPosition _hintPosition;
        /// <summary>保存提示截止时间，供对战会话读取。</summary>
        private double _hintDeadline;
        /// <summary>诱导搜索专用的首选缓冲，避免自动分析覆盖手动建议列表。</summary>
        private readonly GoHint[] _baitBest = new GoHint[1];
        /// <summary>本局最近一次计入轮换的棋盘，自动和手动建议共享一次判断。</summary>
        private GoCore _baitBoard;
        /// <summary>最近棋盘的诱导候选，Reason 为空表示没有明显破绽的候选。</summary>
        private GoHint _baitMove;
        /// <summary>本局已分析或主动问过的不同玩家回合数。</summary>
        private int _advisedTurns;
        /// <summary>对战会话读取的提示待处理，由当前实例提供。</summary>
        public bool HintPending => _hintRequest != null;
        /// <summary>读取当前提示来源，由所属对象在状态变化时更新。</summary>
        public string HintSource
        {
            get;
            private set;
        } = "";
        /// <summary>读取当前提示修订序号，由所属对象在状态变化时更新。</summary>
        public int HintRevision
        {
            get;
            private set;
        }

        /// <summary>普通行棋和扩张都可请求只读建议，沿用当前玩家回合及房间门禁。</summary>
        public bool CanRequestHint => CanAct && IsHintTurn();

        /// <summary>判定业务阶段和棋手，供请求及等待中的回执共同核对。</summary>
        private bool IsHintTurn()
        {
            return !AgentControlsHumanSeat && IsHumanTurn() && (Core.Phase == GoPhase.Playing || Core.Phase == GoPhase.Expanding);
        }

        /// <summary>玩家请求当前回合的建议。返回后可能仍在等云端，点位由同一合法棋盘决定。</summary>
        public void RequestHint()
        {
            if (!CanRequestHint || HintPending)
            {
                return;
            }
            bool expanding = Core.Phase == GoPhase.Expanding;
            if (expanding)
            {
                _expansionAdviceAttempt = Core;
                _expansionHint = null;
            }
            else if (!AgentSettings.Ready && TryGetYayaBait(out GoHint bait))
            {
                _suggestions[0] = bait;
                PublishHint("HintBait", 1);
                return;
            }
            if (AgentSettings.Ready && _clock.Elapsed.TotalSeconds >= _cooldownUntil)
            {
                try
                {
                    _hintCore = Core;
                    _hintPosition = CreateAgentPosition(Core.Turn, advice: true);
                    _hintDeadline = _clock.Elapsed.TotalSeconds + DecisionDeadlineSeconds;
                    _hintRequest = AgentRequestFactory(AgentSettings, _hintPosition);
                    PublishHint(expanding ? "HintExpansionThinking" : "HintThinking", 0);
                    return;
                }
                catch (Exception)
                {
                    CancelHint();
                    // 不把供应商响应、请求地址或凭据写到玩家台词里。
                }
            }
            PublishLocalHint();
        }

        /// <summary>仅在人机玩家回合按 Excel 周期寻找诱饵。找不到明显可反制的合法点就保留原建议。</summary>
        private bool TryGetYayaBait(out GoHint bait)
        {
            bait = default;
            if (!IsComputerGame || Config.localBaitEvery <= 0)
            {
                return false;
            }
            if (!ReferenceEquals(_baitBoard, Core))
            {
                _baitBoard = Core;
                _baitMove = default;
                // 连点按钮与自动分析同一手只算一次，避免在两套建议间反复切换。
                if (++_advisedTurns % Config.localBaitEvery == 0)
                {
                    RankComputerMoves(_baitBest, out _baitMove);
                }
            }
            bait = _baitMove;
            return bait.Reason != null;
        }

        /// <summary>只接受同一棋面的建议。网络心跳可以暂缓发布，但提交、过期或失去房间时取消。</summary>
        private void PollHint()
        {
            if (!HintPending)
            {
                return;
            }
            // 同一快照只对同一手有效。离开或收到远端新盘后不会发布旧落点。
            string block = RoomBlockReason();
            if (!ReferenceEquals(_hintCore, Core) || !IsHintTurn() || _awaiting ||
                (block.Length != 0 && block != "request_pending"))
            {
                CancelHint();
                return;
            }
            if (block.Length != 0)
            {
                return;
            }
            try
            {
                if (_clock.Elapsed.TotalSeconds < _hintDeadline)
                {
                    if (!_hintRequest.IsDone)
                    {
                        return;
                    }
                    if (_hintPosition.Matches(Core) && _hintPosition.TryReadAction(_hintRequest.ReadContent(), out Agent.GoAgentAction action))
                    {
                        CancelHint();
                        if (Core.Phase == GoPhase.Expanding)
                        {
                            // 跳过也是模型可选择的合法建议，不能再用本地默认方向替换。
                            if (action.Kind == GoAction.SkipExpansion)
                            {
                                PublishHint("HintExpansionSkip", 0);
                                return;
                            }
                            if (action.Kind != GoAction.Expand || !TryPublishExpansionHint(action.X, action.Y, "HintExpansionCloud"))
                            {
                                PublishLocalHint();
                            }
                            return;
                        }
                        if (action.Kind == GoAction.Play)
                        {
                            _suggestions[0] = new GoHint { X = action.X, Y = action.Y };
                            PublishHint("HintCloud", 1);
                        }
                        else
                        {
                            PublishHint("HintPass", 0);
                        }
                        return;
                    }
                }
            }
            catch (Exception)
            {
                // 超时、响应格式错误与网络故障统一使用同一份当前盘面的本地候选。
            }
            CancelHint();
            PublishLocalHint();
        }

        /// <summary>未取得有效云端建议时，用同一规则计算本地参考，不修改棋盘。</summary>
        private void PublishLocalHint()
        {
            if (Core.Phase == GoPhase.Expanding)
            {
                if (!_advice.Choose(Core, Core.Turn, out int anchor, out int corner) ||
                    !TryPublishExpansionHint(anchor, corner, "HintExpansionLocal"))
                {
                    PublishHint("HintExpansionSkip", 0);
                }
                return;
            }
            int count = Core.GetHints(Core.Turn, _suggestions);
            PublishHint(count > 0 ? "HintLocal" : "HintPass", count);
        }

        /// <summary>提交提示。</summary>
        private void PublishHint(string source, int count)
        {
            HintSource = source;
            HintRevision++;
            _suggestionCount = count;
            if (count > 0)
            {
                HintsVisible = true;
            }
            Revision++;
        }

        /// <summary>释放请求并清空当前手的提示与金色选区。</summary>
        private void CancelHint()
        {
            _hintRequest?.Dispose();
            _hintRequest = null;
            _hintCore = null;
            _hintPosition = null;
            _expansionHint = null;
            HintSource = "";
        }

        /// <summary>仅在没有有效匹配会话时读取并切换场次配置。</summary>
        public void SetRookie(bool rookie)
        {
            if (ModeBlockReason().Length != 0)
            {
                Status = "请先离开房间再切换场次";
                return;
            }
            Config = PvpConfig.Read(rookie);
            Revision++;
        }
        /// <summary>显示时钟只做无副作用估算；每次真实落子用ElapsedMs重放，读秒不会因UI刷新而重复扣减。</summary>
        public string ClockText(GoSide side)
        {
            if (_goClock == null || Core == null)
            {
                return "--:--";
            }
            double elapsed = Core.Phase == GoPhase.Playing && Core.Turn == side ? Math.Max(0, (ModelPaused ? _agentPauseStarted : _clock.Elapsed.TotalSeconds) - _turnStarted) : 0;
            double remaining = _goClock.PeekRemaining(side, elapsed);
            int seconds = (int)Math.Ceiling(Math.Max(0, remaining));
            int periods = _goClock.PeekPeriods(side, elapsed);
            return (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00")
                + (periods > 0 && _goClock.MainRemaining(side) <= elapsed ? " · 读秒 " + periods : "");
        }
        /// <summary>复盘记录了提交过的动作数，包含落子、停手和终局动作。</summary>
        private string ReplayProgressText => "复盘 " + ReplayStep + " / " + _moves.Count;

        /// <summary>读取指定棋谱步数，加载成功后才更新当前复盘显示。</summary>
        public void Replay(int step)
        {
            if (Core == null || Core.Phase != GoPhase.Finished)
            {
                Status = "对局结束后可复盘";
                return;
            }
            int requestedStep = Math.Max(0, Math.Min(_moves.Count, step));
            var replay = Core.CreateEmptyReplay();
            for (int i = 0; i < requestedStep; i++)
            {
                PvpMove move = _moves[i];
                if (!replay.TryApply((GoAction)move.kind, (GoSide)move.side, move.x, move.y, out GoPlayResult result))
                {
                    Status = "复盘失败：" + result.Error;
                    return;
                }
            }
            ReplayStep = requestedStep;
            _replay = replay;
            Status = ReplayProgressText;
            Revision++;
        }
        /// <summary>执行退出回放，处理本次对战会话操作。</summary>
        public void ExitReplay()
        {
            _replay = null;
            ReplayStep = -1;
            Revision++;
        }
        /// <summary>从权威棋面生成轮次、数子状态和终局原因。认输等判负原因明确写实际判负方。</summary>
        public string ResultText()
        {
            if (Core == null)
            {
                return "";
            }
            if (Core.Phase == GoPhase.Scoring)
            {
                return (Core.PlacementLimitReached ? "落子已满 · " : "") + "确认死子 · 黑" + (Core.HasConfirmed(GoSide.Black) ? "已确认" : "未确认")
                    + " / 白" + (Core.HasConfirmed(GoSide.White) ? "已确认" : "未确认");
            }
            if (Core.Phase != GoPhase.Finished)
            {
                if (Core.Phase == GoPhase.Expanding)
                {
                    return "第 " + (Core.MoveNumber + 1) + " 手 · " + (Core.Turn == GoSide.Black ? "黑方" : "白方")
                        + "扩张";
                }
                string limit = Core.PlacementLimit > 0 ? " · 落子 " + Core.PlacementCount + "/" + Core.PlacementLimit : "";
                string nextGrowth = Core.NextExpansionMove > 0 ? " · 第 " + Core.NextExpansionMove + " 手扩张" : "";
                return (Core.Turn == GoSide.Black ? "黑方" : "白方") + "落子 · 第 " + (Core.MoveNumber + 1) + " 手" + limit + nextGrowth;
            }
            string winner = Core.Winner == GoSide.Black ? "黑方胜" : Core.Winner == GoSide.White ? "白方胜" : "和棋";
            if (Core.EndReason == GoEndReason.Scored)
            {
                GoScore s = Core.Score;
                return winner + " " + (Math.Abs(s.DifferenceHalfPoints) / 2.0).ToString("0.0") + " 目\n"
                    + "黑：" + s.BlackStones + "子 + " + s.BlackTerritory + "空   白：" + s.WhiteStones + "子 + " + s.WhiteTerritory
                    + "空\n白贴 " + (s.KomiHalfPoints / 2.0).ToString("0.0") + " 目 · 中立 " + s.Neutral;
            }
            string reason = Core.EndReason switch
            {
                GoEndReason.Resigned => "认输",
                GoEndReason.Timeout => "超时",
                GoEndReason.Disconnected => "离开对局",
                _ => string.Empty
            };
            GoSide forfeited = GoCore.Opponent(Core.Winner);
            if (reason.Length == 0 || forfeited == GoSide.Empty)
            {
                return winner;
            }
            return winner + " · " + (forfeited == GoSide.Black ? "黑方" : "白方") + reason;
        }
        /// <summary>新局或离场清空棋盘表现与建议轮换，旧盘面的诱饵不能留到新局。</summary>
        private void ResetPresentation()
        {
            ResetExpansionPresentation();
            _replay = null;
            ReplayStep = -1;
            _suggestionCount = 0;
            _baitBoard = null;
            _baitMove = default;
            _advisedTurns = 0;
            Feedback = "";
            SpeechCue = "";
            CancelHint();
            CastHand = 0;
            CastModel = "";
            ResetComputerPresentation();
        }
    }
}
