using System;
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Data;
using RevGame.Flow;
using RevGame.Endless;
using RevGame.Pvp;
using RevGame.Services;
using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.U2D;

namespace RevGame.UI
{
    /// <summary>只为当前菜单依次读本地资源。复用前台逻辑键，不发布面板、不触发下载或读取密钥。</summary>
    internal sealed class FrontPanelWarmup : IDisposable
    {
        /// <summary>每次打开创建独立持有者，退场时同步中止。</summary>
        private RevUIPanel _owner;
        /// <summary>同时只允许一项在途。即使请求尚未完成，也只归还自己的那份引用。</summary>
        private readonly List<RevResLease> _assets = new List<RevResLease>(12);
        /// <summary>后台准备的回放图集与打开中的列表各自持有引用。</summary>
        private GameSpriteAtlasService.ScopedAtlasLease _archive;
        /// <summary>只控制尚未由玩家接管的模型库候选。</summary>
        private IDisposable _shell;
        /// <summary>大厅退出确认需要的表情，实际打开后把租约交给确认框。</summary>
        private GamePortraitScope _quit;
        /// <summary>原生端仅在首次可用时填充可淘汰缓存，返回大厅后不再把刚退出的对战包拉回。</summary>
        private static bool _entryPrimed;

        /// <summary>兼容编辑器不开域重载的连续两轮 Play。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            _entryPrimed = false;
        }

        /// <summary>只转交确实取到的表情；在途点击继续通过图集服务合并。</summary>
        internal GamePortraitScope TakeQuitPortrait()
        {
            var result = _quit;
            _quit = null;
            return result;
        }

        /// <summary>绑定当前宿主；设置页首屏和菜单入场优先。</summary>
        internal FrontPanelWarmup(RevUIPanel owner)
        {
            _owner = owner;
            Application.lowMemory += Dispose;
            RunAsync().Forget();
        }

        /// <summary>宿主退出、内存紧张时回收额外租约，已打开页面有独立的正式租约。</summary>
        public void Dispose()
        {
            Application.lowMemory -= Dispose;
            DropCandidate();
            _quit?.Dispose();
            _quit = null;
            _shell?.Dispose();
            _shell = null;
            if (_owner is PvpEntryPanel menu && menu != null)
            {
                DuelReplayLibraryPart.ReleasePrepared(menu);
            }
            _owner = null;
            _archive?.Dispose();
            _archive = null;
            foreach (RevResLease lease in _assets)
            {
                lease.Dispose();
            }
            _assets.Clear();
        }

        /// <summary>只允许已安装的分组。更新和下载期间不碰可选目录，不替玩家做版本检查。</summary>
        private static bool Available(string group)
        {
            return !RevBundleGroups.Busy && (!RevBundleGroups.Enabled || RevBundleGroups.IsGroupReady(group));
        }

        /// <summary>让出主线程直到菜单可用。其他面板在前台时暂停，宿主失效时退出。</summary>
        private async RevTask<bool> NextAsync()
        {
            await RevTask.Yield();
            while (_owner != null && _owner.IsOpened)
            {
                GameFlow flow = RevServices.Get<GameFlow>();
                if (flow == null)
                {
                    return false;
                }
                if (!_owner.IsCovered && !flow.IsGameplayBlocked && !flow.Updates.Busy && !RevBundleGroups.Busy &&
                    CanPrepare(flow))
                {
                    return true;
                }
                await RevTask.Delay(160);
            }
            return false;
        }

        /// <summary>前台操作优先。大厅不能直接打开网络页，相关资源等到对战入口再借。</summary>
        private bool CanPrepare(GameFlow flow)
        {
            if (_owner is HomePanel home)
            {
                return flow.Screen == GameScreen.Home && home.CanWarmEntries && (!PendingGrid || _gridWaiting);
            }
            if (_owner is LevelSelectPanel)
            {
                return flow.Screen == GameScreen.LevelSelect && RevUI.TopOf(RevUILayer.Popup) == null;
            }
            return RevUI.TopOf(RevUILayer.Popup) == _owner && _owner.FindPart<DuelReplayLibraryPart>() == null;
        }

