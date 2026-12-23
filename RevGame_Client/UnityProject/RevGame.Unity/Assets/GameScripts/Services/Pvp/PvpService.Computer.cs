#if UNITY_EDITOR || (UNITY_ANDROID && UNITY_5_3_OR_NEWER && (DEVELOPMENT_BUILD || REV_AUTOMATION))
using Stopwatch = System.Diagnostics.Stopwatch;
#endif

namespace RevGame.Pvp
{
    /// <summary>本部分集中实现对战服务中的电脑棋手相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class PvpService : Revolution.IRevFrameWork
    {
#if UNITY_EDITOR
        /// <summary>隔离计时临时跳过提前试算，恢复原本到点集中排名的路径。</summary>
        internal bool ReferenceSearchForCheck { get; set; }
        /// <summary>编辑器同盘对照只统计本手实际搜索区段的峰值刻度。</summary>
        internal long SearchPeakTicks { get; private set; }
        /// <summary>本手搜索累计刻度，不包括等待下一帧和预告动画。</summary>
        internal long SearchTotalTicks { get; private set; }
        /// <summary>本手真正推进了搜索的轮询次数。</summary>
        internal int SearchSlices { get; private set; }
        /// <summary>上次电脑到点时是否要同步搜索或补完，用于区分算完等待与到期集中计算。</summary>
        internal bool LastSearchNeededTail { get; private set; }
        /// <summary>正在试算的块宽，零表示尚未开始。</summary>
        internal int SearchWidth => _thinkingBoard == null ? 0 : _tacticalSearch.PointsPerStep;
#endif
        // 这是棋面表现的时长。时钟仍由 SubmitActor 核验，回放也只记录真正落下的一手。
        private const double PreviewSeconds = .8;
        /// <summary>Landing，单位为秒。</summary>
        internal const float LandingSeconds = .24f;
        /// <summary>保存战术搜索，供对战会话读取。</summary>
        private GoTacticalSearch _tacticalSearch;
#if UNITY_EDITOR || (UNITY_ANDROID && UNITY_5_3_OR_NEWER && (DEVELOPMENT_BUILD || REV_AUTOMATION))
        /// <summary>本局安卓试验档位。仅开发态隔离入口创建，换局释放。</summary>
        internal PvpAndroidTacticalTrial AndroidTacticalTrial { get; private set; }
        /// <summary>最近一次实战搜索墙钟时间，毫秒。零表示本局试验尚未搜索。</summary>
        internal double AndroidTacticalSearchMs { get; private set; }
#endif
        /// <summary>保存电脑棋手分析，供对战会话读取。</summary>
        private readonly GoBoardAnalysis _computerAnalysis = new GoBoardAnalysis();
        /// <summary>保存预览位置，供对战会话读取；保存 landing 位置，供对战会话读取。</summary>
        private GoCore _previewPosition, _landingPosition;
        /// <summary>保存预览点位，供对战会话读取；保存 landing 点位，供对战会话读取。</summary>
        private int _previewPoint = -1, _landingPoint = -1;
        // 预告时锁定棋色，双模型局黑白共用同一落子动画。
        private GoSide _previewSide;
        /// <summary>保存预览到期，供对战会话读取；对战会话用来判定已落定时刻的时间点。</summary>
        private double _previewDue, _landedAt;
        /// <summary>对战会话读取的电脑棋手预览点位，由当前实例提供。</summary>
        public int ComputerPreviewPoint => ReferenceEquals(_previewPosition, Core) ? _previewPoint : -1;
        /// <summary>本局最近一次本地试算使用的组数，零表示本局尚未调用或已退出。</summary>
        internal int TacticalSearchPartitions => _tacticalSearch?.LastPartitionCount ?? 0;
        /// <summary>对战会话读取的电脑棋手 Landing 点位，由当前实例提供。</summary>
        public int ComputerLandingPoint => ReferenceEquals(_landingPosition, Core) ? _landingPoint : -1;
        /// <summary>对战会话读取的电脑棋手 Landing 存续时长，由当前实例提供。</summary>
        public float ComputerLandingAge => (float)(_clock.Elapsed.TotalSeconds - _landedAt);

        /// <summary>仅在本地白方原有等待期内持有父盘，换盘时旧进度立即失效。</summary>
        private GoCore _thinkingBoard;
        /// <summary>同一盘内的位置版本，防止恢复或换手后误用上次结果。</summary>
        private int _thinkingSequence;
        /// <summary>已经算完时只等待原定时刻，不再消耗其他帧的额度。</summary>
        private bool _thinkingDone;
        /// <summary>电脑正式决策的成本独立于提示和诱敌，换局重建。</summary>
        private Revolution.RevSliceCost _computerCost = new Revolution.RevSliceCost();

        /// <summary>首次领取在额度内复制父盘，后续从交叉点继续。这里不能发预告、扣时或执棋。</summary>
        bool Revolution.IRevFrameWork.Step()
        {
            if (_thinkingBoard == null)
            {
                _tacticalSearch ??= new GoTacticalSearch(Core);
                _tacticalSearch.BeginSlices(Core, firstOnly: true);
                _thinkingBoard = Core;
                _thinkingSequence = Core.Sequence;
                return false;
            }
            return _tacticalSearch.Step();
        }

        /// <summary>黑方落子后利用原来的思考等待分片计算。到期才按原入口预告，不提前下棋。</summary>
        private void PollComputer()
        {
            if (UseCloudOpponent || !IsComputerGame || Core == null || !CanAct || ComputerPreviewPoint >= 0)
            {
                _thinkingBoard = null;
                return;
            }
            if (!ReferenceEquals(Core, _thinkingBoard) || Core.Sequence != _thinkingSequence)
            {
                _thinkingBoard = null;
            }
            if (_clock.Elapsed.TotalSeconds < _computerAt)
            {
                // 停一手、计分和扩张继续走原决策。试验分组保持同步，避免污染单组与多组对照。
                if (Core.Phase == GoPhase.Playing && Core.Turn == GoSide.White && Core.ConsecutivePasses == 0)
                {
                    ThinkAhead();
                }
                return;
            }
            if (Core.Phase == GoPhase.Scoring)
            {
                if (!Core.HasConfirmed(GoSide.White))
                {
                    ApplyComputer(GoAction.ConfirmScore, -1, -1);
                }
                return;
            }
            if (Core.Phase == GoPhase.Expanding && Core.Turn == GoSide.White)
            {
                ApplyBestExpansion(GoSide.White);
                return;
            }
            if (Core.Phase != GoPhase.Playing || Core.Turn != GoSide.White)
            {
                _computerAt = _clock.Elapsed.TotalSeconds + .35;
                return;
            }
#if UNITY_EDITOR
            long started = Stopwatch.GetTimestamp();
#endif
            bool prepared = _thinkingBoard != null;
#if UNITY_EDITOR
            LastSearchNeededTail = !prepared || !_thinkingDone;
#endif
            if (prepared)
            {
                // 到期仍需得出准确的第一名。不得把未完成的局面拿去预告或多等一帧。
                _thinkingBoard = null;
                int count = _tacticalSearch.FinishSlices(_computerHints, out _);
                QueueRankedMove(count);
            }
            else
            {
                QueueBestComputerMove();
            }
#if UNITY_EDITOR
            NoteSearch(started, !prepared);
#endif
        }

        /// <summary>只推进当前帧被允许的小块，首次等待不足时保留原平台的即时搜索。</summary>
        private void ThinkAhead()
        {
#if UNITY_EDITOR || (UNITY_ANDROID && UNITY_5_3_OR_NEWER && (DEVELOPMENT_BUILD || REV_AUTOMATION))
            if (AndroidTacticalTrial != null)
            {
                return;
            }
#endif
#if UNITY_EDITOR
            if (ReferenceSearchForCheck)
            {
                return;
            }
#endif
            bool first = _thinkingBoard == null;
            if (!first && _thinkingDone)
            {
                return;
            }
            var scheduler = Revolution.RevFrameScheduler.Shared;
#if UNITY_EDITOR
            long started = Stopwatch.GetTimestamp();
            int previous = scheduler.Steps;
#endif
            double remaining = _computerAt - _clock.Elapsed.TotalSeconds;
            if (first && remaining < .05)
            {
                // 来不及建立完整草稿时保留平台原有的即时搜索。
                return;
            }
            if (!first)
            {
                _tacticalSearch.AdaptWidth(_computerCost.ExpectedMs);
            }
            // 在原定等待期末提高一次申请的步数。未领取的时间不会转成延长等待或提前落子。
            bool urgent = remaining < .12;
            double slice = scheduler.LimitMs > 1 ? (urgent ? 1.5 : 1) : .75;
            _thinkingDone = scheduler.RunPredicted(UnityEngine.Time.frameCount, this, urgent ? 48 : 24, slice, _computerCost);
#if UNITY_EDITOR
            if (scheduler.Steps != previous)
            {
                NoteSearch(started, first);
            }
#endif
        }

#if UNITY_EDITOR
        /// <summary>累计同一手的各次计算，允许直接比较整手总耗时与单帧尖峰。</summary>
        private void NoteSearch(long started, bool first)
        {
            long ticks = Stopwatch.GetTimestamp() - started;
            SearchTotalTicks = (first ? 0 : SearchTotalTicks) + ticks;
            SearchPeakTicks = first ? ticks : System.Math.Max(SearchPeakTicks, ticks);
            SearchSlices = first ? 1 : SearchSlices + 1;
        }
#endif

        /// <summary>本局共用搜索工作区。等待全部候选分数后才交给预告或提示，实盘提交仍走原入口。</summary>
        private int RankComputerMoves(GoHint[] destination, out GoHint bait)
        {
            // 诱敌或云端回退共用试盘，先使未提交的预计算失效。
            _thinkingBoard = null;
#if UNITY_EDITOR || (UNITY_ANDROID && UNITY_5_3_OR_NEWER && (DEVELOPMENT_BUILD || REV_AUTOMATION))
            if (AndroidTacticalTrial is { } trial)
            {
                int limit = trial.Limit(trial.RequestedGroups);
                _tacticalSearch ??= new GoTacticalSearch(Core, maxPartitions: 4);
                long start = Stopwatch.GetTimestamp();
                int count = _tacticalSearch.Rank(Core, destination, out bait, partitionLimit: limit);
                AndroidTacticalSearchMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                return count;
            }
#endif
            if (_advice.ReadRank(Core, destination, out int prepared, out bait))
            {
                PreparedRankUses++;
                return prepared;
            }
            _tacticalSearch ??= new GoTacticalSearch(Core);
            return _tacticalSearch.Rank(Core, destination, out bait);
        }

        /// <summary>返回对战会话的电脑棋手是否需要虚手结果。</summary>
        private bool ComputerShouldPass()
        {
            if (Core.ConsecutivePasses == 0)
            {
                return false;
            }
            Core.Analyze(_computerAnalysis);
            return _computerAnalysis.Score.Winner == GoSide.White;
        }

        /// <summary>返回对战会话的队列最优电脑棋手移动结果。</summary>
        private void QueueBestComputerMove()
        {
            QueueRankedMove(ComputerShouldPass() ? 0 : RankComputerMoves(_computerHints, out _));
        }

        /// <summary>两条路径共享停手和预告，最终的落子、提子和超时仍沿 SubmitActor 校验。</summary>
        private void QueueRankedMove(int count)
        {
            if (count == 0)
            {
                ApplyComputer(GoAction.Pass, -1, -1);
                return;
            }
            QueueComputerPlacement(_computerHints[0].X, _computerHints[0].Y);
        }

        /// <summary>标记只在发起时的棋面有效。换局、认输或超时后自然失效，表现无法写进下一盘棋。</summary>
        private void QueueComputerPlacement(int x, int y)
        {
            _previewSide = Core.Turn;
            _previewPosition = Core;
            _previewPoint = y * GoCore.BoardSize + x;
            _previewDue = _clock.Elapsed.TotalSeconds + PreviewSeconds;
            Revision++;
        }

        /// <summary>轮询电脑棋手站位。</summary>
        private void PollComputerPlacement()
        {
            int point = ComputerPreviewPoint;
            if (point < 0 || !CanAct || _clock.Elapsed.TotalSeconds < _previewDue)
            {
                return;
            }
            _previewPosition = null;
            _previewPoint = -1;
            ApplyComputer(GoAction.Play, point % GoCore.BoardSize, point / GoCore.BoardSize, _previewSide);
        }

        /// <summary>应用电脑棋手。</summary>
        private void ApplyComputer(GoAction action, int x, int y, GoSide side = GoSide.White)
        {
            int placementCount = Core.PlacementCount;
            if (SubmitActor(action, side, x, y))
            {
                if (Core.PlacementCount != placementCount)
                {
                    _landingPosition = Core;
                    _landingPoint = y * GoCore.BoardSize + x;
                    _landedAt = _clock.Elapsed.TotalSeconds;
                }
                if (Core.Phase == GoPhase.Playing)
                {
                    SpeakAgent(action == GoAction.Play ? "OpponentPlay" : "OpponentPass", x, y);
                }
            }
            else if (ModelMatch)
            {
                PauseModels(true);
                AgentStatus = "模型落子被拒绝，已暂停";
            }
            _computerAt = _clock.Elapsed.TotalSeconds + .35;
        }

#if UNITY_EDITOR || (UNITY_ANDROID && UNITY_5_3_OR_NEWER && (DEVELOPMENT_BUILD || REV_AUTOMATION))
        /// <summary>隔离调试入口为本局指定组数。零归还试验资源，后续搜索恢复平台默认。</summary>
        internal void SetAndroidTacticalGroups(int groups)
        {
            if (groups == 0)
            {
                ClearAndroidTacticalTrial();
                return;
            }
            if (AndroidTacticalTrial == null)
            {
                _thinkingBoard = null;
                _tacticalSearch = null;
                AndroidTacticalTrial = new PvpAndroidTacticalTrial();
            }
            AndroidTacticalTrial.RequestedGroups = groups;
            AndroidTacticalTrial.Refresh(beforeSearch: true);
        }

        /// <summary>退场、重开或撤销试验时释放工作区、热状态和上次计时。</summary>
        private void ClearAndroidTacticalTrial()
        {
            if (AndroidTacticalTrial != null)
            {
                AndroidTacticalTrial.Dispose();
                AndroidTacticalTrial = null;
                _thinkingBoard = null;
                _tacticalSearch = null;
            }
            AndroidTacticalSearchMs = 0;
        }
#endif

        /// <summary>建议和云端短名单要完整排序，不能与只求第一名的白方搜索共享中间分数。</summary>
        private sealed class AdviceDraft : Revolution.IRevFrameWork
        {
            /// <summary>来源按引用、手号、阶段及行棋方四项核验。</summary>
            private GoCore Source;
            /// <summary>复制前记下的历史序号。</summary>
            private int _sequence;
            /// <summary>当前服务的棋手。</summary>
            private GoSide _side;
            /// <summary>扩张时使用独立棋盘，普通行棋使用搜索器自带副本。</summary>
            private GoCore _expansion;
            /// <summary>同一局内复用完整搜索工作区。</summary>
            private GoTacticalSearch _search;
            /// <summary>下一枚锚点，严格沿原枚举顺序。</summary>
            private int _point;
            /// <summary>迄今最优分数。</summary>
            private int _best;
            /// <summary>当前最优锚点和方向，完整后才能发布。</summary>
            private int _anchor;
            /// <summary>同分保留最早试算的方向。</summary>
            private int _corner;
            /// <summary>是否已经完成本手。</summary>
            internal bool Done;
            /// <summary>单块成本随同类试算复用。</summary>
            internal readonly Revolution.RevSliceCost Cost = new Revolution.RevSliceCost();

            /// <summary>检查同一实盘原地推进以及换盘，避免把上一手的合法点交给新棋手。</summary>
            internal bool Matches(GoCore core)
            {
                return Source != null && ReferenceEquals(Source, core) && core.Sequence == _sequence && core.Turn == _side &&
                    (_point < 0 || core.Phase == (_expansion != null ? GoPhase.Expanding : GoPhase.Playing));
            }

            /// <summary>切换棋盘时重启，不消费提示周期、棋钟或随机数。</summary>
            internal void Begin(GoCore core)
            {
                Source = core;
                _sequence = core.Sequence;
                _side = core.Turn;
                Done = false;
                _point = -1;
                _expansion = null;
            }

            /// <summary>提示沿用独立预测。扩张按锚点评分，无需调整普通交叉点的块宽。</summary>
            internal void AdaptWidth()
            {
                if (_point >= 0 && _expansion == null)
                {
                    _search.AdaptWidth(Cost.ExpectedMs);
                }
            }

            /// <summary>首次领取只复制，之后每块试算一个锚点的四个方向或至多八个普通搜索点。</summary>
            public bool Step()
            {
                if (_point < 0)
                {
                    _point = 0;
                    if (Source.Phase == GoPhase.Expanding)
                    {
                        _expansion = Source.Clone();
                        _anchor = _corner = -1;
                        _best = int.MinValue;
                    }
                    else
                    {
                        _search ??= new GoTacticalSearch(Source, maxPartitions: 1);
                        _search.BeginSlices(Source, firstOnly: false);
                    }
                    return false;
                }
                if (_expansion == null)
                {
                    Done = _search.Step();
                }
                else
                {
                    _expansion.RankAnchor(_side, _point++, ref _best, ref _anchor, ref _corner, true);
                    Done = _point == GoCore.PointCount;
                }
                return Done;
            }

            /// <summary>按原期限补完完整排名，没有启动时仍用原同步算法。</summary>
            internal bool ReadRank(GoCore core, GoHint[] destination, out int count, out GoHint bait)
            {
                count = 0;
                bait = default;
                if (_point < 0 || _expansion != null || !Matches(core) || core.Phase != GoPhase.Playing)
                {
                    return false;
                }
                count = _search.FinishSlices(destination, out bait);
                Done = true;
                return true;
            }

            /// <summary>扩张时只补未试算的尾部，非法扩张仍返回跳过。</summary>
            internal bool Choose(GoCore core, GoSide side, out int anchor, out int corner)
            {
                if (_expansion == null || !Matches(core) || side != _side)
                {
                    return core.TryChooseExpansion(side, out anchor, out corner);
                }
                while (!Done)
                {
                    Step();
                }
                anchor = _anchor;
                corner = _corner;
                return anchor >= 0;
            }
        }

        /// <summary>仅在人机需要诱饵或扩张建议时推进。</summary>
        private AdviceDraft _advice = new AdviceDraft();
        /// <summary>已实际采用的完整排名数。</summary>
        internal int PreparedRankUses { get; private set; }

        /// <summary>本帧网络、棋钟及正式请求先行。没有等待窗口时绝不多等一帧。</summary>
        private void PrepareAdvice()
        {
            if (Core == null || _awaiting || _leaving || _disposed || ComputerPreviewPoint >= 0 || DuelId.Length != 0)
            {
                return;
            }
#if UNITY_EDITOR
            if (ReferenceSearchForCheck)
            {
                return;
            }
#endif
            bool expansion = Core.Phase == GoPhase.Expanding && (IsComputerGame || HintPending);
            bool bait = !AgentSettings.Ready && IsComputerGame && IsHintTurn() && Config.localBaitEvery > 0 &&
                !ReferenceEquals(_baitBoard, Core) && (_advisedTurns + 1) % Config.localBaitEvery == 0;
            if (!expansion && (Core.Phase != GoPhase.Playing || !bait))
            {
                return;
            }
            if (!_advice.Matches(Core))
            {
                _advice.Begin(Core);
            }
            if (!_advice.Done)
            {
                _advice.AdaptWidth();
                Revolution.RevFrameScheduler.Shared.RunPredicted(UnityEngine.Time.frameCount, _advice, 12, .35, _advice.Cost);
            }
        }

        /// <summary>释放上一局的预告、落子表现和战术搜索工作区及试验状态。</summary>
        private void ResetComputerPresentation()
        {
            _advice = new AdviceDraft();
            _computerCost = new Revolution.RevSliceCost();
#if UNITY_EDITOR
            LastSearchNeededTail = false;
#endif
            PreparedRankUses = 0;
            _previewPosition = _landingPosition = null;
            _previewPoint = _landingPoint = -1;
            _thinkingBoard = null;
            _tacticalSearch = null;
#if UNITY_EDITOR || (UNITY_ANDROID && UNITY_5_3_OR_NEWER && (DEVELOPMENT_BUILD || REV_AUTOMATION))
            ClearAndroidTacticalTrial();
#endif
        }
    }
}
