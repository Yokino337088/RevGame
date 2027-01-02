using System;
using System.Collections.Generic;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System.Linq;
#endif
using RevGame.Core;
using RevGame.Generated;
using Revolution;
using UnityEngine;
using UnityEngine.U2D;

namespace RevGame.View
{
    /// <summary>
    /// Unity图集绑定与Revolution资源门面之间的项目适配器，生命周期由GameBootstrap持有。
    /// 预制体仍保留Sprite的GUID引用；当Unity发现它缺少图集像素时，atlasRequested通知本类。
    /// 本类异步加载SpriteAtlas后，把结果交回Unity，原有Image/SpriteRenderer自动改用图集。
    /// 因此不必每次播放一帧都GetSprite，也不会为每颗棋子克隆一批Sprite对象。
    /// </summary>
    public sealed class GameSpriteAtlasService : IDisposable
    {
        /// <summary>只在原生首场景加载到服务装配之间暂存 Unity 的一次性回调。此时还不能读取任何版本的 AB。</summary>
        private static List<KeyValuePair<string, Action<SpriteAtlas>>> _startupRequests;

        /// <summary>图集像素绑定修订号；弹道缓存只在此号变化后重读UV/纹理，避免逐发原生查询。</summary>
        public static int BindingVersion
        {
            get; private set;
        }
        /// <summary>第一章专用图集标签；它与图片/材质/Shader同包，仅由当前背景租约持有。</summary>
        public const string TutorialAtlasName = "SceneBackdrop_0fc7e394Atlas";
        /// <summary>每个标签只发出一次LoadAsync；多个同时等待的渲染器复用同一条请求。</summary>
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        /// <summary>生成器给出的合法图集标签，不允许随意拼磁盘路径或尝试未知AB名。</summary>
        private readonly HashSet<string> _known = new HashSet<string>(GameSpriteAtlases.Names, StringComparer.Ordinal);
        /// <summary>场景离开后阻止迟到回调注册旧图集，避免重进游戏时出现旧资源引用。</summary>
        private bool _disposed;
        /// <summary>画面切换版本；延期释放只对发起那次切换有效，快速返回战斗会使旧操作失效。</summary>
        private int _screenVersion;

        /// <summary>一张图集的一次租约。Release只释放本类的引用，绝不强制卸载别人的依赖包。</summary>
        internal sealed class Entry
        {
            /// <summary>生成清单中的资源名，同时也是Release需要使用的名字；一生不改变。</summary>
            public readonly string Name;
            /// <summary>同一次在途请求的Unity绑定回调；成功、失败、取消时都清空，避免持有旧渲染器。</summary>
            public readonly List<Action<SpriteAtlas>> Waiters = new List<Action<SpriteAtlas>>(2);
            /// <summary>加载完成后的共享图集；释放时清null，不把已撤销的租约当成可用缓存。</summary>
            public SpriteAtlas Atlas;
            /// <summary>图集服务为所有使用者共享的一份实际 AB 资源引用。</summary>
            public RevResLease Resource;
            /// <summary>防重复Release标记；它与Finished分开，因为资源可能还没加载完就退出。</summary>
            public bool Released;
            /// <summary>成功或失败都为true，供启动预热结束等待；失败原因已由回调记录。</summary>
            public bool Finished;
            /// <summary>背景/Boss显式租约用户数；每个调用者只归还自己的一份，最后一份退出才撤图集。</summary>
            public int ScopedUsers;
            /// <summary>先建立租约记录再调用LoadAsync，兼容资源缓存命中时立即同步回调。</summary>
            public Entry(string name)
            {
                Name = name;
            }
        }
        /// <summary>场景里的 Sprite 可能在 Awake 之前就要图集。先订阅，延后读取，已有更新也不会混用两版像素。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ListenBeforeScene()
        {
            if (Application.platform != RuntimePlatform.Android && Application.platform != RuntimePlatform.WindowsPlayer)
            {
                return;
            }
            _startupRequests = new List<KeyValuePair<string, Action<SpriteAtlas>>>();
            SpriteAtlasManager.atlasRequested += QueueStartupRequest;
            Application.quitting += StopStartupListener;
        }