        /// <summary>每个请求独占一次调度。优先准备进入选关、弹窗和已安装玩法的首屏，不加载战斗资产。</summary>
        private async RevTask WarmLobbyAsync()
        {
            await PrefabAsync<LevelSelectPanel>();
            if (await NextAsync())
            {
                await PrefabAsync<GameMessageBoxPanel>();
            }
            if (await NextAsync() && HomePanel.QuitLayout.Portrait is GamePortraitReference portrait)
            {
                var scope = new GamePortraitScope();
                try
                {
                    await scope.WarmAsync(portrait);
                    if (_owner != null)
                    {
                        _quit = scope;
                        scope = null;
                    }
                }
                finally
                {
                    scope?.Dispose();
                }
            }
            if (await NextAsync() && Available("Endless"))
            {
                await HoldAsync(RevResPath.Atlases, "EndlessMenu", typeof(SpriteAtlas), RevResGroup.Scene);
                if (await NextAsync() && Available("Endless"))
                {
                    await PrefabAsync<EndlessEntryPanel>();
                }
                if (await NextAsync() && Available("Endless") && !RevDataTableManager.IsLoaded<EndlessFormationTable>())
                {
                    // 只借正式开局表的原文件，解析与注册仍由真正的入口负责。
                    var table = new EndlessFormationTable();
                    await HoldAsync(table.ResourceRoot, table.ResourceName, typeof(TextAsset), RevResGroup.Config);
                }
                if (await NextAsync() && Available("Endless"))
                {
                    await HoldAsync(RevResPath.Atlases, "PieceFrames", typeof(SpriteAtlas), RevResGroup.Scene);
                }
                if (await NextAsync() && Available("Endless"))
                {
                    // 初次装配只在大厅有余量时发起。连续慢帧则本次不抢预备额度，点击仍可走正常入口。
                    for (int wait = 0; wait < 8 && Time.unscaledDeltaTime > .040f; ++wait)
                    {
                        await RevTaskScheduler.NextFrame();
                    }
                    if (_owner != null && _owner.IsOpened && !_owner.IsCovered && Time.unscaledDeltaTime <= .040f &&
                        RevServices.Get<GameFlow>()?.IsGameplayBlocked == false && Available("Endless"))
                    {
                        ReserveGrid();
                    }
                }
            }
            if (await NextAsync() && Available("Pvp"))
            {
                await HoldAsync(RevResPath.Atlases, "PvpMenu", typeof(SpriteAtlas), RevResGroup.Scene);
                if (HomePanel.WarmBrowserEntry && await NextAsync() && Available("Pvp"))
                {
                    await PrefabAsync<PvpEntryPanel>();
                }
                else if (!_entryPrimed && await NextAsync() && Available("Pvp"))
                {
                    // 完成便还掉临时引用，沿用框架自身的空闲冷却，不在大厅常驻对战菜单。
                    using var entry = BeginPrefab<PvpEntryPanel>();
                    while (_owner != null && entry != null && entry.Handle.IsLoading)
                    {
                        await RevTask.Yield();
                    }
                    _entryPrimed = entry?.IsReady == true;
                }
            }
        }

        /// <summary>只在已安装的无尽入口读取首行排版素材。临时解析不注册表，不改变正式配置缓存寿命。</summary>
        internal static string FormationGlyphs()
        {
            var table = RevDataTableManager.Get<EndlessFormationTable>();
            if (table == null)
            {
                table = new EndlessFormationTable();
                var data = RevResManager.Get(table.ResourceRoot, table.ResourceName).Content as TextAsset;
                if (data == null || table.LoadText(data.text, out int errors) == 0 || errors != 0)
                {
                    return string.Empty;
                }
            }
            return EndlessEntryPanel.FirstFormationGlyphs(table);
        }

        /// <summary>仅当前大厅可领取的隐藏网格。加载票据本身不发布控件，也不读档。</summary>
        private RevUIOpenTicket _gridTicket;
        /// <summary>实点交接或取消时才唤醒，等待期间不轮询。</summary>
        private RevTaskCompletionSource<bool> _gridGate;
        /// <summary>真正挂起后才能安排下一组可选预取，避免和隐藏卡片抢首帧。</summary>
        private bool _gridWaiting;

