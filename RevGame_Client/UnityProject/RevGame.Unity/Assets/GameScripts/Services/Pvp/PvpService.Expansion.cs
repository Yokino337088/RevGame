using System;

namespace RevGame.Pvp
{
    /// <summary>扩张点选、独立计时和动效回执均归当前围棋对局服务持有。</summary>
    public sealed partial class PvpService
    {
        /// <summary>棋盘融合动画的秒数，也用于判断已经过时的表现回执。</summary>
        internal const float ExpansionAnimationSeconds = .72f;

        /// <summary>单席最后一次已提交扩张的表现快照，由棋盘视图按序号播放。</summary>
        internal struct ExpansionEffect
        {
            /// <summary>实际接受的棋谱序号，零表示本席还没有扩张。</summary>
            public int Sequence;
            /// <summary>扩张底角、锚点和参与合并或吞噬的原棋格。</summary>
            public GoExpansion Shape;
            /// <summary>对局单调时钟上的确认秒数，网络重复回执不会更新。</summary>
            public double CommittedAt;
            /// <summary>读出快照时归一化的动画进度，避免视图重建后从头播放。</summary>
            public float Progress;
        }

        /// <summary>黑白各留最近一次表现，连续回包时双方仍可同时完成短动画。</summary>
        private readonly ExpansionEffect[] _expansionEffects = new ExpansionEffect[2];
        /// <summary>是否存在候选按同一局面缓存，避免每帧重算合法方向。</summary>
        private GoCore _expansionChoiceCore;
        /// <summary>缓存局面中当前棋手是否能实际扩张。</summary>
        private bool _expansionHasChoice;
        /// <summary>当前锚点可选的四个角，以低四位分别标记。</summary>
        internal int ExpansionCornerMask { get; private set; }
        /// <summary>已预览的方向，从左下按行编号。-1 表示尚未确认方向。</summary>
        internal int SelectedExpansionCorner { get; private set; } = -1;

        /// <summary>扩张独立倒计时，仅扩张阶段显示，普通棋钟保持上一手结余。</summary>
        internal int ExpansionSecondsLeft => Core?.Phase == GoPhase.Expanding
            ? (int)Math.Ceiling(Math.Max(0, GoCore.ExpansionTimeMs / 1000.0 - (_clock.Elapsed.TotalSeconds - _turnStarted))) : 0;

        /// <summary>每次提交或重放后清除方向缓存，换局时同时释放上一局的动效快照。</summary>
        private void ClearExpansionSelection()
        {
            SelectedExpansionCorner = -1;
            ExpansionCornerMask = 0;
            _expansionChoiceCore = null;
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
            if (effect.Sequence == 0 || ReplayStep >= 0 || age >= ExpansionAnimationSeconds ||
                Core?.LargeStoneOriginAt(effect.Shape.Origin) != effect.Shape.Origin)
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
                _expansionEffects[move.side - 1] = new ExpansionEffect
                    { Sequence = move.sequence, Shape = shape, CommittedAt = _clock.Elapsed.TotalSeconds };
            }
        }

        /// <summary>先选一颗己棋，再点预览方块的对角两次完成确认。真实提交仍会校验棋规。</summary>
        private void SelectExpansionPoint(int point)
        {
            GoSide side = Core.Turn;
            if (TryGetOppositeCorner(SelectedPoint, point, out int corner) &&
                (ExpansionCornerMask & (1 << corner)) != 0)
            {
                if (SelectedExpansionCorner == corner)
                {
                    if (!Submit(GoAction.Expand, SelectedPoint, corner))
                    {
                        PublishRejectedBoardPoint();
                    }
                    return;
                }

                SelectedExpansionCorner = corner;
                Core.TryPreviewExpansion(side, SelectedPoint, corner, out GoExpansion preview, out _);
                PreviewText = "可吞 " + preview.SwallowedCount + " 子 · 再点同一格确认";
                NotifyBoard(PreviewText);
                Revision++;
                return;
            }

            if (Core.GetStone(point) != side || Core.LargeStoneOriginAt(point) >= 0)
            {
                Status = "请先选择己方普通棋，或点亮格预览扩张方向";
                PublishRejectedBoardPoint();
                return;
            }

            SelectedPoint = point;
            SelectedExpansionCorner = -1;
            ExpansionCornerMask = 0;
            for (int i = 0; i < 4; i++)
            {
                if (Core.TryPreviewExpansion(side, point, i, out _, out _))
                {
                    ExpansionCornerMask |= 1 << i;
                }
            }
            PreviewText = ExpansionCornerMask != 0 ? "点亮格预览 2×2 范围" : "这颗棋没有合法扩张方向";
            NotifyBoard(PreviewText);
            Revision++;
        }

        /// <summary>从点击的对角格求锚点位置。只有横纵各相差一格才代表一个 2×2 方向。</summary>
        private static bool TryGetOppositeCorner(int anchor, int point, out int corner)
        {
            int dx = point % GoCore.BoardSize - anchor % GoCore.BoardSize;
            int dy = point / GoCore.BoardSize - anchor / GoCore.BoardSize;
            corner = (dx < 0 ? 1 : 0) + (dy < 0 ? 2 : 0);
            return anchor >= 0 && Math.Abs(dx) == 1 && Math.Abs(dy) == 1;
        }

        /// <summary>没有合法方向即自动跳过，或在本方独立计时耗尽时提交跳过动作。</summary>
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
            if (!_expansionHasChoice || ExpansionSecondsLeft == 0)
            {
                SubmitActor(GoAction.SkipExpansion, Core.Turn);
            }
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
