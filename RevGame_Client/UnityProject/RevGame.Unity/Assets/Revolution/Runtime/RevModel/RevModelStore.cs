using System;
using System.Collections.Generic;

namespace Revolution
{
    /// <summary>
    /// 一个数据实例的写侧。业务决定合法的整份状态，框架提交、递增版本、通知观察者及调度保存。
    /// 在主线程串行使用；将 View 交给只读方，服务或 RevScope 负责释放写侧。
    /// </summary>
    public sealed class RevModelStore<T> : IDisposable, IRevModelSubscriptions where T : unmanaged, IEquatable<T>
    {
        /// <summary>按登记顺序排列的监听条目。派发中的取消会把回调置空，派发结束后移除。</summary>
        private struct Observer
        {
            /// <summary>在一个实例内唯一的登记编号，用于识别过期句柄。</summary>
            public ulong Id;

            /// <summary>提交后读取最新视图的回调。取消后为空。</summary>
            public Action Callback;
        }

        /// <summary>最近一份已提交的快照，关闭时置为默认值。</summary>
        private T _value;

        /// <summary>模型寿命内的修订号。初值为零，实际变化才加一。</summary>
        private ulong _version;

        /// <summary>可选的域所有者。关闭域门后立即拒绝外部读写。</summary>
        private RevScopeHandle _scope;

        /// <summary>存储写入的时机。仅创建了检查点时使用。</summary>
        private readonly RevModelSaveMode _saveMode;

        /// <summary>业务写入适配器。释放时断开适配器捕获的宿主。</summary>
        private RevModelSave<T> _save;

        /// <summary>持久模型独占的框架检查点，纯内存模型没有计时器和应用事件订阅。</summary>
        private RevSaveCheckpoint _checkpoint;

        /// <summary>观察者集合，按需创建。正常提交只遍历已登记的监听。</summary>
        private List<Observer> _observers;

        /// <summary>本模型发过的最后一个观察编号。释放的编号无需复用。</summary>
        private ulong _nextObserver;

        /// <summary>写侧已结束，旧视图只能返回失效。</summary>
        private bool _closed;

        /// <summary>正在同步派发通知，取消订阅需要延后压缩。</summary>
        private bool _notifying;

        /// <summary>存在派发中移除的条目，派发结束时才整理集合。</summary>
        private bool _removed;

        /// <summary>正在调用业务存储适配器，拒绝同一模型的重入写入。</summary>
        private bool _saving;

        /// <summary>由 RevModel 装配数据和可选持久化。造模与预留观察列表发生在启动或进域时。</summary>
        internal RevModelStore(in T initial, int observerCapacity, RevScopeHandle scope, RevModelSave<T> save = null,
            RevModelSaveMode saveMode = RevModelSaveMode.Checkpoint, float delaySeconds = 0f, bool flushOnPause = false)
        {
            if (observerCapacity < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(observerCapacity));
            }
            _value = initial;
            _scope = scope;
            _save = save;
            _saveMode = saveMode;
            if (observerCapacity > 0)
            {
                _observers = new List<Observer>(observerCapacity);
            }
            if (save != null)
            {
                _checkpoint = new RevSaveCheckpoint(SaveSnapshot, delaySeconds, flushOnPause);
            }
        }

        /// <summary>读侧与本实例同寿命。取视图只复制一个引用。</summary>
        public RevModelView<T> View => new RevModelView<T>(this);

        /// <summary>宿主仍接受读写。域开始关闭时即失效，即使清理步骤尚未执行。</summary>
        public bool IsOpen => !_closed && (_scope == null || _scope.IsOpen);

        /// <summary>由业务写侧同步读取当前值，过期时抛出异常。</summary>
        public T Read()
        {
            EnsureOpen();
            return _value;
        }

        /// <summary>将值和版本从同一实例读出。只在模型存活时返回 true。</summary>
        internal bool TryRead(out T value, out ulong version)
        {
            if (IsOpen)
            {
                value = _value;
                version = _version;
                return true;
            }
            value = default;
            version = 0;
            return false;
        }

        /// <summary>提交已校验的完整快照。相同值返回 false；过期或在自身通知、保存回调里重入写入会抛出异常。</summary>
        public bool Set(in T next)
        {
            EnsureOpen();
            if (_notifying || _saving)
            {
                throw new InvalidOperationException("不能在模型自身的通知或保存回调中重入写入。");
            }
            return Commit(in next);
        }

        /// <summary>
        /// 仅当本实例仍存活且版本相符时接收异步结果。版本失效、重入或关闭时返回 false；
        /// 版本相符的重复值也表示接收成功，版本不递增。跨帧必须保留最初读取数据的写侧实例。
        /// </summary>
        public bool TrySet(ulong expectedVersion, in T next)
        {
            if (!IsOpen || _notifying || _saving || _version != expectedVersion)
            {
                return false;
            }
            Commit(in next);
            return true;
        }

