// ============================================================
// RevPool.cs —— 对象池门面（业务唯一入口 · Unity 对象）
//
// 位置：Runtime\ObjectPool\Facade\
//
// 【推荐：按类型取，路径写在脚本的 [RevPoolPrefab] 特性上（和 UI 面板的 [RevUIPanel] 一样）】
//     [RevPoolPrefab("Battle/Bullet", "Bullet_Normal", Group = RevResGroup.Battle)]   // 名字省略 = 类名
//     public class Bullet : MonoBehaviour { }
//
//     Bullet b = RevPool.Get<Bullet>(firePoint);                                       // 同步
//     RevPool.GetAsync<Bullet>(b => b.transform.position = muzzle.position);           // 异步（真机首次 / WebGL）
//     RevPool.Return(b);
//
// 【手填路径的老写法仍然可用（预制体上没有脚本、或临时取一下时）】
//     GameObject bullet = RevPool.Get("Battle/Bullet/Blue", firePoint);          // 同步（池里有 / 已加载）
//     Bullet b = RevPool.Get<Bullet>("Battle/Bullet/Blue", firePoint);           // 直接拿组件
//     RevPool.Return(bullet);                                                    // 归还
//     RevPool.Return(bullet, delayFrames: 5);                                    // 等 5 帧再回收（特效播完）
//
//     // 真机首次 / WebGL：用异步（和资源系统一致，同步加载在 WebGL 上不可用）
//     RevPool.GetAsync("Battle/Bullet/Blue", go => { ... }, firePoint, RevResGroup.Battle);
//
// 【它是怎么"基于资源加载系统"的】
//   · 取对象的路径就是资源系统的逻辑路径（可以用生成的 RevResPath 常量拼，有编译期保护）；
//   · prefab 通过 RevResManager 加载，池**端着那份 RevResHandle 引用** → 池在，prefab 就不会被卸载；
//   · 池销毁时还掉引用，prefab 才有机会卸载；
//   · 传 RevResGroup 后，prefab 归属该分组，切场景时可以整组清账（见下面 ClearGroup）。
//
// 【对象池自己不管"实例状态重置"，那是你的组件的事】
//   预制体上的脚本实现 IRevPoolable，取出/归还时会自动回调：
//     OnPoolGet()     → 重置动画、重新播放粒子、计时归零
//     OnPoolReturn()  → 停止音效、清空数据、解绑事件
//   不需要为了池化去改预制体结构，也不会在业务代码里到处写"取出后记得初始化"。
//
// 【C# 引用对象用另一个门面】RevRefPool（配置 DTO、消息体这类不需要 Unity 对象的东西）。
//
// 【线程约定】只在主线程使用（和 Unity 一致）。
// ============================================================
using System;
using UnityEngine;

namespace Revolution
{
    /// <summary>按值保存一次 GameObject 借用，延迟回调需用原凭证检查写入与归还权限。</summary>
    public readonly struct RevPoolLease
    {
        /// <summary>实例标记不随同一对象的再次借出而更换。</summary>
        private readonly RevPooledMember _member;
        /// <summary>借出时的池身份，重绑后旧凭证失效。</summary>
        private readonly int _pool;
        /// <summary>本次借用代次，归还前立即失效。</summary>
        private readonly long _version;

        /// <summary>捕获现有借用，空对象和非池对象得到无效凭证。</summary>
        internal RevPoolLease(RevPooledMember member)
        {
            _member = member;
            _pool = member != null ? member.PoolId : 0;
            _version = member != null ? member.RentVersion : 0;
        }

        /// <summary>同时核对实例、池和本次借用，不依赖激活状态。</summary>
        public bool IsCurrent => _pool != 0 && (_version & 1L) != 0 && _member != null
            && _member.PoolId == _pool && _member.RentVersion == _version;

        /// <summary>只归还本次借用，重复或迟到的请求不会碰新使用者。</summary>
        public bool TryReturn(int delayFrames = -1)
        {
            if (!IsCurrent)
            {
                RevLifetimeDiagnostics.RejectPool();
                return false;
            }
            return RevPool.Return(_member, delayFrames);
        }
    }

