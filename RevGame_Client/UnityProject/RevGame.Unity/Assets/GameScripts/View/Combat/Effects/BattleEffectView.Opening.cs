using System;
using Revolution;
using RevGame.Core;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>只操作没有借给真实攻击的表现对象。同一次同步调用中启动、停止并隐藏，不创建战斗事实。</summary>
    public sealed partial class BattleEffectView
    {
        /// <summary>每一小步只触碰一种实际配方，不让准备对象占用场景的活动特效额度。</summary>
        internal const int OpeningSteps = 9;

        /// <summary>异常配方可能提前调用 Finish，所有权仍由准备方在 finally 中回收。</summary>
        private static bool RetainPreview(BattleEffectView effect) => true;

        /// <summary>按当前游戏表准备实际字号和粗体数字。图集扩容时仍由正式回调使旧矩形失效。</summary>
        private void PrepareDigits(BattleDamageKind kind)
        {
            BattleText row = GameTextConfig.Damage(kind, GameSide.Enemy);
            Font font = damageText.font;
            if (font != null && font.dynamic)
            {
                font.RequestCharactersInTexture("-0123456789", row.FontSize, FontStyle.Bold);
            }
        }

        /// <summary>开头三项只填充字体与颜色缓存，禁止在准备阶段提前播放后续配方。</summary>
        internal const int TextPreparationSteps = 3;

        /// <summary>供空闲租约使用，不改排序、显示状态、飞行时钟或回调。正式显示仍读取当时的配置。</summary>
        internal bool PrepareTextData(int step, PieceKind kind)
        {
            if (step < 0 || step >= TextPreparationSteps || _animation != null || _flight != null || _onFinished != null)
            {
                return false;
            }
            if (step == 1)
            {
                GameTextConfig.ColorOf(GameTextConfig.Attack(kind));
            }
            else
            {
                PrepareDigits(step == 0 ? BattleDamageKind.Normal : BattleDamageKind.Critical);
            }
            return true;
        }

        /// <summary>用真实显示路径建立字形、几何和动画缓存。无相机时跳过本次，之后沿原入口显示。</summary>
        internal bool PrepareOpening(int step, PieceKind kind, Action<BattleEffectView> arrange, FlightSet flights)
        {
            if (Camera.main == null)
            {
                return false;
            }
            // 取用者只传空闲对象。永远不停止正式播放，也不把临时动画留给下一帧。
            if (_animation != null || _flight != null || _onFinished != null)
            {
                return false;
            }
            BindVolleyOwner(RetainPreview);
            try
            {
                Vector3 from = Vector3.zero;
                Vector3 to = Vector3.right * 3f;
                switch (step)
                {
                    case 0:
                    case 1:
                    case 2:
                        return PrepareTextData(step, kind);
                    case 3:
                        ShowAttack(GameTextConfig.Attack(kind), from, null);
                        break;
                    case 4:
                        ShowDamage(from, 1, BattleDamageKind.Normal, null, GameSide.Enemy, arrange);
                        break;
                    case 5:
                        if (!ProjectileTexturesReady())
                        {
                            return false;
                        }
                        flights?.Begin();
                        StartFlight(from, to, null, GameSide.Enemy, PieceKind.Archer, flights);
                        break;
                    case 6:
                        ShowPattern(from, to, PieceKind.MageFire, 1, null, flights != null);
                        break;
                    case 7:
                        ShowMelee(from, to, PieceKind.Shield, null);
                        break;
                    case 8:
                        ShowDamage(from, 2, BattleDamageKind.Critical, null, GameSide.Enemy);
                        break;
                }
                return true;
            }
            finally
            {
                // 本轮时钟与真实齐射完全隔离。Kill(false) 不补发结束事件，显隐在主线程本次提交前复原。
                flights?.Clear();
                StopAnimation();
                _retain = null;
                _onFinished = null;
                _projectileActive = false;
                _reservationBatch = 0;
                _rectFrame = -1;
                spriteRenderer.sortingOrder = _defaultSpriteOrder;
                HideStandby();
            }
        }
    }
}
