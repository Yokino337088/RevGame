using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Sprites;

namespace RevGame.Pvp
{
    /// <summary>
    /// 一张有限网格绘制象牙白棋盘、黑白棋子及全部提示。整张棋盘由RevPool租用，材质共享；
    /// 棋局改变时只上传81点数据，Shader负责呼吸/流光，不在每帧遍历围棋连通块或克隆材质。
    /// </summary>
    [RevPoolPrefab("Pvp", "PvpBoardView", Group = RevResGroup.Battle)]
    public sealed partial class PvpBoardView : MonoBehaviour
    {
        /// <summary>保存棋盘渲染器，供围棋棋盘表现读取。</summary>
        [SerializeField] private MeshRenderer boardRenderer;
        /// <summary>保存背景渲染器，供围棋棋盘表现读取。</summary>
        [SerializeField] private MeshRenderer backgroundRenderer;
        /// <summary>保存格子的一组值，由围棋棋盘表现按索引使用。</summary>
        private readonly Vector4[] _cells = new Vector4[81];
        /// <summary>保存标记的一组值，由围棋棋盘表现按索引使用。</summary>
        private readonly Vector4[] _marks = new Vector4[81];
        /// <summary>保存气数的一组值，由围棋棋盘表现按索引使用。</summary>
        private readonly int[] _liberties = new int[81];
        /// <summary>保存分析，供围棋棋盘表现读取。</summary>
        private readonly GoBoardAnalysis _analysis = new GoBoardAnalysis();
        /// <summary>保存眼位闪现帧的一组值，由围棋棋盘表现按索引使用。</summary>
        [SerializeField] private Sprite[] eyeBlinkFrames;
        // 棋盘Shader不经过SpriteRenderer，预先取四张图集副本，避免运行时反复找帧。
        private readonly Sprite[] _packedEyeFrames = new Sprite[4];
        /// <summary>保存眼位帧，供围棋棋盘表现读取。</summary>
        private int _eyeFrame = -1;
        /// <summary>保存 analyzed 核心，供围棋棋盘表现读取。</summary>
        private GoCore _analyzedCore;
        /// <summary>与缓存棋局成对检查，避免同一对象的后续手数沿用旧分析。</summary>
        private int _analyzedSequence;
        /// <summary>仅属于当前棋盘的底层标记，悬停时恢复气口和大棋角，再叠选中高亮。</summary>
        private readonly Vector4[] _baseMarks = new Vector4[GoCore.PointCount];
        /// <summary>构建格面时的只读棋局引用。新局、落子、回放和面板复用都要失效。</summary>
        private GoCore _paintedBoard;
        /// <summary>缓存生成时的棋局序号，兼顾同实例更新的教学棋盘。</summary>
        private int _paintedSequence;
        /// <summary>数字通道在气数和数子次序之间切换时必须重建。</summary>
        private bool _paintedCounting;
        /// <summary>独占的悬停试盘，换父盘时重建，绝不写入实盘。</summary>
        private GoCore _hoverTrial;
        /// <summary>保存上一个眼位，供围棋棋盘表现读取。</summary>
        private GoPointSet _previousEyes;
        /// <summary>保存眼位图集版本，供围棋棋盘表现读取。</summary>
        private int _eyeAtlasVersion;
        /// <summary>读取当前眼位版本，由所属对象在状态变化时更新。</summary>
        public int EyeVersion
        {
            get;
            private set;
        }
        /// <summary>读取当前可见眼位数量，由所属对象在状态变化时更新。</summary>
        internal int VisibleEyeCount
        {
            get;
            private set;
        }
        /// <summary>读取当前可见领地数量，由所属对象在状态变化时更新。</summary>
        internal int VisibleTerritoryCount
        {
            get;
            private set;
        }
        /// <summary>围棋棋盘表现读取的眼位已打包，由当前实例提供。</summary>
        internal bool EyePacked => _eyeFrame >= 0 && _packedEyeFrames[_eyeFrame] != null && _packedEyeFrames[_eyeFrame].packed;
        /// <summary>围棋棋盘表现读取的眼位帧名称，由当前实例提供。</summary>
        internal string EyeFrameName => _eyeFrame < 0 ? "" : eyeBlinkFrames[_eyeFrame].name;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>读取当前眼位帧已见，由所属对象在状态变化时更新。</summary>
        internal int EyeFramesSeen { get; private set; }
#endif
        /// <summary>围棋棋盘表现读取的着色器就绪，由当前实例提供。</summary>
        internal bool ShaderReady => Ready && boardRenderer.sharedMaterial.shader.isSupported;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>以正在绘制的棋盘网格边界校验 HUD，避免把预制体参考坐标误当成屏幕尺寸。</summary>
        internal object InspectControls(Transform panel, string[] paths)
        {
            if (_camera == null || boardRenderer == null)
            {
                return null;
            }
            Bounds bounds = boardRenderer.bounds;
            Rect board = Rect.MinMaxRect(bounds.min.x, bounds.min.y, bounds.max.x, bounds.max.y);
            return RevGame.UI.GameMobileLayout.InspectBoardControls(panel, _camera, board, paths);
        }