    /// <summary>Unity 对象池门面（GameObject / 组件）。一行取出、一行归还。</summary>
    public static class RevPool
    {
        /// <summary>取出后立即捕获，异步完成时使用保存的原值，不能重新从实例捕获。</summary>
        public static RevPoolLease CaptureLease(GameObject item)
        {
            return new RevPoolLease(item != null ? item.GetComponent<RevPooledMember>() : null);
        }

        private static int _maxIdlePerPool = 64;
        private static int _delayRecycleFrames;

        // ==================== 配置 ====================

        /// <summary>
        /// 每条池的空闲上限（默认 64，0 = 不限）。
        /// 设置会立即对所有已有池生效（超出部分销毁），以后新建的池也用它。
        /// ★ 同时作用于 GameObject 池和 <see cref="RevRefPool"/> 引用池 —— 一个开关管两类，省得记两处。
        /// </summary>
        public static int MaxIdlePerPool
        {
            get => _maxIdlePerPool;
            set
            {
                _maxIdlePerPool = value < 0 ? 0 : value;
                RevGameObjectPools.ApplyCapacityToAll(_maxIdlePerPool);
                RevRefPools.ApplyCapacityToAll(_maxIdlePerPool);
            }
        }

        /// <summary>归还时默认延迟多少帧才真正进池（默认 0 = 立即）。</summary>
        public static int DelayRecycleFrames
        {
            get => _delayRecycleFrames;
            set => _delayRecycleFrames = value < 0 ? 0 : value;
        }

        /// <summary>日志出口（默认在 Unity 下接 Debug.LogWarning）。</summary>
        public static Action<string> Log
        {
            get => RevPoolLog.Sink;
            set => RevPoolLog.Sink = value;
        }

        // ==================== 取（同步）====================

        /// <summary>
        /// 取一个 GameObject。
        /// 池里有 → 直接复用（一行代码、零加载）；池里没有 → 通过资源系统加载 prefab 再实例化。
        /// ★ 同步加载在 WebGL / 小游戏上不可用，且真机首次加载会卡帧 —— 那两种情况用 <see cref="GetAsync"/>。
        /// </summary>
        /// <param name="rootPath">资源所在的根目录（用生成的 RevResPath 常量，如 "Battle/Bullet/"）</param>
        /// <param name="resName">资源名（不带扩展名，如 "Blue"）</param>
        /// <param name="parent">取出来挂到哪个节点下（可空）</param>
        /// <param name="group">资源分类，用于显式维护操作。</param>
        /// <param name="owner">省略时在当前域内分池。跨域共享传 RevScope.GlobalOwner。</param>
        public static GameObject Get(string rootPath, string resName, Transform parent = null,
            RevResGroup group = RevResGroup.Unknown, object owner = null)
            => RevGameObjectPools.Get(rootPath, resName, parent, group, RevScope.ScopeOf(owner));

        /// <summary>从当前或显式所有者的域池取组件，缺组件时自动归还实例。</summary>
        public static T Get<T>(string rootPath, string resName, Transform parent = null, RevResGroup group = RevResGroup.Unknown, object owner = null)
            where T : Component
        {
            GameObject item = RevGameObjectPools.Get(rootPath, resName, parent, group, RevScope.ScopeOf(owner));
            return ExtractComponent<T>(item, rootPath, resName);
        }

        /// <summary>
        /// 用已经持有的 prefab 引用取对象（省掉路径哈希，热路径更快）。
        /// 注意：这类池不持有资源引用，prefab 的生命周期由调用方保证。
        /// </summary>
        public static GameObject Get(GameObject prefab, Transform parent = null, object owner = null)
            => RevGameObjectPools.Get(prefab, parent, RevScope.ScopeOf(owner));

        /// <summary>在指定所有者的域池中用 prefab 取组件。调用者负责提供有效 prefab。</summary>
        public static T Get<T>(GameObject prefab, Transform parent = null, object owner = null) where T : Component
        {
            GameObject item = RevGameObjectPools.Get(prefab, parent, RevScope.ScopeOf(owner));
            return ExtractComponent<T>(item, prefab);
        }

        // ==================== 取（异步）====================