        /// <summary>只在资源已就绪且首屏空闲时预建一次。玩家已在点击时沿用前台路径。</summary>
        private void ReserveGrid()
        {
            if (_owner is not HomePanel home || !home.CanWarmEntries || RevUI.IsOpen<EndlessEntryPanel>() ||
                !RevUIPanelMeta.TryResolve(typeof(EndlessEntryPanel), out var meta, out _) ||
                !RevResManager.Get(meta.Root, meta.Name).IsLoaded)
            {
                return;
            }
            _gridGate = RevTask<bool>.CreateSource();
            _gridTicket = RevUI.OpenTracked<EndlessEntryPanel>(deferAssembly: true);
            RevTimer.After(RevUISetting.HandoffTimeoutSeconds * .6f, DropCandidate,
                domain: RevTimeDomain.Unscaled, owner: this);
        }

        /// <summary>缓存实例可能在 OpenTracked 返回票据前就进入准备，必须先认领等待源。</summary>
        internal bool ReservingGrid => _gridGate != null;

        /// <summary>只等待属于当前菜单的候选。正常冷开或玩家已提前领取时不等待。</summary>
        internal bool PendingGrid => _gridGate != null && _gridTicket?.Status == RevUIOpenStatus.Pending;

        /// <summary>隐藏实例已完成静态部分，在这一步之后才允许读档、刷新推荐与启动动画。</summary>
        internal RevTask<bool> WaitForClick(RevCancellationToken token)
        {
            if (!PendingGrid)
            {
                return RevTask<bool>.FromResult(!token.IsCancelled && _owner != null);
            }
            var gate = _gridGate;
            _gridWaiting = true;
            FrontFrameTrace.Mark("gridStandby");
            token.Register(RejectGrid);
            return gate.Task;
        }

        /// <summary>同键前台打开复用在途票据，不等待超时，也不把等待玩家的时间算入点击耗时。</summary>
        internal void ClaimGrid(RevUIOpenTicket ticket)
        {
            if (_gridGate != null && ReferenceEquals(ticket, _gridTicket))
            {
                FinishGrid(true);
            }
        }

        /// <summary>框架主动取消时解除等待者，绝不发送第二个开窗请求。</summary>
        private void RejectGrid()
        {
            FinishGrid(false);
        }

        /// <summary>只撤销自己仍持有的票据。清空所有权后再让续体恢复。</summary>
        private void FinishGrid(bool clicked)
        {
            var gate = _gridGate;
            if (gate == null)
            {
                return;
            }
            _gridGate = null;
            _gridTicket = null;
            _gridWaiting = false;
            RevTimer.CancelAllOf(this);
            gate.SetResult(clicked);
        }

        /// <summary>退出、内存压力或候选到期时释放，已接管的前台面板继续走自身生命周期。</summary>
        private void DropCandidate()
        {
            if (PendingGrid)
            {
                RevUI.CancelOpen(_gridTicket.Id);
            }
            RejectGrid();
        }

