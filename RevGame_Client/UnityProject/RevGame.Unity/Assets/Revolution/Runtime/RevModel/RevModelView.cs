using System;

namespace Revolution
{
    /// <summary>观察句柄调用的取消接线。由登记该监听的模型实现，调用者只能取消自己的登记。</summary>
    internal interface IRevModelSubscriptions
    {
        /// <summary>取消本模型的指定登记。重复注销和已经过期的编号都是空操作。</summary>
        void Unsubscribe(ulong id);
    }

    /// <summary>一次观察登记的值类型句柄。面板和域可在退出时归还，复制后的句柄也可安全重复释放。</summary>
    public readonly struct RevModelSubscription : IDisposable
    {
        /// <summary>登记的模型，默认句柄没有来源。</summary>
        private readonly IRevModelSubscriptions _source;

        /// <summary>在该来源实例内唯一的登记编号。</summary>
        private readonly ulong _id;

        /// <summary>由模型在成功登记后创建，保留取消所需的来源和编号。</summary>
        internal RevModelSubscription(IRevModelSubscriptions source, ulong id)
        {
            _source = source;
            _id = id;
        }

        /// <summary>取消观察，之后的通知会跳过这条登记。</summary>
        public void Dispose()
        {
            _source?.Unsubscribe(_id);
        }
    }

    /// <summary>供界面和其它消费者持有的只读入口。快照按值返回，旧域或已释放模型的视图会失效。</summary>
    public readonly struct RevModelView<T> where T : unmanaged, IEquatable<T>
    {
        /// <summary>持有实际数据的实例，默认视图没有来源。</summary>
        private readonly RevModelStore<T> _store;

        /// <summary>由写侧创建视图，消费者拿不到写侧接口。</summary>
        internal RevModelView(RevModelStore<T> store)
        {
            _store = store;
        }

        /// <summary>读取当前快照。用于确认仍在寿命内的同步消费者；无有效来源时抛出异常。</summary>
        public T Read()
        {
            if (_store == null)
            {
                throw new InvalidOperationException("模型视图尚未绑定。");
            }
            return _store.Read();
        }

        /// <summary>同时读快照和实例内版本。迟到回调应使用这个入口，失效时返回 false 和默认值。</summary>
        public bool TryRead(out T value, out ulong version)
        {
            if (_store != null)
            {
                return _store.TryRead(out value, out version);
            }
            value = default;
            version = 0;
            return false;
        }

        /// <summary>
        /// 登记提交后的同步通知。初值用 Read 读取；当前通知期间新增的监听从下一次提交开始工作。
        /// 由消费者或面板绑定释放句柄，模型释放时也会断开。
        /// </summary>
        public RevModelSubscription Subscribe(Action changed)
        {
            if (_store == null)
            {
                throw new InvalidOperationException("模型视图尚未绑定。");
            }
            return _store.Subscribe(changed);
        }
    }
}