        /// <summary>
        /// 异步取一个 GameObject（真机首次加载 / WebGL 必须走这条）。
        /// 加载失败时回调收到 <c>null</c>（失败原因看 <c>RevResManager.Get(rootPath, resName).ErrorReason</c>）。
        /// 请求的引用默认随同一域释放，退出后不再派发回调。全局请求自行配对归还本次引用。
        /// 池若因此新建，会另持有独立的一份 prefab 租约直到池销毁。
        /// </summary>
        public static RevResHandle GetAsync(string rootPath, string resName, Action<GameObject> onFinished,
            Transform parent = null, RevResGroup group = RevResGroup.Unknown, object owner = null)
            => RevGameObjectPools.GetAsync(rootPath, resName, onFinished, parent, group, RevScope.ScopeOf(owner));

        /// <summary>异步取当前域或显式域的组件，缺组件时销掉本次借用并交付失败。</summary>
        public static RevResHandle GetAsync<T>(string rootPath, string resName, Action<T> onFinished,
            Transform parent = null, RevResGroup group = RevResGroup.Unknown, object owner = null) where T : Component
        {
            return RevGameObjectPools.GetAsync(rootPath, resName, item =>
            {
                if (item == null)
                {
                    onFinished?.Invoke(null);
                    return;
                }

                if (item.GetComponent<T>() is T component)
                {
                    onFinished?.Invoke(component);
                    return;
                }

                RevPoolLog.Error($"「{RevResPathUtil.Join(rootPath, resName)}」的预制体上没有 {typeof(T).Name} 组件，已把对象还回池里。");
                RevGameObjectPools.Return(item, 0);
                onFinished?.Invoke(null);
            }, parent, group, RevScope.ScopeOf(owner));
        }

        // ==================== 取（按类型，路径写在特性上）====================

        /// <summary>
        /// 按类型取对象（推荐）：预制体路径从 <typeparamref name="T"/> 上的 <see cref="RevPoolPrefabAttribute"/> 读取，
        /// 取用处不用再写任何路径字符串。
        /// <code>
        /// [RevPoolPrefab("Battle/Bullet", "Bullet_Normal", Group = RevResGroup.Battle)]
        /// public class Bullet : MonoBehaviour { }
        ///
        /// Bullet b = RevPool.Get&lt;Bullet&gt;(firePoint);
        /// </code>
        /// ★ 同步加载在 WebGL / 小游戏上不可用，真机首次加载也会卡帧 —— 那两种情况用 <see cref="GetAsync{T}(Action{T}, Transform)"/>。
        /// ★ 类型上没写特性 → 报错并返回 null（错误信息会告诉你怎么加）。
        /// </summary>
        /// <param name="parent">取出来挂到哪个节点下（可空）</param>
        public static T Get<T>(Transform parent = null, object owner = null) where T : Component
        {
            if (!TryResolve<T>(out string root, out string name, out RevResGroup group)) return null;

            GameObject item = RevGameObjectPools.Get(root, name, parent, group, RevScope.ScopeOf(owner));
            return ExtractComponent<T>(item, root, name);
        }

        /// <summary>
        /// 按类型异步取对象（推荐；真机首次加载 / WebGL 必须走这条）。路径同样来自 <see cref="RevPoolPrefabAttribute"/>。
        /// <code>
        /// RevPool.GetAsync&lt;Bullet&gt;(b => b.transform.position = muzzle.position);
        /// </code>
        /// 加载失败 / 类型没写特性 / 预制体上没有该组件时，回调收到 <c>null</c>（并有明确报错），记得判空。
        /// </summary>
        /// <param name="onFinished">取到后的回调（池里有现成的会立即同步回调）</param>
        /// <param name="parent">取出来挂到哪个节点下（可空）</param>
        /// <returns>prefab 的资源句柄；类型没写特性时返回 <see cref="RevResHandle.Empty"/></returns>
        public static RevResHandle GetAsync<T>(Action<T> onFinished, Transform parent = null, object owner = null) where T : Component
        {
            if (!TryResolve<T>(out string root, out string name, out RevResGroup group))
            {
                onFinished?.Invoke(null);
                return RevResHandle.Empty;
            }

            return GetAsync<T>(root, name, onFinished, parent, group, owner);
        }

        // ==================== 归还 ====================

        /// <summary>
        /// 归还一个 GameObject。
        /// <paramref name="delayFrames"/> 传 -1（默认）表示用 <see cref="DelayRecycleFrames"/> 的全局设置。
        /// </summary>
        public static bool Return(GameObject item, int delayFrames = -1)
            => RevGameObjectPools.Return(item, ResolveDelay(delayFrames));

