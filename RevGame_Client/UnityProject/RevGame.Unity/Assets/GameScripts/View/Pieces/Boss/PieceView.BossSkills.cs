// 棋子上的蓄力、冰壳、黑洞下沉共用原身体Shader；动画只表现服务事实，不负责解除业务状态。
using DG.Tweening;
using RevGame.Core;
using UnityEngine;
namespace RevGame.View
{
    /// <summary>本部分集中实现棋子视图中的首领技能相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class PieceView
    {
        /// <summary>保存首领施法补间动画的动画引用，供棋子表现停止或替换本次播放；保存首领 Sink 补间动画的动画引用，供棋子表现停止或替换本次播放。</summary>
        private Tween _bossCastTween, _bossSinkTween;
        /// <summary>保存首领蓄力，供棋子表现读取；保存首领冰霜，供棋子表现读取。</summary>
        private float _bossCharge, _bossIce;
        /// <summary>武器局部挂点、招式推进方向和蓄力/命中阶段，共用身体参数块保存。</summary>
        private Vector4 _bossStroke;
        /// <summary>参数块写入的导光方向与阶段，避免连续两招开始状态碰巧相同而漏提交。</summary>
        private Vector4 _submittedStroke;
        /// <summary>保存首领色调，供棋子表现读取。</summary>
        private Color _bossTint;
        /// <summary>跟踪棋子表现的首领下沉是否成立。</summary>
        private bool _bossSunk;
        /// <summary>保存首领根节点缩放比例，供棋子表现读取。</summary>
        private Vector3 _bossRootScale;
        /// <summary>上次写给身体渲染器的序列帧，空值表示共用属性块或贴图已经需要重新核对。</summary>
        private Sprite _submittedBossSprite;
        /// <summary>上次写入的图集页。即使 Sprite 相同，图集重新绑定也需要更新它。</summary>
        private Texture2D _submittedBossTexture;
        /// <summary>上次提交的 Boss 蓄力强度，范围 0 到 1，只有提交成功才更新。</summary>
        private float _submittedBossCharge;
        /// <summary>上次提交的冰壳强度，0 无冰壳，1 显示冰壳。</summary>
        private float _submittedBossIce;
        /// <summary>上次提交的技能染色，随技能和虚弱状态变化。</summary>
        private Color _submittedBossTint;
#if UNITY_EDITOR
        /// <summary>此实例累计真正写入过几次 Boss 属性块，供相同输入及回池复用断言读取。</summary>
        public int BossShaderWrites { get; private set; }
#endif
        /// <summary>沿用首领下沉作为当前首领隐藏视觉，从同一处读取该值。</summary>
        public bool BossHiddenVisual => _bossSunk;
        /// <summary>沿用首领冰霜作为当前首领冰霜视觉，从同一处读取该值。</summary>
        public float BossIceVisual => _bossIce;

        /// <summary>主将从原画上的武器聚光。命中改为释放轨，冰封终焉在爆炸前保留冰壳。</summary>
        public void PlayBossCharge(BossSkillKind kind, float seconds, bool windingUp = true)
        {
            _bossCastTween?.Kill(false);
            Vector2 anchor = _bossArt == null ? Vector2.zero : BossPortraitShot.Weapon(_bossArt.Chapter);
            _bossStroke = new Vector4(anchor.x, anchor.y, BossSkillVisualStyle.For(kind).z, windingUp ? 1f : 0f);
            _bossTint = BossSkillFxView.ExclusiveTint(kind);
            _bossIce = windingUp && kind == BossSkillKind.GlacialAegis ? 1f : 0f;
            _bossCharge = 1f;
            ApplyBossShader();
            _bossCastTween = DOTween.To(() => _bossCharge, value => { _bossCharge = value; ApplyBossShader(); }, 0f, seconds)
                .SetEase(Ease.InQuad).OnComplete(() => { _bossCastTween = null; _bossIce = 0f; ApplyBossShader(); });
        }
        /// <summary>同步冰壳、虚弱与下沉状态；同一隐藏状态不重开动画，下沉与返场仍保留本棋身份。</summary>
        public void SetBossStatus(bool hidden, bool frozen, bool weakened)
        {
            _bossIce = frozen ? 1f : 0f;

            if (weakened)
            {
                _bossTint = new Color(.75f, .65f, .2f);
            }
            if (_bossSunk != hidden)
            {
                _bossSinkTween?.Kill(false);

                if (!_bossSunk)
                {
                    _bossRootScale = transform.localScale;
                }
                _bossSunk = hidden;
                _bossSinkTween = transform.DOScale(hidden ? Vector3.zero : _bossRootScale, .38f)
                    .SetEase(hidden ? Ease.InBack : Ease.OutBack).OnComplete(() => _bossSinkTween = null);
            }
            ApplyBossShader();
        }
        /// <summary>身体帧、图集与技能参数相同就沿用已提交的属性块；演出接管后由收尾入口失效缓存。</summary>
        private void ApplyBossShader()
        {
            if (bodyRenderer == null || _visualProperties == null || _bossDeathActive)
            {
                return;
            }

            Sprite sprite = bodyRenderer.sprite;
            if (sprite == null)
            {
                return;
            }

            Texture2D texture = sprite.texture;
            // AB 刚读入时，精灵对象可能先于图集像素就绪。保留待提交状态，等实际页绑定后再写材质。
            if (texture == null)
            {
                InvalidateBossShaderSubmission();
                return;
            }
            if (ReferenceEquals(_submittedBossSprite, sprite) && ReferenceEquals(_submittedBossTexture, texture)
                && _submittedBossCharge == _bossCharge && _submittedBossIce == _bossIce && _submittedBossTint.Equals(_bossTint)
                && _submittedStroke == _bossStroke)
            {
                return;
            }

            SetVisualUv(sprite);
            _visualProperties.SetFloat("_BossCharge", _bossCharge);
            _visualProperties.SetFloat("_BossIce", _bossIce);
            _visualProperties.SetColor("_BossTint", _bossTint);
            _visualProperties.SetVector("_BossStroke", _bossStroke);
            bodyRenderer.SetPropertyBlock(_visualProperties);
            // 先提交再记录，避免图集或其它表现重绑后误认为渲染器仍持有旧的参数。
            _submittedBossSprite = sprite;
            _submittedBossTexture = texture;
            _submittedBossCharge = _bossCharge;
            _submittedBossIce = _bossIce;
            _submittedBossTint = _bossTint;
            _submittedStroke = _bossStroke;
#if UNITY_EDITOR
            BossShaderWrites++;
#endif
        }

        /// <summary>在换绑定、重写共用图集参数和清除渲染器属性块时作废旧提交，释放上一次的图集引用。</summary>
        private void InvalidateBossShaderSubmission()
        {
            _submittedBossSprite = null;
            _submittedBossTexture = null;
        }
        /// <summary>回池及离场必须撤销Tween和材质参数，否则同一池实例会把冰壳/零缩放带给下颗棋。</summary>
        private void ClearBossSkillVisual()
        {
            _bossCastTween?.Kill(false);
            _bossCastTween = null;
            _bossSinkTween?.Kill(false);
            _bossSinkTween = null;

            if (_bossSunk)
            {
                transform.localScale = _bossRootScale;
            }
            _bossSunk = false;
            _bossCharge = 0f;
            _bossIce = 0f;
            _bossStroke = Vector4.zero;
            _visualProperties?.SetTexture("_ShowcaseMap", Texture2D.grayTexture);
            _visualProperties?.SetVector(SurfaceTileId, Vector4.zero);
            _visualProperties?.SetTexture("_StageFields", Texture2D.grayTexture);
            _visualProperties?.SetFloat("_BossElement", 0);
            // 本入口只在回池时调用，随后由收尾统一清空 Renderer，无需为退租的帧再提交一次。
            InvalidateBossShaderSubmission();
        }

        /// <summary>从施法者正在绘制的身体取武器位置，缩放、扑击与换格都沿用同一个精灵变换。</summary>
        public Vector3 BossWeaponPosition()
        {
            if (_bossArt == null || bodyRenderer == null || bodyRenderer.sprite == null)
            {
                return transform.position;
            }
            Vector2 uv = BossPortraitShot.Weapon(_bossArt.Chapter);
            Sprite sprite = bodyRenderer.sprite;
            Vector2 local = (Vector2.Scale(uv, sprite.rect.size) - sprite.pivot) / sprite.pixelsPerUnit;
            return bodyRenderer.transform.TransformPoint(local);
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>核对真正在屏幕上参与施法的角色帧、线性页与蓄力时间，取帧不创建新特效。</summary>
        public bool CastingOnSurface(Texture page)
        {
            return !_bossDeathActive && _bossCharge > .035f && _bossCharge < .98f && bodyRenderer.isVisible
                && _visualProperties.GetTexture("_ShowcaseMap") == page && _visualProperties.GetVector(SurfaceTileId).x > 0;
        }
#endif
    }
}