        /// <summary>每个宿主独立准备下一层。按钮、监听和业务请求不会随预制体加载而创建。</summary>
        private async RevTask RunAsync()
        {
            try
            {
                // 选关入场后先让设置页完成首批准备，避免两个后台队列在同一帧开始。
                await RevTask.Delay(_owner is LevelSelectPanel ? 850 : 450);
                if (!await NextAsync())
                {
                    return;
                }
                if (_owner is LevelSelectPanel)
                {
                    await PrefabAsync<GameMessageBoxPanel>();
                    if (await NextAsync())
                    {
                        await PrefabAsync<StoryPanel>();
                    }
                    if (await NextAsync())
                    {
                        await PrefabAsync<TutorialPanel>();
                    }
                    return;
                }
                if (_owner is HomePanel)
                {
                    await WarmLobbyAsync();
                    if (!await NextAsync())
                    {
                        return;
                    }
                    bool memories = Available("Memories");
                    bool project = Available("ProjectBook");
                    if (memories || project)
                    {
                        await HoldAsync(RevResPath.Atlases, "UIYayaMemories", typeof(SpriteAtlas), RevResGroup.Scene);
                    }
                    if (memories && await NextAsync() && Available("Memories"))
                    {
                        await PrefabAsync<YayaMemoryBookPanel>();
                    }
                    if (project && await NextAsync() && Available("ProjectBook"))
                    {
                        await HoldAsync(RevResPath.Atlases, "UIProjectOpenSource", typeof(SpriteAtlas), RevResGroup.Scene);
                        if (await NextAsync() && Available("ProjectBook"))
                        {
                            await PrefabAsync<ProjectOpenSourcePanel>();
                        }
                    }
                    // 小屋只读已获准的本地讲稿和首屏，不改变书签或访问标记。
                    if (await NextAsync() && Available("Cottage") &&
                        RevServices.GetRequired<YayaMemoryProgress>().IsCottageStoryUnlocked)
                    {
                        await HoldAsync(CottageReader.ContentRoot, "Book", typeof(TextAsset), RevResGroup.Scene);
                        if (await NextAsync() && Available("Cottage"))
                        {
                            await HoldAsync(CottageReader.ContentRoot, "JourneyCover", typeof(Texture2D), RevResGroup.Scene);
                        }
                    }
                    return;
                }
                if (Available("Pvp"))
                {
                    // 只在大厅打开的四选一入口预热两个子菜单，进入对战域后由该域的实例池负责。
                    if (RevServices.GetRequired<GameFlow>().Screen == GameScreen.Home)
                    {
                        await PrefabAsync<PvpServerPanel>();
                        if (await NextAsync() && Available("Pvp"))
                        {
                            await PrefabAsync<PvpLanPanel>();
                        }
                        if (!await NextAsync() || !Available("Pvp"))
                        {
                            return;
                        }
                    }
                    await HoldAsync(RevResPath.Atlases, "PvpAgent", typeof(SpriteAtlas), RevResGroup.Scene);
                    if (await NextAsync() && Available("Pvp"))
                    {
                        await PrefabAsync<PvpAgentSettingsPanel>();
                        if (await NextAsync() && Available("Pvp") &&
                            RevUIPanelMeta.TryResolve(typeof(PvpAgentSettingsPanel), out var agent, out _) &&
                            RevResManager.Get(agent.Root, agent.Name).IsLoaded)
                        {
                            _shell = PvpAgentSettingsPanel.PrepareShell();
                        }
                    }
                    if (await NextAsync() && Available("Pvp"))
                    {
                        _archive = RevServices.GetRequired<GameSpriteAtlasService>().AcquireScopedAtlas("DuelReplay");
                        await _archive.WaitReadyAsync();
                    }
                    if (await NextAsync() && Available("Pvp"))
                    {
                        RevUIPartMeta meta = RevUIPartMeta.Resolve(typeof(DuelReplayLibraryPart));
                        await HoldAsync(meta.Root, meta.Name, typeof(GameObject), RevResGroup.UI);
                        if (await NextAsync() && Available("Pvp") && RevResManager.Get(meta.Root, meta.Name).IsLoaded)
                        {
                            DuelReplayLibraryPart.Prepare((PvpEntryPanel)_owner);
                        }
                    }
                }
            }
            catch (Exception error)
            {
                if (_owner != null)
                {
                    RevLog.Warn("停止可选界面预热，保留正常打开入口 " + error.Message, "RevGame");
                    Dispose();
                }
            }
        }

        /// <summary>玩家已通过许可后，与图集或过场并行取目标预制体。正式请求有自己的资源引用。</summary>
        internal static RevResLease BeginPrefab<T>() where T : RevUIPanel
        {
            if (!RevUIPanelMeta.TryResolve(typeof(T), out RevUIPanelMeta meta, out _))
            {
                return null;
            }
            return RevResManager.LoadOwnedAsync(meta.Root, meta.Name, typeof(GameObject), nameof(FrontPanelWarmup), group: RevResGroup.UI);
        }

