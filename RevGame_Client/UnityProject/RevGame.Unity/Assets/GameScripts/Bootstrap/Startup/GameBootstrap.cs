// ============================================================
// GameBootstrap.cs —— 场景唯一启动入口。
// 框架初始化一次，注册服务后交给 GameFlow 统一开关域。销毁时按相反顺序注销，便于重复 Play。
// ============================================================
using DG.Tweening;
using RevGame.Data;
using RevGame.Flow;
using RevGame.Services;
using Revolution;
using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>在本模块中保存或提交游戏启动装配用到的数据。</summary>
    [DefaultExecutionOrder(-100)]
    public sealed class GameBootstrap : MonoBehaviour
    {
        /// <summary>跨场景只保留一个启动宿主；新场景里的调试启动器只能销毁自己，不能重新初始化框架。</summary>
        private static GameBootstrap _instance;

        //作者原话：这个状态变量代表是否已经初始化过了，防止重复初始化
        private bool _ownsServices;

        /// <summary>首次原生启动的本地恢复任务，只由全局启动宿主取消。</summary>
        private readonly RevCancellationTokenSource _bootLifetime = new RevCancellationTokenSource();

        /// <summary>只有当前安装版本的本机记录需要冷恢复；没有记录时沿用最初的 Awake 装配顺序。</summary>
        private bool _restoreBeforeLoading;

        /// <summary>Awake 失败时仍要回收已注册的服务，但 Start 不能再次进入半初始化的流程。</summary>
        private bool _startupReady;

        /// <summary>只有可安装的原生 Player 才有联合版本。编辑器和网页保持各自的启动入口。</summary>
        private static bool NativePlayer => Application.platform == RuntimePlatform.Android || Application.platform == RuntimePlatform.WindowsPlayer;

        //作者原话：这个状态变量代表是否已经被释放掉了
        private bool _released;
        /// <summary>只复用当前宿主登记的设备策略，读热状态上限无需逐帧访问原生服务。</summary>
        private GameBattleDeviceSettings _budgetDevice;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>本次启动是否装配项目测试服务。启动、补登记和退出共用一次判定。</summary>
        private bool _diagnosticsEnabled;
#endif

        /// <summary>装配一次项目服务。设备预算在流程可用后订阅屏幕，到销毁时与其它常驻服务一起释放。</summary>
        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            Application.lowMemory += RevGame.UI.FrontMotionMesh.Clear;
            DontDestroyOnLoad(gameObject);
            _restoreBeforeLoading = NativePlayer && GameUpdates.RequiresLocalRestore;
            if (_restoreBeforeLoading)
            {
                // 确实有待恢复的本机记录才推迟资源策略。绝不在已打开的首屏上切换映射。
                return;
            }
            try
            {
                // 和原版相同，场景组件 Start 前就有服务与图集回调。离线转码在真实 Loading 内完成。
                InstallServices();
                if (!NativePlayer)
                {
                    RevServices.GetRequired<GameFlow>().Updates.InitializeOffline();
                }
                _startupReady = true;
            }
            catch (System.Exception error)
            {
                ShowStartupFailure(null, "服务初始化", error);
            }
        }

        /// <summary>原生平台在本机版本决定以后才建立地址索引。编辑器和网页沿用原有同步入口。</summary>
        private void InstallServices()
        {
            _ownsServices = true;
#if UNITY_EDITOR
            // 配置资产负责持久化；此赋值防止域重载后编辑器延迟同步晚于场景 Awake。
            RevEditorResPolicy.ResRoot = "Assets/GameRes/";
            Application.runInBackground = true;
#endif
            RevUISetting.CanvasOrientation = RevUICanvasOrientation.Landscape;
            // 画布使用项目设计坐标；窗口和设备像素由系统与显示设置服务管理。
            RevUISetting.ReferenceResolution = UI.GameBattleLayout.DesignResolution;
            // 结算与奖励是必经步骤，点遮罩不能把唯一的继续入口关掉。
            RevUISetting.ClickMaskClosesTop = false;
            RevInitialize.Initialize();
            // 在玩法域创建前装配共用确认队列，避免首个开窗的玩法域接管全局队列。
            RevServices.Register<UI.GameMessageBoxes>(_ => new UI.GameMessageBoxes(), owner: this);
            RevServices.GetRequired<UI.GameMessageBoxes>();
            // 图集必须在任何面板/棋子加载前接上Unity回调；通过RevServices统一注销，重复Play不累积监听。
            RevServices.Register<View.GameSpriteAtlasService, View.GameSpriteAtlasService>(owner: this);
            // ★ 必须立刻取一次，强制现在就创建：RevServices 对 Register<I, T>() 是“懒创建”，不取就要等到第一次 GetRequired 才 new，
            //   而这个服务的构造函数才去订阅 SpriteAtlasManager.atlasRequested。场景里已有 Image 用到图集 Sprite 时，
            //   Unity 会在更早的帧发出请求；那一刻没人监听，Unity 只请求一次、不会重发，图集永远不会交还给 Unity，
            //   结果就是 Image 的 texture 为空（“UI图集像素未绑定”）。取到的对象仍由容器持有并在注销时 Dispose，这里不保存引用。
            RevServices.GetRequired<View.GameSpriteAtlasService>();
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            // 移动端沉浸显示，交互仍跟随设备安全区。Device.Screen 在 Simulator 中作用于模拟手机。
            if (UnityEngine.Device.Application.isMobilePlatform)
            {
                UnityEngine.Device.Screen.fullScreen = true;
            }
#endif
            // DOTween 仅负责表现；预留容量避免密集弹幕时扩容，Tween 本身也允许复用。
            // 每个池对象自己 Kill 自己的动画，不能用全局 KillAll 误伤其他面板。
            DOTween.Init(recycleAllByDefault: true, useSafeMode: true, logBehaviour: LogBehaviour.ErrorsOnly);
            DOTween.SetTweensCapacity(512, 128);
#if !UNITY_EDITOR && (UNITY_ANDROID || UNITY_IOS)
            // 用户明确要求手机横屏；设备方向和根 Canvas 都固定横屏。
            Screen.orientation = ScreenOrientation.LandscapeLeft;
#endif
            // ==================== 全局服务注册（新手必读） ====================
            // 【两个泛型参数是什么】Register<TService, TImpl>() 的第一个是「取用键」，第二个是「实现类」，
            //   并不是固定「接口 + 实现」的写法：
            //     · 取用键：以后谁要拿这个服务，就写 RevServices.GetRequired<取用键>()；
            //     · 实现类：容器真正 new 出来的类型，框架要求它能赋值给取用键（约束 TImpl : TService）。
            //   因此 Register<X, X>() 是合法的“自注册”：拿 X 当键、new 一个 X(这里框架的做法是懒加载new出来)。
            //   写成这样只有一个目的——
            //   让容器负责创建，并在注销时 Dispose（等价于 Register<T>(new T())，但释放权在容器手上）。
            //
            // 【什么时候用接口做键，什么时候用类做键】两种都合规，判断标准是“以后会不会换实现”：
            //     · 会换、要单测 Mock、或只想对外暴露能力  → 用接口做键（下方 IBattleService / IScoreProgress）；
            //     · 全项目只有这一份实现，且调用方要用到具体成员(这个就是单例模式) → 直接用类做键（下方 StoryProgress / GameAudioSettings）；
            //   为了“看起来像接口”而抽一个没有成员的接口，只会多一层跳转，没有收益。
            //
            // 【owner: this 的作用】把这批服务登记在 GameBootstrap 名下；
            //   OnDestroy 里一行 RevServices.UnregisterAllOf(this) 会按相反顺序全部注销，
            //   其中“容器创建”的实例会被 Dispose。RevModel 的长寿命实例由这些服务回收。
            // ================================================================
            // 纯本地进度存档（按位标记开场/教学是否看完），没有替换需求，用类做键即可；无参构造供容器创建。
            RevServices.Register<StoryProgress, StoryProgress>(owner: this);
            RevServices.Register<YayaMemoryProgress, YayaMemoryProgress>(owner: this);
            // 音量跨战斗常驻。隔离 Play 使用相同业务入口和声音总线，但从内存模型读取和写入。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            RevServices.Register<GameAudioSettings>(_ => RevServices.GetRequired<StoryProgress>().IsIsolated
                ? GameAudioSettings.CreateIsolated() : new GameAudioSettings(), owner: this);