        /// <summary>复制气标记适用检查。</summary>
        internal int[] CopyLibertyMarksForCheck()
        {
            var marks = new int[GoCore.PointCount];
            for (int i = 0; i < marks.Length; i++)
            {
                marks[i] = (int)_marks[i].x;
            }
            return marks;
        }
#endif
        /// <summary>保存棋盘阻挡，供围棋棋盘表现读取；保存背景阻挡，供围棋棋盘表现读取。</summary>
        private MaterialPropertyBlock _boardBlock, _backgroundBlock;
        /// <summary>缓存着色器属性 _AnalysisPoint 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int AnalysisPointId = Shader.PropertyToID("_AnalysisPoint");
        /// <summary>缓存着色器属性 _AnalysisStarted 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int AnalysisStartedId = Shader.PropertyToID("_AnalysisStarted");
        /// <summary>保存分析点位，供围棋棋盘表现读取。</summary>
        private int _analysisPoint = -1;
        /// <summary>保存分析已开始，供围棋棋盘表现读取。</summary>
        private float _analysisStarted;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>围棋棋盘表现读取的可见分析点位，由当前实例提供。</summary>
        internal int VisibleAnalysisPoint => isActiveAndEnabled ? _analysisPoint : -1;
        /// <summary>围棋棋盘表现读取的分析着色器就绪，由当前实例提供。</summary>
        internal bool AnalysisShaderReady => ShaderReady && boardRenderer.sharedMaterial.HasProperty(AnalysisPointId);
#endif
        /// <summary>保存修订序号，供围棋棋盘表现读取；保存 hover，供围棋棋盘表现读取；保存宽度，供围棋棋盘表现读取；保存高度，供围棋棋盘表现读取。</summary>
        private int _revision = -1, _hover = -1, _width, _height;
        /// <summary>保存布局视口，供围棋棋盘表现读取。</summary>
        private Rect _layoutViewport;
        /// <summary>保存相机，供围棋棋盘表现读取。</summary>
        private Camera _camera;
        /// <summary>跟踪围棋棋盘表现的就绪是否成立。</summary>
        public bool Ready { get { return boardRenderer != null && backgroundRenderer != null && boardRenderer.sharedMaterial != null && backgroundRenderer.sharedMaterial != null && eyeBlinkFrames != null && eyeBlinkFrames.Length == 4 && eyeBlinkFrames[0] != null; } }

