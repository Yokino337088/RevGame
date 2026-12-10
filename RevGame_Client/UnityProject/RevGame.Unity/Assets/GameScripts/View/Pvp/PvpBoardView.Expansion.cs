using DG.Tweening;
using UnityEngine;

namespace RevGame.Pvp
{
    /// <summary>用同一棋盘面片画扩张预览、方形大棋和短促的流体融合。</summary>
    public sealed partial class PvpBoardView
    {
        /// <summary>分别保存黑白两席的左下坐标、锚点格号和动画进度。进度 -1 表示已经结束。</summary>
        private readonly Vector4[] _expansionMotion = new Vector4[2];
        /// <summary>动画前四格的棋色。与棋盘着色器使用相同的左下起逐行角编号。</summary>
        private readonly Vector4[] _expansionOldColors = new Vector4[2];
        /// <summary>每席已经播放的正式操作序号。重复网络回执或界面刷新不会重播。</summary>
        private readonly int[] _expansionSequence = new int[2];
        /// <summary>每席最多持有一段短动画。对象池归还前成对停止。</summary>
        private readonly Tween[] _expansionTweens = new Tween[2];
        /// <summary>棋盘材质的扩张进度及位置数组。</summary>
        private static readonly int ExpansionMotionId = Shader.PropertyToID("_ExpansionMotion");
        /// <summary>棋盘材质的扩张前棋色数组。</summary>
        private static readonly int ExpansionOldColorsId = Shader.PropertyToID("_ExpansionOldColors");
        /// <summary>四个候选对角格，负数表示该方向不可选。</summary>
        private static readonly int ExpansionCornersId = Shader.PropertyToID("_ExpansionCorners");
        /// <summary>当前预览的左下格和锚点格号。</summary>
        private static readonly int ExpansionPreviewId = Shader.PropertyToID("_ExpansionPreview");

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>实际绑定了带扩张属性的棋盘材质，供真资源包与画面检查核对。</summary>
        internal bool ExpansionShaderReady => ShaderReady && boardRenderer.sharedMaterial.HasProperty(ExpansionPreviewId);

        /// <summary>只读返回棋盘上实际送给着色器的进度，供关键帧和离场测试验证。</summary>
        internal float ExpansionProgress(GoSide side)
        {
            return _expansionMotion[(int)side - 1].w;
        }
#endif

        /// <summary>把四个合法方向和当前预览一次上传。候选由服务核对，着色器只读交付的格号。</summary>
        private void BindExpansionPreview(PvpService service, GoCore core)
        {
            var corners = new Vector4(-1, -1, -1, -1);
            var preview = new Vector4(-1, -1, 0, 0);
            if (core?.Phase == GoPhase.Expanding && service.ReplayStep < 0 && service.SelectedPoint >= 0)
            {
                int anchor = service.SelectedPoint;
                preview.y = anchor;
                for (int corner = 0; corner < 4; corner++)
                {
                    if ((service.ExpansionCornerMask & (1 << corner)) == 0 ||
                        !GoCore.TryGetExpansionOrigin(anchor, corner, out int origin))
                    {
                        continue;
                    }

                    corners[corner] = GoCore.ExpansionPoint(origin, 3 - corner);
                    if (service.SelectedExpansionCorner == corner)
                    {
                        preview.x = origin;
                    }
                }
            }
            _boardBlock.SetVector(ExpansionCornersId, corners);
            _boardBlock.SetVector(ExpansionPreviewId, preview);
        }

        /// <summary>接收已同步的扩张快照。每席各占一组常量，只有活动短动画需要修改进度。</summary>
        private void TickExpansionMotion(PvpService service)
        {
            for (int slot = 0; slot < 2; slot++)
            {
                var side = (GoSide)(slot + 1);
                PvpService.ExpansionEffect effect = service.GetExpansionEffect(side);
                if (effect.Sequence == 0)
                {
                    if (_expansionTweens[slot] != null)
                    {
                        StopExpansionMotion(slot);
                    }
                    _expansionSequence[slot] = 0;
                    continue;
                }

                if (effect.Sequence != _expansionSequence[slot])
                {
                    BeginExpansionMotion(slot, side, effect);
                }
            }

            _boardBlock.SetVectorArray(ExpansionMotionId, _expansionMotion);
            _boardBlock.SetVectorArray(ExpansionOldColorsId, _expansionOldColors);
        }

        /// <summary>从旧棋格长大并合拢，逐帧只修改进度。吞噬的普通棋颜色也来自同一份规则回执。</summary>
        private void BeginExpansionMotion(int slot, GoSide side, PvpService.ExpansionEffect effect)
        {
            StopExpansionMotion(slot);
            _expansionSequence[slot] = effect.Sequence;
            GoExpansion shape = effect.Shape;
            _expansionMotion[slot] = new Vector4(shape.Origin % GoCore.BoardSize, shape.Origin / GoCore.BoardSize, shape.Anchor, effect.Progress);
            for (int corner = 0; corner < 4; corner++)
            {
                int point = GoCore.ExpansionPoint(shape.Origin, corner);
                _expansionOldColors[slot][corner] = point == shape.Anchor || shape.Merged.Contains(point) ? (int)side :
                    shape.Swallowed.Contains(point) ? (int)GoCore.Opponent(side) : 0;
            }

            float remaining = PvpService.ExpansionAnimationSeconds * (1f - effect.Progress);
            _expansionTweens[slot] = DOTween.To(() => _expansionMotion[slot].w, value => _expansionMotion[slot].w = value, 1f, remaining)
                .SetEase(Ease.Linear).SetUpdate(true).OnComplete(() =>
                {
                    _expansionMotion[slot].w = -1;
                    _expansionTweens[slot] = null;
                });
        }

        /// <summary>取消一席的短动画并隐藏旧棋格着色。正常棋盘仍显示最终大棋。</summary>
        private void StopExpansionMotion(int slot)
        {
            _expansionTweens[slot]?.Kill();
            _expansionTweens[slot] = null;
            _expansionMotion[slot].w = -1;
            _expansionOldColors[slot] = Vector4.zero;
        }

        /// <summary>进出对象池时清空两席动画和播放序号，保证旧对局无法污染新棋盘。</summary>
        private void ResetExpansionMotion()
        {
            for (int slot = 0; slot < 2; slot++)
            {
                StopExpansionMotion(slot);
                _expansionSequence[slot] = 0;
            }
        }
    }
}
