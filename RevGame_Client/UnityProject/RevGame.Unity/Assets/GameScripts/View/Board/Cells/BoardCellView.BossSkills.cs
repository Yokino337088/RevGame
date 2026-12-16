// 格面层在共享章节Shader上写实例参数，DOTween只驱动短期脉冲。Collider和棋盘坐标始终不移动。
using DG.Tweening;
using UnityEngine;
namespace RevGame.View
{
    /// <summary>本部分集中实现棋盘格子视图中的首领技能相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class BoardCellView
    {
        /// <summary>保存首领地格补间动画的动画引用，供棋盘表现停止或替换本次播放。</summary>
        private Tween _bossTileTween;
        /// <summary>保存首领地格属性，供棋盘表现读取。</summary>
        private MaterialPropertyBlock _bossTileProperties;
        /// <summary>保存首领地格脉冲，供棋盘表现读取。</summary>
        private float _bossTilePulse;
        /// <summary>检查当前是否已有首领技能动画。</summary>
        public bool HasBossSkillAnimation => _bossTileTween != null && _bossTileTween.IsActive();

        /// <summary>
        /// 技能格面双跳：首次冲击抬起，回落后再轻弹一次。延迟由到技能中心的距离决定，形成逐格传播的波浪。
        /// duration/delay仅决定表现，玩家能否被命中仍由服务判断；每格只保留一条Tween，后来的冲击替换旧冲击。
        /// </summary>
        public void PlayBossTile(Color tint, float duration, float delay = 0f, float elapsed = 0f)
        {
            ClearBossTile();

            if (_surfaceRenderer == null)
            {
                return;
            }
            _bossTileProperties ??= new MaterialPropertyBlock();
            _surfaceRenderer.GetPropertyBlock(_bossTileProperties);

            // 自定义参数块必须携带真实图集页；仅写颜色可能让某些SpriteRenderer路径退回材质的白色默认贴图。
            if (_surfaceRenderer.sprite != null)
            {
                _bossTileProperties.SetTexture("_MainTex", _surfaceRenderer.sprite.texture);
            }
            _bossTileProperties.SetColor("_BossTint", tint);
            _bossTilePulse = 0f;
            _bossTileTween = DOTween.To(() => _bossTilePulse, value =>
            {
                _bossTilePulse = value;
                float flash = !RevGame.Services.GameDisplaySettings.Budget.Enabled(Revolution.RevVisualMute.Flash) ? .25f * (1f - value) : (1f - value) * (.74f + .26f * Mathf.Cos(value * Mathf.PI * 8f));
                _bossTileProperties.SetFloat("_BossPulse", flash);
                _surfaceRenderer.SetPropertyBlock(_bossTileProperties);
                // 复用已有的纯视觉起伏层：只动Sprite，绝不移动根节点上的格子碰撞器。
                float wave = value < .65f ? value / .65f : (value - .65f) / .35f;
                SetVictoryWave(Mathf.Clamp01(wave), value < .65f ? .62f : .23f);

                if (_victorySurface != null && _victorySurface.enabled)
                {
                    _victorySurface.SetPropertyBlock(_bossTileProperties);
                }
            }, 1f, Mathf.Clamp(duration, .65f, 1.25f)).SetDelay(delay).SetEase(Ease.Linear)
                .OnComplete(() => { _bossTileTween = null; ClearBossTile(); });
            if (elapsed > delay)
            {
                // Goto不包含Tween的SetDelay：先扣除已经等待的延迟，再对齐原技能时钟。
                _bossTileTween.SetDelay(0f);
                _bossTileTween.Goto(elapsed - delay, true);
            }
            else
            {
                _bossTileTween.SetDelay(delay - elapsed);
            }
        }
        /// <summary>清理首领地格，结束上一次操作留下的运行状态。</summary>
        public void ClearBossTile()
        {
            _bossTileTween?.Kill(false);
            _bossTileTween = null;

            if (_surfaceRenderer != null && _bossTileProperties != null)
            {
                // 短效结束后彻底撤销自定义参数块，恢复章节材质默认值与SpriteRenderer图集绑定。
                // 保留零脉冲参数块会让81个静态格长久携带实例状态，影响共享批次条件。
                _surfaceRenderer.SetPropertyBlock(null);
            }
            SetVictoryWave(1f);
        }
    }
}