        /// <summary>归还一个组件（等价于归还它所在的 GameObject）。</summary>
        public static bool Return(Component item, int delayFrames = -1)
            => RevGameObjectPools.Return(item, ResolveDelay(delayFrames));

        // ==================== 清理 ====================

        /// <summary>清空某条池的空闲实例（池保留，之后还能继续用）。返回销毁数量。</summary>
        public static int Clear(string rootPath, string resName) => RevGameObjectPools.Clear(rootPath, resName);

        /// <summary>
        /// 按类型清空某条池的空闲实例（推荐）：路径从 <typeparamref name="T"/> 上的 <see cref="RevPoolPrefabAttribute"/> 读取，
        /// 和 <c>RevPool.Get&lt;T&gt;()</c> 找的是同一条池，取用时没写路径字符串，清理时也不用再写。
        /// <code>
        /// RevPool.Clear&lt;Bullet&gt;();      // 等价于 RevPool.Clear("Battle/Bullet", "Bullet_Normal")
        /// </code>
        /// 类型上没写特性 → 报错（提示怎么加特性）并返回 0，不会误清别的池。
        /// </summary>
        public static int Clear<T>() where T : Component
        {
            // 解析失败（没写特性）时 TryResolve 内部已经报过错，这里安静地返回 0 即可。
            if (!TryResolve<T>(out string root, out string name, out _)) return 0;

            return RevGameObjectPools.Clear(root, name);
        }

        /// <summary>清空所有池的空闲实例（池保留）。返回销毁总数。</summary>
        public static int ClearAll() => RevGameObjectPools.ClearAll();

        /// <summary>清空某资源分组下各池的空闲实例，但保留池本身和 prefab 引用。</summary>
        public static int ClearGroup(RevResGroup group) => RevGameObjectPools.ClearGroup(group);

        /// <summary>
        /// 销毁某资源分组下的所有池，包括空闲、延迟回收和借出中的实例，并归还池持有的 prefab 引用。
        /// 调用顺序：先调用此方法，再调用 <c>RevResBootstrap.Instance.Shutdown(group)</c>。
        /// </summary>
        public static int DestroyGroup(RevResGroup group) => RevGameObjectPools.DestroyGroup(group);

        /// <summary>销毁整条池（空闲实例销毁 + 还掉 prefab 引用）。按"根目录 + 资源名"找。</summary>
        public static bool DestroyPool(string rootPath, string resName, object owner = null)
            => RevGameObjectPools.DestroyPool(rootPath, resName, RevScope.ScopeOf(owner));

        /// <summary>
        /// 按类型销毁整条池（推荐）：路径从 <typeparamref name="T"/> 上的 <see cref="RevPoolPrefabAttribute"/> 读取，
        /// 和 <c>RevPool.Get&lt;T&gt;()</c> 找的是同一条池。
        /// <code>
        /// RevPool.DestroyPool&lt;Bullet&gt;();   // 等价于 RevPool.DestroyPool("Battle/Bullet", "Bullet_Normal")
        /// </code>
        /// 类型上没写特性 → 报错并返回 false；池本来就不存在 → 也返回 false（和字符串版本行为一致）。
        /// </summary>
        public static bool DestroyPool<T>(object owner = null) where T : Component
        {
            if (!TryResolve<T>(out string root, out string name, out _)) return false;

            return RevGameObjectPools.DestroyPool(root, name, RevScope.ScopeOf(owner));
        }

        /// <summary>销毁整条池。按 prefab 引用找。</summary>
        public static bool DestroyPool(GameObject prefab, object owner = null) => RevGameObjectPools.DestroyPool(prefab, RevScope.ScopeOf(owner));

        /// <summary>销毁全部对象池（GameObject 池 + 引用池）。回登录 / 退出游戏时用。</summary>
        public static void DestroyAll()
        {
            RevGameObjectPools.DestroyAll();
            RevRefPools.DestroyAll();
        }

        /// <summary>统一设置所有池的空闲上限（等价于设置 <see cref="MaxIdlePerPool"/>）。</summary>
        public static void ApplyCapacityToAll(int capacity) => MaxIdlePerPool = capacity;

        /// <summary>每条池最多留 <paramref name="keepCount"/> 个空闲实例，其余销毁。返回销毁总数。</summary>
        public static int TrimAll(int keepCount) => RevGameObjectPools.TrimAll(keepCount);