        /// <summary>通过正常票据开窗，缓存命中时也遵守框架装配预算。</summary>
        internal static async RevTask<T> OpenAsync<T>(RevUIOpenTicket ticket) where T : RevUIPanel
        {
            var status = await ticket.WaitAsync();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            Record(ticket);
#endif
            return status == RevUIOpenStatus.Succeeded ? RevUI.Get<T>() : null;
        }

        /// <summary>路径由现有面板登记决定，和 RevUI 创建请求合并读包。</summary>
        private RevTask PrefabAsync<T>() where T : RevUIPanel
        {
            if (!RevUIPanelMeta.TryResolve(typeof(T), out RevUIPanelMeta meta, out _))
            {
                throw new InvalidOperationException(typeof(T).Name);
            }
            return HoldAsync(meta.Root, meta.Name, typeof(GameObject), RevResGroup.UI);
        }

        /// <summary>持有者失效后不再接管迟到资源。失败的预取不影响正式打开时重试。</summary>
        private async RevTask HoldAsync(string root, string name, Type type, RevResGroup group)
        {
            var lease = RevResManager.LoadOwnedAsync(root, name, type, nameof(FrontPanelWarmup), group: group);
            if (_owner == null)
            {
                lease.Dispose();
                return;
            }
            _assets.Add(lease);
            while (_owner != null && lease.Handle.IsLoading)
            {
                await RevTask.Yield();
            }
            if (_owner != null && !lease.IsReady)
            {
                _assets.Remove(lease);
                lease.Dispose();
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>最近一次开窗的阶段耗时。只记录票据数值，不持有面板实例。</summary>
        private static string _last = "none";

        /// <summary>窗口收尾时读取各段的墙钟耗时。Reveal 含原动画的正常播放时间。</summary>
        internal static void Record(RevUIOpenTicket ticket)
        {
            _last = $"{ticket.PanelKey} {ticket.Status} resource={ticket.DurationMs(RevUIOpenStage.Resource):F1} " +
                $"queue={ticket.DurationMs(RevUIOpenStage.Queued):F1} clone={ticket.DurationMs(RevUIOpenStage.Instance):F1} " +
                $"bind={ticket.DurationMs(RevUIOpenStage.Binding):F1} prepare={ticket.DurationMs(RevUIOpenStage.FirstScreen):F1} " +
                $"reveal={ticket.DurationMs(RevUIOpenStage.Reveal):F1}";
        }

        /// <summary>查询真实缓存和上次面板票据；查询不会启动预热。</summary>
        internal static string State()
        {
            var replay = RevUIPartMeta.Resolve(typeof(DuelReplayLibraryPart));
            var entry = RevUI.Get<PvpEntryPanel>();
            var part = entry != null ? entry.FindPart<DuelReplayLibraryPart>() : null;
            var lobby = RevUI.Get<HomePanel>();
            return $"gridPending={lobby != null && lobby.EntryWarmup?.PendingGrid == true} gridReady={lobby != null && lobby.EntryWarmup?._gridWaiting == true} levels={Ready<LevelSelectPanel>()} endless={Ready<EndlessEntryPanel>()} dialog={Ready<GameMessageBoxPanel>()} " +
                $"entry={Ready<PvpEntryPanel>()} server={Ready<PvpServerPanel>()} lan={Ready<PvpLanPanel>()} story={Ready<StoryPanel>()} " +
                $"agentPending={PvpAgentSettingsPanel.ShellPending} replayPrepared={part != null && !part.IsOpened} " +
                $"memories={Ready<YayaMemoryBookPanel>()} project={Ready<ProjectOpenSourcePanel>()} " +
                $"agent={Ready<PvpAgentSettingsPanel>()} replay={RevResManager.Get(replay.Root, replay.Name).IsLoaded} last={_last}";
        }

        /// <summary>匹配前台请求使用的同一个逻辑键。</summary>
        private static bool Ready<T>() where T : RevUIPanel
        {
            return RevUIPanelMeta.TryResolve(typeof(T), out RevUIPanelMeta meta, out _) &&
                RevResManager.Get(meta.Root, meta.Name).IsLoaded;
        }
#endif
    }
}
