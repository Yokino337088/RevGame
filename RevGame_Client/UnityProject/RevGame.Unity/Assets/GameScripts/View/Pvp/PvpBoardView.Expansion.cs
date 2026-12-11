using DG.Tweening;
using UnityEngine;

namespace RevGame.Pvp
{
    /// <summary>用同一棋盘面片画四色区域、圆形大棋和短促的流体融合。</summary>
    public sealed partial class PvpBoardView
    {
        /// <summary>分别保存黑白两席的左下坐标、锚点格号和动画进度。进度 -1 表示已经结束。</summary>
        private readonly Vector4[] _expansionMotion = new Vector4[2];
        /// <summary>动画前四格的棋色。与棋盘着色器使用相同的左下起逐行角编号。</summary>
        private readonly Vector4[] _expansionOldColors = new Vector4[2];
        /// <summary>每席已播放的动画编号，界面刷新不重播，重新作答可播放新的动画。</summary>
        private readonly int[] _expansionEffectIds = new int[2];
        /// <summary>每席最多持有一段短动画。对象池归还前成对停止。</summary>
        private readonly Tween[] _expansionTweens = new Tween[2];
        /// <summary>棋盘材质的扩张进度及位置数组。</summary>
        private static readonly int ExpansionMotionId = Shader.PropertyToID("_ExpansionMotion");
        /// <summary>棋盘材质的扩张前棋色数组。</summary>
        private static readonly int ExpansionOldColorsId = Shader.PropertyToID("_ExpansionOldColors");
        /// <summary>四个候选区域的左下格号，按锚点的角编号排列，负数表示不可选。</summary>
        private static readonly int ExpansionOriginsId = Shader.PropertyToID("_ExpansionOrigins");
        /// <summary>当前选中的扩张锚点格号，负数表示未选择。</summary>
        private static readonly int ExpansionAnchorId = Shader.PropertyToID("_ExpansionAnchor");
        /// <summary>金色区域的左下格与流金棋子格号，分别写入向量的 x、y。</summary>
        private static readonly int ExpansionAdviceId = Shader.PropertyToID("_ExpansionAdvice");
        /// <summary>当前实际传给棋盘 Shader 的建议位置，负数表示高光已关闭。</summary>
        private Vector4 _visibleExpansionAdvice = new Vector4(-1, -1, 0, 0);

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>实际绑定了带扩张属性的棋盘材质，供真资源包与画面检查核对。</summary>
        internal bool ExpansionShaderReady => ShaderReady && boardRenderer.sharedMaterial.HasProperty(ExpansionOriginsId);
        /// <summary>验收可读到实际上传的高光锚点，隐藏或退场时返回 -1。</summary>
        internal int VisibleExpansionAdviceAnchor => isActiveAndEnabled ? (int)_visibleExpansionAdvice.y : -1;
        /// <summary>验收可读到实际上传的金色区域左下格，隐藏或退场时返回 -1。</summary>
        internal int VisibleExpansionAdviceOrigin => isActiveAndEnabled ? (int)_visibleExpansionAdvice.x : -1;

        /// <summary>只读返回棋盘上实际送给着色器的进度，供关键帧和离场测试验证。</summary>
        internal float ExpansionProgress(GoSide side)
        {
            return _expansionMotion[(int)side - 1].w;
        }
#endif

        /// <summary>上传对局或教学中通过棋规的扩张范围。未选中锚点、换局和复盘时清空高光。</summary>
        private void BindExpansionPreview(PvpService service, GoCore core)
        {
            var origins = new Vector4(-1, -1, -1, -1);
            int anchor = core?.Phase == GoPhase.Expanding && service.ReplayStep < 0
                ? service.Tutorial?.ExpansionAnchor ?? service.SelectedPoint : -1;
            if (anchor >= 0)
            {
                int mask = service.Tutorial?.ExpansionCornerMask ?? service.ExpansionCornerMask;
                for (int corner = 0; corner < 4; corner++)
                {
                    if ((mask & (1 << corner)) == 0 ||
                        !GoCore.TryGetExpansionOrigin(anchor, corner, out int origin))
                    {
                        continue;
                    }

                    origins[corner] = origin;
                }
            }
            _boardBlock.SetVector(ExpansionOriginsId, origins);
            _boardBlock.SetFloat(ExpansionAnchorId, anchor);
        }

        /// <summary>正式建议和教学示例共用流金棋子与金色区域。教学引导跟随课内进度，正式建议跟随辅助开关。</summary>
        private void BindExpansionAdvice(PvpService service)
        {
            _visibleExpansionAdvice = new Vector4(-1, -1, 0, 0);
            PvpTutorial tutorial = service.Tutorial;
            GoExpansion? recommendation = tutorial != null ? tutorial.ExpansionAdvice :
                service.HintsVisible ? service.ExpansionHint : null;
            int selected = tutorial?.ExpansionAnchor ?? service.SelectedPoint;
            if (recommendation is GoExpansion hint && (selected < 0 || selected == hint.Anchor))
            {
                _visibleExpansionAdvice = new Vector4(hint.Origin, hint.Anchor, 0, 0);
            }
            _boardBlock.SetVector(ExpansionAdviceId, _visibleExpansionAdvice);
        }

        /// <summary>接收已同步的扩张快照。每席各占一组常量，只有活动短动画需要修改进度。</summary>
        private void TickExpansionMotion(PvpService service)
        {
            for (int slot = 0; slot < 2; slot++)
            {
                var side = (GoSide)(slot + 1);
                PvpService.ExpansionEffect effect = service.GetExpansionEffect(side);
                if (effect.Id == 0)
                {
                    if (_expansionTweens[slot] != null)
                    {
                        StopExpansionMotion(slot);
                    }
                    _expansionEffectIds[slot] = 0;
                    continue;
                }

                if (effect.Id != _expansionEffectIds[slot])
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
            _expansionEffectIds[slot] = effect.Id;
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
                _expansionEffectIds[slot] = 0;
            }
        }
    }
}
