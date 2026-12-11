using System;

namespace RevGame.Pvp
{
    /// <summary>当前围棋对局服务持有扩张点选与动效回执。</summary>
    public sealed partial class PvpService
    {
        /// <summary>棋盘融合动画的秒数，也用于判断已经过时的表现回执。</summary>
        internal const float ExpansionAnimationSeconds = .72f;

        /// <summary>单席最后一次已提交扩张的表现快照，由棋盘视图按动画编号播放。</summary>
        internal struct ExpansionEffect
        {
            /// <summary>本次扩张的动画编号。重复练习同一手也生成新编号，零表示没有动画。</summary>
            public int Id;
            /// <summary>扩张底角、锚点和参与合并或吞噬的原棋格。</summary>
            public GoExpansion Shape;
            /// <summary>对局单调时钟上的确认秒数，网络重复回执不会更新。</summary>
            public double CommittedAt;
            /// <summary>读出快照时归一化的动画进度，避免视图重建后从头播放。</summary>
            public float Progress;
        }

        /// <summary>黑白各留最近一次表现，连续回包时双方仍可同时完成短动画。</summary>
        private readonly ExpansionEffect[] _expansionEffects = new ExpansionEffect[2];
        /// <summary>服务内递增的动画编号，练习重置棋谱后继续递增。</summary>
        private int _nextExpansionEffectId;
        /// <summary>是否存在候选按同一局面缓存，避免每帧重算合法方向。</summary>
        private GoCore _expansionChoiceCore;
        /// <summary>缓存局面中当前棋手是否能实际扩张。</summary>
        private bool _expansionHasChoice;
        /// <summary>当前锚点可选的四个角，以低四位分别标记。</summary>
        internal int ExpansionCornerMask { get; private set; }
        /// <summary>已经发起过扩张建议的棋面，避免一手内重复自动请求。</summary>
        private GoCore _expansionAdviceAttempt;
        /// <summary>本手经规则验证的建议范围，仅供棋盘和鸦鸦显示。</summary>
        private GoExpansion? _expansionHint;

        /// <summary>同步正常时返回当前建议。短暂心跳不撤下高光，提交待确认、换手或断线时隐藏。</summary>
        internal GoExpansion? ExpansionHint
        {
            get
            {
                if (!_expansionHint.HasValue || Core?.Phase != GoPhase.Expanding || _awaiting || AgentControlsHumanSeat || !IsHumanTurn())
                {
                    return null;
                }
                string block = RoomBlockReason();
                return block.Length == 0 || block == "request_pending" ? _expansionHint : null;
            }
        }

        /// <summary>从锚点在四格里的位置反推生长方向，供鸦鸦台词直接填入。</summary>
        internal string ExpansionHintDirection => ExpansionHint is GoExpansion hint ? (hint.Anchor - hint.Origin) switch
        {
            0 => "右上",
            1 => "左上",
            GoCore.BoardSize => "右下",
            _ => "左下"
        } : "";

        /// <summary>每次提交或重放后清除方向缓存，换局时同时释放上一局的动效快照。</summary>
        private void ClearExpansionSelection()
        {
            ExpansionCornerMask = 0;
            _expansionChoiceCore = null;
            _expansionAdviceAttempt = null;
        }

        /// <summary>全量同步或换局只展示当前棋面，不能把旧局面的动效补播到新局。</summary>
        private void ResetExpansionPresentation()
        {
            ClearExpansionSelection();
            Array.Clear(_expansionEffects, 0, _expansionEffects.Length);
        }

        /// <summary>返回指定席最近的表现。本局复盘和已经被提的大棋只显示规则快照。</summary>
        internal ExpansionEffect GetExpansionEffect(GoSide side)
        {
            ExpansionEffect effect = _expansionEffects[(int)side - 1];
            double age = _clock.Elapsed.TotalSeconds - effect.CommittedAt;
            if (effect.Id == 0 || ReplayStep >= 0 || age >= ExpansionAnimationSeconds ||
                DisplayCore?.LargeStoneOriginAt(effect.Shape.Origin) != effect.Shape.Origin)
            {
                return default;
            }
            effect.Progress = (float)(age / ExpansionAnimationSeconds);
            return effect;
        }