#else
            RevServices.Register<GameAudioSettings, GameAudioSettings>(owner: this);
#endif
            // 在任何BGM请求之前应用玩家已保存音量；此服务是全局寿命，不随战斗退场丢失。
            // 注意 Register<TService, TImpl>() 是“懒创建”：不在这里取一次，构造函数就不会执行，音量也就不会应用。
            RevServices.GetRequired<GameAudioSettings>();
            // 恢复 PC 显示偏好并观察系统窗口变化，场景切换不重复设置分辨率。
            RevServices.Register<GameDisplaySettings>(_ => new GameDisplaySettings(Vector2Int.RoundToInt(UI.GameBattleLayout.DesignResolution)), owner: this);
            RevServices.GetRequired<GameDisplaySettings>();
            // 全局服务只声明实现和依赖。此处各项均同步登记，在 Awake 返回前完成一致的发布。
            var services = new RevStartupPlan()
                .AddService<IScoreProgress, ScoreProgressStore>(this, eager: false)
                .AddService<IBattleService, BattleService>(this, eager: false)
                .AddService<RevGame.Pvp.PvpService, RevGame.Pvp.PvpService>(this, eager: false)
                .Add("恢复围棋托管设置", () =>
                {
                    // WebGL 解密依赖浏览器异步事务，服务先就位，授权等恢复完成后单独发布。
                    RevServices.GetRequired<RevGame.Pvp.PvpService>().RestoreSavedAgent().Forget();
                    return RevTask.Completed;
                }, requires: new[] { nameof(RevGame.Pvp.PvpService) })
                .AddService<RevGame.Endless.EndlessService, RevGame.Endless.EndlessService>(this, eager: false)
                .AddService<GameFlow, GameFlow>(this, false, nameof(IBattleService), nameof(RevGame.Endless.EndlessService));
            services.RunAsync().GetAwaiter().GetResult();
            RevServices.Register<GameBattleDeviceSettings, GameBattleDeviceSettings>(owner: this);
            _budgetDevice = RevServices.GetRequired<GameBattleDeviceSettings>();
            // 同一宿主只挂一次寿命检查，正常播放仍由原动画时钟驱动。
            RevMono.AddLateUpdate(RevGame.View.BattleEffectView.CheckLifetimes, owner: this);

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            // 正式 WebGL 仅在独立测试入口隔离进度后装配诊断服务。原有内测包继续支持 GM 面板。
#if UNITY_WEBGL && !UNITY_EDITOR && !DEVELOPMENT_BUILD
            _diagnosticsEnabled = Application.productName == "围棋大作战test"
                || RevServices.GetRequired<StoryProgress>().IsIsolated;
