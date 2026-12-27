// ============================================================
// GameFlow.cs —— 唯一的局外流程控制者，组合 RevLightFSM + RevScope。
// Home/选关共用大厅域，进入战斗时退出大厅；结算与奖励仍属于战斗域。
// 本类不创建 GameObject：状态先开域和启动 Logic，随后广播给表现层打开界面。
// ============================================================
using System;
using System.Collections.Generic;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
using RevGame.Core;
using RevGame.Services;
using Revolution;

namespace RevGame.Flow
{
    /// <summary>唯一流程服务，由常驻GameBootstrap创建/注销。FSM管理业务域，Scenes部分编排异步场景交付。</summary>
    public sealed partial class GameFlow : IDisposable
    {
        /// <summary>互斥流程状态机：大厅、教学、战斗同时只激活一个域，不把场景回调当成第二台状态机。</summary>
        private readonly RevLightFSM<FlowState> _fsm = new RevLightFSM<FlowState>();
        /// <summary>启动时创建状态实例并复用；回合变化不会反复new状态对象。</summary>
        private readonly Dictionary<GameScreen, FlowState> _states = new Dictionary<GameScreen, FlowState>();
        /// <summary>已通过解锁检查的目标章节，从1开始；直到战斗域交割时才用于BeginCampaign。</summary>
        private int _chapter = 1;
        /// <summary>编辑器结束 Play，原生 Player 退出应用。网页先提交待保存设置与积分，再由页面确认存档写回并退出。</summary>
        public static void RequestQuit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#elif UNITY_WEBGL
            // 退出按钮在大厅。先提交尚在合并窗口内的常驻数据，再交给网页完成持久化。
            try
            {
                RevServices.Get<GameAudioSettings>()?.Save();
                RevServices.Get<IScoreProgress>()?.Flush();
                UnityEngine.PlayerPrefs.Save();
            }
            catch (Exception error)
            {
                RevLog.Exception(error, "退出前提交网页存档失败", "RevGame");
                RequestBrowserQuit(0);
                return;
            }
            RequestBrowserQuit(1);
#else
            UnityEngine.Application.Quit();
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        /// <summary>把退出前的业务提交结果交给当前网页。1 表示可结束 Player 并确认写回，0 表示本轮提交失败。</summary>
        [DllImport("__Internal", EntryPoint = "RevGame_RequestBrowserQuit")]
        private static extern void RequestBrowserQuit(int savePrepared);
#endif

        /// <summary>当前 FSM 业务屏幕，可能早于首屏就绪。完整交付可等待 LatestSceneHandoff。</summary>
        public GameScreen Screen { get; private set; } = GameScreen.Exit;
        /// <summary>上次拒绝/失败的人话原因；按钮与GM均读取它，成功交割后清空。</summary>
        public string LastError { get; private set; } = string.Empty;

        /// <summary>全局流程唯一持有版本与下载方案，设置和 GM 对同一份清单操作。</summary>
        public GameUpdates Updates
        {
            get;
        }

        /// <summary>创建流程和更新会话，注册场景状态。此时还不访问资源或网络。</summary>
        public GameFlow()
        {
            Updates = new GameUpdates(this);
            // 这里只登记状态，首屏加载成功之前不提交更新确认。
            foreach (GameScreen screen in Enum.GetValues(typeof(GameScreen)))
            {
                _states.Add(screen, new FlowState(this, screen));
            }
        }
        /// <summary>由 Bootstrap 唯一调用，注册开发态交接查询并走大厅的完整就绪流程。</summary>
        public async RevTask StartAsync()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            RegisterGalAutomation();
            RegisterSceneHandoffAutomation();
#endif
            RevEvent.AddEventListener<bool>(Events.GameFinished, OnFinished, owner: this);
            RevEvent.AddEventListener<BossDefeatedInfo>(Events.BossDefeated, OnBossDefeated, priority: 100, owner: this);
            RevEvent.AddEventListener<int>(Events.PhaseEnterPrepare, OnBossPrepare, priority: 200, owner: this);
            RevEvent.AddEventListener<int>(Events.PhaseEnterPrepare, OnCampaignCheckpointReady, priority: 250, owner: this);
            ((BattleService)RevServices.GetRequired<IBattleService>()).RestoreCampaignUnlocks(
                RevServices.GetRequired<YayaMemoryProgress>().Cleared);
            IsTransitioning = true;
            await SwitchSceneAsync(GameScreen.Home);

