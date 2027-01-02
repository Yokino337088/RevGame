using System;
using RevGame.Core;
using RevGame.Pvp;
using RevGame.Pvp.Duel;
using RevGame.Pvp.Networking;
using RevGame.Services;
using RevGame.UI;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Flow
{
    /// <summary>本部分集中实现游戏流程中的对战相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class GameFlow
    {
        // 仅在首次大厅到围棋场景的过渡期间持有，不能在普通匹配里复用。
        private ColdDuel _startupDuel;
        // 对战首屏装配期间，原邀请已交给切场任务，阻止全局轮询另开端口。
        private bool _acceptingLan;

        // 让应用重启复用正式场景加载入口。没有可用凭据时照常进入大厅。
        private bool TryResumeColdDuel()
        {
            if (RevServices.GetRequired<StoryProgress>().IsIsolated)
            {
                return false;
            }
            _startupDuel = PvpService.ReadColdDuel();
            if (_startupDuel != null && EnterPvp("Entry"))
            {
                return true;
            }
            _startupDuel = null;
            return false;
        }

        /// <summary>实战和录像共用同一份决斗资源，单独持有到场景销毁。</summary>
        private static RevResLease LoadArena()
        {
            return RevResManager.LoadOwnedAsync("Pvp", "DuelArenaView", typeof(GameObject), "DuelArena", group: RevResGroup.Scene);
        }

        /// <summary>编辑器使用制作场景，玩家版将加载租约移交给表现根。</summary>
        private static PvpDuelView MountArena(ref RevResLease arena)
        {
            if (arena == null)
            {
                return UnityEngine.Object.FindObjectOfType<PvpDuelView>();
            }
            var prefab = arena.Handle.Content as GameObject;
            if (prefab == null || !prefab.GetComponent<PvpDuelView>())
            {
                throw new InvalidOperationException("决斗表现预制体缺失");
            }
            var host = UnityEngine.Object.Instantiate(prefab);
            host.name = "Duel";
            var view = host.GetComponent<PvpDuelView>();
            view.ArenaLease = arena;
            arena = null;
            return view;
        }

        // 围棋场景。决斗切场前在这里完成房间资格校验。
        public const string PvpSceneName = "PvpScene";
        // 独立决斗表现场景名，与编辑器构建列表保持一致。
        public const string DuelSceneName = "PvpDuelScene";
        /// <summary>主线 StoryBook 中九路教学前的开场篇章。</summary>
        private const string PvpTutorialIntroId = "pvp_tutorial_intro";
        /// <summary>主线 StoryBook 中完成全部九路课程后的收尾篇章。</summary>
        private const string PvpTutorialOutroId = "pvp_tutorial_outro";
        // 准备页随当前 PvP 域存活，两个阶段换同一套图集，不在每帧加载资源。
        private DuelPrepPanelBase _duelPreparationPanel;
        // 决斗 HUD 独立于准备页，直到 HUD 关闭后才归还专用图集。
        private GameSpriteAtlasService.ScopedAtlasLease _duelHudAtlas;
        // 围棋面板关掉后提前持有同一张败北立绘，终局无需现取素材。
        private GameSpriteAtlasService.ScopedAtlasLease _duelDefeatAtlas;
        // 只在可见状态变化时传新数据，进度补间不会被网络轮询反复重启。
        private (int revision, int seconds, bool canPick, int side, string blackName, string whiteName) _duelPainted;

        /// <summary>接受请求和实际完成分开；所有UI/GM只走此入口，防止连点创建两条连接或场景加载链。</summary>
        public string PvpDestination { get; private set; } = "Entry";

        /// <summary>正式流程在首次九路教学未处理时询问玩家。测试包和 Editor 预览直接开放模式选择，保留手动教学入口。</summary>
        public bool ShouldPromptPvpTutorial => !Consts.IsTestPlayer && !Consts.EditorContentOpenByDefault
            && !RevServices.GetRequired<StoryProgress>().PvpTutorialResolved;

        /// <summary>玩家选择直接进入对战方式时记录选择，普通模式由原菜单启动。</summary>
        public void SkipPvpTutorial()
        {
            RevServices.GetRequired<StoryProgress>().ResolvePvpTutorial();
        }

        /// <summary>首次进入和从空闲围棋菜单重看都先播放开场。接单时不创建练习、不写教学进度。</summary>
        public bool EnterPvpTutorial()
        {
            GameScreen origin = Screen;
            if (_disposed || _storyBook == null || IsGameplayBlocked ||
                (origin != GameScreen.Home && (origin != GameScreen.Pvp || RevScene.CurrentName != PvpSceneName ||
                    !RevUI.IsOpen<PvpPanel>() || !RevServices.GetRequired<PvpService>().CanStartTutorial)))
            {
                LastError = "请离开当前棋局或匹配后再打开教学";
                return false;
            }
            LastError = "";
            PlayStory(PvpTutorialIntroId, () => StartPvpTutorialAfterStory(origin));
            return true;
        }

        /// <summary>对白完成或跳过后才进入真实教学，旧场景或失效请求不得创建练习。</summary>
        private void StartPvpTutorialAfterStory(GameScreen origin)
        {
            if (_disposed || Screen != origin)
            {
                return;
            }
            if (origin == GameScreen.Home)
            {
                // 从大厅走原有的场景交接和棋盘首屏，开场此时已经归还背景和立绘。
                if (!EnterPvpFromHome("Tutorial"))
                {
                    PvpNoticePanel.ShowMessage(LastError);
                }
                return;
            }
            var panel = RevUI.Get<PvpPanel>();
            if (IsGameplayBlocked || RevScene.CurrentName != PvpSceneName || panel == null ||
                !RevServices.GetRequired<PvpService>().StartTutorial(FinishPvpTutorial))
            {
                LastError = "请离开当前棋局或匹配后再打开教学";
                if (panel != null && panel.Menu == "Entry")
                {
                    panel.ShowDestination("Entry");
                }
                PvpNoticePanel.ShowMessage(LastError);
                return;
            }
            panel.ShowDestination("Tutorial");
        }

        /// <summary>仅在真实完成最后一课时提交进度。收起练习后播放收尾，读完或跳过才打开模式选择。</summary>
        private void FinishPvpTutorial()
        {
            var panel = RevUI.Get<PvpPanel>();
            if (_disposed || Screen != GameScreen.Pvp || RevScene.CurrentName != PvpSceneName || panel == null)
            {
                return;
            }

            RevServices.GetRequired<StoryProgress>().ResolvePvpTutorial();
            panel.HideTutorialBoard();
            PlayStory(PvpTutorialOutroId, () =>
            {
                // 只向发起这次教学的面板交付菜单，退场后不让旧回调重开对战入口。
                if (Screen == GameScreen.Pvp && RevScene.CurrentName == PvpSceneName &&
                    RevUI.IsOpen<PvpPanel>() && ReferenceEquals(RevUI.Get<PvpPanel>(), panel))
                {
                    panel.ShowDestination("Entry");
                }
            });
        }

        /// <summary>从大厅选择对战方式。教学请求先由统一的开场入口接单。</summary>
        public bool EnterPvp(string destination = "Entry")
        {
            return destination == "Tutorial" ? EnterPvpTutorial() : EnterPvpFromHome(destination);
        }

        /// <summary>主动进入围棋时检查大厅门禁，被动邀请另走跨页交接。</summary>
        private bool EnterPvpFromHome(string destination)
        {
            if (IsGameplayBlocked || Screen != GameScreen.Home)
            {
                LastError = "请从大厅进入九路围棋";
                return false;
            }
            PvpDestination = destination;
            IsTransitioning = true;
            EnterPvpFromButton(null);
            return true;
        }

        // 决斗仍属于 PvP 域：切独立表现场景，但保留原房间的传输和权威命令流。
        // 收到权威决斗标识后尝试切场；重连时如果场景已就绪，只重新声明 Ready。
        internal void TryEnterPvpDuel()
        {
            var service = RevServices.GetRequired<PvpService>();
            RefreshDuelPreparation(service);
            if (Screen == GameScreen.Pvp && !IsTransitioning && RevScene.CurrentName == DuelSceneName && service.DuelId.Length != 0)
            {
                // 复连时场景仍可用。重新声明 Ready，并沿当前已确认游标补帧，预测等新锚点才恢复。
                service.MarkDuelSceneReady();
                return;
            }
            if (Screen != GameScreen.Pvp || IsTransitioning || RevScene.CurrentName != PvpSceneName ||
                service.DuelId.Length == 0 || service.DuelError.Length != 0)
            {
                return;
            }
            IsTransitioning = true;
            EnterPvpDuelAsync();
        }

        /// <summary>本次交接是否仍持有切场锁，与连接是否已重建分别判断。</summary>
        private int _duelTransition;

        /// <summary>保留旧棋盘域和连接，异步返回后按切场身份、对局代次和决斗号核对写入权。</summary>
        private async void EnterPvpDuelAsync()
        {
            var service = RevServices.GetRequired<PvpService>();
            string duelId = service.DuelId;
            int transition = ++_duelTransition;
            int generation = service.DuelGeneration;
            // 退出先撤销交接。同号重连的旧请求仍可清理自己持有的过场，但不能中止新决斗。
            bool OwnsTransition() => !_disposed && transition == _duelTransition && Screen == GameScreen.Pvp;
            bool SameDuel() => OwnsTransition() && generation == service.DuelGeneration && service.DuelId == duelId;
            bool Preparing() => SameDuel() && !service.DuelPreparationFailed;
            bool completed = false;
            GameSpriteAtlasService.ScopedAtlasLease atlas = null;
            RevResLease arena = null;
            try
            {
                // 仅在权威对局已进入准备阶段时取选角资源，绝不预先提交角色或启动倒计时。
                using var selectPrefab = FrontPanelWarmup.BeginPrefab<DuelSelectPanel>();
                atlas = RevServices.GetRequired<GameSpriteAtlasService>().AcquireScopedAtlas("DuelPrep");
                await atlas.WaitReadyAsync();
                if (!Preparing())
                {
                    return;
                }
                ThrowIfDisposed();
                // 收掉旧棋盘的面板、弹窗与通知，保留 PvP 域的连接和权威准备时钟。
                RevUI.Close<PvpPanel>();
                var select = await FrontPanelWarmup.OpenAsync<DuelSelectPanel>(
                    RevUI.OpenTracked<DuelSelectPanel, DuelPrepViewData>(DuelViewData(service), deferAssembly: true));
                if (!Preparing())
                {
                    return;
                }
                if (select == null)
                {
                    throw new InvalidOperationException("决斗选角面板加载失败。");
                }
                _duelPreparationPanel = select;
                _duelPainted = default;
                service.ShowDuelSelection();
                using var loadingPrefab = FrontPanelWarmup.BeginPrefab<DuelLoadingPanel>();
                while (Preparing() &&
                    (service.DuelPrep == null || service.DuelPrep.phase <= DuelPrepPhase.Choosing))
                {
                    await RevTask.Yield();
                }
                if (!Preparing())
                {
                    return;
                }
                var loading = await FrontPanelWarmup.OpenAsync<DuelLoadingPanel>(
                    RevUI.OpenTracked<DuelLoadingPanel, DuelPrepViewData>(DuelViewData(service), deferAssembly: true));
                if (!Preparing())
                {
                    return;
                }
                if (loading == null)
                {
                    throw new InvalidOperationException("决斗加载面板加载失败。");
                }
                _duelPreparationPanel = loading;
                _duelPainted = default;
                RevUI.Close<DuelSelectPanel>();
                var atlases = RevServices.GetRequired<GameSpriteAtlasService>();
                _duelHudAtlas = atlases.AcquireScopedAtlas("DuelHud");
                _duelDefeatAtlas = atlases.AcquireScopedAtlas("PvpDefeat");
                await _duelHudAtlas.WaitReadyAsync();
                if (!Preparing())
                {
                    return;
                }
                await _duelDefeatAtlas.WaitReadyAsync();
                ThrowIfDisposed();
                if (!Preparing())
                {
                    return;
                }
                // 玩家版只内置相机，必须在向对手报告场景就绪前拿到全部决斗资源。
                if (!Application.isEditor)
                {
                    arena = LoadArena();
                    while (arena.Handle.IsLoading && Preparing())
                    {
                        await RevTask.Yield();
                    }
                    if (!Preparing())
                    {
                        return;
                    }
                    if (arena.Handle.Content == null)
                    {
                        throw new InvalidOperationException("决斗资源加载失败");
                    }
                }
                // 先准备真正的 Unity 场景。不到预加载完成的门禁回调，任何帧都不能上报 100%。
                await RevScene.LoadWithGateAsync(DuelSceneName, value =>
                {
                    if (Preparing())
                    {
                        service.ReportDuelSceneProgress(Mathf.FloorToInt(value * 99f));
                    }
                }, token => WaitForDuelActivation(service, Preparing, token), _flowCancellation.Token, minSeconds: .55f);
                ThrowIfDisposed();
                if (RevScene.CurrentName != DuelSceneName || !Preparing())
                {
                    return;
                }
                var view = MountArena(ref arena);
                var hud = await RevUI.OpenAsync<DuelHudPanel>();
                if (!Preparing())
                {
                    return;
                }
                ThrowIfDisposed();
                if (view == null || hud == null)
                {
                    throw new InvalidOperationException("决斗场景或 HUD 尚未就绪。");
                }
                if (!Preparing())
                {
                    return;
                }
                view.AttachHud(hud);
                service.MarkDuelSceneReady();
                double deadline = Time.realtimeSinceStartupAsDouble + DuelPreparation.StageTimeoutMs / 1000.0;
                int lastProgress = service.DuelSnapshot.Frame;
                // 激活后仍保留原 Ready 屏障，直到双端场景对象已可用才移开遮挡。
                while (!service.DuelBothReady && Preparing() && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    // 长局复算按无进展时间超时。持续收到重复包不能借此无限延长加载。
                    if (service.ColdRestored && service.DuelSnapshot.Frame > lastProgress)
                    {
                        lastProgress = service.DuelSnapshot.Frame;
                        deadline = Time.realtimeSinceStartupAsDouble + DuelPreparation.StageTimeoutMs / 1000.0;
                    }
                    await RevTask.Yield();
                }
                completed = service.DuelBothReady && Preparing();
            }
            catch (Exception error)
            {
                if (!SameDuel())
                {
                    return;
                }
                LastError = error.Message;
                service.SetDuelError(error.Message);
                RevLog.Exception(error, "决斗切场失败", "Pvp");
            }
            finally
            {
                try
                {
                    if (!completed && SameDuel())
                    {
                        service.AbortDuelPreparation();
                    }
                    if (OwnsTransition())
                    {
                        if (!completed)
                        {
                            CloseDuelHud();
                        }
                        _duelPreparationPanel = null;
                        RevUI.Close<DuelSelectPanel>();
                        RevUI.Close<DuelLoadingPanel>();
                        double deadline = Time.realtimeSinceStartupAsDouble + 1;
                        while (OwnsTransition() && (RevUI.Get<DuelSelectPanel>() != null || RevUI.Get<DuelLoadingPanel>() != null)
                            && Time.realtimeSinceStartupAsDouble < deadline)
                        {
                            await RevTask.Yield();
                        }
                    }
                }
                finally
                {
                    // 私有图集必须归还。只有原交接仍有效时才释放互斥，旧错误不能把已恢复的新局送回大厅。
                    arena?.Dispose();
                    atlas?.Dispose();
                    if (OwnsTransition())
                    {
                        IsTransitioning = false;
                        if (!completed && generation == service.DuelGeneration && (SameDuel() || service.DuelId.Length == 0))
                        {
                            ReturnHome();
                        }
                    }
                }
            }
        }

        // 遮挡画面后关闭 HUD，再释放它持有的图集，返回大厅和异常退出共用同一收尾。
        private void CloseDuelHud()
        {
            RevUI.Close<DuelHudPanel>();
            _duelHudAtlas?.Dispose();
            _duelHudAtlas = null;
            _duelDefeatAtlas?.Dispose();
            _duelDefeatAtlas = null;
        }

        // 门禁只等待网络状态，不请求新的 Unity AsyncOperation；否则挂起的加载队列无法继续。
        private async RevTask<bool> WaitForDuelActivation(PvpService service, Func<bool> preparing, RevCancellationToken token)
        {
            if (token.IsCancelled || !preparing())
            {
                return false;
            }
            service.ReportDuelSceneProgress(100);
            while (!token.IsCancelled && preparing() && service.DuelPrep?.phase != DuelPrepPhase.Released)
            {
                await RevTask.Yield();
            }
            return !token.IsCancelled && preparing() && service.DuelPrep?.phase == DuelPrepPhase.Released;
        }

        /// <summary>取当前对局的选角与加载展示数据。</summary>
        private static DuelPrepViewData DuelViewData(PvpService service)
        {
            return new DuelPrepViewData
            {
                State = service.DuelPrep,
                BlackName = string.IsNullOrWhiteSpace(service.BlackName) ? "黑方棋友" : service.BlackName,
                WhiteName = string.IsNullOrWhiteSpace(service.WhiteName) ? "白方棋友" : service.WhiteName,
                LocalSeat = (int)service.MySide,
                Seconds = service.DuelPickSeconds, CanPick = service.DuelCanPick
            };
        }

        // PvP Logic 每帧先处理通信，再按快照版本、倒计时和确认许可的变化刷新 RevUI。
        private void RefreshDuelPreparation(PvpService service)
        {
            if (_duelPreparationPanel == null)
            {
                return;
            }
            var stamp = (service.DuelPrep?.revision ?? 0, service.DuelPickSeconds, service.DuelCanPick,
                (int)service.MySide, service.BlackName, service.WhiteName);
            if (_duelPainted != stamp)
            {
                _duelPainted = stamp;
                _duelPreparationPanel.SetData(DuelViewData(service));
            }
        }
        /// <summary>下载前固定玩家接受的邀请，回来后再轮询。撤回、过期或被替换时归还端口并留在大厅。</summary>
        private async void EnterPvpFromButton(LanPeerTransport invitation)
        {
            _acceptingLan = invitation != null;
            var acceptedPeer = invitation?.IncomingInvitation;
            // 切场的完成标记只在正式入口返回后设置，异常分支仍要结束过场并给出错误。
            bool completed = false;
            try
            {
                // 邀请、恢复与直接进入也必须经过同一资源门禁。
                if (!await RevGame.UI.GameDownloads.RequireAsync("Pvp"))
                {
                    LastError = "未完成资源准备";
                    return;
                }
                ThrowIfDisposed();
                if (invitation != null)
                {
                    invitation.Poll();
                    if (acceptedPeer == null || !ReferenceEquals(acceptedPeer, invitation.IncomingInvitation))
                    {
                        LastError = "邀请已失效，请让对方重新邀请。";
                        new GameConfirmation("局域网邀请", LastError, null, "知道了");
                        return;
                    }
                }
                await EnterPvpAsync(invitation);
                completed = true;
            }
            catch (Exception error)
            {
                LastError = (acceptedPeer?.DuelInvitation == true ? "决斗加载失败：" : "九路围棋加载失败：") + error.Message;
                RevLog.Exception(error, LastError, "Pvp");
                if (_loading != null)
                {
                    _loading.SetData(new LoadingPanel.ProgressData(LoadProgress, LoadStep, LastError));
                }
            }
            finally
            {
                _acceptingLan = false;
                if (!completed && invitation != null)
                {
                    var service = RevServices.Get<PvpService>();
                    if (service != null && ReferenceEquals(service.Lan, invitation))
                    {
                        service.Dispose();
                    }
                    else
                    {
                        invitation.Dispose();
                    }
                }
                IsTransitioning = false;
            }
        }
        /// <summary>共用对战域和网络轮询。决斗来邀只展示连接进度，由握手后的决斗号接管选角。</summary>
        private async RevTask EnterPvpAsync(LanPeerTransport invitation)
        {
            // 图集加载期间邀请方可能取消，稍后只允许回复玩家亲自确认的那一张票据。
            var confirmedPeer = invitation?.IncomingInvitation;
            bool duelInvite = confirmedPeer?.DuelInvitation == true;
            _loading = await RevUI.OpenAsync<LoadingPanel>();
            ThrowIfDisposed();
            RevScope.Detach(_loading);
            _loading.ResetCover();
            Report(.05f, duelInvite ? "正在准备局域网决斗…" : "正在铺开九路棋盘…");
            // 同一正式许可后预取，跨过大厅退场后仍持有目的页。不预先握手或创建发现会话。
            using var boardPrefab = FrontPanelWarmup.BeginPrefab<PvpPanel>();
            await RevDataTableManager.LoadAsync<PvpRuleTable>();
            ThrowIfDisposed();
            using var destinationPrefab = PvpDestination == "Server" ? FrontPanelWarmup.BeginPrefab<PvpServerPanel>() :
                PvpDestination == "Lan" ? FrontPanelWarmup.BeginPrefab<PvpLanPanel>() : null;
            await RevDataTableManager.LoadAsync<PvpYayaLineTable>();
            ColdDuel startup = _startupDuel;
            _startupDuel = null;
            PvpConfig config = PvpConfig.Read(startup?.rookie ?? true);
            await RevServices.GetRequired<GameSpriteAtlasService>().PreloadAsync(new[] { "UIBattle", "UIMenus", "PvpMenu" });
            ThrowIfDisposed();
            var service = RevServices.GetRequired<PvpService>();
            // 围棋服务沿用当前启动会话的隔离选择，测试连通不会改写玩家记住的地址。
            service.Begin(config, isolateServerAddress: RevServices.GetRequired<StoryProgress>().IsIsolated);
            RevTimerHandle receiveDuringLoad = default;
            if (invitation != null)
            {
                invitation.Poll();
                if (confirmedPeer == null || !ReferenceEquals(confirmedPeer, invitation.IncomingInvitation))
                {
                    invitation.Dispose();
                    invitation = null;
                }
            }
            if (invitation != null && service.AdoptLobbyLanInvitation(invitation))
            {
                // 加载阶段 PvP Logic 尚未运行，短暂推进原传输，避免对方已接受后卡在握手。
                receiveDuringLoad = RevTimer.Every(.05f, invitation.Poll, domain: RevTimeDomain.Unscaled, owner: this);
            }
            try
            {
                await SwitchMenuStageAsync(PvpSceneName, p => Report(.2f + p * .5f,
                    duelInvite ? "正在连接决斗对手…" : "正在进入象牙白棋盘…"), _flowCancellation.Token);
            }
            finally
            {
                // 场景交接后只由 PvP Logic 轮询，避免同一传输被两个计时器推进。
                receiveDuringLoad.Stop();
            }
            ThrowIfDisposed();
            if (RevScene.CurrentName != PvpSceneName)
            {
                throw new InvalidOperationException("九路围棋场景未完成加载");
            }
            _activePresentation = null;
            Change(GameScreen.Pvp);
            PvpPanel panel = await FrontPanelWarmup.OpenAsync<PvpPanel>(RevUI.OpenTracked<PvpPanel>(deferAssembly: true));
            ThrowIfDisposed();
            if (panel == null)
            {
                throw new InvalidOperationException("九路围棋面板未交付");
            }
            await panel.PrepareAsync();
            // 等棋盘和界面都装配好再分配练习盘，玩家中途退出时没有正式房间需要退。
            if (PvpDestination == "Tutorial" && !service.StartTutorial(FinishPvpTutorial))
            {
                throw new InvalidOperationException("九路围棋教学尚未就绪");
            }
            if (!await panel.ShowDestinationAsync(PvpDestination))
            {
                throw new InvalidOperationException("九路围棋首屏菜单未完成交割");
            }
            ThrowIfDisposed();
            Report(1, duelInvite ? "决斗准备" : "九路围棋已就绪");
            await _loading.FadeOutAsync();
            RevUI.Close<LoadingPanel>();
            _loading = null;
            LastError = "";
            // 图集准备期间票据失效时，留在局域网页明确提示，绝不沿新票据自动应战。
            if (confirmedPeer != null && invitation == null)
            {
                PvpNoticePanel.ShowMessage("邀请已失效，请让对方重新邀请。");
            }
            if (startup != null)
            {
                service.StartColdDuel(startup);
            }
        }
    }
}