        /// <summary>同一个标签可对应多个等待绑定的对象。保留每个回调，由正式服务合并物理加载。</summary>
        private static void QueueStartupRequest(string tag, Action<SpriteAtlas> register)
        {
            _startupRequests?.Add(new KeyValuePair<string, Action<SpriteAtlas>>(tag, register));
        }

        /// <summary>正式服务接手或在恢复期间退出时注销临时监听，释放所有临时回调。</summary>
        public static void StopStartupListener()
        {
            if (_startupRequests == null)
            {
                return;
            }
            SpriteAtlasManager.atlasRequested -= QueueStartupRequest;
            Application.quitting -= StopStartupListener;
            _startupRequests = null;
        }

        /// <summary>资源策略就绪后一次接手首场景请求。只在正式服务内创建可释放的图集租约。</summary>
        public GameSpriteAtlasService()
        {
            BindingVersion++;
            SpriteAtlasManager.atlasRegistered += OnAtlasRegistered;
            SpriteAtlasManager.atlasRequested += OnAtlasRequested;
            RevEvent.AddEventListener<GameScreen>(Events.ScreenChanged, OnScreenChanged, owner: this);
            var pending = _startupRequests;
            if (pending == null)
            {
                return;
            }
            StopStartupListener();
            try
            {
                foreach (var request in pending)
                {
                    OnAtlasRequested(request.Key, request.Value);
                }
            }
            catch
            {
                // 构造未完成，容器还拿不到本实例。必须自己退订并归还此前已发出的租约。
                Dispose();
                throw;
            }
        }
        /// <summary>在图集已登记回调中更新场景表现相关状态。</summary>
        private static void OnAtlasRegistered(SpriteAtlas atlas)
        {
            BindingVersion++;
        }
        /// <summary>开发验收读取当前租约数量；它表示本类持有数，不代表整个Unity进程纹理数。</summary>
        public int HeldCount
        {
            get
            {
                return _entries.Count;
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>读取角色图集租约与 Unity 已加载包，供验证场景只借用所需的图集。</summary>
        public object PortraitSnapshot()
        {
            var names = new HashSet<string>(GameSpriteAtlases.Names.Where(YayaPortraitGroups.IsPortraitAtlas)
                .Select(name => "atlas_" + name.ToLowerInvariant()), StringComparer.Ordinal);
            return new Dictionary<string, object>
            {
                ["held"] = _entries.Keys.Where(YayaPortraitGroups.IsPortraitAtlas).OrderBy(name => name, StringComparer.Ordinal).ToArray(),
                ["loadedBundles"] = AssetBundle.GetAllLoadedAssetBundles().Select(bundle => bundle.name)
                    .Where(names.Contains).OrderBy(name => name, StringComparer.Ordinal).ToArray()
            };
        }
#endif
        /// <summary>第一章的一份明确租约；持有原Entry，旧请求失败后也绝不会扣减后来新请求的计数。</summary>
        public sealed class TutorialSpriteLease : IDisposable
        {
            /// <summary>供场景表现执行业务操作和读取状态的所有者服务引用。</summary>
            private readonly GameSpriteAtlasService _owner;
            /// <summary>保存入口，供场景表现读取。</summary>
            private readonly Entry _entry;
            /// <summary>跟踪场景表现的已释放是否成立。</summary>
            private bool _released;
            /// <summary>用给定的所有者、入口建立教学精灵图租约的初始状态。</summary>
            internal TutorialSpriteLease(GameSpriteAtlasService owner, Entry entry)
            {
                _owner = owner;
                _entry = entry;
            }
            /// <summary>仅切入时复制一次Sprite，不逐帧查询；副本交给背景拥有并销毁，取消时返回null。</summary>
            public async RevTask<Sprite> LoadAsync(string spriteName)
            {
                while (!_released && !_owner._disposed && !_entry.Released && !_entry.Finished)
                {
                    await RevTask.Yield();
                }
                if (_released || _owner._disposed)
                {
                    return null;
                }
                if (_entry.Released || _entry.Atlas == null)
                {
                    throw new InvalidOperationException("第一章图集加载失败或已释放");
                }
                Sprite sprite = _entry.Atlas.GetSprite(spriteName);

                if (sprite == null)
                {
                    throw new InvalidOperationException("第一章图集不含背景Sprite：" + spriteName);
                }
                return sprite;
            }
            /// <summary>结束当前实例的使用并收回它持有的资源。</summary>
            public void Dispose()
            {
                if (_released)
                {
                    return;
                }
                _released = true;
                _owner.ReleaseScopedAtlas(_entry);
            }
        }
        /// <summary>第一章被选中才加载；多个在途背景共享图集，但各自拥有可独立取消的租约。</summary>
        public TutorialSpriteLease AcquireTutorialSprite()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(GameSpriteAtlasService));
            }
            Entry entry = Request(TutorialAtlasName, null);
            entry.ScopedUsers++;
            return new TutorialSpriteLease(this, entry);
        }
        /// <summary>Boss回合的有限图集租约；多个调用者共用加载，最后一个归还后释放，不将六章图集全局预热。</summary>
        public sealed class ScopedAtlasLease : IDisposable
        {
            /// <summary>供场景表现执行业务操作和读取状态的所有者服务引用。</summary>
            private readonly GameSpriteAtlasService _owner;
            /// <summary>保存入口，供场景表现读取。</summary>
            private readonly Entry _entry;
            /// <summary>跟踪场景表现的已释放是否成立。</summary>
            private bool _released;
            /// <summary>用给定的所有者、入口建立有域归属图集租约的初始状态。</summary>
            internal ScopedAtlasLease(GameSpriteAtlasService owner, Entry entry)
            {
                _owner = owner;
                _entry = entry;
            }
            /// <summary>等待就绪。</summary>
            public async RevTask WaitReadyAsync()
            {
                float deadline = Time.realtimeSinceStartup + 30f;
                while (!_released && !_owner._disposed && !_entry.Finished)
                {
                    if (Time.realtimeSinceStartup > deadline)
                    {
                        throw new TimeoutException("图集加载超时：" + _entry.Name);
                    }
                    await RevTask.Yield();
                }
                if (_released || _owner._disposed || _entry.Released)
                {
                    throw new OperationCanceledException("Boss图集租约已释放");
                }
                if (_entry.Atlas == null)
                {
                    throw new InvalidOperationException("Boss图集加载失败：" + _entry.Name);
                }
            }