        /// <summary>组件启用时恢复本次可见期间需要的处理。</summary>
        private void OnEnable()
        {
            _camera = Camera.main;
            _revision = -1;
            _hover = -1;
            _width = 0;
            _eyeAtlasVersion = -1;
            _eyeFrame = -1;
            _analysisPoint = -1;
            _analysisStarted = 0;
            EyeVersion = 0;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            EyeFramesSeen = 0;
#endif
            _previousEyes = default;
            _analyzedCore = null;
            _paintedBoard = null;
            _hoverTrial = null;
            ResetExpansionMotion();
            _boardBlock = _boardBlock ?? new MaterialPropertyBlock();
            _backgroundBlock = _backgroundBlock ?? new MaterialPropertyBlock();
            if (boardRenderer != null && backgroundRenderer != null)
            {
                RestoreTheme();
            }
        }
        /// <summary>驱动真实棋盘交互与时钟效果。练习沿用正常材质，棋局变动时才重建点位标记。</summary>
        private void Update()
        {
            PvpService service = RevServices.Get<PvpService>();
            if (service == null || !Ready || _camera == null)
            {
                return;
            }
            FitCamera();
            ReadInput(service);
            if (_revision != service.Revision)
            {
                _revision = service.Revision;
                RefreshBoard(service);
            }
            GoCore core = service.DisplayCore;
            // 围住的区域按规则分析结果常显；Shader时钟只控制呼吸光，不改变落子、领地或胜负。
            bool counting = core != null && ReferenceEquals(_scoreCore, core);
            _boardBlock.SetFloat("_ShowTerritory", core != null && (service.HintsVisible || service.Tutorial != null || core.Phase == GoPhase.Scoring) ? 1 : 0);
            _boardBlock.SetFloat("_ScoreProgress", counting ? _scoreProgress : -1);
            _boardBlock.SetFloat("_Clock", Time.unscaledTime);
            // 状态只上传一个格子和动画起点。高亮不会写入棋盘数组，也不需要另建格子对象。
            int analysisPoint = service.HintsVisible ? service.AnalysisPoint : -1;
            if (_analysisPoint != analysisPoint)
            {
                _analysisPoint = analysisPoint;
                _analysisStarted = Time.unscaledTime;
            }
            _boardBlock.SetFloat(AnalysisPointId, _analysisPoint);
            _boardBlock.SetFloat(AnalysisStartedId, _analysisStarted);
            bool live = service.ReplayStep < 0;
            _boardBlock.SetFloat("_ComputerPreview", live ? service.ComputerPreviewPoint : -1);
            _boardBlock.SetFloat("_ComputerLand", live ? service.ComputerLandingPoint : -1);
            _boardBlock.SetFloat("_ComputerDrop", Mathf.Clamp01(service.ComputerLandingAge / PvpService.LandingSeconds));
            TickExpansionMotion(service);
            BindExpansionAdvice(service);
            BindEyeTexture();
            boardRenderer.SetPropertyBlock(_boardBlock);
        }
        /// <summary>屏幕变化时对齐棋盘和 HUD，让神殿原图按实际素材宽高等比铺满相机。</summary>
        private void FitCamera()
        {
            Vector2 pixels = new Vector2(_camera.pixelWidth, _camera.pixelHeight);
            if (pixels.x <= 0 || pixels.y <= 0)
            {
                return;
            }
            // 棋盘占比按 HUD 的安全设计框计算，窄窗口也保留两侧操作按钮。
            Rect viewport = RevGame.UI.GameBattleLayout.BoardViewport(pixels);
            if (_width == pixels.x && _height == pixels.y && _layoutViewport == viewport)
            {
                return;
            }
            _width = (int)pixels.x;
            _height = (int)pixels.y;
            _layoutViewport = viewport;
            float aspect = _camera.aspect;
            _camera.orthographicSize = 6.4f / viewport.height;
            float halfHeight = _camera.orthographicSize;
            Vector2 offset = (Vector2.one * .5f - viewport.center) * (halfHeight * 2f);
            _camera.transform.position = new Vector3(4 + offset.x * aspect, 4 + offset.y, -10);
            Vector3 backgroundPosition = backgroundRenderer.transform.position;
            backgroundPosition.x = _camera.transform.position.x;
            backgroundPosition.y = _camera.transform.position.y;
            backgroundRenderer.transform.position = backgroundPosition;
            float height = _camera.orthographicSize * 2f;
            Texture texture = backgroundRenderer.sharedMaterial.GetTexture("_MainTex");
            Vector2 art = texture == null ? RevGame.UI.GameBattleLayout.DesignResolution : new Vector2(texture.width, texture.height);
            Vector2 cover = RevUIViewport.FitArtworkSize(new Vector2(height * aspect, height), art, RevUIArtworkFit.Cover);
            backgroundRenderer.transform.localScale = new Vector3(cover.x, cover.y, 1f);
            _backgroundBlock.SetFloat("_Aspect", art.x / art.y);
            _backgroundBlock.SetVector("_InkViewport", new Vector4(cover.x / (height * aspect), cover.y / height, 0, 0));
            backgroundRenderer.SetPropertyBlock(_backgroundBlock);
        }
        /// <summary>将玩家点击按棋盘着色器的格界投影，保留格内偏移用于扩张重叠色块。</summary>
        private void ReadInput(PvpService service)
        {
            PvpPanel panel = RevUI.Get<PvpPanel>();
            if (panel == null || panel.IsModalOpen || service.DisplayCore == null || service.ReplayStep >= 0)
            {
                return;
            }
            bool touch = Input.touchCount > 0;
            Vector2 screen = touch ? Input.GetTouch(0).position : (Vector2)Input.mousePosition;
            // 编辑器失焦、鼠标离开Game窗口时可能返回无穷坐标；投影前拒绝，避免逐帧刷警告和伪落点。
            if (float.IsNaN(screen.x) || float.IsInfinity(screen.x) || float.IsNaN(screen.y) || float.IsInfinity(screen.y)
                || !_camera.pixelRect.Contains(screen))
            {
                if (_hover != -1)
                {
                    _hover = -1;
                    RefreshBoard(service);
                }
                return;
            }
            bool click = touch ? Input.GetTouch(0).phase == TouchPhase.Ended : Input.GetMouseButtonDown(0);
            bool overUi = EventSystem.current != null && (touch
                ? EventSystem.current.IsPointerOverGameObject(Input.GetTouch(0).fingerId)
                : EventSystem.current.IsPointerOverGameObject());
            if (overUi)
            {
                return;
            }
            Vector3 world = _camera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10));
            // 与 Shader 的 floor(boardPoint + .5) 一致，半格边界也命中同一个棋格。
            int x = Mathf.FloorToInt(world.x + .5f), y = Mathf.FloorToInt(world.y + .5f);
            int point = x >= 0 && x < 9 && y >= 0 && y < 9 ? y * 9 + x : -1;
            if (_hover != point)
            {
                _hover = point;
                RefreshBoard(service);
            }
            if (click && point >= 0)
            {
                service.SelectPoint(x, y, world.x - x, world.y - y);
            }
        }
        /// <summary>棋局或练习盘变更时上传格面、气口、提子预览和提示，复用棋盘现有材质与缓冲。</summary>
        private void RefreshBoard(PvpService service)
        {
            GoCore core = service.DisplayCore;
            bool counting = core != null && ReferenceEquals(_scoreCore, core);
            bool rebuild = core == null || !ReferenceEquals(_paintedBoard, core) ||
                _paintedSequence != core.Sequence || _paintedCounting != counting;
            if (rebuild)
            {
                _paintedBoard = core;
                _paintedSequence = core?.Sequence ?? 0;
                _paintedCounting = counting;
                _hoverTrial = null;
                System.Array.Clear(_marks, 0, _marks.Length);
                VisibleTerritoryCount = 0;
                VisibleEyeCount = 0;
                if (core == null)
                {
                    System.Array.Clear(_cells, 0, _cells.Length);
                }
            }
            else
            {
                System.Array.Copy(_baseMarks, _marks, _marks.Length);
            }
            int selected = core != null && core.Phase == GoPhase.Playing && service.ReplayStep < 0
                ? (service.SelectedPoint >= 0 ? service.SelectedPoint : _hover) : -1;
            int last = -1;
            if (core != null)
            {
                if (rebuild)
                {
                    AnalyzeBoard(core, service.ReplayStep < 0);
                    for (int i = 0; i < GoCore.PointCount; i++)
                    {
                        bool open = core.Phase == GoPhase.Playing && _analysis.OpenTerritory[i];
                        int owner = open ? 0 : _analysis.Territory[i];
                        int eye = core.Phase == GoPhase.Playing && _analysis.Eye[i] == 1 ? 1 : 0;
                        _cells[i] = new Vector4((int)core.GetStone(i), counting ? _scoreOrder[i] : _analysis.Liberties[i], owner, eye);
                        int origin = core.LargeStoneOriginAt(i);
                        int offset = i - origin;
                        int packedCorner = origin < 0 ? 0 : offset % GoCore.BoardSize + 2 * (offset / GoCore.BoardSize) + 1;
                        // 低位沿用死子标记，高位保存大棋的角编号，避免为 81 点增加一个 Shader 数组。
                        _marks[i].w = packedCorner * 2 + (core.DeadStones.Contains(i) ? 1 : 0);
                        VisibleTerritoryCount += owner == 0 ? 0 : 1;
                        VisibleEyeCount += eye;
                    }
                    // 两气以内的棋块常显气口，悬停只在这份底图上叠临时标记。
                    for (int i = 0; i < 81; i++)
                    {
                        if (_analysis.Group[i] == i && _analysis.Liberties[i] <= 2)
                        {
                            MarkLiberties(core, i);
                        }
                    }
                    System.Array.Copy(_marks, _baseMarks, _marks.Length);
                }
                int visibleMoves = service.ReplayStep >= 0 ? service.ReplayStep : service.Moves.Count;
                if (visibleMoves > 0)
                {
                    for (int i = visibleMoves - 1; i >= 0; i--)
                    {
                        PvpMove move = service.Moves[i];
                        if (move.kind == (int)GoAction.Play)
                        {
                            last = move.y * 9 + move.x;
                            break;
                        }
                    }
                }
                if (selected >= 0 && selected < 81)
                {
                    if (core.GetStone(selected) != GoSide.Empty)
                    {
                        MarkLiberties(core, selected);
                    }
                    else if ((_hoverTrial ??= core.Clone()).TryAlternativePlayFrom(core, selected, out GoPlayResult preview))
                    {
                        for (int i = 0; i < 81; i++)
                        {
                            _marks[i].y = preview.Captured.Contains(i) ? 1 : 0;
                        }
                    }
                }
                for (int i = 0; i < service.SuggestionCount; i++)
                {
                    GoHint hint = service.Suggestions[i];
                    _marks[hint.Y * 9 + hint.X].z = i + 1;
                }
                // 教学目标沿用建议点的可见标记，最近一手用正式棋盘的落子特效。
                if (service.Tutorial != null)
                {
                    int focus = service.Tutorial.FocusPoint;
                    if (focus >= 0)
                    {
                        MarkLiberties(core, focus);
                    }
                    int target = service.Tutorial.HintPoint;
                    if (target >= 0 && target < GoCore.PointCount)
                    {
                        _marks[target].z = 1;
                    }
                    last = service.Tutorial.LastPoint;
                }
            }
            if (rebuild)
            {
                _boardBlock.SetVectorArray("_Cells", _cells);
            }
            _boardBlock.SetVectorArray("_Marks", _marks);
            _boardBlock.SetFloat("_ShowHints", service.HintsVisible || service.Tutorial != null ? 1 : 0);
            _boardBlock.SetFloat("_Selected", selected);
            _boardBlock.SetFloat("_Last", core != null && core.Phase == GoPhase.Playing ? last : -1);
            _boardBlock.SetFloat("_Turn", core == null ? 1 : (int)core.Turn);
            BindExpansionPreview(service, core);
            boardRenderer.SetPropertyBlock(_boardBlock);
        }

        /// <summary>气口按所属棋块着色。黑1、白2，可合并为3，避免共用气口被最后遍历的棋块覆盖。</summary>
        private void MarkLiberties(GoCore core, int stone)
        {
            int side = (int)core.GetStone(stone);
            int count = core.CopyLiberties(stone, _liberties);
            for (int i = 0; i < count; i++)
            {
                int point = _liberties[i];
                _marks[point].x = (int)_marks[point].x | side;
            }
        }

        /// <summary>返回围棋棋盘表现的 Analyze 棋盘结果。</summary>
        private void AnalyzeBoard(GoCore core, bool live)
        {
            if (ReferenceEquals(core, _analyzedCore) && _analyzedSequence == core.Sequence)
            {
                return;
            }
            // 棋局实例变化才刷新整个分析缓冲，用户反馈与地盘、眼位使用同一份分析。
            core.Analyze(_analysis);
            _analyzedCore = core;
            _analyzedSequence = core.Sequence;
            if (live && core.Phase == GoPhase.Playing)
            {
                GoPointSet eyes = default;
                for (int i = 0; i < GoCore.PointCount; i++)
                {
                    if (_analysis.Eye[i] == 1)
                    {
                        eyes.Add(i);
                    }
                }
                if ((eyes.Low & ~_previousEyes.Low) != 0 || (eyes.High & ~_previousEyes.High) != 0)
                {
                    EyeVersion++;
                }
                _previousEyes = eyes;
            }
        }

        /// <summary>绑定眼位贴图。</summary>
        private void BindEyeTexture()
        {
            // 与六章一致：平时睁眼，短时依次闭合再睁开。整张棋盘共用时钟和图集UV。
            float age = Mathf.Repeat(Time.unscaledTime, 3.8f);
            int frame = age < 3.25f ? 0 : age < 3.35f ? 1 : age < 3.43f ? 2 : age < 3.55f ? 3 : age < 3.63f ? 2 : age < 3.73f ? 1 : 0;
            if (frame == _eyeFrame && _eyeAtlasVersion == GameSpriteAtlasService.BindingVersion)
            {
                return;
            }
            _eyeFrame = frame;
            _eyeAtlasVersion = GameSpriteAtlasService.BindingVersion;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (VisibleEyeCount > 0)
            {
                EyeFramesSeen |= 1 << frame;
            }
#endif
            Sprite sprite = _packedEyeFrames[frame] ?? eyeBlinkFrames[frame];
            _boardBlock.SetTexture("_EyeTex", sprite.texture);
            _boardBlock.SetVector("_EyeUv", DataUtility.GetOuterUV(sprite));
        }

        /// <summary>绑定眼位帧。</summary>
        internal void BindEyeFrames(GameSpriteAtlasService.ScopedAtlasLease atlas)
        {
            ReleaseEyeFrames();
            try
            {
                for (int i = 0; i < _packedEyeFrames.Length; i++)
                {
                    _packedEyeFrames[i] = atlas.GetPackedSprite(eyeBlinkFrames[i].name);
                }
            }
            catch
            {
                ReleaseEyeFrames();
                throw;
            }
        }

        /// <summary>归还眼位帧。</summary>
        internal void ReleaseEyeFrames()
        {
            for (int i = 0; i < _packedEyeFrames.Length; i++)
            {
                if (_packedEyeFrames[i] != null)
                {
                    Destroy(_packedEyeFrames[i]);
                    _packedEyeFrames[i] = null;
                }
            }
            _eyeFrame = -1;
        }

        /// <summary>对象销毁时释放组件持有的资源和回调。</summary>
        private void OnDestroy()
        {
            ReleaseEyeFrames();
        }

        /// <summary>组件停用时撤销本次启用留下的状态。</summary>
        private void OnDisable()
        {
            _revision = -1;
            _analysisPoint = -1;
            _hover = -1;
            _analyzedCore = null;
            _paintedBoard = null;
            _hoverTrial = null;
            ResetExpansionMotion();
            ResetScoreCount();
            ReleaseTheme();
            if (boardRenderer != null)
            {
                boardRenderer.SetPropertyBlock(null);
            }
            _boardBlock?.Clear();
        }
    }
}
