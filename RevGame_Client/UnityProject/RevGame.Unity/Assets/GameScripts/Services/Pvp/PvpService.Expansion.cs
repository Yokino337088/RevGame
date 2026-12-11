using System;

namespace RevGame.Pvp
{
    /// <summary>当前围棋对局服务持有扩张点选与动效回执。</summary>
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

        /// <summary>每次提交或重放后清除方向缓存，换局时同时释放上一局的动效快照。</summary>
        private void ClearExpansionSelection()
        {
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

        /// <summary>点己棋列出合法范围，再点区域内的任意棋格提交。命中重叠格时以点中的色块为准。</summary>
        private void SelectExpansionPoint(int point, float offsetX, float offsetY)
        {
            GoSide side = Core.Turn;
            if (TryPickExpansionCorner(point, offsetX, offsetY, out int corner))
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
            ExpansionCornerMask = 0;
            for (int i = 0; i < 4; i++)
            {
                if (Core.TryPreviewExpansion(side, point, i, out _, out _))
                {
                    ExpansionCornerMask |= 1 << i;
                }
            }
            PreviewText = ExpansionCornerMask != 0 ? "点彩色区域确认扩张" : "这颗棋没有合法扩张方向";
            NotifyBoard(PreviewText);
            Revision++;
        }

        /// <summary>与棋盘 Shader 按相同顺序比较覆盖该格的合法区域。以点击点到各区域中心的距离区分共享色块。</summary>
        private bool TryPickExpansionCorner(int point, float offsetX, float offsetY, out int corner)
        {
            corner = -1;
            int x = point % GoCore.BoardSize;
            int y = point / GoCore.BoardSize;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < 4; i++)
            {
                if ((ExpansionCornerMask & (1 << i)) == 0 ||
                    !GoCore.TryGetExpansionOrigin(SelectedPoint, i, out int origin))
                {
                    continue;
                }

                int left = origin % GoCore.BoardSize;
                int bottom = origin / GoCore.BoardSize;
                if (x < left || x > left + 1 || y < bottom || y > bottom + 1)
                {
                    continue;
                }

                float dx = x - left + offsetX - .5f;
                float dy = y - bottom + offsetY - .5f;
                float distance = dx * dx + dy * dy;
                if (distance < nearest)
                {
                    nearest = distance;
                    corner = i;
                }
            }
            return corner >= 0;
        }

        /// <summary>只有当前棋手无任何合法方向时才自动跳过，等待中的合法选择由棋手提交。</summary>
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
