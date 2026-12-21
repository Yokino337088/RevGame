using System;
using System.Collections.Generic;
using Revolution;
using RevGame.Core;
using RevGame.Endless;
using RevGame.Flow;
using RevGame.Services;
using RevGame.View;
using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>在战斗生存期内应用设备预算。只接触显示与执行路径，游戏规则仍由原有服务推进。</summary>
    internal sealed class GameBattleDeviceSettings : IDisposable
    {
        /// <summary>每个有效窗口的时长，单位秒。慢帧也计入；只有后台、遮挡与非交火阶段不采样。</summary>
        private const float WindowSeconds = 4f;
        /// <summary>安卓两秒结束一个交火窗口。短回合也能较早试降，同时仍需多个完整窗口作证。</summary>
        private const float AndroidWindowSeconds = 2f;
        /// <summary>Unity 所在平台。Windows Editor 也能检测当前适配器。</summary>
        private readonly GameBattlePlatform _platform;
        /// <summary>Windows 当前渲染适配器的硬件拓扑。</summary>
        private readonly GameBattleGpuKind _gpuKind;
        /// <summary>启动时估计的表现预算，重进玩法从这一档开始。</summary>
        private readonly GameBattleDeviceTier _initial;
        /// <summary>连续稳定时允许尝试的最高档，来源是机器提示与平台能力。</summary>
        private readonly GameBattleDeviceTier _ceiling;
        /// <summary>当前游戏屏幕与真实输入门禁由现有流程负责。</summary>
        private readonly GameFlow _flow;
        /// <summary>与启动宿主同寿命的帧节奏请求。画质试档只读当前显示周期。</summary>
        private readonly GameFramePacing _framePacing;
        /// <summary>进程可见的逻辑处理器数量，仅启动读取。</summary>
        private readonly int _processors;
        /// <summary>Shader 级别，例如 45 表示 Shader Model 4.5。</summary>
        private readonly int _shaderLevel;
        /// <summary>启动请求了隔离存档或固定基准。普通安卓远征入场时再确认本局是否固定。</summary>
        private readonly bool _fixedTest;
        /// <summary>启动参数是否显式要求固定基准。该选择整进程有效，普通远征也不会覆盖。</summary>
        private readonly bool _explicitBenchmark;
        /// <summary>本次 Android 隔离普通远征使用正式设备策略。退场清除此标记。</summary>
        private bool _normalAndroidTest;
        /// <summary>固定压力测试保留原分辨率对照和帧率条件。</summary>
        private bool FixedTest => _fixedTest && !_normalAndroidTest;
        /// <summary>安卓 Vulkan 独有的世界相机试验。其他图形路径不收集像素试验计数。</summary>
        private readonly GameAndroidBattlePixelTrial _androidPixels;
        /// <summary>当前在远征或无尽时为真，退出负责恢复宿主原配置。</summary>
        private bool _active;
        /// <summary>本次有效采样窗口的累计秒数。</summary>
        private float _elapsed;
        /// <summary>本次有效采样窗口的可见帧数。</summary>
        private int _frames;
        /// <summary>超过当前预算 125% 的可见帧数。</summary>
        private int _slowFrames;
        /// <summary>本窗口达到或超过 35 ms 的帧数，供自动试档比较。</summary>
        private int _androidLateFrames;
        /// <summary>本窗口达到或超过 30 ms 的帧数，保留历史诊断口径。</summary>
        private int _androidFramesAtOrOver30;
        /// <summary>本窗口达到或超过 40 ms 的帧数，供普通局硬验收。</summary>
        private int _androidFramesAtOrOver40;
        /// <summary>最近完整安卓交火窗口的实际平均帧率。诊断可用，退场归零。</summary>
        private float _lastAndroidWindowFps;
        /// <summary>最近完整安卓交火窗口的总帧数，进入新对局时重新记录。</summary>
        private int _lastAndroidWindowFrames;
        /// <summary>最近完整安卓交火窗口的 30 ms 超线帧数，供判断 P95 是否过线。</summary>
        private int _lastAndroidAtOrOver30;
        /// <summary>最近完整安卓交火窗口的 35 ms 超线帧数，供判断首选目标。</summary>
        private int _lastAndroidAtOrOver35;
        /// <summary>最近完整安卓交火窗口的 40 ms 超线帧数，供判断硬通过线。</summary>
        private int _lastAndroidAtOrOver40;
        /// <summary>连续有超预算迹象的完整窗口数。</summary>
        private int _slowWindows;
        /// <summary>连续稳定的完整窗口数。</summary>
        private int _stableWindows;
        /// <summary>最近一次更新计划的实时时刻，单位秒。升档需要经过冷却期。</summary>
        private float _changedAt;
        /// <summary>前一个 Update 是否也在同一段有效交火，用来过滤属于遮挡或恢复过程的时间。</summary>
        private bool _observePrevious;
        /// <summary>采样对应的远征章回或无尽波次。零表示尚无有效阶段。</summary>
        private int _observationStage;
        /// <summary>网页试降未获益的阶段，本阶段不重复尝试减少像素。</summary>
        private int _webRejectedStage;
        /// <summary>确认较低像素有实际收益的阶段，同一远征章且画幅相同可继续使用。</summary>
        private int _webAcceptedStage;
        /// <summary>接受较低档时 Unity 回读的有效画幅。画幅改变后不继承旧档的收益证据。</summary>
        private Vector2Int _webAcceptedSize;
        /// <summary>试降前的档位。存在时需要完成两个同阶段窗口才接受结果。</summary>
        private GameBattleDeviceTier? _webTrialPrevious;
        /// <summary>试降前可比较的平均帧间隔和慢帧占比。</summary>
        private float _webBeforeTime, _webBeforeSlow;
        /// <summary>试降期间的累计采样时间、帧数及超线帧数。</summary>
        private float _webTrialSeconds;
        /// <summary>试降期间完整的窗口数、实际帧数和慢帧数。</summary>
        private int _webTrialWindows, _webTrialFrames, _webTrialSlowFrames;
        /// <summary>最近的策略决定，用于诊断实际档位与试验状态。</summary>
        private string _lastDecision = "startup";
        /// <summary>Android 热等级，-1 表示接口不可用。其他平台也保持 -1。</summary>
        private int _thermal = -1;
        /// <summary>只读已有的温度采样。安卓未知时不升档，发热时收缩，不从热路径访问系统服务或改玩家偏好。</summary>
        internal double OptionalWorkLimitMs => _platform != GameBattlePlatform.Android ? 2 :
            _thermal >= 3 ? 0 : _thermal >= 2 ? .25 : _thermal < 0 ? 1 : 2;
        /// <summary>下次查询系统热状态的时刻，单位秒；失焦后归零，回到前台立即复核。</summary>
        private float _nextThermalAt;
#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Android 29 起可查热等级，进入战斗才持有一次 Java PowerManager。</summary>
        private AndroidJavaObject _power;
        /// <summary>当前进程的系统热接口不可用时，后续窗口直接使用未知等级。</summary>
        private bool _thermalUnavailable;
#endif

        /// <summary>用户档位与自动算法分开保存；自动观察只调整用户交给系统的项目。</summary>
        private readonly RevVisualSettings _visuals;
        /// <summary>记住上一次选择，开关变化不重建世界画布。</summary>
        private RevVisualOptions _lastChoice;
        /// <summary>手动缩放的归属和退出清理由本局设备宿主持有。</summary>
        private readonly GameManualWorldScale _manual = new GameManualWorldScale();
        /// <summary>热上限变化与自动升降档分开处理。</summary>
        private RevVisualLevel _lastLimit = RevVisualLevel.High;

        /// <summary>由启动器装配，读取本地能力并订阅游戏屏幕。读取失败使用未知或兼容档。</summary>
        public GameBattleDeviceSettings()
        {
            _flow = RevServices.GetRequired<GameFlow>();
            _platform = Platform();
            if (_platform == GameBattlePlatform.Android && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Vulkan)
            {
                _androidPixels = new GameAndroidBattlePixelTrial();
            }
            _gpuKind = IdentifyGpu(_platform);
            _processors = SystemInfo.processorCount;
            _shaderLevel = SystemInfo.graphicsShaderLevel;
            int ram = SystemInfo.systemMemorySize;
            _initial = GameBattleDevicePolicy.InitialTier(_platform, _gpuKind, ram, _processors, SystemInfo.graphicsMemorySize);
            _ceiling = _platform == GameBattlePlatform.Android && (ram < 7000 || _processors < 8 || _shaderLevel < 45)
                ? GameBattleDeviceTier.Balanced :
                _platform == GameBattlePlatform.Web && _initial == GameBattleDeviceTier.Economy
                    ? GameBattleDeviceTier.Balanced : GameBattleDeviceTier.High;
            _explicitBenchmark = Array.IndexOf(Environment.GetCommandLineArgs(), "-revBenchmark") >= 0;
            _fixedTest = _explicitBenchmark || RevServices.GetRequired<StoryProgress>().IsIsolated;
            var display = RevServices.GetRequired<GameDisplaySettings>();
            _framePacing = new GameFramePacing(_platform, _explicitBenchmark, display);
            display.ConfigureVisuals(Level(_initial), _fixedTest || Array.IndexOf(Environment.GetCommandLineArgs(), "-revTestSession") >= 0);
            _visuals = GameDisplaySettings.Visuals;
            _lastChoice = _visuals.Choice;
            _visuals.Changed += OnChoiceChanged;
            PublishVisuals(_initial);
            GameBattleDevicePolicy.Publish(Create(_initial));
            UpdateLobbyPixels(_flow.Screen);
            RevEvent.AddEventListener<GameScreen>(Events.ScreenChanged, OnScreen, owner: this);
            if (_platform == GameBattlePlatform.Android || _platform == GameBattlePlatform.Web)
            {
                RevEvent.AddEventListener(RevAppLifecycle.Paused, OnSuspending, owner: this);
            }
        }

        /// <summary>诊断记录预算、世界画面提交帧、原生回退和引擎排队策略，不上传设备数据。</summary>
        public object Snapshot()
        {
            var plan = GameBattleDevicePolicy.Current;
            var display = RevServices.GetRequired<GameDisplaySettings>();
            return new Dictionary<string, object>
            {
                ["platform"] = plan.Platform.ToString(),
                ["gpuKind"] = plan.GpuKind.ToString(),
                ["gpuName"] = SystemInfo.graphicsDeviceName,
                ["graphicsApi"] = SystemInfo.graphicsDeviceType.ToString(),
                ["renderThreaded"] = SystemInfo.graphicsMultiThreaded,
                ["renderThreadingMode"] = SystemInfo.renderingThreadingMode.ToString(),
                ["tier"] = plan.Tier.ToString(),
                ["qualityChoice"] = _visuals.Choice.Quality.ToString(),
                ["effectsChoice"] = _visuals.Choice.Effects.ToString(),
                ["qualityEffective"] = _visuals.Effective.Quality.ToString(),
                ["effectsEffective"] = _visuals.Effective.Effects.ToString(),
                ["visualLimit"] = _visuals.Limit.ToString(),
                ["disabledVisuals"] = _visuals.Choice.Muted.ToString(),
                ["manualWorldScale"] = _manual.Scale,
                ["deviceSnapshotFrame"] = Time.frameCount,
                ["manualWorldBlitFrame"] = _manual.LastBlitFrame,
                ["manualWorldFallback"] = _manual.NativeFallback,
                ["active"] = _active,
                ["fixedTest"] = FixedTest,
                ["normalAndroidTest"] = _normalAndroidTest,
                ["cpuLogical"] = _processors,
                ["thermal"] = _thermal,
                ["androidTarget"] = _platform == GameBattlePlatform.Android ? Application.targetFrameRate : 0,
                ["androidObservedRate"] = plan.AndroidFrameRate,
                ["refreshHz"] = _platform == GameBattlePlatform.Android ? _framePacing.ActiveRefresh : Screen.currentResolution.refreshRateRatio.value,
                ["peakRefreshHz"] = _framePacing.PeakRefresh,
                ["androidAverageGoal"] = GameBattleDevicePolicy.AndroidAverageGoal(plan.AndroidFrameRate),
                ["androidWindowFps"] = _lastAndroidWindowFps,
                ["androidWindowFrames"] = _lastAndroidWindowFrames,
                ["androidWindowAtOrOver30"] = _lastAndroidAtOrOver30,
                ["androidWindowP95Below30"] = GameBattleDevicePolicy.AndroidTailMeetsGoal(_lastAndroidWindowFrames, _lastAndroidAtOrOver30),
                ["androidWindowAtOrOver35"] = _lastAndroidAtOrOver35,
                ["androidWindowP95Below35"] = GameBattleDevicePolicy.AndroidTailMeetsGoal(_lastAndroidWindowFrames, _lastAndroidAtOrOver35),
                ["androidWindowAtOrOver40"] = _lastAndroidAtOrOver40,
                ["androidWindowP95Below40"] = GameBattleDevicePolicy.AndroidTailMeetsGoal(_lastAndroidWindowFrames, _lastAndroidAtOrOver40),
                ["actualTargetFrameRate"] = Application.targetFrameRate,
                ["vSyncCount"] = QualitySettings.vSyncCount,
                ["verticalSyncAvailable"] = display.VerticalSyncAvailable,
                ["verticalSyncEnabled"] = display.VerticalSyncEnabled,
                ["androidWorld"] = _androidPixels?.Snapshot(AndroidBattleScene()),
                ["webPixels"] = WebPixels(plan),
                ["webPixelTrial"] = _webTrialPrevious.HasValue,
                // 只在自动档使用平台计划。手选中低档收紧额度，选高时按设备保护后的实际档判断。
                ["ordinaryProjectileLimit"] = _visuals.Choice.Effects == RevVisualLevel.Auto
                    ? plan.LimitOrdinaryProjectiles : _visuals.Effective.Effects != RevVisualLevel.High,
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                // 弹道容量只通过开发诊断跨程序集读取，发布编译不开放 BoardView 的内部成员。
                ["campaignOrdinaryProjectileCapacity"] = BoardView.OrdinaryProjectileCapacity,
#endif
                ["decision"] = _lastDecision,
                ["gpuInterpolation"] = plan.AllowGpuInterpolation,
                ["gpuMinimumSprites"] = plan.GpuMinimumSprites
            };
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>隔离局可比较原生、0.75、0.60 与 0.55 倍。请求成功后回读实际世界相机尺寸。</summary>
        internal object SetAndroidPixelsForComparison(bool reduced, bool economy, bool deepEconomy)
        {
            if (_androidPixels == null || !FixedTest || !RevServices.GetRequired<StoryProgress>().IsIsolated
                || !_active || _flow.IsGameplayBlocked || FightingStage() == 0)
            {
                throw new InvalidOperationException("需要正在交火的安卓隔离测试局");
            }

            if (!_androidPixels.SetForComparison(AndroidBattleScene(), reduced, economy, deepEconomy))
            {
                throw new InvalidOperationException("当前相机无法启用安卓 Vulkan 画面缩放");
            }

            return Snapshot();
        }
#endif

        /// <summary>只把当前远征或无尽的正式场景交给相机所有权检查。</summary>
        private string AndroidBattleScene()
        {
            return _flow.Screen == GameScreen.Battle ? GameFlow.BattleSceneName :
                _flow.Screen == GameScreen.Endless ? GameFlow.EndlessSceneName : null;
        }

        /// <summary>识别实际 Player 宿主。编辑器不会冒充 Android 或浏览器来切全局显示设置。</summary>
        private static GameBattlePlatform Platform()
        {
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
            return GameBattlePlatform.Web;
#elif UNITY_ANDROID && !UNITY_EDITOR
            return GameBattlePlatform.Android;
#elif UNITY_IOS && !UNITY_EDITOR
            return GameBattlePlatform.Mobile;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return GameBattlePlatform.Windows;
#else
            return GameBattlePlatform.Other;
#endif
        }

        /// <summary>只在实际 Windows 驱动上查询当前 Unity 适配器，其它图形环境保留未知。</summary>
        private static GameBattleGpuKind IdentifyGpu(GameBattlePlatform platform)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (platform == GameBattlePlatform.Windows)
            {
                return GameWindowsGpu.Identify(SystemInfo.graphicsDeviceVendorID, SystemInfo.graphicsDeviceID);
            }
#endif
            return GameBattleGpuKind.Unknown;
        }

        /// <summary>用实际显示刷新率形成安卓观察基准，高刷请求和战斗画质档各自持有。</summary>
        private GameBattleDevicePlan Create(GameBattleDeviceTier tier)
        {
            // 档位按当前负载调整；插值能力使用启动时的硬件预算，避免两者相互牵制。
            bool nativeGpuEligible = _platform == GameBattlePlatform.Android ? _ceiling == GameBattleDeviceTier.High
                : _initial == GameBattleDeviceTier.High;
            return GameBattleDevicePolicy.Create(_platform, _gpuKind, tier, _shaderLevel, _framePacing.ActiveRefresh,
                FixedTest, nativeGpuEligible: nativeGpuEligible,
                constrainedBrowser: _initial == GameBattleDeviceTier.Economy);
        }

        /// <summary>项目档位从经济档起算，框架的零号位置留给自动。</summary>
        private static RevVisualLevel Level(GameBattleDeviceTier tier) => (RevVisualLevel)((int)tier + 1);

        /// <summary>固定负载默认用完整效果；Web 反馈不跟随单项像素对照。温度未知时沿用保守上限。</summary>
        private void PublishVisuals(GameBattleDeviceTier tier)
        {
            var auto = FixedTest ? RevVisualLevel.High : Level(tier);
            var effects = _platform == GameBattlePlatform.Web && !FixedTest ? Level(_initial) : auto;
            _lastLimit = _active && !FixedTest && _platform == GameBattlePlatform.Android
                ? Level(AllowedTier()) : RevVisualLevel.High;
            _visuals.SetDevice(auto, effects, _lastLimit);
        }

        /// <summary>保留自动网页策略；显式选择只改绘制像素，不改浏览器帧请求。</summary>
        private int WebPixels(GameBattleDevicePlan plan)
        {
            if (_platform != GameBattlePlatform.Web || _visuals.Choice.Quality == RevVisualLevel.Auto)
            {
                return plan.WebPixelBudget;
            }
            return _visuals.Effective.Quality switch
            {
                RevVisualLevel.Low => 1280 * 720,
                RevVisualLevel.Medium => 1600 * 900,
                _ => 1920 * 1080
            };
        }

        /// <summary>手动改变画质时撤销旧试档；手动特效改变只废弃旧样本，下一次发射即按新额度。</summary>
        private void OnChoiceChanged(bool manual)
        {
            if (!manual)
            {
                return;
            }
            var choice = _visuals.Choice;
            bool qualityChanged = choice.Quality != _lastChoice.Quality;
            bool shakeChanged = choice.Enabled(RevVisualMute.Shake) != _lastChoice.Enabled(RevVisualMute.Shake);
            _lastChoice = choice;
            if (!_active)
            {
                return;
            }
            if (shakeChanged && _flow.Screen == GameScreen.Endless)
            {
                var run = RevServices.Get<EndlessService>()?.Run;
                if (run != null)
                {
                    run.shake = choice.Enabled(RevVisualMute.Shake);
                }
            }
            if (qualityChanged)
            {
                _webTrialPrevious = null;
                _webAcceptedStage = _webRejectedStage = 0;
                _observationStage = 0;
                _androidPixels?.Reset();
                Apply(GameBattleDevicePolicy.Current.Tier, "player-quality");
            }
            else
            {
                _androidPixels?.CancelTrial();
                CancelWebTrial("player-effects");
                DiscardEvidence();
            }
        }

        /// <summary>在界面交接后选择手动世界画面路径，自动档归还全部临时目标。</summary>
        private void ApplyManualQuality()
        {
            var level = _visuals.Choice.Quality == RevVisualLevel.Auto ? RevVisualLevel.Auto : _visuals.Effective.Quality;
            if (_platform != GameBattlePlatform.Web)
            {
                _manual.Set(AndroidBattleScene(), level);
            }
        }

        /// <summary>随实际界面更新大厅的画质申请。选关沿用同一底图，切到其他界面时归还。</summary>
        private static void UpdateLobbyPixels(GameScreen screen)
        {
            GameWebBackgroundPixels.Set(GameWebBackgroundPixels.Lobby, screen == GameScreen.Home || screen == GameScreen.LevelSelect);
        }

        /// <summary>更新大厅画质并处理战斗档位。退出归还世界像素设置，帧率请求继续由启动宿主管理。</summary>
        private void OnScreen(GameScreen screen)
        {
            UpdateLobbyPixels(screen);
            bool battle = screen == GameScreen.Battle || screen == GameScreen.Endless;
            if (battle == _active)
            {
                return;
            }
            if (!battle)
            {
                Restore();
                return;
            }

            _active = true;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _normalAndroidTest = screen == GameScreen.Battle && GameBattleDevicePolicy.UseProductionBudgetInIsolatedCampaign(
                _platform, _fixedTest, _explicitBenchmark,
                RevServices.Get<RevGame.Automation.GamePlayerPerformanceSession>()?.UsesFixedChapterBudget == true);
#endif
            if (screen == GameScreen.Endless)
            {
                RevServices.GetRequired<EndlessService>().BindVisualSettings(_visuals);
            }
            Apply(_initial, "battle-enter");
            if (!FixedTest && (_platform == GameBattlePlatform.Android || _platform == GameBattlePlatform.Web))
            {
                RevMono.AddUpdate(ObserveFrame, owner: this);
            }
        }

        /// <summary>前台交火统计平均值和慢帧，按当前阶段的世界像素预算试档并续用有效比例。</summary>
        private void ObserveFrame()
        {
            if (!_active || !Application.isFocused)
            {
                _nextThermalAt = 0f;
                _androidPixels?.CancelTrial();
                CancelWebTrial("focus-lost");
                DiscardEvidence();
                return;
            }

            float now = Time.realtimeSinceStartup;
            if (_platform == GameBattlePlatform.Android && now >= _nextThermalAt)
            {
                _nextThermalAt = now + WindowSeconds;
                int previousThermal = _thermal;
                _thermal = ReadThermal();
                GameBattleDeviceTier allowed = AllowedTier();
                var currentPlan = GameBattleDevicePolicy.Current;
                if (_lastLimit != Level(allowed))
                {
                    PublishVisuals(currentPlan.Tier);
                    ApplyManualQuality();
                    DiscardEvidence();
                }
                if (currentPlan.Tier > allowed)
                {
                    _androidPixels?.CancelTrial();
                    Apply(allowed, "thermal-ceiling");
                    return;
                }
                // 系统可因高刷切换、省电或温度改变实际节律。重新建观察窗口，峰值请求继续由启动宿主维护。
                if (currentPlan.AndroidFrameRate != Create(currentPlan.Tier).AndroidFrameRate)
                {
                    _androidPixels?.CancelTrial();
                    Apply(currentPlan.Tier, "display-refresh-changed");
                    return;
                }
                if (previousThermal != _thermal && _androidPixels?.Measuring == true)
                {
                    _androidPixels.CancelTrial();
                    _lastDecision = "android-pixels-thermal-changed";
                    DiscardEvidence();
                    return;
                }
            }

            int stage = _flow.IsGameplayBlocked ? 0 : FightingStage();
            if (stage == 0)
            {
                _androidPixels?.CancelTrial();
                CancelWebTrial("battle-interrupted");
                DiscardEvidence();
                return;
            }
            if (stage != _observationStage)
            {
                if (_androidPixels != null && _visuals.Choice.Quality == RevVisualLevel.Auto)
                {
                    if (stage > 0 && _observationStage > 0 && stage / 100 == _observationStage / 100)
                    {
                        if (_androidPixels.BeginCampaignRound(AndroidBattleScene(), AndroidShortSide(GameBattleDevicePolicy.Current, stage)))
                        {
                            _lastDecision = "android-pixels-retained-for-round";
                        }
                    }
                    else
                    {
                        _androidPixels.Reset();
                    }
                }
                CancelWebTrial("stage-changed");
                _observationStage = stage;
                DiscardEvidence();
            }
            if (!_observePrevious)
            {
                // 这个 delta 覆盖的是上一次 Update 到现在，中间可能仍在加载、切波、恢复或重建画布。
                _observePrevious = true;
                return;
            }

            var plan = GameBattleDevicePolicy.Current;
            // 跑不满高刷不等于卡顿。用独立的流畅参考判断画质，不用这个值设置引擎出帧。
            int observationRate = GameBattleDevicePolicy.QualityObservationRate(plan.AndroidFrameRate);
            float androidGoal = GameBattleDevicePolicy.AndroidAverageGoal(plan.AndroidFrameRate);
            float elapsed = Time.unscaledDeltaTime;
            if (elapsed >= WindowSeconds)
            {
                // 浏览器挂起时可能没有失焦帧。单个间隔不能冒充整段连续交火，长停顿由独立诊断记录。
                _androidPixels?.CancelTrial();
                CancelWebTrial("observation-gap");
                DiscardEvidence();
                return;
            }
            _elapsed += elapsed;
            _frames++;
            if (elapsed > 1.25f / observationRate)
            {
                _slowFrames++;
            }
            if (androidGoal > 0f && elapsed >= .030f)
            {
                // 用同一完整窗口同时读取历史、首选和硬验收口径，常见快帧只做一次比较。
                _androidFramesAtOrOver30++;
                if (elapsed >= GameBattleDevicePolicy.AndroidTailBudgetSeconds)
                {
                    _androidLateFrames++;
                    if (elapsed >= GameBattleDevicePolicy.AndroidAcceptanceTailSeconds)
                    {
                        _androidFramesAtOrOver40++;
                    }
                }
            }
            if (_elapsed < (androidGoal > 0f ? AndroidWindowSeconds : WindowSeconds))
            {
                return;
            }

            if (_webTrialPrevious.HasValue)
            {
                ObserveWebTrialWindow();
                ResetWindow();
                return;
            }

            int frames = _frames, late = _slowFrames, androidLate = _androidLateFrames;
            int androidAtOrOver30 = _androidFramesAtOrOver30;
            int androidAtOrOver40 = _androidFramesAtOrOver40;
            float seconds = _elapsed;
            // 屏幕单次刷新已经达到首选预算时照常记录数据，避免用物理上限触发无效的画质试降。
            bool androidTailMiss = plan.AndroidFrameRate * GameBattleDevicePolicy.AndroidTailBudgetSeconds > 1f &&
                !GameBattleDevicePolicy.AndroidTailMeetsGoal(frames, androidLate);
            bool slow = androidGoal > 0f ? frames < seconds * androidGoal || androidTailMiss : late * 10 > frames;
            bool stable = !androidTailMiss && late * 50 <= frames && frames >= seconds * observationRate * .96f;
            ResetWindow();

            GameBattleDeviceTier current = plan.Tier;
            GameBattleDeviceTier ceiling = AllowedTier();

            _slowWindows = slow ? _slowWindows + 1 : 0;
            _stableWindows = stable ? _stableWindows + 1 : 0;
            if (androidGoal > 0f)
            {
                _lastAndroidWindowFps = frames / seconds;
                _lastAndroidWindowFrames = frames;
                _lastAndroidAtOrOver30 = androidAtOrOver30;
                _lastAndroidAtOrOver35 = androidLate;
                _lastAndroidAtOrOver40 = androidAtOrOver40;
            }
            if (_visuals.Choice.Quality == RevVisualLevel.Auto && _androidPixels != null && ObserveAndroidPixels(plan, stage, seconds, frames, androidLate))
            {
                return;
            }

            if (_platform == GameBattlePlatform.Web && _visuals.Choice.Quality != RevVisualLevel.Auto)
            {
                return;
            }
            if (_slowWindows >= 2 && current > GameBattleDeviceTier.Economy)
            {
                if (_platform == GameBattlePlatform.Web)
                {
                    if (_webRejectedStage != stage)
                    {
                        BeginWebTrial(current, seconds / frames, (float)late / frames);
                    }
                }
                else
                {
                    Apply(current - 1, "slow-windows");
                }
            }
            else if (_stableWindows >= 5 && current < ceiling && now - _changedAt >= 20f &&
                ((_platform == GameBattlePlatform.Web && !KeepsWebPixelReduction(stage)) ||
                 (_platform == GameBattlePlatform.Android && _thermal >= 0 && _thermal < 2)))
            {
                Apply(current + 1, "stable-windows");
            }
            else if (_platform == GameBattlePlatform.Android && Create(current).AndroidFrameRate != plan.AndroidFrameRate)
            {
                Apply(current, "display-refresh-changed");
            }
        }

        /// <summary>同章且当前实际画幅与验证时相同，就保留生效的低像素档。更换画幅后重新允许评估升档。</summary>
        private bool KeepsWebPixelReduction(int stage)
        {
            return GameBattleDevicePolicy.WebPixelReductionMatchesStage(_webAcceptedStage, stage) &&
                _webAcceptedSize.x > 0 && _webAcceptedSize.y > 0 &&
                Screen.width == _webAcceptedSize.x && Screen.height == _webAcceptedSize.y;
        }

        /// <summary>明显低于普通局目标时可早一窗试降。低端远征可比较较小画布，仍按实际尺寸和收益保留或回退。</summary>
        private bool ObserveAndroidPixels(GameBattleDevicePlan plan, int stage, float seconds, int frames, int late)
        {
            int minimumShortSide = AndroidShortSide(plan, stage);
            if (_androidPixels.Measuring)
            {
                // 显示刷新率换了，原生档与缩放档已失去同一目标。先还原比例，再更新观察节律。
                if (Create(plan.Tier).AndroidFrameRate != plan.AndroidFrameRate)
                {
                    _androidPixels.CancelTrial();
                    Apply(plan.Tier, "display-refresh-changed");
                    return true;
                }

                string decision = _androidPixels.RecordWindow(seconds, frames, late, minimumShortSide);
                if (decision != null)
                {
                    _lastDecision = decision;
                    DiscardEvidence();
                }
                return true;
            }

            // 请求至少 50 FPS 时，普通局首窗已明显低于验收线就试一次像素对照，无收益仍按原规则归还画质。
            bool severe = plan.AndroidFrameRate >= 50 && _slowWindows == 1 && GameAndroidBattlePixelTrial.IsSevereWindow(seconds, frames, late);
            bool economy = plan.Tier == GameBattleDeviceTier.Economy;
            // 1280×800 等小画布上的低端远征也会持续掉帧。达到同一慢帧门槛后开放对照，再由实际结果决定画质。
            if ((_slowWindows >= 2 || severe) && _androidPixels.TryBegin(AndroidBattleScene(), minimumShortSide,
                economy, seconds / frames, (float)late / frames, allowCompactViewport: economy && stage > 0))
            {
                _lastDecision = "android-pixel-trial";
                DiscardEvidence();
                return true;
            }
            return false;
        }

        /// <summary>当前世界相机短边的最低预算，单位像素。第一、四章低档可额外验证更小的绘制尺寸。</summary>
        private static int AndroidShortSide(GameBattleDevicePlan plan, int stage)
        {
            if (plan.Tier == GameBattleDeviceTier.High)
            {
                return 800;
            }
            if (plan.Tier == GameBattleDeviceTier.Balanced)
            {
                return 720;
            }

            // 远征阶段以章回编码，无尽波次为负数。只有真机确认过的重绘制章节开放额外试档。
            int chapter = stage / 100;
            return chapter == 1 || chapter == 4
                ? GameAndroidBattlePixelTrial.DeepEconomyShortSide
                : GameAndroidBattlePixelTrial.EconomyShortSide;
        }

        /// <summary>热状态中等、未知时最多均衡，严重时只留省电；其余条件继续受设备初始上限约束。</summary>
        private GameBattleDeviceTier AllowedTier()
        {
            if (_platform != GameBattlePlatform.Android || (_thermal >= 0 && _thermal < 2))
            {
                return _ceiling;
            }
            return _thermal >= 3 ? GameBattleDeviceTier.Economy : GameBattleDeviceTier.Balanced;
        }

        /// <summary>真正交火返回可比阶段标记。远征以章回、无尽以波次区分，布阵和结算返回零。</summary>
        private int FightingStage()
        {
            if (_flow.Screen == GameScreen.Battle)
            {
                var battle = RevServices.GetRequired<IBattleService>();
                return battle.Phase == GamePhase.Battle ? battle.Chapter * 100 + battle.Round : 0;
            }
            if (_flow.Screen == GameScreen.Endless)
            {
                var endless = RevServices.GetRequired<EndlessService>();
                return endless.Run?.phase == EndlessPhase.Fighting ? -1 - endless.WaveNumber : 0;
            }
            return 0;
        }

        /// <summary>只改网页像素一项。两段后核对是否得到了实质性改善，未确认前保留原档。</summary>
        private void BeginWebTrial(GameBattleDeviceTier previous, float meanSeconds, float slowShare)
        {
            _webTrialPrevious = previous;
            _webBeforeTime = meanSeconds;
            _webBeforeSlow = slowShare;
            _webTrialWindows = 0;
            _webTrialFrames = 0;
            _webTrialSlowFrames = 0;
            _webTrialSeconds = 0f;
            Apply(previous - 1, "web-pixel-trial");
        }

        /// <summary>累积试降后的两个有效窗口。收益不足恢复原档，同阶段避免反复试降。</summary>
        private void ObserveWebTrialWindow()
        {
            _webTrialFrames += _frames;
            _webTrialSlowFrames += _slowFrames;
            _webTrialSeconds += _elapsed;
            if (++_webTrialWindows < 2)
            {
                return;
            }

            if (GameBattleDevicePolicy.WebPixelReductionHelps(_webBeforeTime, _webBeforeSlow,
                _webTrialSeconds / _webTrialFrames, (float)_webTrialSlowFrames / _webTrialFrames))
            {
                _webTrialPrevious = null;
                _webAcceptedStage = _observationStage;
                _webAcceptedSize = new Vector2Int(Screen.width, Screen.height);
                _lastDecision = "web-pixel-kept";
                return;
            }

            _webRejectedStage = _observationStage;
            CancelWebTrial("web-pixel-no-gain");
        }

        /// <summary>中断或未见收益时恢复到试验前。没有在途试验就不重新触发画布变更。</summary>
        private void CancelWebTrial(string reason)
        {
            if (!_webTrialPrevious.HasValue)
            {
                return;
            }

            var previous = _webTrialPrevious.Value;
            _webTrialPrevious = null;
            Apply(previous, reason);
        }

        /// <summary>读取 Android 热等级。API 或服务出错后不再重复探查。</summary>
        private int ReadThermal()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (_thermalUnavailable)
            {
                return -1;
            }

            try
            {
                if (_power == null)
                {
                    using var api = new AndroidJavaClass("android.os.Build$VERSION");
                    if (api.GetStatic<int>("SDK_INT") < 29)
                    {
                        _thermalUnavailable = true;
                        return -1;
                    }
                    using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                    _power = activity?.Call<AndroidJavaObject>("getSystemService", "power");
                }
                if (_power == null)
                {
                    _thermalUnavailable = true;
                    return -1;
                }
                return _power.Call<int>("getCurrentThermalStatus");
            }
            catch (AndroidJavaException)
            {
                _thermalUnavailable = true;
                _power?.Dispose();
                _power = null;
                return -1;
            }
#else
            return -1;
#endif
        }

        /// <summary>发布完整计划后应用当前平台的显示预算并记录原因。用新窗口观察生效后的节奏。</summary>
        private void Apply(GameBattleDeviceTier tier, string reason)
        {
            var plan = Create(tier);
            GameBattleDevicePolicy.Publish(plan);
            PublishVisuals(tier);
            ApplyManualQuality();
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
            if (WebPixels(plan) > 0)
            {
                RevGame_SetBattlePixelBudget(WebPixels(plan));
            }
#endif
            _changedAt = Time.realtimeSinceStartup;
            _lastDecision = reason;
            DiscardEvidence();
        }

        /// <summary>清空当窗的累计时间、帧数和超出两种预算的计数。</summary>
        private void ResetWindow()
        {
            _elapsed = 0f;
            _frames = 0;
            _slowFrames = 0;
            _androidLateFrames = 0;
            _androidFramesAtOrOver30 = 0;
            _androidFramesAtOrOver40 = 0;
        }

        /// <summary>暂停、遮挡或失焦中断对照时，清空窗口、连续升降档与安卓缩放的触发证据。</summary>
        private void DiscardEvidence()
        {
            ResetWindow();
            _slowWindows = 0;
            _stableWindows = 0;
            _observePrevious = false;
        }

        /// <summary>进入后台时取消在途像素试验并清空热采样期限，恢复后的第一帧读取系统现状。</summary>
        private void OnSuspending()
        {
            _nextThermalAt = 0f;
            _androidPixels?.CancelTrial();
            CancelWebTrial("application-paused");
            DiscardEvidence();
        }

        /// <summary>关闭当前战斗预算，还原安卓缓冲比例或网页画布。帧节奏仍随游戏宿主存活。</summary>
        private void Restore()
        {
            if (!_active)
            {
                return;
            }

            _active = false;
            _manual.Reset();
            RevMono.RemoveAllOf(this);
            _androidPixels?.Reset();
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
            if (WebPixels(GameBattleDevicePolicy.Current) > 0)
            {
                RevGame_SetBattlePixelBudget(0);
            }
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
            _power?.Dispose();
            _power = null;
#endif
            _thermal = -1;
            _normalAndroidTest = false;
            _lastAndroidWindowFps = 0;
            _lastAndroidWindowFrames = 0;
            _lastAndroidAtOrOver30 = 0;
            _lastAndroidAtOrOver35 = 0;
            _lastAndroidAtOrOver40 = 0;
            _nextThermalAt = 0f;
            _observationStage = 0;
            _webRejectedStage = 0;
            _webAcceptedStage = 0;
            _webAcceptedSize = default;
            _webTrialPrevious = null;
            _lastDecision = "battle-exit";
            PublishVisuals(_initial);
            GameBattleDevicePolicy.Publish(Create(_initial));
        }

#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
        /// <summary>向拥有画布的网页发出像素预算，零要求恢复模板默认值。</summary>
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void RevGame_SetBattlePixelBudget(int pixels);
#endif

        /// <summary>销毁启动宿主时撤销大厅画质和帧率申请，解除所有定时、事件与 Java 引用。</summary>
        public void Dispose()
        {
            Restore();
            _visuals.Changed -= OnChoiceChanged;
            _framePacing.Dispose();
            GameWebBackgroundPixels.Set(GameWebBackgroundPixels.Lobby, false);
            RevEvent.RemoveAllByOwner(this);
            GameBattleDevicePolicy.Publish(default);
        }
    }
}