            /// <summary>无 SpriteRenderer 的 Shader 可在入场时取一次已打包的 Sprite。调用方离场时销毁返回的副本。</summary>
            internal Sprite GetPackedSprite(string name)
            {
                if (_released || _entry.Released || _entry.Atlas == null)
                {
                    throw new InvalidOperationException("图集尚未就绪或已释放：" + _entry.Name);
                }
                Sprite sprite = _entry.Atlas.GetSprite(name);
                if (sprite == null)
                {
                    throw new InvalidOperationException("图集没有登记图片：" + name);
                }
                return sprite;
            }

            /// <summary>结束当前实例的使用并收回它持有的资源。</summary>
            public void Dispose()
            {
                if (_released)
                {
                    return;
                }
                _released = true;
                _owner.ReleaseScopedAtlas(_entry);
            }
        }
        /// <summary>返回场景表现的 Acquire 有域归属图集结果。</summary>
        public ScopedAtlasLease AcquireScopedAtlas(string name)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(GameSpriteAtlasService));
            }
            if (!_known.Contains(name))
            {
                throw new InvalidOperationException("Boss图集没有登记：" + name);
            }
            Entry entry = Request(name, null);
            entry.ScopedUsers++;
            return new ScopedAtlasLease(this, entry);
        }
        /// <summary>换到其它章节/退出时归还；不强制卸载仍有持有者的包，也不会重复扣减在途请求。</summary>
        private void ReleaseScopedAtlas(Entry entry)
        {
            if (entry.ScopedUsers <= 0)
            {
                return;
            }
            entry.ScopedUsers--;

            if (entry.ScopedUsers > 0)
            {
                return;
            }
            Release(entry);

            if (_entries.TryGetValue(entry.Name, out Entry current) && ReferenceEquals(current, entry))
            {
                _entries.Remove(entry.Name);
            }
        }

        /// <summary>补上场景加载早于Awake的背景请求。首次真机加载用RevTask等待，首页开放前就绪。</summary>
        public async RevTask PreloadSceneAsync()
        {
            await PreloadAsync(GameSpriteAtlases.SceneNames);
        }
        /// <summary>仅在同一绑定代次的所有图集与原始租约仍有效时跳过重复的逐帧屏障。</summary>
        public bool HasReadyAtlases(string[] names, int bindingVersion)
        {
            if (_disposed || bindingVersion != BindingVersion)
            {
                return false;
            }
            foreach (string name in names)
            {
                if (!_entries.TryGetValue(name, out Entry entry) || !entry.Finished || entry.Released ||
                    entry.Atlas == null || entry.Resource == null || !entry.Resource.IsReady)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>无尽入口已预取的图集合并交给服务，等一次画布刷新。只要有冷资源，仍走逐项预载。</summary>
        public async RevTask PrepareEntryAtlasesAsync(string[] names)
        {
            if (HasReadyAtlases(names, BindingVersion))
            {
                return;
            }
            foreach (string name in names)
            {
                if (_disposed || !_known.Contains(name) || !(RevResManager.Get(RevResPath.Atlases, name).Content is SpriteAtlas))
                {
                    await PreloadAsync(names);
                    return;
                }
            }

            // 预取层只持有资源，实际图集租约仍由 Request 取得。未命中时不能仅凭资源名放行。
            foreach (string name in names)
            {
                Request(name, null);
            }
            await RevTaskScheduler.NextFrame();
            if (!HasReadyAtlases(names, BindingVersion))
            {
                await PreloadAsync(names);
            }
        }

        /// <summary>冷加载和绑定换代仍逐项等待图集与引擎刷新，保留原来的首帧屏障。</summary>

        public async RevTask PreloadAsync(string[] names, RevSceneHandoffResources trace = null, Action<float> progress = null)
        {
            for (int i = 0; i < names.Length; i++)
            {
                string name = names[i];
                if (!_known.Contains(name))
                {
                    throw new InvalidOperationException("未配置的图集：" + name);
                }
                trace?.Require(RevResPath.Atlases, name, "GameSpriteAtlasService.PreloadAsync", blocksFirstFrame: true);
                Entry entry = Request(name, null);
                while (!_disposed && !entry.Finished)
                {
                    await RevTask.Yield();
                }
                if (_disposed)
                {
                    throw new OperationCanceledException("图集服务已释放");
                }
                if (entry.Atlas == null)
                {
                    throw new InvalidOperationException("图集未就绪：" + name);
                }
                // 已确认的图集可以计入进度；即使缓存命中也让出一帧，供引擎与遮挡更新。
                progress?.Invoke((i + 1f) / names.Length);
                await RevTask.Yield();
            }
        }
        /// <summary>Unity给出的register必须在图集完成后调用；缓存命中也可能同步发生，所以先建Entry再发请求。</summary>
        private void OnAtlasRequested(string tag, Action<SpriteAtlas> register)
        {
            if (_disposed)
            {
                return;
            }
            if (!_known.Contains(tag))
            {
                RevLog.Error("未配置的图集标签：" + tag + "，请重跑资源配置", "RevGame");
                return;
            }
            Request(tag, register);
        }
        /// <summary>为每个图集登记唯一具名租约；失败也记录完成状态，让预热报错并释放实际引用。</summary>
        private Entry Request(string name, Action<SpriteAtlas> register)
        {
            Entry entry;

            if (_entries.TryGetValue(name, out entry))
            {
                if (entry.Atlas != null)
                {
                    register?.Invoke(entry.Atlas);
                }
                else

                    if (!entry.Finished && register != null)
                    {
                        entry.Waiters.Add(register);
                    }
                return entry;
            }
            entry = new Entry(name);

            if (register != null)
            {
                entry.Waiters.Add(register);
            }
            _entries.Add(name, entry);
            entry.Resource = RevResManager.LoadOwnedAsync(RevResPath.Atlases, name, typeof(SpriteAtlas), nameof(GameSpriteAtlasService), lease =>
            {
                // 同步缓存命中时，失败或绑定回调可能直接触发退出，所以先交付本次租约。
                entry.Resource = lease;
                RevResHandle handle = lease.Handle;
                entry.Finished = true;

                // 退出时已Release的租约不能再减一次，也不能把旧atlas重新交给Unity。
                if (_disposed || entry.Released)
                {
                    entry.Waiters.Clear();
                    return;
                }
                if (!handle.IsLoaded)
                {
                    entry.Waiters.Clear();
                    RevLog.Error("图集加载失败：" + name + "，" + handle.ErrorReason, "RevGame");
                    Release(entry);
                    _entries.Remove(name);
                    return;
                }
                entry.Atlas = handle.Content as SpriteAtlas;
                for (int i = 0; i < entry.Waiters.Count; i++)
                {
                    entry.Waiters[i](entry.Atlas);
                }
                entry.Waiters.Clear();
            }, RevResGroup.Scene);
            // 这里用Scene组是为了避免战斗域force回收误伤同包UI引用；战斗专用图集由下方显式释放。
            return entry;
        }
        /// <summary>离开战斗后延一帧，先让棋盘回池、面板关闭，再撤掉战斗图集租约。</summary>
        private void OnScreenChanged(GameScreen screen)
        {
            int version = ++_screenVersion;

            if (screen != GameScreen.Battle && screen != GameScreen.Endless && screen != GameScreen.Pvp)
            {
                ReleaseBattleAfterViewsAsync(version);
            }
        }

        /// <summary>等本次 UI 和棋盘退出通知处理完，版本相符才释放战斗与无尽界面的共享引用。</summary>
        private async void ReleaseBattleAfterViewsAsync(int version)
        {
            await RevTask.Yield();

            if (_disposed || version != _screenVersion)
            {
                return;
            }
            // 仅在流程边界分配这个小清单；不能一边遍历Dictionary一边删除元素。
            var names = new[] { "PieceFrames", "CombatFrames", "BoardStatus", "EndlessHeartEye", "EndlessCardArrow", "EndlessMenu" };
            foreach (string name in names)
            {
                Entry entry;

                if (!_entries.TryGetValue(name, out entry))
                {
                    continue;
                }
                Release(entry);
                _entries.Remove(name);
            }
            // 真正卸载留给框架流程的资源整理点；这里不在每次关小面板时强制GC或UnloadUnusedAssets。
        }
        /// <summary>一次性释放自己的引用并断开等待者。重复退出、迟到回调不会导致负引用计数。</summary>
        private static void Release(Entry entry)
        {
            if (entry.Released)
            {
                return;
            }
            entry.Released = true;
            entry.Waiters.Clear();
            entry.Atlas = null;
            entry.Resource?.Dispose();
        }
        /// <summary>先退订事件再释放资源，防止卸载过程中又收到新请求；由Bootstrap反向注销服务调用。</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            SpriteAtlasManager.atlasRegistered -= OnAtlasRegistered;
            BindingVersion++;
            SpriteAtlasManager.atlasRequested -= OnAtlasRequested;
            RevEvent.RemoveAllByOwner(this);
            foreach (Entry entry in _entries.Values)
            {
                Release(entry);
            }
            _entries.Clear();
        }
    }
}