        // ==================== 驱动 / 诊断 ====================

        /// <summary>
        /// 推进延迟回收。<b>由 <see cref="RevPoolDriver"/> 每帧自动调用</b>，
        /// 业务不用管（工程外测试可以手动调它来验证延迟回收）。
        /// </summary>
        public static void Tick()
        {
            RevRefPools.Tick();
            RevGameObjectPools.Tick();
        }

        /// <summary>当前域或显式所有者的一条池统计。读取其它域时明确指定所有者。</summary>
        public static RevPoolStats GetStats(string rootPath, string resName, object owner = null)
            => RevGameObjectPools.GetStats(rootPath, resName, RevScope.ScopeOf(owner));

        /// <summary>把某条池的请求计数清零。</summary>
        public static void ResetStats(string rootPath, string resName) => RevGameObjectPools.ResetStats(rootPath, resName);

        /// <summary>把所有池（含引用对象池）的请求计数清零。</summary>
        public static void ResetStatsAll() => RevGameObjectPools.ResetStatsAll();

        /// <summary>所有池（含引用池）的合计统计。</summary>
        public static RevPoolStats GetGlobalStats()
        {
            RevPoolStats go = RevGameObjectPools.GetGlobalStats();
            RevPoolStats reference = RevRefPools.GetGlobalStats();

            go.Created += reference.Created;
            go.Destroyed += reference.Destroyed;
            go.Lost += reference.Lost;
            go.GetCount += reference.GetCount;
            go.Hit += reference.Hit;
            go.Miss += reference.Miss;
            go.ReturnCount += reference.ReturnCount;
            go.IdleCount += reference.IdleCount;
            go.ActiveCount += reference.ActiveCount;
            go.Recycling += reference.Recycling;

            return go;
        }

        /// <summary>把所有池的统计打成一坨文本（排查 / 汇报用）。</summary>
        public static string DumpStats() => RevGameObjectPools.DumpStats();

        // ==================== 内部 ====================

        private static int ResolveDelay(int delayFrames) => delayFrames < 0 ? _delayRecycleFrames : delayFrames;

        /// <summary>读取类型上的 [RevPoolPrefab]；没写就报一条能直接照抄修复的错误。</summary>
        private static bool TryResolve<T>(out string root, out string name, out RevResGroup group)
        {
            if (RevPoolPrefabInfo<T>.Declared)
            {
                root = RevPoolPrefabInfo<T>.Root;
                name = RevPoolPrefabInfo<T>.ResName;
                group = RevPoolPrefabInfo<T>.Group;
                return true;
            }

            root = null;
            name = null;
            group = RevResGroup.Unknown;
            RevPoolLog.Error($"{typeof(T).Name} 上没有 [RevPoolPrefab] 特性，不知道它的预制体在哪。" +
                             $"在类上加一行：[RevPoolPrefab(\"资源根目录\", \"预制体名（可省略，默认 {typeof(T).Name}）\")]；" +
                             $"（特性不会继承，子类要自己写）。也可以改用 RevPool.Get(\"根目录\", \"资源名\") 的手填路径写法。");
            return false;
        }

        /// <summary>按逻辑路径找组件。只有异常路径才拼接资源名，正常每次取用不分配字符串。</summary>
        private static T ExtractComponent<T>(GameObject item, string rootPath, string resName) where T : Component
        {
            if (item == null)
            {
                return null;
            }
            if (item.TryGetComponent(out T component))
            {
                return component;
            }
            RevPoolLog.Error($"「{RevResPathUtil.Join(rootPath, resName)}」的预制体上没有 {typeof(T).Name} 组件，已归还实例。");
            RevGameObjectPools.Return(item, 0);
            return null;
        }

        /// <summary>按已有 prefab 取组件。正常复用无须读取 Unity 对象的名称。</summary>
        private static T ExtractComponent<T>(GameObject item, GameObject prefab) where T : Component
        {
            if (item == null)
            {
                return null;
            }
            if (item.TryGetComponent(out T component))
            {
                return component;
            }
            RevPoolLog.Error($"「{prefab.name}」的预制体上没有 {typeof(T).Name} 组件，已归还实例。");
            RevGameObjectPools.Return(item, 0);
            return null;
        }
    }
}