        /// <summary>检测真实变化，完整提交后登记保存，再依登记顺序通知观察方。</summary>
        private bool Commit(in T next)
        {
            if (_value.Equals(next))
            {
                return false;
            }

            // 整份状态先完成提交。观察方读取同一版本，永远不会看到更新到一半的字段。
            _value = next;
            _version++;
            if (_checkpoint != null)
            {
                _checkpoint.MarkDirty(schedule: _saveMode == RevModelSaveMode.Deferred);
                if (_saveMode == RevModelSaveMode.Immediate)
                {
                    _checkpoint.FlushAutomatically();
                }
            }
            Notify();
            return true;
        }

        /// <summary>通知本轮开始时已有的监听。关闭域或释放后停止，不影响已经完成的状态提交。</summary>
        private void Notify()
        {
            List<Observer> observers = _observers;
            if (observers == null || observers.Count == 0)
            {
                return;
            }

            // 此轮只遍历进入派发时的范围。取消会原地置空，避免跳过其它监听或复制列表。
            int count = observers.Count;
            _notifying = true;
            try
            {
                for (int i = 0; i < count && IsOpen; i++)
                {
                    try
                    {
                        observers[i].Callback?.Invoke();
                    }
                    catch (Exception error)
                    {
                        RevLog.Exception(error, "数据模型的观察回调失败", "RevModel");
                    }
                }
            }
            finally
            {
                _notifying = false;
                if (_removed)
                {
                    CompactObservers(observers);
                    _removed = false;
                }
            }
        }

        /// <summary>接入一个观察者并返回可复制的取消句柄。这里只登记，初次显示由读取方主动取值。</summary>
        internal RevModelSubscription Subscribe(Action changed)
        {
            EnsureOpen();
            if (changed == null)
            {
                throw new ArgumentNullException(nameof(changed));
            }
            ulong id = ++_nextObserver;
            (_observers ??= new List<Observer>(1)).Add(new Observer { Id = id, Callback = changed });
            return new RevModelSubscription(this, id);
        }

        /// <summary>按登记编号摘掉监听。派发中延后压缩，防止删除改变后续监听顺序。</summary>
        void IRevModelSubscriptions.Unsubscribe(ulong id)
        {
            if (_observers == null)
            {
                return;
            }
            for (int i = 0; i < _observers.Count; i++)
            {
                if (_observers[i].Id != id)
                {
                    continue;
                }
                if (_notifying)
                {
                    _observers[i] = default;
                    _removed = true;
                }
                else
                {
                    _observers.RemoveAt(i);
                }
                return;
            }
        }

        /// <summary>只在派发中发生取消时按原顺序压紧集合，下一次通知只遍历有效项。</summary>
        private static void CompactObservers(List<Observer> observers)
        {
            int write = 0;
            for (int read = 0; read < observers.Count; read++)
            {
                Observer item = observers[read];
                if (item.Callback != null)
                {
                    observers[write++] = item;
                }
            }
            observers.RemoveRange(write, observers.Count - write);
        }

        /// <summary>立即保存已标脏的数据。写入失败抛给调用者并保留待保存标记。</summary>
        public void Flush()
        {
            EnsureOpen();
            _checkpoint?.Flush();
        }

        /// <summary>检查点写入同步快照。禁止存储适配器在写入中修改同一个实例。</summary>
        private void SaveSnapshot()
        {
            T snapshot = _value;
            _saving = true;
            try
            {
                _save(in snapshot);
            }
            finally
            {
                _saving = false;
            }
        }

        /// <summary>关闭的写侧读写都不应悄悄成功。跨帧消费者使用 TryRead 或 TrySet。</summary>
        private void EnsureOpen()
        {
            if (!IsOpen)
            {
                throw new ObjectDisposedException(nameof(RevModelStore<T>));
            }
        }

        /// <summary>到期或提前释放时先停止对外变化，再尝试提交存档，并归还计时器、观察者和宿主引用。</summary>
        public void Dispose()
        {
            if (_closed)
            {
                return;
            }
            _closed = true;
            _scope?.Disown(this);
            _scope = null;

            // 关闭期间仍需要最后一个内部快照。即使存储失败，收尾也不能留下全局事件或定时器。
            try
            {
                _checkpoint?.Flush();
            }
            finally
            {
                _checkpoint?.Dispose();
                _checkpoint = null;
                _save = null;
                _observers?.Clear();
                _observers = null;
                _value = default;
            }
        }
    }
}
