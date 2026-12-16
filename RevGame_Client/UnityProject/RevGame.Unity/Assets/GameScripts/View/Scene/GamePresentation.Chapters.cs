// 章节背景仅属于场景表现：每张原画使用自己的材质与 Shader，美术参数在对应材质 Inspector 中调节。
// 图片与材质按章成对租用；换章先提交完整新画面再释放旧引用，取消/退出也必须配对归还。
using System;
using RevGame.Core;
using RevGame.Flow;
using RevGame.Services;
using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.Rendering;

namespace RevGame.View
{
    /// <summary>本部分集中实现游戏表现中的章节相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class GamePresentation
    {
        /// <summary>集中处理章节背景样式，供场景表现调用。</summary>
        [Serializable]
        public sealed class ChapterBackgroundStyle
        {
            /// <summary>保存贴图名称，供场景表现读取。</summary>
            [Header("图片替换（资源系统逻辑名，不填磁盘路径）")]
            [Tooltip("图片位于 Assets/GameRes/ChapterBackground，替换同名 PNG 后重新打包即可；更改逻辑名需重新进入战斗。")]
            [InspectorName("背景图片逻辑名")] public string textureName;
            /// <summary>保存材质名称，供场景表现读取。</summary>
            [Tooltip("材质在 Material/Background 中，原画名加 _Material。主题专属参数直接在该材质上调，不由场景的公共参数覆盖。")]
            [InspectorName("独立材质逻辑名")] public string materialName;
            /// <summary>保存着色器名称，供场景表现读取。</summary>
            [Tooltip("必须与该章节专用 Shader 的声明名称一致，避免换图后误用其它章节的效果。")]
            [InspectorName("独立 Shader 名称")] public string shaderName;

            /// <summary>用给定的名称建立章节背景样式的初始状态。</summary>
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
        /// <summary>保存 village 背景，供场景表现读取。</summary>
        [Header("第 2 章 · 魔法村落（明朗阳光 / 绿金流光 / 萤火）")]
        [SerializeField] private ChapterBackgroundStyle villageBackground = DefaultBackgroundStyle(2);
        /// <summary>保存 lake 背景，供场景表现读取。</summary>
        [Header("第 3 章 · 魔法湖泊（波动 / 银蓝反光 / 焦散）")]
        [SerializeField] private ChapterBackgroundStyle lakeBackground = DefaultBackgroundStyle(3);
        /// <summary>保存沼泽背景，供场景表现读取。</summary>
        [Header("第 4 章 · 死亡沼泽（使用湖面 v1 / 黏稠暗流 / 泥泡）")]
        [SerializeField] private ChapterBackgroundStyle swampBackground = DefaultBackgroundStyle(4);
        /// <summary>保存冰霜背景，供场景表现读取。</summary>
        [Header("第 5 章 · 冰雪极地（冰封扫光 / 寒雾 / 双层飘雪）")]
        [SerializeField] private ChapterBackgroundStyle iceBackground = DefaultBackgroundStyle(5);
        /// <summary>保存 temple 背景，供场景表现读取。</summary>
        [Header("第 6 章 · 象牙金神殿（迷幻螺纹 / 慢旋符文 / 呼吸法阵）")]
        [SerializeField] private ChapterBackgroundStyle templeBackground = DefaultBackgroundStyle(6);
        /// <summary>保存背景棋盘保护，供场景表现读取。</summary>
        [Header("背景可读性与换章演出")]
        [Tooltip("棋盘内减弱光束、雪花及扭曲，外围保留完整效果；不会给棋盘盖黑色遮罩。")]
        [Range(0f, 1f)][SerializeField] private float backgroundBoardProtection = 0.82f;
        /// <summary>背景到达，单位为秒。</summary>
        [Tooltip("换章短暂的柔和光晕过渡，纯表现时长，不暂停额外的玩法时间。")]
        [Range(0.1f, 2f)][SerializeField] private float backgroundArrivalSeconds = 0.85f;

        /// <summary>章节背景根节点使用的固定文字或标识。</summary>
        public const string ChapterBackgroundRoot = "ChapterBackground";

        /// <summary>第一章世界与剧情共用的 Shader 名称，用于限定已验证的深度路径。</summary>
        private const string FirstChapterBackgroundShader = "RevGame/Background/Chapter01_Tutorial";
        /// <summary>只在场景装配时借棋盘组件；准备门禁高频读取不反复GetComponent。</summary>
        private BoardView _backgroundBoard;
        /// <summary>标记是否章节背景就绪。</summary>
        public bool IsChapterBackgroundReady
        {
            get
            {
                // Boss回合首次加载关键帧也属于画面就绪，不能在美术还没到时消耗准备/战斗时间。
                return _chapterReady && (_backgroundBoard == null || _backgroundBoard.IsBossArtReady);
            }
        }
        /// <summary>提供场景表现中背景章节的当前值。</summary>
        public int BackgroundChapter
        {
            get
            {
                return _activeBackgroundChapter;
            }
        }
        /// <summary>提供场景表现中背景贴图名称的当前值。</summary>
        public string BackgroundTextureName
        {
            get
            {
                return _currentBackground == null ? "Original" : _currentBackground.Name;
            }
        }
        /// <summary>提供场景表现中背景加载错误的当前值。</summary>
        public string BackgroundLoadError
        {
            get
            {
                return _backgroundError;
            }
        }
        /// <summary>提供场景表现中背景渲染器的当前值。</summary>
        public SpriteRenderer BackgroundRenderer
        {
            get
            {
                return backgroundRenderer;
            }
        }
        /// <summary>保存待处理背景，供场景表现读取。</summary>
        private ChapterBackgroundLease _pendingBackground;
        /// <summary>保存当前背景，供场景表现读取。</summary>
        private ChapterBackgroundLease _currentBackground;
        /// <summary>跟踪场景表现的章节就绪是否成立。</summary>
        private bool _chapterReady = true;
        /// <summary>保存 requested 背景章节，供场景表现读取。</summary>
        private int _requestedBackgroundChapter;
        /// <summary>保存生效背景章节，供场景表现读取。</summary>
        private int _activeBackgroundChapter;
        /// <summary>保存背景版本，供场景表现读取。</summary>
        private int _backgroundVersion;
        /// <summary>保存背景到达时间，供场景表现读取。</summary>
        private float _backgroundArrivalTime;
        /// <summary>保存原有设置背景缩放比例，供场景表现读取。</summary>
        private Vector3 _originalBackgroundScale;
        /// <summary>保存原有设置背景位置，供场景表现读取。</summary>
        private Vector3 _originalBackgroundPosition;
        /// <summary>世界背景的非缩放秒数，表现层每帧填写。</summary>
        private static readonly int EffectTimeId = RevShader.Id("_EffectTime");
        /// <summary>章节交接后从0到1增长的入场量。</summary>
        private static readonly int TransitionId = RevShader.Id("_Transition");
        /// <summary>当前画幅中归一化的棋盘矩形。</summary>
        private static readonly int BoardRectId = RevShader.Id("_BoardRect");
        /// <summary>该材质已写入的棋盘区域。换章时失效，窗口或安全区改变时写入。</summary>
        private Vector4 _lastBackgroundBoardRect;
        /// <summary>最近写入的入场进度。进度到达终点后仍按帧推进时钟，但无需重复写同一个入场值。</summary>
        private float _lastBackgroundTransition;
        /// <summary>Shader实际采样的章节原画或图集页。</summary>
        private static readonly int ChapterTextureId = RevShader.Id("_ChapterTex");
        /// <summary>固定验收时间。负数让Shader继续用原时钟。</summary>
        private static readonly int PreviewTimeId = RevShader.Id("_PreviewTime");
        /// <summary>控制棋盘下方的背景对比范围。</summary>
        private static readonly int BoardProtectionId = RevShader.Id("_BoardProtection");
        /// <summary>原画宽高比，材质按此矫正坐标。</summary>
        private static readonly int AspectId = RevShader.Id("_Aspect");
        /// <summary>控制背景装饰动效，不改变棋盘或风险提示。</summary>
        private float _baseStrength;
        /// <summary>用于同口径画面对照的动效强度。</summary>
        private static readonly int StrengthId = RevShader.Id("_Strength");
        /// <summary>最近应用的测试强度。编辑器修改检测与正常帧共用，无改动时跳过属性写入。</summary>
        private float _lastBackgroundStrength;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>用于同口径画面对照的播放速度。</summary>
        private static readonly int SpeedId = RevShader.Id("_Speed");
#endif
        /// <summary>初始化章节背景。</summary>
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
        /// <summary>在章节准备回调中更新场景表现相关状态。</summary>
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
                        shaderName = FirstChapterBackgroundShader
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

        /// <summary>返回场景表现的背景样式结果。</summary>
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
        /// <summary>在提交下一章之前记录旧景绘制输入。刚结束剧情时先交还世界层，让前景和格子各自就绪。</summary>
        internal ChapterPassage CaptureChapterPassage(Material template, int source, int destination)
        {
            if (_released || boardCamera == null || !boardCamera.isActiveAndEnabled || _backgroundBoard == null ||
                _activeBackgroundChapter != source || _backgroundBoard.SurfaceChapter != source)
            {
                throw new InvalidOperationException("上一章的相机、棋格与背景还未交付");
            }
            UpdateStoryWorld();
            FitCamera();
            Rect pixels = _layoutRegions.Board;
            var rect = new Rect(pixels.x / _layoutPixels.x, pixels.y / _layoutPixels.y,
                pixels.width / _layoutPixels.x, pixels.height / _layoutPixels.y);
            return new ChapterPassage(boardCamera, template, destination, rect, backgroundRenderer,
                _backgroundBoard.PassageSurfaces(), source);
        }

        /// <summary>新章原画、81 格的新材质和开局棋子同时就绪才可揭幕。错误交给原有场景提示。</summary>
        internal bool CanRevealChapter(int chapter)
        {
            return !_released && _activeBackgroundChapter == chapter && IsChapterBackgroundReady &&
                _backgroundBoard != null && _backgroundBoard.SurfaceChapter == chapter && _backgroundBoard.IsReady;
        }

        /// <summary>格面或原画的原始错误供转场等待方及时撤去旧画面。</summary>
        internal bool ChapterArtFailed => !string.IsNullOrEmpty(_backgroundError) || !string.IsNullOrEmpty(_backgroundBoard?.LoadError);

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>读取棋盘已经接管的实际格面章节，用于对照背景和转场时序。</summary>
        internal int BoardSurfaceChapter => _backgroundBoard == null ? 0 : _backgroundBoard.SurfaceChapter;
#endif

        /// <summary>应用章节背景。</summary>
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
        /// <summary>加载并提交当前代章节背景。各端共用第四章水流网格，换章与退场按租约归还旧图。</summary>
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
                ChapterBackgroundLease oldLease = _currentBackground;
                BindChapterBackground(lease, chapter, Time.unscaledTime);
                _pendingBackground = null;
                // 正式换章的旧原画和图集页由过场接管，最后一帧画完再释放。GM 预览另有原场地所有者。
                if (oldLease != null && _storyFlow?.ActiveChapterPassage is ChapterPassage passage)
                {
                    passage.RetainBackground(oldLease);
                }
                else if (oldLease != null)
                {
                    // 普通切换在新 Renderer 接管后清理。纸片过场在最后一次绘制结束后再执行这一步。
                    oldLease.Dispose();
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
        /// <summary>将当前租约提交给 Renderer 和格面深度。正式切章及预览均使用真实章节的绘制参数。</summary>
        private void BindChapterBackground(ChapterBackgroundLease lease, int chapter, float arrivalTime)
        {
            bool useSwampFlowGrid = chapter == 4 && backgroundRenderer.drawMode == SpriteDrawMode.Simple;
            Sprite sprite = lease.GetRendererSprite(useSwampFlowGrid);

            _currentBackground = lease;
            _activeBackgroundChapter = chapter;
            backgroundRenderer.sprite = sprite;
            backgroundRenderer.sharedMaterial = lease.Material;

            if (chapter == 1)
            {
                backgroundRenderer.transform.localScale = _originalBackgroundScale;
                backgroundRenderer.transform.position = _originalBackgroundPosition;
            }
            _backgroundArrivalTime = arrivalTime;
            UploadChapterStyle();
            FitCamera();
            // 第 2～6 章显式声明 LEqual。第一章借用 uGUI 的深度状态，只在已验证的 DX11 世界相机挂接。
            bool useBoardDepth = chapter > 1 || (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11
                && lease.Material.shader.name == FirstChapterBackgroundShader);
            _backgroundBoard?.BindBackgroundDepth(useBoardDepth ? boardCamera : null, backgroundRenderer.transform.position.z);
        }

        /// <summary>把当前章节已经载入的原画借给特写舞台。第一章取图集矩形，其余章使用独立原图。</summary>
        internal void BindPortraitScenery(PieceView actor, int chapter)
        {
            if (actor == null || _currentBackground == null || chapter != _activeBackgroundChapter)
            {
                return;
            }
            Sprite sprite = _currentBackground.Sprite;
            Vector4 rect = new Vector4(0, 0, 1, 1);
            Texture2D texture = _currentBackground.Texture;
            if (chapter == 1)
            {
                Vector4 outer = UnityEngine.Sprites.DataUtility.GetOuterUV(sprite);
                rect = new Vector4(outer.x, outer.y, outer.z - outer.x, outer.w - outer.y);
                texture = sprite.texture;
            }
            actor.BindPortraitScenery(texture, rect);
        }

        /// <summary>先清旧参数和提交记录，再一次装配原画及实时参数。后续帧按变化更新画面输入。</summary>
        private void UploadChapterStyle()
        {
            if (_backgroundProperties == null)
            {
                _backgroundProperties = new RevShaderBlock();
            }
            // 世界 SpriteRenderer 的 _MainTex 由内部绘制批次管理。使用项目显式纹理属性，避免取到白色默认纹理。
            _backgroundProperties.Clear();
            Texture2D artTexture = _activeBackgroundChapter == 1 ? _currentBackground.Sprite.texture : _currentBackground.Texture;
            _backgroundProperties.SetTexture(ChapterTextureId, artTexture);
            _lastBackgroundAtlasPage = _activeBackgroundChapter == 1 ? artTexture : null;
            // Shader/速度/颜色等由当前独立材质决定；参数块只持有场景时钟、图片与棋盘布局。
            _backgroundProperties.SetFloat(EffectTimeId, Time.unscaledTime);
            _backgroundProperties.SetFloat(BoardProtectionId, backgroundBoardProtection);
            _backgroundProperties.SetFloat(AspectId, _currentBackground.Sprite.rect.width / _currentBackground.Sprite.rect.height);
            _backgroundProperties.SetFloat(PreviewTimeId, -1f);
            if (_currentBackground.HasSwampFlowGrid)
            {
                // 标记放在世界渲染器的参数块。剧情 RawImage 使用原材质默认值，照常按像素算水流。
                _backgroundProperties.SetFloat(ChapterBackgroundLease.SwampVertexFlowId, 1f);
            }
            // 正式表现各端按同一个时钟计算完整动效。固定周期的预烘图只留给诊断对照。
            if (_currentBackground.Material.HasProperty(ChapterBackgroundMotionBake.EnabledId))
            {
                _backgroundProperties.SetFloat(ChapterBackgroundMotionBake.EnabledId, 0f);
            }
            _lastBackgroundUv = Vector4.zero;
            _lastBackgroundBoardRect = Vector4.zero;
            _lastBackgroundTransition = float.NaN;
            _baseStrength = _currentBackground.Material.GetFloat(StrengthId);
            _lastBackgroundStrength = float.NaN;

            if (_activeBackgroundChapter == 1)
            {
                UpdateBackgroundAtlasBinding(_currentBackground.Sprite);
            }
            _backgroundProperties.ApplyTo(backgroundRenderer);
        }

        /// <summary>每帧保留原效果时钟，静态的棋盘范围和已结束的入场只在变化时写入。图集与本帧参数一次提交。</summary>
        private void UpdateChapterFrame(Sprite background, GameBattleLayout.Regions areas, Vector2 screenSize)
        {
            if (_currentBackground == null)
            {
                return;
            }
            float time = Time.unscaledTime;
            var budget = RevGame.Services.GameDisplaySettings.Budget;
            bool motion = budget.Enabled(Revolution.RevVisualMute.Background);
            _backgroundProperties.SetFloat(EffectTimeId, motion ? time : 0f);
            float strength = motion ? _baseStrength * budget.EffectBudget(55, 80, 100) / 100f : 0f;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (_previewBackgroundStrength >= 0f)
            {
                strength = _previewBackgroundStrength;
            }
#endif
            if (!_lastBackgroundStrength.Equals(strength))
            {
                _lastBackgroundStrength = strength;
                _backgroundProperties.SetFloat(StrengthId, strength);
            }
            float transition = Mathf.Clamp01((time - _backgroundArrivalTime) / Mathf.Max(0.1f, backgroundArrivalSeconds));
            if (!_lastBackgroundTransition.Equals(transition))
            {
                _lastBackgroundTransition = transition;
                _backgroundProperties.SetFloat(TransitionId, transition);
            }
            Rect board = areas.Board;
            var boardRect = new Vector4(board.x / screenSize.x, board.y / screenSize.y, board.width / screenSize.x, board.height / screenSize.y);
            if (!_lastBackgroundBoardRect.Equals(boardRect))
            {
                _lastBackgroundBoardRect = boardRect;
                _backgroundProperties.SetVector(BoardRectId, boardRect);
            }
            if (_activeBackgroundChapter == 1)
            {
                UpdateBackgroundAtlasBinding(background);
            }
            _backgroundProperties.ApplyTo(backgroundRenderer);
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>为诊断借用材质已加载的动效图。自定义原画若与烘焙输入不同，则不能套用原章颜色差。</summary>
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
#endif

        /// <summary>先清 Renderer 再归还章节材质，动效图随持有它的原材质一起释放。</summary>
        private void RestoreOriginalBackground()
        {
            if (backgroundRenderer != null)
            {
                backgroundRenderer.sprite = null;
                backgroundRenderer.sharedMaterial = _originalBackgroundMaterial;
                backgroundRenderer.transform.localScale = _originalBackgroundScale;
                backgroundRenderer.transform.position = _originalBackgroundPosition;
                RevShader.ClearOverrides(backgroundRenderer);
            }
            // 参数缓冲也借着原图。先清除绘制与本地缓存的引用，再归还章节资源。
            _backgroundProperties?.Clear();
            _currentBackground?.Dispose();
            _currentBackground = null;
            _activeBackgroundChapter = 0;
            _lastBackgroundUv = Vector4.zero;
            _lastBackgroundAtlasPage = null;
            _backgroundProperties = null;
        }
        /// <summary>执行释放章节背景，处理本次场景表现操作。</summary>
        private void DisposeChapterBackground()
        {
            ++_backgroundVersion;
            RestoreOriginalBackground();
            _pendingBackground?.Dispose();
            _pendingBackground = null;
        }
        /// <summary>在校验回调中更新场景表现相关状态。</summary>
        private void OnValidate()
        {
            if (Application.isPlaying && _currentBackground != null && backgroundRenderer != null)
            {
                UploadChapterStyle();
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>保存预览背景强度，供场景表现读取。</summary>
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
            _backgroundProperties.ApplyTo(backgroundRenderer);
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
            _backgroundProperties.ApplyTo(backgroundRenderer);
            return true;
        }

        /// <summary>隔离测试归还表现参数。章节已销毁时直接返回，不能改写下一场景。</summary>
        internal void RestoreBackgroundDiagnostics()
        {
            if (!TrySetBackgroundBakeForDiagnostics(false, -1f))
            {
                TrySetSwampFlowForDiagnostics(true, -1f);
            }
        }

        // 固定渲染时间仅用于两帧 GPU 像素差异验收，不修改战斗计时、章节或存档。
        public void SetBackgroundPreviewStrength(float strength)
        {
            _previewBackgroundStrength = strength;
        }
        /// <summary>为预览提交一个速度。负值恢复材质默认值，章节已离场时保持原样。</summary>
        public void SetBackgroundPreviewSpeed(float speed)
        {
            if (_currentBackground == null || _backgroundProperties == null)
            {
                return;
            }
            _backgroundProperties.SetFloat(SpeedId, speed >= 0f ? speed : _currentBackground.Material.GetFloat(SpeedId));
            _backgroundProperties.ApplyTo(backgroundRenderer);
        }
        /// <summary>冻结预览用的Shader时间。负值恢复场景时钟，只在当前章节已装配时提交。</summary>
        public void SetBackgroundPreviewTime(float seconds)
        {
            if (_backgroundProperties == null)
            {
                return;
            }
            _backgroundProperties.SetFloat(PreviewTimeId, seconds);
            _backgroundProperties.ApplyTo(backgroundRenderer);
        }
#endif
    }
}