            if (!_disposed && string.IsNullOrEmpty(LastError))
            {
                Updates.ConfirmMenu();
                StartLanReception();
                // 大厅交割完成后只检查一次。隔离会话不能读取玩家的真实凭据。
                if (!TryResumeColdDuel())
                {
                    BeginIntroduction();
                }
            }
        }

        /// <summary>大厅内部切页，不切Unity场景。必须已离开过场且处于首页，否则返回false与LastError。</summary>
        public bool OpenLevels()
        {
            if (IsGameplayBlocked || Screen != GameScreen.Home)
            {
                LastError = "请从主界面进入选关";
                return false;
            }
            Change(GameScreen.LevelSelect);
            return true;
        }
        /// <summary>提交指定章节的异步请求。true 表示已接单，可通过 LatestSceneHandoff 查询和等待结果。</summary>
        public bool EnterBattle(int chapter)
        {
            return EnterCampaign(chapter, null);
        }
        /// <summary>选关返回只切页，战斗返回先停掉章间绘制再卸载 GameScene。场景交接期间保留在途句柄。</summary>
        public bool ReturnHome()
        {
            if (_chapterDownloadPending || IsTransitioning || Screen == GameScreen.Home || Screen == GameScreen.Exit)
            {
                LastError = "当前已经离开战斗";
                return false;
            }
            DismissBattleExitConfirmation();
            DismissCampaignChoice();
            CancelChapterPassage();
            CancelStory();
            CancelBossVictory();
            CancelBossIntro();
            IsTutorialActive = false;
            _tutorialReplay = false;

            if (Screen == GameScreen.LevelSelect)
            {
                Change(GameScreen.Home);
            }
            else
            {
                IsTransitioning = true;
                SwitchFromButtonAsync(GameScreen.Home);
            }
            return true;
        }
        /// <summary>
        /// 整场战斗结束后的分流。只有首次打赢时才播 "ending"；
        /// 重打最终 Boss 时 FinalBossStoryShown 已为 true，直接回首页，不重复放结局；
        /// 失败不播剧情——中途失败没有结局可放，直接回首页。
        /// </summary>
        private void OnFinished(bool won)
        {
            if (won && FinalBossStoryShown)
            {
                ReturnHome();
            }
            else

                if (won)
                {
                    PlayStory("ending", () => ReturnHome());
                }
                else
                {
                    ReturnHome();
                }
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>本次自动化打开的选关页编号，空表示没有自动化所有权，随机编号防止重连误领新局。</summary>
        internal string MenuLease { get; private set; } = string.Empty;

        /// <summary>每次真实提交选关递增，供断线后复核是否重复执行。</summary>
        internal int MenuOpenCount { get; private set; }

        /// <summary>限时打开一次选关。调用者退出后由 Unity 时钟兜底，切到其它页面立即失效。</summary>
        internal bool OpenLeasedLevels(int seconds)
        {
            if (seconds < 2 || seconds > 120 || MenuLease.Length != 0 || !OpenLevels())
            {
                return false;
            }
            MenuLease = Guid.NewGuid().ToString("N");
            ExpireMenuAsync(MenuLease, UnityEngine.Time.realtimeSinceStartupAsDouble + seconds);
            return true;
        }

        /// <summary>只有原页仍归本次调用持有时才返回大厅，拒绝迟到的清理和玩家打开的浮层。</summary>
        internal bool ReleaseMenu(string lease)
        {
            if (_disposed || string.IsNullOrEmpty(lease) || MenuLease != lease || Screen != GameScreen.LevelSelect)
            {
                return false;
            }
            if (IsTransitioning || IsAudioSettingsVisible || IsStoryPlaying || IsGalPlaying || _campaignChoice?.IsOpen == true)
            {
                MenuLease = string.Empty;
                return false;
            }
            return ReturnHome();
        }

        /// <summary>使用非缩放实时时钟，仅开发态申请租约后运行，退出或页面换代后放弃回收。</summary>
        private async void ExpireMenuAsync(string lease, double deadline)
        {
            while (!_disposed && MenuLease == lease && UnityEngine.Time.realtimeSinceStartupAsDouble < deadline)
            {
                await RevTask.Yield();
            }
            ReleaseMenu(lease);
        }
#endif

        /// <summary>提交 FSM 和域。需要分帧预建的战斗先提交域，等预建完成后再发布视图事件。</summary>
        private void Change(GameScreen screen, bool publish = true)
        {
            if (Screen == GameScreen.Gal && screen != GameScreen.Gal)
            {
                CloseOwnedGalPanel();
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            // 任何真实切页都解除旧租约，后续延迟收尾不得碰玩家重新打开的同名面板。
            MenuLease = string.Empty;
            if (screen == GameScreen.LevelSelect)
            {
                MenuOpenCount++;
            }
#endif
            _fsm.ChangeTo(_states[screen]);
            LastError = string.Empty;
            if (publish)
            {
                PublishScreenChanged();
            }
        }

        /// <summary>把当前已提交的屏幕交给视图。战斗预建结束后才启动棋盘与材质装配。</summary>
        private void PublishScreenChanged()
        {
            GameScreen screen = Screen;
            RevEvent.DispatchEvent<GameScreen>(Events.ScreenChanged, screen);
        }
        /// <summary>流程状态文本，给 GM 只读查询与自动化断言用：屏幕、场景、过场、加载进度，再附框架域与 Logic 数量。</summary>
        public string Snapshot()
        {
            return "流程=" + Screen + "，场景=" + RevScene.CurrentName + "，过场=" + IsTransitioning
                + "，加载进度=" + LoadProgress.ToString("P0") + "，步骤=" + LoadStep + "\n" + RevScope.Dump() + "\nLogic数量=" + RevLogic.Count;
        }
        /// <summary>
        /// 退出前的收尾，顺序不能调换：先置 _disposed 挡住后续回调，
        /// 再取消 Boss 演出与剧情、释放剧情资源和预热句柄、摘掉本对象注册的事件，
        /// 最后才 Change(Exit) 让 FSM 关闭域——域一关服务就没了，此时还在跑的演出回调会直接打到空引用上。
        /// </summary>
        public void Dispose()
        {
            _disposed = true;
            Updates.Dispose();
            StopLanReception();
            ++_duelTransition;
            DismissBattleExitConfirmation();
            EndCampaignCheckpointSession();
            _flowCancellation.Cancel();
            _galOpening?.Cancel();
            CloseOwnedGalPanel();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            RevRuntimeAutomation.UnregisterAllOf(this);
#endif
            CloseDuelHud();
            CancelChapterPassage();
            CancelBossIntro();
            _introRunner?.Dispose();
            _introRunner = null;
            CancelBossVictory();
            _victoryRunner?.Dispose();
            _victoryRunner = null;
            CancelStory();

            if (_storyHandle != null)
            {
                RevResManager.Release("Config/Story", "StoryBook", RevResLifetime.Manual);
                _storyHandle = null;
            }
            _storyBook = null;
            _activeWarmup?.Dispose();
            _activeWarmup = null;
            RevEvent.RemoveAllByOwner(this);
            Change(GameScreen.Exit);
            // 退出 Play 时异步加载可能不会再有一帧可续跑，在所有者清理后主动结束等待。
            IsTransitioning = false;
            _sceneHandoffs.TryComplete(LatestSceneHandoff, RevSceneHandoffStatus.Cancelled, Screen.ToString(), true,
                "flow-disposed", "游戏流程已退出");
        }
        /// <summary>一个屏幕对应一个域句柄。只关闭自己Enter拿到的域，不能ExitAll误清别人的服务。</summary>
        private sealed class FlowState : RevLightStateBase
        {
            /// <summary>外层的 GameFlow，用来读写章节号这类全流程共享的数据。</summary>
            private readonly GameFlow _owner;
            /// <summary>这个状态代表哪个屏幕（首页/选关/战斗/退出），创建时就定死，之后不会变。</summary>
            private readonly GameScreen _screen;
            /// <summary>本状态拥有的域；退出后置null，避免重复退出与复用旧句柄。</summary>
            private RevScopeHandle _scope;
            /// <summary>用给定的所有者、画面建立流程状态的初始状态。</summary>
            public FlowState(GameFlow owner, GameScreen screen)
            {
                _owner = owner;
                _screen = screen;
            }
            /// <summary>
            /// 切换到这个屏幕时执行一次（状态机的"进入"回调）。按顺序做四件事：
            /// ① 先更新 Screen，这样外面任何时候问"现在在哪个屏幕"，读到的都是新值；
            /// ② Exit 只是程序退出用的假屏幕，不需要开域，直接返回；
            /// ③ 开一个"域"——域是这个屏幕的逻辑容器，里面的服务和 Logic 会随域一起销毁，
            ///    所以每个屏幕自己开一个，不要共用；
            /// ④ 如果进的是战斗屏幕，再把棋局真正建起来（见下方 if 块）。
            /// </summary>
            public override void OnEnter()
            {
                _owner.Screen = _screen;

                if (_screen == GameScreen.Exit)
                {
                    return;
                }
                // 首页和选关共用大厅域，独立模式的资源只随各自的状态保留。
                string domain = _screen switch
                {
                    GameScreen.Pvp => GameDomain.Pvp,
                    GameScreen.DuelReplay => GameDomain.DuelReplay,
                    GameScreen.Endless => GameDomain.Endless,
                    GameScreen.Battle => GameDomain.Battle,
                    GameScreen.Gal => GameDomain.Gal,
                    _ => GameDomain.Lobby
                };
                //开启对应的域
                _scope = RevScope.Enter(domain);

                if (_scope == null || !_scope.IsOpen)
                {
                    throw new InvalidOperationException("无法进入游戏域：" + domain);
                }
                if (_screen == GameScreen.Endless)
                {
                    if (RevLogic.Start<RevGame.Endless.EndlessLogic>() == null)
                    {
                        throw new InvalidOperationException("无法启动无尽逻辑");
                    }
                    if (RevLogic.Start<EndlessYayaReactionLogic>() == null)
                    {
                        throw new InvalidOperationException("无法启动无尽鸦鸦互动");
                    }
                }
                if (_screen == GameScreen.Pvp)
                {
                    if (RevLogic.Start<RevGame.Pvp.PvpLogic>() == null)
                    {
                        throw new InvalidOperationException("无法启动九路围棋逻辑");
                    }
                }
                if (_screen == GameScreen.Battle)
                {
                    // 进战斗屏幕要按顺序做三步：建首回合 → 配教学开局 → 启动计时逻辑。
                    // 模型先生成首回合，再启动计时Logic；过场门禁阻止这段时间消耗准备秒数。
                    var battle = RevServices.GetRequired<IBattleService>();
                    // 恢复用原来的棋盘和手牌；读取请求只在新的战斗域消费一次。
                    CampaignRoundCheckpoint saved = _owner._campaignResume;
                    _owner._campaignResume = null;
                    bool started;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                    // 新 Battle 域只消费一次开发回合号，零仍正常开章。初始化在表现和计时启动之前。
                    int developmentRound = _owner._developmentRoundPending;
                    _owner._developmentRoundPending = 0;
                    if (developmentRound > 0)
                    {
                        started = ((BattleService)battle).BeginCampaignRoundForDevelopment(_owner._chapter, developmentRound);
                    }
                    else
#endif
                    {
                        started = saved == null ? battle.BeginCampaign(_owner._chapter)
                            : ((BattleService)battle).RestoreCampaignRound(saved);
                    }
                    if (!started)
                    {
                        throw new InvalidOperationException(battle.LastError);
                    }
                    // 教学局要先配好引导用的初始棋面，再启动引导逻辑，顺序反了引导会拿到普通开局。
                    if (_owner.IsTutorialActive)
                    {
                        ((BattleService)battle).ConfigureTutorialOpening();

                        if (RevLogic.Start<TutorialLogic>() == null)
                        {
                            throw new InvalidOperationException("无法启动真实棋盘引导");
                        }
                    }

                    // 最后才启动 BattleLogic：它一启动就开始按秒推进准备计时，必须放在棋局建好之后。
                    if (RevLogic.Start<BattleLogic>() == null)
                    {
                        throw new InvalidOperationException("无法启动战斗域逻辑");
                    }
                    if (RevLogic.Start<CampaignYayaReactionLogic>() == null)
                    {
                        throw new InvalidOperationException("无法启动六章鸦鸦互动");
                    }
                }
            }
            /// <summary>先撤销旧页的异步交付，再退出作用域。关闭中的票据不能污染下一页的就绪状态。</summary>
            public override void OnExit()
            {
                if ((_screen == GameScreen.Home || _screen == GameScreen.LevelSelect) && _owner._activePresentation != null)
                {
                    _owner._activePresentation.InvalidateMenu();
                }
                if (_screen == GameScreen.Battle)
                {
                    _owner.EndCampaignCheckpointSession();
                }
                // RevScope负责停Logic和关闭它持有的UI。全局加载面板已经Detach，不会被这里提前关闭。
                if (_scope != null && _scope.IsOpen)
                {
                    RevScope.Exit(_scope);
                }
                _scope = null;
            }
        }
    }
}
