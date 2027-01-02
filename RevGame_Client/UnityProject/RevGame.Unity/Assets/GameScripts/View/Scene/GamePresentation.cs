// ============================================================
// GamePresentation.cs —— 场景中的大流程表现接线。
// GameFlow 只切状态和域；本组件负责显示/隐藏棋盘、打开局外面板、适配相机。
// 大厅不保留战斗画面，离开战斗时 BoardView.OnDisable 会归还所有棋子和格子。
// ============================================================
using RevGame.Core;
using RevGame.Flow;
using RevGame.UI;
using Revolution;
using UnityEngine;
using System;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>在场景表现中保存或提交游戏表现用到的数据。</summary>
    public sealed partial class GamePresentation : MonoBehaviour
    {
        /// <summary>场景表现场景或预制体中用于棋盘根节点的节点。</summary>
        [Header("场景接线 · 棋盘根节点与渲染相机")]
        [SerializeField]
        private GameObject boardRoot;
        /// <summary>保存棋盘相机，供场景表现读取。</summary>
        [SerializeField]
        private Camera boardCamera;
        /// <summary>StartScene专用场景画面；GameScene不绑定，不把大厅角色资源带进战斗。</summary>
        [SerializeField] private LobbySceneView lobbyScene;
        /// <summary>保存背景渲染器，供场景表现读取。</summary>
        [Header("章节背景渲染节点（图片、材质全部按章加载）")]
        [Tooltip("场景不直接引用背景 Sprite/专属材质；第 1 章经图集服务绑定，其余章按逻辑名异步加载。")]
        [SerializeField]
        private SpriteRenderer backgroundRenderer;
        /// <summary>
        /// 是否让背景按相机自动铺满。默认关闭：尊重场景里手动设置的位置与（可能非等比的）缩放，
        /// 每帧只同步图集 UV；只有需要背景跟随任意屏幕比例自动铺满时才在 Inspector 勾上。
        /// </summary>
        [Tooltip("勾上=按相机自动铺满背景（等比缩放并居中对齐相机）；关闭=保留场景里手动设置的尺寸，只同步图集UV")]
        [SerializeField]
        private bool fitBackgroundToCamera;
        /// <summary>跟踪场景表现的已释放是否成立。</summary>
        private bool _released;
        // 安全区布局只依赖屏幕/比例。相机震动和Boss特写仍每帧叠加，不能缓存最终相机位置。
        // 上一渲染相机像素宽高，不是桌面分辨率；Game窗口尺寸变化后重算棋盘安全布局。
        private Vector2 _layoutPixels;
        /// <summary>上次从设备取得的归一化安全区。尺寸、画幅或安全区有变化时才重新内接棋盘设计框。</summary>
        private Rect _layoutSafe;
        // 上次宽高比和计算得到的正交相机半高（世界单位）；几何输入未变时复用计算结果。
        private float _layoutAspect, _layoutCameraSize;
        // 缓存的棋盘/HUD区域矩形，单位像素；相机与UI使用相同比例，避免缩放时布局错位。
        private GameBattleLayout.Regions _layoutRegions;
        // 未叠加镜头震动/主将特写的基础相机中心（世界坐标）。缓存最终位置会使动态震动失效。
        private Vector2 _layoutCameraCenter;
        /// <summary>当前屏幕的异步装配版本；快速切换时旧面板加载回调不能覆盖新屏幕。</summary>
        private int _screenVersion;
        /// <summary>保存就绪画面，供场景表现读取。</summary>
        private GameScreen _readyScreen = GameScreen.Exit;
        /// <summary>保存加载错误，供场景表现读取。</summary>
        private string _loadError;
        // 背景失败由过场流程显示；实际材质由当前章节租约持有，节点默认材质只用于退出清空。
        private string _backgroundError;
        /// <summary>场景表现为原有设置背景材质使用的材质。</summary>
        private Material _originalBackgroundMaterial;
        /// <summary>背景只有一张，允许独立参数块；棋子/弹道仍共享参数以保留合批。</summary>
        private RevShaderBlock _backgroundProperties;
        /// <summary>上次写入的图集矩形，迟到的绑定改变矩形时与本帧时钟一起提交。</summary>
        private Vector4 _lastBackgroundUv;
        /// <summary>第一章最近绑定的实际图集页。章节交接时解除借用，避免同 UV 的换页继续读旧图。</summary>
        private Texture2D _lastBackgroundAtlasPage;
        /// <summary>实际图集页中的原画像素区域。启动时缓存Shader属性编号。</summary>
        private static readonly int ArtUvRectId = RevShader.Id("_ArtUvRect");
        /// <summary>当前场景的剧情状态来源。只在装配时取得，渲染前直接读取是否播放。</summary>
        private GameFlow _storyFlow;
        /// <summary>TagManager 中只给剧情背景使用的相机层。负数表示本场景未接入此表现。</summary>
        private int _storyBackdropLayer = -1;
        /// <summary>剧情是否已经为当前相机接管世界可见范围。只在开始和结束时写渲染设置。</summary>
        private bool _storyWorldHidden;
        /// <summary>进入剧情前的相机遮罩。退出、停用时按原值归还。</summary>
        private int _storyPreviousCameraMask;
        /// <summary>进入剧情前的背景图层。退场前恢复，避免背景落在旧相机遮罩外。</summary>
        private int _storyPreviousBackgroundLayer;

        /// <summary>组件启用时恢复本次可见期间需要的处理。</summary>
        private void OnEnable()
        {
            // 相机真正渲染前再核对一次布局：拖动窗口时不能等 0.25 秒计时器才适配新尺寸。
            // Game 与 Simulator 的目标尺寸也可能不同，使用当前相机的像素大小，不用上次窗口的快照。
            Camera.onPreCull += OnCameraRendering;
        }
        /// <summary>停止接管本相机，复位剧情遮罩和战斗镜头影响。</summary>
        private void OnDisable()
        {
            Camera.onPreCull -= OnCameraRendering;
            RestoreStoryWorld();
            ClearBossFocus();
            ClearEnergyShake();
        }
        /// <summary>在实际相机剔除前更新剧情可见范围，保证状态变化的第一张显示帧即生效。</summary>
        private void OnCameraRendering(Camera camera)
        {
            if (camera == boardCamera)
            {
                UpdateStoryWorld();
                FitCamera();
            }
        }
        /// <summary>装配当前场景的表现订阅和剧情相机层，首帧沿用流程持有的剧情状态。</summary>
        private void Start()
        {
            if (lobbyScene != null)
            {
                Application.lowMemory += TrimMenuAssets;
            }
            RevEvent.AddEventListener<GameScreen>(Events.ScreenChanged, OnScreen, owner: this);
            RevEvent.AddEventListener<EnergyBombInfo>(Events.EnergyBombImpact, OnEnergyImpact, owner: this);
            RevEvent.AddEventListener<BattleHitInfo>(Events.BattleHit, OnBossSkillHit, owner: this);
            RevEvent.AddEventListener<int>(Events.PhaseEnterPrepare, _ => ClearEnergyShake(), owner: this);
            RevEvent.AddEventListener<GameSide>(Events.PhaseEnterSettle, _ => ClearEnergyShake(), owner: this);
            InitializeChapterBackground();
            if (boardRoot != null && boardCamera != null && backgroundRenderer != null)
            {
                _storyFlow = RevServices.Get<GameFlow>();
                _storyBackdropLayer = LayerMask.NameToLayer("StoryBackdrop");
            }
            // GameBootstrap 在配置表就绪后发出首次 ScreenChanged，此前不提前开放操作。
            FitCamera();
        }

        /// <summary>剧情时只绘制场景背景以及原相机承担的 UI。棋盘组件保持活动，继续完成初始化和资源交接。</summary>
        private void UpdateStoryWorld()
        {
            bool hide = _storyBackdropLayer >= 0 && _storyFlow != null && _storyFlow.IsStoryPlaying
                && backgroundRenderer != null;
            if (hide == _storyWorldHidden)
            {
                return;
            }
            if (!hide)
            {
                RestoreStoryWorld();
                return;
            }

            // 先保存原遮罩和背景层，再只把背景暂迁到独立层。棋盘、棋子与战斗特效保持原层，剔除阶段直接排除。
            _storyPreviousCameraMask = boardCamera.cullingMask;
            _storyPreviousBackgroundLayer = backgroundRenderer.gameObject.layer;
            backgroundRenderer.gameObject.layer = _storyBackdropLayer;
            boardCamera.cullingMask = (1 << _storyBackdropLayer) | (_storyPreviousCameraMask & LayerMask.GetMask("UI"));
            _storyWorldHidden = true;
            if (_backgroundBoard != null)
            {
                _backgroundBoard.StoryPresentationHidden = true;
            }
        }

        /// <summary>剧情完成、跳过或场景停用时归还原相机与背景设置，并恢复棋盘的逐帧表现。</summary>
        private void RestoreStoryWorld()
        {
            if (!_storyWorldHidden)
            {
                return;
            }
            _storyWorldHidden = false;
            if (boardCamera != null)
            {
                boardCamera.cullingMask = _storyPreviousCameraMask;
            }
            if (backgroundRenderer != null)
            {
                backgroundRenderer.gameObject.layer = _storyPreviousBackgroundLayer;
            }
            if (_backgroundBoard != null)
            {
                _backgroundBoard.StoryPresentationHidden = false;
            }
        }
        /// <summary>在剔除前同步大厅遮挡或棋盘布局，震动和特写只合成一次，再提交实际变化的姿态。</summary>
        private void FitCamera()
        {
            if (lobbyScene != null)
            {
                lobbyScene.RefreshVisibility();
                lobbyScene.FitCamera();
                return;
            }
            // 棋盘必须同时放得进横向与纵向；窄窗口不能仅固定 orthographicSize 导致两侧被裁。
            if (boardCamera == null)
            {
                return;
            }
            float aspect = Mathf.Max(0.1f, boardCamera.aspect);
            // 与手牌/HUD 使用相同安全区域。这里用像素计算，UI 用画布单位计算，比例完全一致。
            Vector2 screenSize = new Vector2(boardCamera.pixelWidth, boardCamera.pixelHeight);

            if (screenSize.x < 1f || screenSize.y < 1f)
            {
                return;
            }
            Rect safe = GameBattleLayout.SafeViewport();

            // 完整几何输入没变就沿用_cameraSize/center/regions，省掉同一帧多次布局计算。
            // 退出场景这些字段随组件释放；新场景重新计算，不设全局静态布局草稿。
            if (_layoutPixels != screenSize || _layoutSafe != safe || _layoutAspect != aspect)
            {
                _layoutPixels = screenSize;
                _layoutSafe = safe;
                _layoutAspect = aspect;
                Rect boardViewport = GameBattleLayout.FitBoardViewport(screenSize, safe);
                _layoutRegions = GameBattleLayout.Calculate(screenSize, boardViewport);
                float boardFraction = _layoutRegions.Board.height / screenSize.y;
                _layoutCameraSize = Consts.BoardSize * Consts.CellSize / (2f * boardFraction);
                Vector2 center = _layoutRegions.Board.center;
                _layoutCameraCenter = new Vector2((0.5f - center.x / screenSize.x) * _layoutCameraSize * 2f * aspect,
                    (0.5f - center.y / screenSize.y) * _layoutCameraSize * 2f);
            }
            GameBattleLayout.Regions areas = _layoutRegions;
            Transform cameraTransform = boardCamera.transform;
            Vector3 previousPosition = cameraTransform.position;
            Vector3 cameraPosition = new Vector3(_layoutCameraCenter.x, _layoutCameraCenter.y, previousPosition.z) + EnergyShakeOffset();
            float cameraSize = _layoutCameraSize;
            // 在 C# 值上先叠震动再做特写。减少原生 Transform 写入，同时保留演出顺序。
            ApplyBossFocus(ref cameraPosition, ref cameraSize);
            if (_ownsPortraitRotation)
            {
                Quaternion rotation = _beforePortraitRotation * Quaternion.Euler(0f, 0f, _portraitRoll);
                if (cameraTransform.rotation != rotation)
                {
                    cameraTransform.rotation = rotation;
                }
            }
            if (!cameraPosition.Equals(previousPosition))
            {
                cameraTransform.position = cameraPosition;
            }
            if (!cameraSize.Equals(boardCamera.orthographicSize))
            {
                boardCamera.orthographicSize = cameraSize;
            }

            Sprite background = backgroundRenderer == null ? null : backgroundRenderer.sprite;
            if (background != null)
            {
                UpdateChapterFrame(background, areas, screenSize);
                // 窗口形状或安全区变化时，章节背景始终填满相机画幅。
                bool coverViewport = fitBackgroundToCamera || _activeBackgroundChapter > 0;
                if (coverViewport)
                {
                    // ★ 旧场景曾把背景设成Sliced；它实际绘制size，而旧代码却按sprite.bounds计算，导致留白。
                    // 统一使用完整矩形Sprite，缩放才与下面的源图尺寸一一对应；背景不参与安全区内缩。
                    if (backgroundRenderer.drawMode != SpriteDrawMode.Simple)
                    {
                        backgroundRenderer.drawMode = SpriteDrawMode.Simple;
                    }
                    // ★ 用同一个比例同时缩放宽和高，背景中的房屋才不会被拉扁。
                    // 取宽、高需要的缩放中较大的一个，保证填满窗口；多出来的部分由相机自然裁掉。
                    Bounds spriteBounds = background.bounds;
                    float height = cameraSize * 2f;
                    float width = height * aspect;
                    float coverHeight = height;
                    if (Mathf.Abs(_portraitRoll) > .001f)
                    {
                        // 相机绕视轴倾斜，背景留在世界坐标。外接矩形保证超宽屏的角也有原画。
                        float angle = _portraitRoll * Mathf.Deg2Rad;
                        float cos = Mathf.Abs(Mathf.Cos(angle));
                        float sin = Mathf.Abs(Mathf.Sin(angle));
                        coverHeight = height * cos + width * sin;
                        width = width * cos + height * sin;
                    }
                    float scale = Mathf.Max(width / spriteBounds.size.x, coverHeight / spriteBounds.size.y) * 1.02f;
                    Transform backdrop = backgroundRenderer.transform;
                    Vector3 targetScale = Vector3.one * scale;
                    if (!targetScale.Equals(backdrop.localScale))
                    {
                        backdrop.localScale = targetScale;
                    }
                    // 背景Pivot不一定在中心，扣掉缩放后的bounds.center，确保四边总围绕相机而非图片锚点。
                    Vector3 pivotOffset = spriteBounds.center * scale;
                    Vector3 targetPosition = new Vector3(cameraPosition.x - pivotOffset.x, cameraPosition.y - pivotOffset.y, 5f);
                    if (!targetPosition.Equals(backdrop.position))
                    {
                        backdrop.position = targetPosition;
                    }
                }
            }
        }
        /// <summary>
        /// 只修改背景拥有的参数草稿。图集晚绑定后同一个 Sprite 可能换页或换 UV，由调用方连同时间一次提交。
        /// </summary>
        private void UpdateBackgroundAtlasBinding(Sprite sprite)
        {
            Texture2D page = sprite.texture;
            if (page != null && _lastBackgroundAtlasPage != page)
            {
                _lastBackgroundAtlasPage = page;
                _backgroundProperties.SetTexture(ChapterTextureId, page);
            }
            Vector4 outer = UnityEngine.Sprites.DataUtility.GetOuterUV(sprite);
            Vector4 rect = new Vector4(outer.x, outer.y, outer.z - outer.x, outer.w - outer.y);
            if (_lastBackgroundUv.Equals(rect))
            {
                return;
            }
            _lastBackgroundUv = rect;
            _backgroundProperties.SetVector(ArtUvRectId, rect);
        }
        /// <summary>状态机退出时先撤销本页等待者。随后关闭作用域会同步完成取消票据，早于下一次切页广播。</summary>
        internal void InvalidateMenu()
        {
            // 大厅退域会立即释放本页预取。换页前由场景只接手已经预热完成的选关预制体。
            if (_readyScreen == GameScreen.Home && !_released && lobbyScene != null && !_trimmed)
            {
                KeepMenuAsset<LevelSelectPanel>(ref _levelsAsset);
            }
            ++_screenVersion;
            _readyScreen = GameScreen.Exit;
            _loadError = null;
        }

        /// <summary>先作废上一代等待者，再关闭旧页并开始当前画面的装配。</summary>
        private void OnScreen(GameScreen screen)
        {
            InvalidateMenu();
            int version = _screenVersion;

            if (screen == GameScreen.Battle)
            {
                ApplyChapterBackground(RevServices.GetRequired<RevGame.Services.IBattleService>().Chapter);
            }
            if (boardRoot != null)
            {
                boardRoot.SetActive(screen == GameScreen.Battle);
            }
            RevUI.Close<HomePanel>();
            RevUI.Close<LevelSelectPanel>();
            RevUI.Close<TutorialPanel>();

            if (screen == GameScreen.Home || screen == GameScreen.LevelSelect)
            {
                ShowMenuAsync(screen, version);
            }
            else if (screen == GameScreen.Battle && boardRoot == null)
            {
                _loadError = "战斗场景没有接上棋盘根节点";
            }
        }

        /// <summary>当前页面只有在本代票据已交付且面板仍打开时才允许操作。</summary>
        internal bool MenuReady(GameScreen screen)
        {
            return !_released && _readyScreen == screen && _loadError == null
                && (screen == GameScreen.Home ? RevUI.IsOpen<HomePanel>() : RevUI.IsOpen<LevelSelectPanel>());
        }

        /// <summary>保留当前代次的真实装配失败，供诊断与交接读取。</summary>
        internal string MenuError => _loadError;

        /// <summary>大厅两个页面共享的现有图集，按场景首屏成功后的绑定代次复用。</summary>
        private static readonly string[] MenuAtlases = { "UIMenus", "UIBattle" };
        /// <summary>只保留预制体引用，不缓存打开过的界面实例。</summary>
        private RevResLease _homeAsset;
        /// <summary>离开大厅时接手已加载的选关预制体，首次未命中时由实际开窗补齐。</summary>
        private RevResLease _levelsAsset;
        /// <summary>大厅和选关共用的核心设置预制体。仅当前场景保留引用，不跨场景持有 UI 或业务会话。</summary>
        private RevResLease _settingsAsset;
        /// <summary>最后一次请求准备的宿主，内存告急时只释放其休眠实例。</summary>
        private RevUIPanel _settingsHost;
        /// <summary>首次进入、内存压力或重绑时回到完整图集路径。</summary>
        private int _menuBinding = -1;
        /// <summary>低内存后本场景停止额外保留，避免回收和立刻重新申请。</summary>
        private bool _trimmed;

        /// <summary>撤销场景额外的菜单和设置引用。已打开的面板仍持有自己的资源。</summary>
        private void TrimMenuAssets()
        {
            _trimmed = true;
            _menuBinding = -1;
            _homeAsset?.Dispose();
            _homeAsset = null;
            _levelsAsset?.Dispose();
            _levelsAsset = null;
            _settingsAsset?.Dispose();
            _settingsAsset = null;
            if (_settingsHost != null)
            {
                AudioSettingsPart.ReleaseRetained(_settingsHost);
            }
            _settingsHost = null;
        }

        /// <summary>与大厅自身的装配和入场并行读取已有核心资源。预取失败不阻塞菜单，点击时仍走原创建入口。</summary>
        private void PrefetchSettings()
        {
            if (lobbyScene == null || _trimmed || (_settingsAsset != null &&
                (_settingsAsset.IsReady || _settingsAsset.Handle?.IsLoading == true)))
            {
                return;
            }
            _settingsAsset?.Dispose();
            _settingsAsset = null;
            try
            {
                RevUIPartMeta meta = RevUIPartMeta.Resolve(typeof(AudioSettingsPart));
                _settingsAsset = RevResManager.LoadOwnedAsync(meta.Root, meta.Name, typeof(GameObject),
                    nameof(GamePresentation), group: RevResGroup.UI);
            }
            catch (Exception error)
            {
                RevLog.Warn("设置预取已跳过 " + error.Message, "RevGame");
            }
        }

        /// <summary>等待菜单交付和预制体就绪后再借宿主。业务遮挡、切页、内存压力或抢先点击都会取消预备。</summary>
        private async RevTask PrepareSettingsAsync(GameScreen screen, int version)
        {
            // 让出宿主动画收尾帧，绝不把可选工作算作菜单就绪条件。
            do
            {
                await RevTask.Yield();
                if (_released || _trimmed || version != _screenVersion || _settingsAsset == null)
                {
                    return;
                }
            }
            while (_settingsAsset.Handle?.IsLoading == true);
            if (!_settingsAsset.IsReady)
            {
                _settingsAsset.Dispose();
                _settingsAsset = null;
                return;
            }
            _settingsHost = screen == GameScreen.Home ? (RevUIPanel)RevUI.Get<HomePanel>() : RevUI.Get<LevelSelectPanel>();
            if (screen == GameScreen.LevelSelect && _settingsHost != null &&
                _settingsHost.TryGetComponent<FrontMotionPlayer>(out var opening))
            {
                // 选关在动画开始前就交付了菜单。等本轮演出结束再建设置，真实点击仍可直接走原请求。
                while (opening != null && opening.ActiveLayers != 0)
                {
                    await RevTaskScheduler.NextFrame();
                    if (_released || _trimmed || version != _screenVersion || _settingsHost == null || !_settingsHost.IsOpened)
                    {
                        return;
                    }
                }
            }
            RevServices.Get<GameFlow>()?.PrepareAudioSettings(_settingsHost);
        }

        /// <summary>在成功交付后捕获当前实际使用的资源。缓存换代时只归还自己的旧句柄。</summary>
        private void KeepMenuAsset<T>(ref RevResLease asset) where T : RevUIPanel
        {
            if (_trimmed || (asset != null && asset.IsReady))
            {
                return;
            }
            asset?.Dispose();
            asset = RevUI.RetainLoadedPrefab<T>(nameof(GamePresentation));
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
#if UNITY_EDITOR
        /// <summary>隔离验收通过同一低内存回调释放两份额外引用，不卸载活动面板。</summary>
        internal void TrimForCheck() => TrimMenuAssets();
#endif

        /// <summary>按需查询当前场景内的实际有效预制体借据，供退场对照。</summary>
        internal int HeldMenuAssets => (_homeAsset?.IsReady == true ? 1 : 0) + (_levelsAsset?.IsReady == true ? 1 : 0);
        /// <summary>同场景中只走已验证热图集的次数。</summary>
        internal int AtlasFastHits { get; private set; }
#endif

        /// <summary>切页先递增版本再关闭旧面板。取消会同步唤醒旧等待者，不能由它关闭新页或写入新错误。</summary>
        private async void ShowMenuAsync(GameScreen screen, int version)
        {
            try
            {
                var atlases = RevServices.GetRequired<GameSpriteAtlasService>();
                // 新场景或图集版本变化仍经完整屏障。热切页也必须等待面板票据与原始转场动画。
                if (lobbyScene == null || !lobbyScene.Ready || !atlases.HasReadyAtlases(MenuAtlases, _menuBinding))
                {
                    await atlases.PreloadAsync(MenuAtlases);
                }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                else
                {
                    ++AtlasFastHits;
                }
#endif
                if (_released || version != _screenVersion)
                {
                    return;
                }
                // 只在已有菜单请求时提前读取，和场景底图并行。首屏交付仍由正式开窗票据决定。
                using var pendingMenu = screen == GameScreen.Home
                    ? FrontPanelWarmup.BeginPrefab<HomePanel>() : FrontPanelWarmup.BeginPrefab<LevelSelectPanel>();
                PrefetchSettings();
                if (lobbyScene != null)
                {
                    await lobbyScene.PrepareAsync();
                }
                if (_released || version != _screenVersion)
                {
                    return;
                }

                // 跟踪票据区分正常撤销和装配失败，避免把切页产生的空回调误报成缺包。
                RevUIOpenTicket ticket = screen == GameScreen.Home
                    ? RevUI.OpenTracked<HomePanel>(deferAssembly: true) : RevUI.OpenTracked<LevelSelectPanel>(deferAssembly: true);
                RevUIOpenStatus status = await ticket.WaitAsync();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                FrontPanelWarmup.Record(ticket);
#endif
                if (_released || version != _screenVersion)
                {
                    return;
                }
                if (status != RevUIOpenStatus.Succeeded || !ticket.FirstScreenReady)
                {
                    throw new InvalidOperationException($"局外面板 {screen} 未交付：{status} {ticket.Stage} {ticket.Reason}");
                }
                if (lobbyScene != null && !_trimmed)
                {
                    if (screen == GameScreen.Home)
                    {
                        KeepMenuAsset<HomePanel>(ref _homeAsset);
                    }
                    else
                    {
                        KeepMenuAsset<LevelSelectPanel>(ref _levelsAsset);
                    }
                    _menuBinding = GameSpriteAtlasService.BindingVersion;
                }
                _readyScreen = screen;
                if (_settingsAsset != null && !_trimmed)
                {
                    PrepareSettingsAsync(screen, version).Forget();
                }
            }
            catch (Exception error)
            {
                if (_released || version != _screenVersion)
                {
                    return;
                }
                _loadError = error.Message;
                RevLog.Exception(error, "局外面板装配失败", "RevGame");
            }
        }
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
        /// <summary>过场确认画面就绪后，交给网页预热读取当前场景已绑定的棋盘。</summary>
        internal BoardView BrowserReadyBoard => _backgroundBoard;
#endif

        /// <summary>先让棋盘正常OnDisable回收对象，再交给RevScene清池/卸场景，避免双重归还或旧弹幕残留。</summary>
        public void SuspendBattle()
        {
            if (boardRoot != null)
            {
                boardRoot.SetActive(false);
            }
        }

        /// <summary>
        /// 可见性屏障：等待81格、所有开局棋子、HUD和六张手牌完成装配，才允许过场淡出。
        /// 仅流程边界检查一次Image清单，不放进战斗Update；超时给出明确原因，不能无限等加载条。
        /// </summary>
        public async RevTask WaitUntilReadyAsync(GameScreen screen, Action<float> progress)
        {
            float deadline = Time.realtimeSinceStartup + 30f;
            BoardView board = boardRoot == null ? null : boardRoot.GetComponent<BoardView>();
            while (!_released)
            {
                if (!string.IsNullOrEmpty(_loadError))
                {
                    throw new InvalidOperationException(_loadError);
                }
                if (!string.IsNullOrEmpty(_backgroundError))
                {
                    throw new InvalidOperationException(_backgroundError);
                }
                if (screen == GameScreen.Battle)
                {
                    if (board == null)
                    {
                        throw new InvalidOperationException("GameScene缺少BoardView");
                    }
                    if (!string.IsNullOrEmpty(board.LoadError))
                    {
                        throw new InvalidOperationException(board.LoadError);
                    }
                    progress?.Invoke(board.CellCount / (float)(Consts.BoardSize * Consts.BoardSize) * 0.8f);

                    if (board.IsReady && IsChapterBackgroundReady && RevUI.IsOpen<PreparePanel>() && RevUI.IsOpen<BattleHudPanel>())
                    {
                        break;
                    }
                }

                else if (MenuReady(screen))
                {
                    break;
                }
                if (Time.realtimeSinceStartup > deadline)
                {
                    throw new TimeoutException("画面装配超时：" + screen);
                }
                await RevTask.Yield();
            }
            if (_released)
            {
                throw new OperationCanceledException("场景已释放");
            }
            // 图集注册与UGUI提交不是同一个步骤。刷新后让引擎完成一次真实Canvas重建和渲染，再撤遮挡。
            Image[] images = UnityEngine.Object.FindObjectsOfType<Image>();
            foreach (Image image in images)
            {
                image.SetAllDirty();
            }
            Canvas.ForceUpdateCanvases();
            await RevTask.Yield();
            foreach (Image image in images)
            {
                if (image == null || image.sprite == null)
                {
                    continue;
                }
                if (image.sprite.texture == null || image.mainTexture == Texture2D.whiteTexture)
                {
                    throw new InvalidOperationException("UI图集像素未绑定：" + image.name + " / " + image.sprite.name);
                }
            }

            if (screen == GameScreen.Battle)
            {
                CardItem[] cards = RevUI.Get<PreparePanel>().GetComponentsInChildren<CardItem>();

                if (cards.Length != 6)
                {
                    throw new InvalidOperationException("开局手牌视图必须完整显示6张");
                }
            }

            if (screen == GameScreen.Battle && RevServices.GetRequired<GameFlow>().IsTutorialActive)
            {
                if (await RevUI.OpenAsync<TutorialPanel>() == null)
                {
                    throw new InvalidOperationException("引导浮层加载失败");
                }
            }

            progress?.Invoke(1f);
            await RevTask.Yield();
        }
        /// <summary>对象销毁时释放组件持有的资源和回调。</summary>
        private void OnDestroy()
        {
            _released = true;
            Application.lowMemory -= TrimMenuAssets;
            TrimMenuAssets();
            DisposeChapterBackground();
            RevEvent.RemoveAllByOwner(this);
            RevTimer.CancelAllOf(this);
            RevUI.Close<HomePanel>();
            RevUI.Close<LevelSelectPanel>();
            RevUI.Close<TutorialPanel>();
        }
    }
}
