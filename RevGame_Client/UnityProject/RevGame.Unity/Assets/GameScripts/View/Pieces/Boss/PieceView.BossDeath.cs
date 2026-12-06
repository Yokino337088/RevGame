// Boss胜利演出借用原视图和当前帧；规则层已结算，不重新扣血或占格，不创建第二颗Boss。
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>本部分集中实现棋子视图中的首领死亡相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class PieceView
    {
        /// <summary>棋子表现为首领停歇材质使用的材质。</summary>
        private Material _bossRestMaterial;
        /// <summary>保存首领死亡光环，供棋子表现读取。</summary>
        private SpriteRenderer _bossDeathAura;
        /// <summary>保存首领死亡属性，供棋子表现读取。</summary>
        private MaterialPropertyBlock _bossDeathProperties;
        /// <summary>跟踪棋子表现的首领死亡生效是否成立。</summary>
        private bool _bossDeathActive;
        /// <summary>同一个原画视图分别播放到场和离场时间轴，归还共享材质时清零。</summary>
        private bool _bossArriving;
        /// <summary>每帧只改同一个参数块中的阶段，不创建材质实例。</summary>
        private static readonly int ArrivalId = Shader.PropertyToID("_Arrival");
        /// <summary>演出开始时真正显示的帧和排序。退场预演、取消与复用都交还这一份状态。</summary>
        private Sprite _portraitRestFrame;
        /// <summary>原画在本章八帧中的起点，进度驱动的换帧不会改写普通待机时钟。</summary>
        private int _portraitFirstFrame;
        /// <summary>特写期间主将位于棋盘与其它棋子之前，退出后恢复原本的遮挡次序。</summary>
        private int _portraitRestOrder;
        /// <summary>舞台网格覆盖横屏特写，Shader 只在身体附近读取轮廓，外围只画环境色。</summary>
        private const float PortraitRoomScale = 12f;
        /// <summary>身体表面数据页在 8 列 6 行中的当前矩形。</summary>
        private static readonly int SurfaceTileId = Shader.PropertyToID("_SurfaceTile");
        /// <summary>只读章节材质持有的线性表面页，离场后随原章节资源租约释放。</summary>
        private Texture _bossSurfaceMap;
        /// <summary>六章舞台的原创元素场，由当前章节材质持有；技能借用到该次回池。</summary>
        private Texture _bossElementFields;
        /// <summary>演出期间借当前章已经加载的场景原画，归池前释放视图引用。</summary>
        private Texture _portraitScenery;
        /// <summary>原画在章节纹理中的范围，第一章使用 Sprite Atlas 时必须约束采样。</summary>
        private Vector4 _portraitSceneryRect;

        /// <summary>只记录当前对局的借用引用，表面光照每帧与这个场景使用同一束主题色。</summary>
        internal void BindPortraitScenery(Texture texture, Vector4 rect)
        {
            _portraitScenery = texture;
            _portraitSceneryRect = rect;
        }
        /// <summary>首次演出缓存附属渲染层；出生末尾还原其可见状态，死亡回池不重新点亮血条/底座。</summary>
        private SpriteRenderer[] _bossDecorations;
        /// <summary>保存首领 Decoration 已启用的一组值，由棋子表现按索引使用。</summary>
        private bool[] _bossDecorationEnabled;
        /// <summary>跟踪棋子表现的首领 Held 是否成立。</summary>
        private bool _bossHeld;
        /// <summary>标记是否王棋视觉。</summary>
        public bool IsKingVisual
        {
            get; private set;
        }
        /// <summary>标记是否具备首领死亡视觉。</summary>
        public bool HasBossDeathVisual
        {
            get
            {
                return _bossDeathActive;
            }
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>把实际提交给身体的时钟、角色原帧与数据页绑定写入取样回执。</summary>
        internal void ReadPortraitFrame(System.Collections.Generic.Dictionary<string, object> result)
        {
            if (!_bossDeathActive || bodyRenderer == null)
            {
                return;
            }
            float t = _bossDeathProperties.GetFloat("_Progress");
            int beat = t >= .10f && t <= .28f ? 1 : t >= .40f && t <= .57f ? 2 : t >= .71f && t <= .88f ? 3 : 0;
            int frame = System.Array.IndexOf(_bossArt.Frames, bodyRenderer.sprite);
            Vector4 tile = _bossDeathProperties.GetVector(SurfaceTileId);
            result["stage"] = _bossArriving ? "entry" : "exit";
            result[_bossArriving ? "entryBeat" : "exitBeat"] = beat;
            result["progress"] = t;
            Vector4 edit = _bossDeathProperties.GetVector("_Montage");
            result["shot"] = (int)edit.x;
            result[_bossArriving ? "entryShot" : "exitShot"] = (int)edit.x;
            result["cutWeight"] = edit.y;
            result["fieldBound"] = _bossElementFields != null && bodyRenderer.sharedMaterial.GetTexture("_StageFields") == _bossElementFields;
            result["chapterScenery"] = _portraitScenery != null;
            result["sourceFrame"] = frame + 1;
            result["surfaceMatches"] = frame >= 0 && bodyRenderer.sharedMaterial.GetTexture("_ShowcaseMap") == _bossSurfaceMap
                && _bossSurfaceMap != null && tile == SurfaceRect(bodyRenderer.sprite, frame)
                && _bossDeathAura.sortingOrder < bodyRenderer.sortingOrder;
        }

        /// <summary>读取原画材质刚提交的进度，在原画变形与舞台光同时可见的中段允许取帧。</summary>
        public bool AtShowcaseBeat(bool arriving)
        {
            if (!_bossDeathActive || _bossArriving != arriving || _bossDeathAura == null || !_bossDeathAura.enabled)
            {
                return false;
            }
            float progress = _bossDeathProperties.GetFloat("_Progress");
            return progress >= .42f && progress < .64f;
        }
#endif
        /// <summary>致死瞬间保留当前帧和旧材质，停止移动/换帧；由棋盘持有直到演出结束后回池。</summary>
        public void HoldBossDefeat()
        {
            if (_bossHeld)
            {
                return;
            }
            _bossHeld = true;
            StopFormationMove();
            StopAttackPulse();
            StopBodyVisual();
            RevTimer.CancelAllOf(this);
            RevMono.RemoveAllOf(this);
            _moving = false;

            if (_bossDecorations == null)
            {
                _bossDecorations = GetComponentsInChildren<SpriteRenderer>(true);
                _bossDecorationEnabled = new bool[_bossDecorations.Length];
            }
            for (int index = 0; index < _bossDecorations.Length; index++)
            {
                SpriteRenderer renderer = _bossDecorations[index];

                if (renderer == null || renderer == bodyRenderer || renderer == _bossDeathAura)
                {
                    continue;
                }
                _bossDecorationEnabled[index] = renderer.enabled;
                renderer.enabled = false;
            }
        }
        /// <summary>以当前活帧作为击败首帧，向前播放物质破碎和镜头跟随。</summary>
        public void BeginBossDeath()
        {
            BeginPortrait(false);
        }

        /// <summary>入场和离场共用资源借还。各自的镜头、原画变形和遮罩按独立时间轨计算。</summary>
        private void BeginPortrait(bool arriving)
        {
            if (_bossDeathActive)
            {
                return;
            }
            if (_bossArt == null || _bossArt.DeathMaterial == null || _bossArt.DeathAuraMaterial == null || bodyRenderer.sprite == null)
            {
                throw new System.InvalidOperationException("Boss章节死亡材质未就绪");
            }
            // 图集租约加载和Sprite的引擎绑定分属两步；空贴图必须在开始前拒绝，不能留下半启动的材质状态。
            if (bodyRenderer.sprite.texture == null)
            {
                throw new System.InvalidOperationException("Boss帧图集像素尚未绑定");
            }
            // 棋盘在致死事实时已Hold；不要再次保存全false的附属层状态，出生也复用此停止入口。
            HoldBossDefeat();
            _bossArriving = arriving;
            _portraitRestFrame = bodyRenderer.sprite;
            _portraitFirstFrame = Mathf.Max(0, System.Array.IndexOf(_bossArt.Frames, _portraitRestFrame));
            _portraitRestOrder = bodyRenderer.sortingOrder;
            bodyRenderer.sortingOrder = Mathf.Max(120, _portraitRestOrder);
            _bossRestMaterial = bodyRenderer.sharedMaterial;
            bodyRenderer.sharedMaterial = _bossArt.DeathMaterial;
            _bossDeathProperties ??= new MaterialPropertyBlock();
            _bossDeathActive = true;

            if (_bossDeathAura == null)
            {
                var obj = new GameObject("BossDeathAura");
                obj.transform.SetParent(transform, false);
                _bossDeathAura = obj.AddComponent<SpriteRenderer>();
            }
            _bossDeathAura.sprite = bodyRenderer.sprite;
            _bossDeathAura.sharedMaterial = _bossArt.DeathAuraMaterial;
            _bossDeathAura.sortingLayerID = bodyRenderer.sortingLayerID;
            _bossDeathAura.sortingOrder = bodyRenderer.sortingOrder - 1;
            _bossDeathAura.transform.localPosition = bodyRenderer.transform.localPosition;
            _bossDeathAura.transform.localRotation = bodyRenderer.transform.localRotation;
            _bossDeathAura.transform.localScale = bodyRenderer.transform.localScale * PortraitRoomScale;
            SetPortraitProgress(0);
        }
        /// <summary>首领死亡，单位为秒。</summary>
        public float BossDeathSeconds
        {
            get
            {
                return _bossArt == null ? 3.2f : _bossArt.DeathSeconds;
            }
        }
        /// <summary>标记是否首领帧贴图就绪。</summary>
        public bool IsBossFrameTextureReady
        {
            get
            {
                return bodyRenderer != null && bodyRenderer.sprite != null && bodyRenderer.sprite.texture != null;
            }
        }
        /// <summary>从本章武器的接光面开始显形，前进到正常待机的原画位置。</summary>
        public void BeginBossBirth()
        {
            BeginPortrait(true);
        }
        /// <summary>入场结束仍是活棋，恢复共享材质与计时监听；死亡则由回池清理，绝不能恢复死亡对象。</summary>
        public void FinishBossBirth()
        {
            if (!_bossDeathActive)
            {
                return;
            }
            bool king = IsKingVisual;
            ClearBossDeath();
            IsKingVisual = king;

            if (_bossDecorations != null)
            {
                for (int index = 0; index < _bossDecorations.Length; index++)
                {
                    SpriteRenderer renderer = _bossDecorations[index];

                    if (renderer != null && renderer != bodyRenderer && renderer != _bossDeathAura)
                    {
                        renderer.enabled = _bossDecorationEnabled[index];
                    }
                }
            }
            if (bodyRenderer != null && bodyRenderer.sprite != null)
            {
                Sprite frame = bodyRenderer.sprite;
                bodyRenderer.sprite = null;
                bodyRenderer.sprite = frame;
            }
            if (isActiveAndEnabled)
            {
                RevTimer.Every(tickInterval, OnTick, -1, RevTimeDomain.Scaled, this);
                RevMono.AddUpdate(AdvanceMove, owner: this);
            }
        }

        /// <summary>保留原有退场调用入口，击败序列按正向实际时间推进。</summary>
        public void SetBossDeathProgress(float progress)
        {
            SetPortraitProgress(progress);
        }

        /// <summary>按正向时间提交这一拍的角色帧、武器浮雕和场景。入场与退场分别选用自己的材质轨。</summary>
        public void SetPortraitProgress(float progress)
        {
            if (!_bossDeathActive || bodyRenderer == null)
            {
                return;
            }
            float time = Mathf.Clamp01(progress);
            int stride = _bossArriving ? Mathf.RoundToInt(Mathf.Sin(time * Mathf.PI) * 6f) : Mathf.FloorToInt(time * 6f);
            int index = 7 - Mathf.Abs((_portraitFirstFrame + stride) % 14 - 7);
            Sprite frame = _bossArt.Frames[index];
            if (bodyRenderer.sprite != frame)
            {
                bodyRenderer.sprite = frame;
                _bossDeathAura.sprite = frame;
            }
            Vector4 uv = UnityEngine.Sprites.DataUtility.GetOuterUV(frame);
            _bossDeathProperties.Clear();
            _bossDeathProperties.SetFloat(ArrivalId, _bossArriving ? 1f : 0f);
            _bossDeathProperties.SetFloat("_Progress", time);
            _bossDeathProperties.SetFloat("_ShellScale", PortraitRoomScale);
            _bossDeathProperties.SetVector("_Montage", BossPortraitShot.Montage(_bossArt.Chapter, !_bossArriving, time));
            _bossDeathProperties.SetVector(SurfaceTileId, SurfaceRect(frame, index));
            if (_portraitScenery != null)
            {
                _bossDeathProperties.SetTexture("_StageScenery", _portraitScenery);
                _bossDeathProperties.SetVector("_SceneryRect", _portraitSceneryRect);
            }
            _bossDeathAura.enabled = time > .001f && time < .999f;
            _bossDeathProperties.SetVector("_FrameUV", new Vector4(uv.x, uv.y, uv.z - uv.x, uv.w - uv.y));
            _bossDeathProperties.SetTexture("_MainTex", bodyRenderer.sprite.texture);
            bodyRenderer.SetPropertyBlock(_bossDeathProperties);
            _bossDeathAura.SetPropertyBlock(_bossDeathProperties);
        }
        /// <summary>把精灵图集有效矩形映回原画坐标后，再定位数据页。八帧分别拥有自己的武器遮罩。</summary>
        private Vector4 SurfaceRect(Sprite frame, int index)
        {
            Vector4 pad = UnityEngine.Sprites.DataUtility.GetPadding(frame);
            Vector2 size = frame.rect.size;
            return new Vector4((1f - (pad.x + pad.z) / size.x) / 8f, (1f - (pad.y + pad.w) / size.y) / 6f,
                (index + pad.x / size.x) / 8f, (6 - _bossArt.Chapter + pad.y / size.y) / 6f);
        }
        /// <summary>正常结束与取消共用；回池恢复原材质，清掉动态帧和引用，后续普通棋子不带死亡Shader。</summary>
        private void ClearBossDeath()
        {
            if (_bossDeathActive && bodyRenderer != null)
            {
                bodyRenderer.sharedMaterial = _bossRestMaterial;
                bodyRenderer.sortingOrder = _portraitRestOrder;
                bodyRenderer.SetPropertyBlock(null);
                InvalidateBossShaderSubmission();
                // 清掉Boss参数块后无条件重新绑定同帧，让Unity重建Atlas采样；取消/出生末帧也不能白闪。
                Sprite frame = _portraitRestFrame;
                bodyRenderer.sprite = null;
                bodyRenderer.sprite = frame;
            }
            _bossDeathActive = false;
            _bossArriving = false;
            _bossRestMaterial = null;
            _portraitRestFrame = null;
            _portraitScenery = null;
            _bossDeathProperties?.Clear();
            _bossHeld = false;

            if (_bossDeathAura != null)
            {
                _bossDeathAura.enabled = false;
                _bossDeathAura.sprite = null;
                _bossDeathAura.sharedMaterial = null;
                _bossDeathAura.SetPropertyBlock(null);
            }
            IsKingVisual = false;
        }
    }
}