#else
            _diagnosticsEnabled = true;
#endif
            if (_diagnosticsEnabled)
            {
                RegisterDiagnostics();
            }
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>测试入口注册全局 GM、自动化与性能服务。它们由本启动宿主跨场景持有。</summary>
        private void RegisterDiagnostics()
        {
            RevRuntimeAutomation.Register("game.device-optimization.state", "只读当前适配器、战斗画质预算和热状态",
                "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}",
                _ => RevServices.GetRequired<GameBattleDeviceSettings>().Snapshot(), readOnly: true, owner: this);
            RevRuntimeAutomation.Register("game.device-optimization.policy-check", "核对各宿主帧率请求、移动刷新模式与画质预算",
                "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}",
                _ => GameDevicePolicyChecks.Run(), readOnly: true, owner: this);
            RevRuntimeAutomation.Register("game.display.vsync-persistence-check", "以临时设置槽位验证垂直同步默认关闭、开启及关闭后的恢复",
                "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}",
                _ => GameDisplaySettings.CheckVerticalSyncPersistence(), owner: this);
            RevRuntimeAutomation.Register("game.device-optimization.android-pixels", "安卓隔离交火比较原生、0.75、0.60 或 0.55 倍世界相机尺寸",
                "{\"type\":\"object\",\"properties\":{\"reduced\":{\"type\":\"boolean\"},\"economy\":{\"type\":\"boolean\"},\"deepEconomy\":{\"type\":\"boolean\"}},\"required\":[\"reduced\"],\"additionalProperties\":false}",
                json =>
                {
                    var request = JsonUtility.FromJson<AndroidPixelComparison>(json);
                    return RevServices.GetRequired<GameBattleDeviceSettings>().SetAndroidPixelsForComparison(request.reduced, request.economy, request.deepEconomy);
                }, owner: this);
            // 自动化服务与启动宿主同寿命，才能从大厅跨场景跑到章节奖励。
            // 执行器只模拟输入和观察结果，游戏规则仍由原来的GameFlow/BattleService决定。
            RevServices.Register<RevGame.Automation.GameAutomationRunner, RevGame.Automation.GameAutomationRunner>(owner: this);
            GameDomainChecks.Register(this);
            RevServices.GetRequired<GameFlow>().IsAutomationRunningForDevelopment =
                () => RevServices.Get<RevGame.Automation.GameAutomationRunner>()?.State == "running";
            GameGmCommands.RegisterAll();
            StoryAutomationCommands.Register();
            YayaMemoryAutomation.Register();
            RevGame.UI.ProjectOpenSourceAutomation.Register();
            YayaReactionAutomation.Register();
            RevGame.Endless.EndlessAutomation.Register();
            CardFoilChecks.Register();
            RevGame.Pvp.PvpAutomation.Register();
            RevServices.Register<GameGmPanelLauncher, GameGmPanelLauncher>(owner: this);
            RevServices.GetRequired<GameGmPanelLauncher>();
            // 性能夹具与监控服务都从实际场景取数据，退出时解除订阅并归还原设置。
            RevServices.Register<RevGame.Automation.GamePerformanceMonitor, RevGame.Automation.GamePerformanceMonitor>(owner: this);
            RevServices.GetRequired<RevGame.Automation.GamePerformanceMonitor>();
            RevServices.Register<RevGame.Automation.GamePlayerPerformanceSession, RevGame.Automation.GamePlayerPerformanceSession>(owner: this);
            RevServices.GetRequired<RevGame.Automation.GamePlayerPerformanceSession>();
        }

        /// <summary>先停本宿主已启用的测试服务，再由销毁流程回收正常游戏域。</summary>
        private void UnregisterDiagnostics()
        {
            RevRuntimeAutomation.Unregister("game.device-optimization.state");
            RevRuntimeAutomation.Unregister("game.device-optimization.policy-check");
            RevRuntimeAutomation.Unregister("game.display.vsync-persistence-check");
            RevRuntimeAutomation.Unregister("game.device-optimization.android-pixels");
            RevServices.Unregister<GameGmPanelLauncher>();
            RevServices.Unregister<RevGame.Automation.GamePlayerPerformanceSession>();
            RevServices.Unregister<RevGame.Automation.GamePerformanceMonitor>();
            GameGmCommands.UnregisterAll();
            StoryAutomationCommands.Unregister();
            YayaMemoryAutomation.Unregister();
            RevGame.UI.ProjectOpenSourceAutomation.Unregister();
            YayaReactionAutomation.Unregister();
            RevGame.Endless.EndlessAutomation.Unregister();
            CardFoilChecks.Unregister();
            RevGame.Pvp.PvpAutomation.Unregister();
            RevServices.Unregister<RevGame.Automation.GameAutomationRunner>();
        }

        /// <summary>开发测试动作的单变量输入，由 RevRuntimeAutomation 的参数校验后交给 JSON 反序列化。</summary>
        [System.Serializable]
        private sealed class AndroidPixelComparison
        {
            /// <summary>真表示试降世界相机像素，假表示恢复原生尺寸。</summary>
            public bool reduced;
            /// <summary>试降时为真表示选择 0.60 倍档，缺省沿用 0.75 倍档。恢复原生时忽略。</summary>
            public bool economy;
            /// <summary>试降时优先选择 0.55 倍。恢复原生时忽略，旧脚本省略该字段时沿用原档位。</summary>
            public bool deepEconomy;
        }
