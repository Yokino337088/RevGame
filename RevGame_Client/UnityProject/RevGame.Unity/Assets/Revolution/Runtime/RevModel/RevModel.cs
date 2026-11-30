using System;

namespace Revolution
{
    /// <summary>存档提交时机。业务挑选检查点，RevModel 负责标脏、合并和释放时提交。</summary>
    public enum RevModelSaveMode
    {
        /// <summary>值变化后立刻提交，适合低频、需要马上记账的进度。</summary>
        Immediate,
        /// <summary>从第一次变化开始合并一个非缩放时间窗口，适合滑杆和积分。</summary>
        Deferred,
        /// <summary>只在显式 Flush、配置的应用生命周期或释放时提交。</summary>
        Checkpoint
    }

    /// <summary>将已提交的只读快照同步写入业务存储。写入失败应抛出异常以保留待保存标记。</summary>
    public delegate void RevModelSave<T>(in T value) where T : unmanaged, IEquatable<T>;

    /// <summary>
    /// 创建具有明确寿命的数据模型。模型实例由业务宿主或 RevScope 持有，同一类型可以有多个独立实例。
    /// 所有入口在 Unity 主线程使用，启动时只声明初值、所有者和可选存储适配器。
    /// </summary>
    public static class RevModel
    {
        /// <summary>创建纯内存模型。常驻服务或测试宿主持有写侧，结束时释放。预留观察容量可省去接线时扩容。</summary>
        public static RevModelStore<T> Create<T>(in T initial, int observerCapacity = 0) where T : unmanaged, IEquatable<T>
        {
            return new RevModelStore<T>(in initial, observerCapacity, null);
        }

        /// <summary>创建域内模型，退出时自动清理。省略作用域时继承 RevScope 有效归属，无活动域时拒绝创建。</summary>
        public static RevModelStore<T> CreateScoped<T>(in T initial, RevScopeHandle scope = null, int observerCapacity = 0)
            where T : unmanaged, IEquatable<T>
        {
            scope ??= RevScope.DefaultNode;
            if (scope == null || !scope.IsOpen)
            {
                throw new InvalidOperationException("创建域内模型需要已打开的 RevScope。");
            }
            return scope.Own(new RevModelStore<T>(in initial, observerCapacity, scope));
        }

        /// <summary>
        /// 从业务存储恢复一次，之后用快照读写内存。适配器负责默认值、格式、版本和损坏数据的判定。
        /// 指定域时由域自动释放，否则由业务宿主释放。保存失败后可以在 Flush 再次尝试。
        /// </summary>
        public static RevModelStore<T> CreatePersistent<T>(Func<T> restore, RevModelSave<T> save,
            RevModelSaveMode mode = RevModelSaveMode.Deferred, float delaySeconds = 0.2f, bool flushOnPause = true,
            RevScopeHandle scope = null, int observerCapacity = 0) where T : unmanaged, IEquatable<T>
        {
            if (restore == null)
            {
                throw new ArgumentNullException(nameof(restore));
            }
            if (save == null)
            {
                throw new ArgumentNullException(nameof(save));
            }
            if (mode != RevModelSaveMode.Immediate && mode != RevModelSaveMode.Deferred && mode != RevModelSaveMode.Checkpoint)
            {
                throw new ArgumentOutOfRangeException(nameof(mode));
            }
            if (delaySeconds < 0f || float.IsNaN(delaySeconds) || float.IsInfinity(delaySeconds))
            {
                throw new ArgumentOutOfRangeException(nameof(delaySeconds));
            }
            if (observerCapacity < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(observerCapacity));
            }
            if (scope != null && !scope.IsOpen)
            {
                throw new InvalidOperationException("目标 RevScope 已关闭，无法恢复模型。");
            }

            // 先读既有格式，成功后再登记保存回调。恢复失败不会留下定时器或监听。
            T initial = restore();
            if (scope != null && !scope.IsOpen)
            {
                throw new InvalidOperationException("模型恢复期间目标 RevScope 已关闭。");
            }
            var store = new RevModelStore<T>(in initial, observerCapacity, scope, save, mode, delaySeconds, flushOnPause);
            return scope == null ? store : scope.Own(store);
        }
    }
}
