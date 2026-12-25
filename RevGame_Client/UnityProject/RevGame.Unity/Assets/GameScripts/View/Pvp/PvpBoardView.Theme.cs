using DG.Tweening;
using UnityEngine;

namespace RevGame.Pvp
{
    /// <summary>同一租期内用一条非缩放时间轴驱动棋盘和背景，避免网络帧或计时器影响墨迹。</summary>
    public sealed partial class PvpBoardView
    {
        /// <summary>共用的 Shader 参数，分别写入两块网格自己的属性块。</summary>
        private static readonly int InkWaveId = Shader.PropertyToID("_InkWave");
        /// <summary>完整扩散秒数，包括起墨和最后一圈褪墨。</summary>
        private const float InkSeconds = 1.65f;
        /// <summary>当前租期唯一的转场，反向选择和回池时先取消。</summary>
        private Tween _inkTween;
        /// <summary>进度为一时显示的主题，零时显示另一套主题。</summary>
        private bool _inkDestination;
        /// <summary>连续的扩散距离比例，快速重选时从最后一帧接续。</summary>
        private float _inkProgress;

        /// <summary>启用时直达已保存的主题，消除首次显示和对象池复用时的旧帧。</summary>
        private void RestoreTheme()
        {
            _inkDestination = PvpThemePicker.InkSelected;
            PaintTheme(1);
        }

        /// <summary>静止时从中央开始一轮新扩散，途中反选则原路退墨，确保同一像素连续。</summary>
        internal void SwitchTheme(bool ink)
        {
            if (!isActiveAndEnabled)
            {
                return;
            }
            _inkTween?.Kill();
            if (_inkProgress >= 1 && _inkDestination != ink)
            {
                _inkDestination = ink;
                _inkProgress = 0;
            }
            float end = ink == _inkDestination ? 1 : 0;
            float duration = Mathf.Abs(end - _inkProgress) * InkSeconds;
            if (duration <= 0)
            {
                // 同帧反选时尚无首帧可退，直接回到请求的静止端。
                _inkDestination = ink;
                _inkTween = null;
                PaintTheme(1);
                return;
            }
            _inkTween = DOTween.To(() => _inkProgress, PaintTheme, end, duration)
                .SetEase(Ease.Linear).SetUpdate(true).SetTarget(this).SetRecyclable(false)
                .OnComplete(FinishTheme);
        }

        /// <summary>退墨完成时把旧主题规范为静止端，恢复单图采样。</summary>
        private void FinishTheme()
        {
            _inkTween = null;
            if (_inkProgress <= 0)
            {
                _inkDestination = !_inkDestination;
                PaintTheme(1);
            }
        }

        /// <summary>同步提交到现有棋盘和背景，复用落子属性块，避免改动共享材质或覆盖提示。</summary>
        private void PaintTheme(float progress)
        {
            _inkProgress = progress;
            Vector4 wave = new Vector4(progress, _inkDestination ? 1 : 0, 0, 0);
            _boardBlock.SetVector(InkWaveId, wave);
            _backgroundBlock.SetVector(InkWaveId, wave);
            boardRenderer.SetPropertyBlock(_boardBlock);
            backgroundRenderer.SetPropertyBlock(_backgroundBlock);
        }

        /// <summary>归还棋盘前停止动画，解除背景属性块；棋子数据由原有离场逻辑清空。</summary>
        private void ReleaseTheme()
        {
            _inkTween?.Kill();
            _inkTween = null;
            _backgroundBlock?.Clear();
            if (backgroundRenderer != null)
            {
                backgroundRenderer.SetPropertyBlock(null);
            }
        }
    }
}