        /// <summary>用提交前的棋面获取吞噬和融合快照。只有通过同步校验的实际操作进入表现。</summary>
        private void RecordExpansionEffect(PvpMove move)
        {
            if ((GoAction)move.kind == GoAction.Expand &&
                Core.TryPreviewExpansion((GoSide)move.side, move.x, move.y, out GoExpansion shape, out _))
            {
                RecordExpansionEffect((GoSide)move.side, shape);
            }
        }

        /// <summary>将正式对局或练习盘的已确认扩张交给同一段棋盘动画。</summary>
        private void RecordExpansionEffect(GoSide side, GoExpansion shape)
        {
            _expansionEffects[(int)side - 1] = new ExpansionEffect
                { Id = ++_nextExpansionEffectId, Shape = shape, CommittedAt = _clock.Elapsed.TotalSeconds };
        }

        /// <summary>点己棋列出合法范围，再点区域内的任意棋格提交。命中重叠格时以点中的色块为准。</summary>
        private void SelectExpansionPoint(int point, float offsetX, float offsetY)
        {
            GoSide side = Core.Turn;
            int corner = GoCore.PickExpansionCorner(SelectedPoint, ExpansionCornerMask, point, offsetX, offsetY);
            if (corner >= 0)
            {
                if (!Submit(GoAction.Expand, SelectedPoint, corner))
                {
                    PublishRejectedBoardPoint();
                }
                return;
            }

            if (Core.GetStone(point) != side || Core.LargeStoneOriginAt(point) >= 0)
            {
                Status = "请选择己方普通棋，或点彩色区域确认扩张";
                PublishRejectedBoardPoint();
                return;
            }

            SelectedPoint = point;
            ExpansionCornerMask = Core.GetExpansionCornerMask(side, point);
            PreviewText = ExpansionCornerMask != 0 ? "点彩色区域确认扩张" : "这颗棋没有合法扩张方向";
            NotifyBoard(PreviewText);
            Revision++;
        }

        /// <summary>无合法方向时跳过。支持自动分析的对局在授权后可每手请求一次扩张建议，提交仍归当前棋手。</summary>
        private void PollExpansion()
        {
            if (Core?.Phase != GoPhase.Expanding || !CanAct ||
                (Mode != PvpConnectionMode.Local && Core.Turn != MySide))
            {
                return;
            }

            if (!ReferenceEquals(_expansionChoiceCore, Core))
            {
                _expansionChoiceCore = Core;
                _expansionHasChoice = Core.HasLegalExpansion(Core.Turn);
            }
            if (!_expansionHasChoice)
            {
                SubmitActor(GoAction.SkipExpansion, Core.Turn);
                return;
            }
            if (AnalysisMode && HintsVisible && AgentSettings.Ready && !ReferenceEquals(_expansionAdviceAttempt, Core) &&
                _clock.Elapsed.TotalSeconds >= _cooldownUntil && _clock.Elapsed.TotalSeconds - _turnStarted >= AnalysisQuietSeconds)
            {
                RequestHint();
            }
        }

        /// <summary>复核云端或本地选择，把锚点、方向和覆盖范围作为只读建议发布。</summary>
        private bool TryPublishExpansionHint(int anchor, int corner, string source)
        {
            if (!Core.TryPreviewExpansion(Core.Turn, anchor, corner, out GoExpansion hint, out _))
            {
                return false;
            }
            _expansionHint = hint;
            PublishHint(source, 0);
            HintsVisible = true;
            return true;
        }

        /// <summary>本地电脑和云端失败回退共用合法选择，仍沿正常命令入口提交。</summary>
        private void ApplyBestExpansion(GoSide side)
        {
            if (Core.TryChooseExpansion(side, out int anchor, out int corner))
            {
                SubmitActor(GoAction.Expand, side, anchor, corner);
            }
            else
            {
                SubmitActor(GoAction.SkipExpansion, side);
            }
        }
    }
}