#endif
        /// <summary>只在真正无法交付首屏时使用独立提示。内置版已有原生 Loading 的重试入口时，保留它和具体错误。</summary>
        private void ShowStartupFailure(GameFlow flow, string stage, System.Exception error)
        {
            RevLog.Exception(error, "游戏启动失败，阶段=" + stage, "RevGame");
            if (!NativePlayer || _released || flow?.FirstMenuDelivered == true)
            {
                return;
            }
            bool canRestore = flow?.Updates.UsingExternal == true;
            if (canRestore || flow?.HasLoadingCover != true)
            {
                gameObject.AddComponent<GameStartupGuard>().Show(GameUpdates.DescribeFailure(stage, error), canRestore);
            }
        }

        /// <summary>启动读表与首页交接。在流程登记自身动作后补齐开发态 GM 指令。</summary>
        private async void Start()
        {
            if (_instance != this || (!_restoreBeforeLoading && !_startupReady))
            {
                return;
            }
            GameFlow flow = null;
            string stage = "本机版本恢复";
            try
            {
                // 让场景表现先订阅 ScreenChanged，避免表已缓存时同步完成而漏掉首页事件。
                await RevTask.Yield();

                if (_released)
                {
                    return;
                }
                GameUpdates.LocalStartup delivery = null;
                System.Exception restoreError = null;
                if (_restoreBeforeLoading)
                {
                    try
                    {
                        delivery = await GameUpdates.PrepareLocalAsync(GameStartupGuard.Requested, _bootLifetime.Token);
                    }
                    catch (System.Exception error) when (!_released && !_bootLifetime.Token.IsCancelled)
                    {
                        // 框架在抛出前已经撤销未完成的挂载。此刻还没创建资源策略，可安全回到 APK 自带内容。
                        restoreError = error;
                        RevLog.Warn("更新恢复失败，继续打开内置 Loading。" + error, "RevGame");
                    }
                    if (_released)
                    {
                        return;
                    }
                    stage = "服务初始化";
                    InstallServices();
                    _startupReady = true;
                }
                flow = RevServices.GetRequired<GameFlow>();
                delivery?.Attach(flow.Updates);
                if (restoreError != null)
                {
                    flow.Updates.RecordStartupError("本机版本恢复", restoreError);
                }
                if (NativePlayer && (!_restoreBeforeLoading || delivery != null))
                {
                    GameStartupGuard.Accepted();
                }
                stage = "加载界面与大厅";
                RevTask startup = flow.StartAsync();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                // StartAsync 的同步阶段先登记续篇和场景交接，再等待首屏。此时全部项目动作才可用于补 GM。
                if (_diagnosticsEnabled)
                {
                    GameGmCommands.RegisterTestActionCommands();
                }
#endif
                await startup;
                if (!_released && !flow.FirstMenuDelivered)
                {
                    string reason = string.IsNullOrEmpty(flow.LastError) ? "首次大厅交接未完成" : flow.LastError;
                    ShowStartupFailure(flow, stage, flow.FirstMenuError ?? new System.InvalidOperationException(reason));
                }
            }
            catch (System.Exception error)
            {
                if (_released)
                {
                    return;
                }
                ShowStartupFailure(flow, stage, error);
            }
        }
        /// <summary>宿主比玩法更早更新，按未缩放帧长为当前帧所有可延后工作共同开窗。</summary>
        private void Update()
        {
            if (!_startupReady || _released)
            {
                return;
            }
            // 不改变玩家的帧率选择。没有显式请求时按 60 帧估计，至少留半帧给后续提交与渲染。
#if UNITY_EDITOR
            RevGame.Core.OpeningTrace.Sample();
#endif
            int requested = Application.targetFrameRate;
            double target = 1000d / Mathf.Clamp(requested > 0 ? requested : 60, 30, 240);
            RevFrameScheduler.Shared.BeginAdaptiveFrame(Time.frameCount, target, Time.unscaledDeltaTime * 1000d, target * .5,
                _budgetDevice?.OptionalWorkLimitMs ?? 1);
        }

        /// <summary>所有 Update 申报结束后只推进本帧仍有效的草稿。视图的真实回执、动画和固定步都沿原路径执行。</summary>
        private void LateUpdate()
        {
            if (_startupReady && !_released)
            {
                RevFrameScheduler.Shared.Dispatch(Time.frameCount);
            }
        }

        /// <summary>停开发入口、退出游戏流和释放常驻服务，设备服务同时还原自己借用的显示设置。</summary>
        private void OnDestroy()
        {
            // 重复启动器没有注册过服务，绝不能在销毁时注销真正的全局宿主。
            if (_instance != this)
            {
                return;
            }
            _released = true;
            Application.lowMemory -= RevGame.UI.FrontMotionMesh.Clear;
            RevGame.UI.FrontMotionMesh.Clear();
            _bootLifetime.Cancel();
            View.GameSpriteAtlasService.StopStartupListener();
            if (!_ownsServices)
            {
                _instance = null;
                return;
            }
#if UNITY_EDITOR
            RevGame.Core.OpeningTrace.Reset();
#endif
            RevMono.RemoveLateUpdate(RevGame.View.BattleEffectView.CheckLifetimes);
            RevFrameScheduler.Shared.Close();
            _budgetDevice = null;
            _instance = null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            // 必须先停测试再退出游戏域：测试可能还按着按钮，不能对已销毁的旧面板补发松手/点击。
            if (_diagnosticsEnabled)
            {
                UnregisterDiagnostics();
            }
#endif
            // 先退出流程再注销战斗服务，退出回调仍然可以读取最后一份战斗数据。
            RevServices.Unregister<GameFlow>();
            RevServices.UnregisterAllOf(this);
            // 先清掉配置快照再卸载表：之后任何迟到的读取都会立刻报“配置尚未装配”，而不是读到半卸载的数据。
            GameConfig.Reset();
            // 14 张配置表在这里统一卸载（加载方是 GameFlow，释放方是启动宿主，避免两边都卸一次）。
            // 顺序不强制，但必须先 Reset 快照（上一行）：让迟到的读取立刻报“配置尚未装配”，
            // 而不是读到正在被卸载的数据；重复 Play 也不会残留上一局的表。
            RevDataTableManager.Unload<BattleTextTable>();
            RevDataTableManager.Unload<EndlessRuleTable>();
            RevDataTableManager.Unload<EndlessRouteTable>();
            RevDataTableManager.Unload<EndlessBossTable>();
            RevDataTableManager.Unload<EndlessBossSkillTable>();
            RevDataTableManager.Unload<EndlessMusicTable>();
            RevDataTableManager.Unload<EndlessComboTable>();
            RevDataTableManager.Unload<EndlessFormationTable>();
            RevDataTableManager.Unload<EndlessBoonTable>();
            RevDataTableManager.Unload<BattleTuningTable>();
            RevDataTableManager.Unload<PieceConfigTable>();
            RevDataTableManager.Unload<StarConfigTable>();
            RevDataTableManager.Unload<PrepBuffConfigTable>();
            RevDataTableManager.Unload<BattleEventConfigTable>();
            RevDataTableManager.Unload<EventRotationConfigTable>();
            RevDataTableManager.Unload<ChapterConfigTable>();
            RevDataTableManager.Unload<EnemyRosterConfigTable>();
            RevDataTableManager.Unload<EnemyReinforceConfigTable>();
            RevDataTableManager.Unload<RewardConfigTable>();
            RevDataTableManager.Unload<RewardBoostConfigTable>();
            RevDataTableManager.Unload<BossSkillConfigTable>();
            RevDataTableManager.Unload<BalanceRuleTable>();
        }
    }
}
