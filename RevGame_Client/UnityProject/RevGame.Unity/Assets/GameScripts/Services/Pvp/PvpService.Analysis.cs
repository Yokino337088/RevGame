using System;
using RevGame.Pvp.Agent;

namespace RevGame.Pvp
{
    /// <summary>本部分集中实现对战服务中的分析相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class PvpService
    {
        // 独立于落子和手动建议。低频、单请求，避免快棋或云端异常反复消耗额度。
        private const double AnalysisQuietSeconds = .45;
        /// <summary>分析下限间隔的统一取值，在对战会话内复用。</summary>
        private const double AnalysisMinInterval = 5;
        /// <summary>分析失败间隔的统一取值，在对战会话内复用。</summary>
        private const double AnalysisFailureInterval = 30;
        /// <summary>分析截止时间的统一取值，在对战会话内复用。</summary>
        private const double AnalysisDeadline = 12;
        /// <summary>保存分析请求，供对战会话读取。</summary>
        private IGoAgentRequest _analysisRequest;
        /// <summary>保存分析位置，供对战会话读取。</summary>
        private GoAgentPosition _analysisPosition;
        /// <summary>保存分析尝试，供对战会话读取；保存分析棋盘，供对战会话读取。</summary>
        private GoCore _analysisAttempt, _analysisBoard;
        /// <summary>保存分析已开始，供对战会话读取；保存分析下一个，供对战会话读取。</summary>
        private double _analysisStarted, _analysisNext;
        /// <summary>保存分析请求工厂，供对战会话读取。</summary>
        internal Func<PvpAgentSettings, GoAgentPosition, IGoAgentRequest> AnalysisRequestFactory = DeepSeekGoRequest.StartAnalysis;
        /// <summary>读取当前位置分析，由所属对象在状态变化时更新。</summary>
        internal GoPositionAnalysis PositionAnalysis { get; private set; }
        /// <summary>对战会话读取的分析新鲜度，由当前实例提供。</summary>
        internal bool AnalysisFresh => PositionAnalysis != null && ReferenceEquals(Core, _analysisBoard) && CanShowAnalysis && !_awaiting;
        /// <summary>同一盘面优先显示玩家主动请求的建议；胜率条仍可使用自动分析。</summary>
        internal bool ShowAnalysisAdvice => AnalysisFresh && HintSource.Length == 0;
        /// <summary>只公开当前显示的自动落点。停一手、断线、终局和过期回复均没有格子可画。</summary>
        internal int AnalysisPoint
        {
            get
            {
                GoAgentAction suggestion = ShowAnalysisAdvice ? PositionAnalysis.Suggestion : null;
                return suggestion?.Kind == GoAction.Play ? suggestion.Y * GoCore.BoardSize + suggestion.X : -1;
            }
        }
        /// <summary>对战会话读取的分析待处理，由当前实例提供。</summary>
        internal bool AnalysisPending => _analysisRequest != null;
        /// <summary>读取当前分析失败，由所属对象在状态变化时更新。</summary>
        internal string AnalysisFailure { get; private set; } = "";
        /// <summary>对战会话读取的分析模式，由当前实例提供。</summary>
        internal bool AnalysisMode => Mode != PvpConnectionMode.Local || IsComputerGame;
        /// <summary>判断当前条件是否允许显示分析。</summary>
        private bool CanShowAnalysis => AnalysisMode && Core?.Phase == GoPhase.Playing && DuelId.Length == 0 &&
            !_leaving && ReplayStep < 0 && (Mode == PvpConnectionMode.Local || Connected && !_needsServerSync && _syncMoves == null);

        /// <summary>仅分析轮到自己的已同步棋面；请求结果始终只读，永远不进 SubmitActor。</summary>
        private void PollAnalysis()
        {
            if (!CanShowAnalysis || !AgentSettings.Ready || AgentControlsHumanSeat || AnalysisRequestFactory == null)
            {
                if (_analysisRequest != null || PositionAnalysis != null)
                {
                    ClearAnalysis();
                }
                return;
            }

            if (_analysisRequest != null && (!ReferenceEquals(_analysisAttempt, Core) || _awaiting))
            {
                ReleaseAnalysisRequest();
            }
            double now = _clock.Elapsed.TotalSeconds;
            try
            {
                if (_analysisRequest == null)
                {
                    if (Core.Turn != MySide || _awaiting || HintPending || ReferenceEquals(_analysisAttempt, Core) ||
                        now < _analysisNext || now - _turnStarted < AnalysisQuietSeconds)
                    {
                        return;
                    }

                    _analysisAttempt = Core;
                    _analysisStarted = now;
                    _analysisNext = now + AnalysisMinInterval;
                    _analysisPosition = GoAgentPosition.Create(Core, MySide, analysis: true);
                    _analysisRequest = AnalysisRequestFactory(AgentSettings, _analysisPosition);
                }
                if (!_analysisRequest.IsDone)
                {
                    if (now - _analysisStarted >= AnalysisDeadline)
                    {
                        throw new GoAgentRequestException("局势分析超时");
                    }
                    return;
                }
                if (!_analysisPosition.Matches(Core) || !GoPositionAnalysis.TryRead(_analysisRequest.ReadContent(), _analysisPosition, out GoPositionAnalysis result))
                {
                    throw new GoAgentRequestException("局势分析响应无效");
                }

                _analysisBoard = Core;
                // 胜率仍描述当前棋局。仅人机模式可以更换推荐点；不修改云端原报告或实盘。
                PositionAnalysis = TryGetYayaBait(out GoHint bait) ? result.WithBait(bait) : result;
                AnalysisFailure = "";
                ReleaseAnalysisRequest();
            }
            catch (Exception error)
            {
                // 只记录本地分类，不回传模型响应、请求正文或 Key。
                AnalysisFailure = error is GoAgentRequestException ? error.Message : "局势分析请求失败";
                PositionAnalysis = null;
                _analysisBoard = null;
                _analysisNext = now + AnalysisFailureInterval;
                ReleaseAnalysisRequest();
            }
        }

        /// <summary>归还分析请求。</summary>
        private void ReleaseAnalysisRequest()
        {
            _analysisRequest?.Dispose();
            _analysisRequest = null;
            _analysisPosition = null;
        }

        /// <summary>清理分析。</summary>
        private void ClearAnalysis()
        {
            ReleaseAnalysisRequest();
            _analysisBoard = _analysisAttempt = null;
            PositionAnalysis = null;
            AnalysisFailure = "";
            _analysisNext = 0;
        }
    }
}
