using System;
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Flow;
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
        private readonly List<RevResLease> _assets = new List<RevResLease>(5);
        /// <summary>后台准备的回放图集与打开中的列表各自持有引用。</summary>
        private GameSpriteAtlasService.ScopedAtlasLease _archive;
        /// <summary>只控制尚未由玩家接管的模型库候选。</summary>
        private IDisposable _shell;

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
                    (_owner is HomePanel home ? home.CanWarmBooks && flow.Screen == GameScreen.Home :
                        RevUI.TopOf(RevUILayer.Popup) == _owner && _owner.FindPart<DuelReplayLibraryPart>() == null))
                {
                    return true;
                }
                await RevTask.Delay(160);
            }
            return false;
        }

        /// <summary>优先共享书页资源或当前对战的模型库，下一项等上一项交付后另起一帧。</summary>
        private async RevTask RunAsync()
        {
            try
            {
                await RevTask.Delay(450);
                if (!await NextAsync())
                {
                    return;
                }
                if (_owner is HomePanel)
                {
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
                    return;
                }
                if (Available("Pvp"))
                {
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
            return $"agentPending={PvpAgentSettingsPanel.ShellPending} replayPrepared={part != null && !part.IsOpened} " +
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
