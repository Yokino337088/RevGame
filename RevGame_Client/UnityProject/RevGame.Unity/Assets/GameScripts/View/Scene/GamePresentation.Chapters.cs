// 章节背景仅属于场景表现：每张原画使用自己的材质与 Shader，美术参数在对应材质 Inspector 中调节。
// 图片与材质按章成对租用；换章先提交完整新画面再释放旧引用，取消/退出也必须配对归还。
using System;
using RevGame.Core;
using RevGame.Flow;
using RevGame.Services;
using RevGame.UI;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    public sealed partial class GamePresentation
    {
        [Serializable]
        public sealed class ChapterBackgroundStyle
        {
            [Header("图片替换（资源系统逻辑名，不填磁盘路径）")]
            [Tooltip("图片位于 Assets/GameRes/ChapterBackground，替换同名 PNG 后重新打包即可；更改逻辑名需重新进入战斗。")]
            [InspectorName("背景图片逻辑名")] public string textureName;
            [Tooltip("材质在 Material/Background 中，原画名加 _Material。主题专属参数直接在该材质上调，不由场景的公共参数覆盖。")]
            [InspectorName("独立材质逻辑名")] public string materialName;
            [Tooltip("必须与该章节专用 Shader 的声明名称一致，避免换图后误用其它章节的效果。")]
            [InspectorName("独立 Shader 名称")] public string shaderName;

            public ChapterBackgroundStyle(string name)
            {
                textureName = name;
                materialName = name + "_Material";
                shaderName = "RevGame/Background/" + name;
            }
        }
        // 章节与图像的对应是美术绑定，不是策划关卡规则；参数在场景中序列化，修改无需重编代码。
        [Header("第 1 章 · 原始教学背景（独立图集与专用材质）")]
        [SerializeField]
        private ChapterBackgroundStyle tutorialBackground = DefaultBackgroundStyle(1);
        [Header("第 2 章 · 魔法村落（明朗阳光 / 绿金流光 / 萤火）")]
        [SerializeField] private ChapterBackgroundStyle villageBackground = DefaultBackgroundStyle(2);
        [Header("第 3 章 · 魔法湖泊（波动 / 银蓝反光 / 焦散）")]
        [SerializeField] private ChapterBackgroundStyle lakeBackground = DefaultBackgroundStyle(3);
        [Header("第 4 章 · 死亡沼泽（使用湖面 v1 / 黏稠暗流 / 泥泡）")]
        [SerializeField] private ChapterBackgroundStyle swampBackground = DefaultBackgroundStyle(4);
        [Header("第 5 章 · 冰雪极地（冰封扫光 / 寒雾 / 双层飘雪）")]
        [SerializeField] private ChapterBackgroundStyle iceBackground = DefaultBackgroundStyle(5);
        [Header("第 6 章 · 象牙金神殿（迷幻螺纹 / 慢旋符文 / 呼吸法阵）")]
        [SerializeField] private ChapterBackgroundStyle templeBackground = DefaultBackgroundStyle(6);
        [Header("背景可读性与换章演出")]
        [Tooltip("棋盘内减弱光束、雪花及扭曲，外围保留完整效果；不会给棋盘盖黑色遮罩。")]
        [Range(0f, 1f)][SerializeField] private float backgroundBoardProtection = 0.82f;
        [Tooltip("换章短暂的柔和光晕过渡，纯表现时长，不暂停额外的玩法时间。")]
        [Range(0.1f, 2f)][SerializeField] private float backgroundArrivalSeconds = 0.85f;

        public const string ChapterBackgroundRoot = "ChapterBackground";
        /// <summary>只在场景装配时借棋盘组件；准备门禁高频读取不反复GetComponent。</summary>
        private BoardView _backgroundBoard;
        public bool IsChapterBackgroundReady
        {
            get
            {
                // Boss回合首次加载关键帧也属于画面就绪，不能在美术还没到时消耗准备/战斗时间。
                return _chapterReady && (_backgroundBoard == null || _backgroundBoard.IsBossArtReady);
            }
        }
        public int BackgroundChapter
        {
            get
            {
                return _activeBackgroundChapter;
            }
        }
        public string BackgroundTextureName
        {
            get
            {
                return _currentBackground == null ? "Original" : _currentBackground.Name;
            }
        }
        public string BackgroundLoadError
        {
            get
            {
                return _backgroundError;
            }
        }
        public SpriteRenderer BackgroundRenderer
        {
            get
            {
                return backgroundRenderer;
            }
        }
        private ChapterBackgroundLease _pendingBackground;
        private ChapterBackgroundLease _currentBackground;
        private bool _chapterReady = true;
        private int _requestedBackgroundChapter;
        private int _activeBackgroundChapter;
        private int _backgroundVersion;
        private float _backgroundArrivalTime;
        private Vector3 _originalBackgroundScale;
        private Vector3 _originalBackgroundPosition;
        private static readonly int EffectTimeId = Shader.PropertyToID("_EffectTime");
        private static readonly int TransitionId = Shader.PropertyToID("_Transition");
        private static readonly int BoardRectId = Shader.PropertyToID("_BoardRect");
        private static readonly int ChapterTextureId = Shader.PropertyToID("_ChapterTex");
        private static readonly int PreviewTimeId = Shader.PropertyToID("_PreviewTime");
        /// <summary>当前章入场选定的动效路径。对照结束恢复此值，整局不会因短窗抖动频繁切换。</summary>
        private bool _defaultBakedBackground;

        private void InitializeChapterBackground()
        {
            _backgroundBoard = boardRoot == null ? null : boardRoot.GetComponent<BoardView>();

            if (backgroundRenderer != null)
            {
                _originalBackgroundMaterial = backgroundRenderer.sharedMaterial;
                _originalBackgroundScale = backgroundRenderer.transform.localScale;
                _originalBackgroundPosition = backgroundRenderer.transform.position;
            }
            RevEvent.AddEventListener<int>(Events.PhaseEnterPrepare, OnChapterPrepare, owner: this);
        }
        private void OnChapterPrepare(int round)
        {
            GameFlow flow = RevServices.Get<GameFlow>();

            if (flow != null && flow.Screen == GameScreen.Battle)
            {
                ApplyChapterBackground(RevServices.GetRequired<IBattleService>().Chapter);
            }
        }

        /// <summary>没有战斗场景时使用项目默认分包绑定。战斗场景保留 Inspector 配置，同场景预览也可读取。</summary>
        internal static ChapterBackgroundStyle DefaultBackgroundStyle(int chapter)
        {
            switch (chapter)
            {
                case 1:
                    return new ChapterBackgroundStyle(ChapterBackgroundMotionBake.TutorialArtwork)
                    {
                        materialName = "ArcaneScene",
                        shaderName = "RevGame/Background/Chapter01_Tutorial"
                    };
                case 2:
                    return new ChapterBackgroundStyle("Chapter02_Village");
                case 3:
                    return new ChapterBackgroundStyle("Chapter03_Lake");
                case 4:
                    return new ChapterBackgroundStyle("Chapter04_Swamp");
                case 5:
                    return new ChapterBackgroundStyle("Chapter05_Ice");
                case 6:
                    return new ChapterBackgroundStyle("Chapter06_Temple");
                default:
                    throw new ArgumentOutOfRangeException(nameof(chapter), "背景章节只允许 1~6");
            }
        }

        internal ChapterBackgroundStyle BackgroundStyle(int chapter)
        {
            switch (chapter)
            {
                case 1:
                    return tutorialBackground;
                case 2:
                    return villageBackground;
                case 3:
                    return lakeBackground;
                case 4:
                    return swampBackground;
                case 5:
                    return iceBackground;
                case 6:
                    return templeBackground;
                default:
                    throw new ArgumentOutOfRangeException(nameof(chapter), "背景章节只允许 1~6");
            }
        }
        private void ApplyChapterBackground(int chapter)
        {
            if (_released || backgroundRenderer == null || chapter == _requestedBackgroundChapter)
            {
                return;
            }
            int version = ++_backgroundVersion;
            _requestedBackgroundChapter = chapter;
            _backgroundError = null;
            _chapterReady = false;
            _pendingBackground?.Dispose();
            _pendingBackground = null;
            LoadChapterBackgroundAsync(chapter, version);
        }
        /// <summary>加载并提交当前代章节背景。场景首屏等待时记录依赖，换章与退场仍按租约所有权回收。</summary>
        private async void LoadChapterBackgroundAsync(int chapter, int version)
        {
            ChapterBackgroundLease lease = null;
            try
            {
                lease = new ChapterBackgroundLease(chapter, BackgroundStyle(chapter));
                _pendingBackground = lease;
                RevSceneHandoffResources trace = RevServices.Get<GameFlow>()?.EnteringBattleResources;
                await lease.LoadAsync(chapter, "GamePresentation.ChapterBackground", trace);
                if (_released || version != _backgroundVersion)
                {
                    return;
                }
                if (!string.IsNullOrEmpty(_backgroundError))
                {
                    throw new InvalidOperationException(_backgroundError);
                }
                // 第四章停绘对照来自安卓设备，网格只在安卓交付。编辑器用同一条路径验收。
                bool useSwampFlowGrid = chapter == 4 && backgroundRenderer.drawMode == SpriteDrawMode.Simple
                    && (Application.isEditor || Application.platform == RuntimePlatform.Android);
                Sprite sprite = lease.GetRendererSprite(useSwampFlowGrid);
                // 先让 Renderer 与参数块指向新图，再销毁旧 Sprite、Release 旧图；不能在渲染器还持有它时卸包。
                ChapterBackgroundLease oldLease = _currentBackground;
                _currentBackground = lease;
                _pendingBackground = null;
                _activeBackgroundChapter = chapter;
                backgroundRenderer.sprite = sprite;
                backgroundRenderer.sharedMaterial = lease.Material;

                if (chapter == 1)
                {
                    backgroundRenderer.transform.localScale = _originalBackgroundScale;
                    backgroundRenderer.transform.position = _originalBackgroundPosition;
                }
                _backgroundArrivalTime = Time.unscaledTime;
                UploadChapterStyle();
                FitCamera();
                // 仅第 2～6 章的世界背景明确启用深度比较。第 1 章与 UI 共用原 Shader。
                _backgroundBoard?.BindBackgroundDepth(chapter > 1 ? boardCamera : null, backgroundRenderer.transform.position.z);
                oldLease?.Dispose();

                // 新Renderer已接管，等旧Sprite的Destroy落地后再清理零引用包。
                // 章节交接时做一次，不把昂贵的闲置资源扫描放进战斗Update；有其他使用者的包由引用计数保留。
                if (oldLease != null)
                {
                    await RevTask.Yield();

                    if (_released || version != _backgroundVersion)
                    {
                        return;
                    }
                    RevResManager.FlushUnused();
                }
                _chapterReady = true;
            }
            catch (Exception error)
            {
                if (!_released && version == _backgroundVersion)
                {
                    _backgroundError = error.Message;
                    RevLog.Exception(error, "章节背景交接失败", "RevGame");
                    GameFlow flow = RevServices.Get<GameFlow>();

                    if (flow != null && !flow.IsTransitioning)
                    {
                        flow.ShowChapterBackgroundFailure(error.Message);
                    }
                }
            }
            finally
            {
                if (lease != null && !ReferenceEquals(lease, _currentBackground))
                {
                    lease.Dispose();
                }
            }
        }
        /// <summary>提交当前背景的显式采样纹理和表现参数。第一章绑定图集纹理，后续章绑定独立原画。</summary>
        private void UploadChapterStyle()
        {
            if (_backgroundProperties == null)
            {
                _backgroundProperties = new MaterialPropertyBlock();
            }
            // 世界 SpriteRenderer 的 _MainTex 由内部绘制批次管理。使用项目显式纹理属性，避免取到白色默认纹理。
            _backgroundProperties.Clear();
            Texture2D artTexture = _activeBackgroundChapter == 1 ? _currentBackground.Sprite.texture : _currentBackground.Texture;
            _backgroundProperties.SetTexture(ChapterTextureId, artTexture);
            // Shader/速度/颜色等由当前独立材质决定；参数块只持有场景时钟、图片与棋盘布局。
            _backgroundProperties.SetFloat(EffectTimeId, Time.unscaledTime);
            _backgroundProperties.SetFloat("_BoardProtection", backgroundBoardProtection);
            _backgroundProperties.SetFloat("_Aspect", _currentBackground.Sprite.rect.width / _currentBackground.Sprite.rect.height);
            _backgroundProperties.SetFloat(PreviewTimeId, -1f);
            if (_currentBackground.HasSwampFlowGrid)
            {
                // 标记放在世界渲染器的参数块。剧情 RawImage 使用原材质默认值，照常按像素算水流。
                _backgroundProperties.SetFloat(ChapterBackgroundLease.SwampVertexFlowId, 1f);
            }
            Texture2D motion = GetCurrentMotionAtlas();
            // 只在安卓低档且实际加载 ETC2 压缩图时用预烘效果。其它档位和旧资源继续走原路径。
            _defaultBakedBackground = Application.platform == RuntimePlatform.Android
                && GameBattleDevicePolicy.Current.Tier == GameBattleDeviceTier.Economy
                && motion != null && (motion.format == TextureFormat.ETC2_RGB || motion.format == TextureFormat.ETC2_RGBA8);
            if (motion != null)
            {
                _backgroundProperties.SetFloat(ChapterBackgroundMotionBake.EnabledId, _defaultBakedBackground ? 1f : 0f);
            }
            backgroundRenderer.SetPropertyBlock(_backgroundProperties);
            _lastBackgroundUv = Vector4.zero;

            if (_activeBackgroundChapter == 1)
            {
                UpdateBackgroundAtlasUv();
            }
        }

        private void UpdateChapterFrame(GameBattleLayout.Regions areas, Vector2 screenSize)
        {
            if (_currentBackground == null)
            {
                return;
            }
            _backgroundProperties.SetFloat(EffectTimeId, Time.unscaledTime);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _backgroundProperties.SetFloat("_Strength", _previewBackgroundStrength >= 0f ? _previewBackgroundStrength : _currentBackground.Material.GetFloat("_Strength"));
#endif
            _backgroundProperties.SetFloat(TransitionId, Mathf.Clamp01((Time.unscaledTime - _backgroundArrivalTime) / Mathf.Max(0.1f, backgroundArrivalSeconds)));
            Rect board = areas.Board;
            _backgroundProperties.SetVector(BoardRectId, new Vector4(board.x / screenSize.x, board.y / screenSize.y, board.width / screenSize.x, board.height / screenSize.y));
            backgroundRenderer.SetPropertyBlock(_backgroundProperties);
        }
        /// <summary>借用已由章节材质加载的动效图。自定义原画若与烘焙输入不同，则不能套用原章颜色差。</summary>
        private Texture2D GetCurrentMotionAtlas()
        {
            Material material = _currentBackground?.Material;
            Texture2D motion = ChapterBackgroundMotionBake.GetAtlas(material);
            if (motion == null || !string.Equals(motion.name, _currentBackground.Name + ChapterBackgroundMotionBake.Suffix, StringComparison.Ordinal))
            {
                return null;
            }
            // 第一章原画已在图集页中，不能用原材质纹理对象做相等判断。以章节原画名和实际就绪 Sprite 配对。
            if (_activeBackgroundChapter == 1)
            {
                return _currentBackground.Sprite != null ? motion : null;
            }
            return _currentBackground.Texture != null && material.GetTexture(ChapterTextureId) == _currentBackground.Texture ? motion : null;
        }

        /// <summary>先清 Renderer 再归还章节材质，动效图随持有它的原材质一起释放。</summary>
        private void RestoreOriginalBackground()
        {
            if (backgroundRenderer != null)
            {
                backgroundRenderer.sprite = null;
                backgroundRenderer.sharedMaterial = _originalBackgroundMaterial;
                backgroundRenderer.transform.localScale = _originalBackgroundScale;
                backgroundRenderer.transform.position = _originalBackgroundPosition;
                backgroundRenderer.SetPropertyBlock(null);
            }
            _currentBackground?.Dispose();
            _currentBackground = null;
            _activeBackgroundChapter = 0;
            _lastBackgroundUv = Vector4.zero;
            _backgroundProperties = null;
            _defaultBakedBackground = false;
        }
        private void DisposeChapterBackground()
        {
            ++_backgroundVersion;
            RestoreOriginalBackground();
            _pendingBackground?.Dispose();
            _pendingBackground = null;
        }
        private void OnValidate()
        {
            if (Application.isPlaying && _currentBackground != null && backgroundRenderer != null)
            {
                UploadChapterStyle();
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        private float _previewBackgroundStrength = -1f;

        /// <summary>在已装配的第四章世界背景切换水流计算位置。场景已交接时返回 false；负时间跟随场景时钟。</summary>
        internal bool TrySetSwampFlowForDiagnostics(bool vertex, float previewSeconds)
        {
            if (_currentBackground?.HasSwampFlowGrid != true || _backgroundProperties == null || backgroundRenderer == null)
            {
                return false;
            }
            // 两条路径共用同一 Sprite、相机和材质，仅改当前 Renderer 的参数。退出时按租约收尾。
            if (GetCurrentMotionAtlas() != null)
            {
                _backgroundProperties.SetFloat(ChapterBackgroundMotionBake.EnabledId, 0f);
            }
            _backgroundProperties.SetFloat(ChapterBackgroundLease.SwampVertexFlowId, vertex ? 1f : 0f);
            _backgroundProperties.SetFloat(PreviewTimeId, previewSeconds);
            backgroundRenderer.SetPropertyBlock(_backgroundProperties);
            return true;
        }

        /// <summary>在已绑定烘焙图的当前世界背景切换路径。预览秒为负时恢复运行时的画面时钟。</summary>
        internal bool TrySetBackgroundBakeForDiagnostics(bool enabled, float previewSeconds)
        {
            if (GetCurrentMotionAtlas() == null || _backgroundProperties == null || backgroundRenderer == null)
            {
                return false;
            }
            _backgroundProperties.SetFloat(ChapterBackgroundMotionBake.EnabledId, enabled ? 1f : 0f);
            _backgroundProperties.SetFloat(PreviewTimeId, previewSeconds);
            // 两种模式比较时使用同一份正式世界背景。第四章的实时对照保留上一轮顶点水流优化。
            if (_currentBackground.HasSwampFlowGrid)
            {
                _backgroundProperties.SetFloat(ChapterBackgroundLease.SwampVertexFlowId, 1f);
            }
            backgroundRenderer.SetPropertyBlock(_backgroundProperties);
            return true;
        }

        /// <summary>隔离测试归还表现参数。章节已销毁时直接返回，不能改写下一场景。</summary>
        internal void RestoreBackgroundDiagnostics()
        {
            if (!TrySetBackgroundBakeForDiagnostics(_defaultBakedBackground, -1f))
            {
                TrySetSwampFlowForDiagnostics(true, -1f);
            }
        }

        // 固定渲染时间仅用于两帧 GPU 像素差异验收，不修改战斗计时、章节或存档。
        public void SetBackgroundPreviewStrength(float strength)
        {
            _previewBackgroundStrength = strength;
        }
        public void SetBackgroundPreviewSpeed(float speed)
        {
            if (_currentBackground == null || _backgroundProperties == null)
            {
                return;
            }
            _backgroundProperties.SetFloat("_Speed", speed >= 0f ? speed : _currentBackground.Material.GetFloat("_Speed"));
            backgroundRenderer.SetPropertyBlock(_backgroundProperties);
        }
        public void SetBackgroundPreviewTime(float seconds)
        {
            if (_backgroundProperties == null)
            {
                return;
            }
            _backgroundProperties.SetFloat(PreviewTimeId, seconds);
            backgroundRenderer.SetPropertyBlock(_backgroundProperties);
        }
#endif
    }
}
