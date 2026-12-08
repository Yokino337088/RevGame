using System;
using Revolution;

namespace RevGame.UI
{
    /// <summary>由独立启动程序集登记的全局确认框队列。窗口调度留在 UI 层，退 Play 时统一撤销。</summary>
    public sealed class GameMessageBoxes : IDisposable
    {
        /// <summary>负责串行展示、等待过期和先关窗后交付结果。各业务仍管理自己的阶段与去重。</summary>
        internal RevPopupQueue Queue { get; } = new RevPopupQueue();

        /// <summary>撤销还在等待的请求并关掉当前窗口。</summary>
        public void Dispose()
        {
            Queue.Dispose();
        }
    }

    /// <summary>业务持有的一次弹窗请求。有确认动作时显示两个按钮，只有说明时显示居中的关闭按钮。</summary>
    public sealed class GameConfirmation : IDisposable
    {
        /// <summary>唯一拥有通用弹窗展示权的队列。</summary>
        private readonly RevPopupQueue _queue;
        /// <summary>本次请求的身份和状态，旧窗口无法结案下一条请求。</summary>
        private readonly RevPopupRequest _ticket;
        /// <summary>仅主动确认时执行，所有终态均会释放。</summary>
        private Action _confirm;
        /// <summary>仅主动点击取消时执行，供需要记录拒绝结果的业务使用。</summary>
        private Action _cancel;
        /// <summary>返回键、加载失败或等待过期时通知业务撤销；宿主主动释放时清掉该回调。</summary>
        private Action _dismiss;

        /// <summary>本次窗口的标题。</summary>
        internal string Title { get; }
        /// <summary>本次窗口的正文，保留调用方传入的换行。</summary>
        internal string Message { get; }
        /// <summary>右侧确认按钮标题。</summary>
        internal string ConfirmLabel { get; }
        /// <summary>取消按钮或单按钮提示的关闭标题。</summary>
        internal string CancelLabel { get; }
        /// <summary>窗体是否应提供确认按钮，由创建时的动作决定。</summary>
        internal bool NeedsConfirmation { get; }
        /// <summary>等待或显示时为真，宿主可以据此挡住重复提交和玩法输入。</summary>
        public bool IsOpen => _ticket.Status == RevPopupStatus.Pending;
        /// <summary>窗口已实际交付并且仍在显示本请求，供诊断读取。</summary>
        internal bool IsVisible => RevUI.Get<GameMessageBoxPanel>()?.Displays(this) == true;

        /// <summary>把这次独立的文案和动作送入通用队列。宿主离场时用 Dispose 撤销。</summary>
        internal GameConfirmation(string title, string message, string confirmLabel, string cancelLabel,
            Action confirm = null, Action cancel = null, Action dismiss = null)
        {
            Title = title;
            Message = message;
            ConfirmLabel = confirmLabel;
            CancelLabel = cancelLabel;
            NeedsConfirmation = confirm != null;
            _confirm = confirm;
            _cancel = cancel;
            _dismiss = dismiss;
            _queue = RevServices.GetRequired<GameMessageBoxes>().Queue;
            _ticket = _queue.Enqueue(Guid.NewGuid().ToString("N"), null, 0, 20, Show, Hide);
            DeliverResultAsync().Forget();
        }

        /// <summary>只让当前票据提交玩家选择。队列会先关闭界面，再交付结果。</summary>
        internal void Choose(bool confirmed)
        {
            _queue.TryComplete(_ticket, confirmed && NeedsConfirmation);
        }

        /// <summary>系统返回或框架收回界面时取消，保留与主动拒绝的区分。</summary>
        internal void Dismiss()
        {
            _queue.Cancel(_ticket);
        }

        /// <summary>宿主退场时释放回调和票据。不会执行玩家的确认或取消动作。</summary>
        public void Dispose()
        {
            _confirm = _cancel = _dismiss = null;
            Dismiss();
        }

        /// <summary>经框架加载唯一通用预制体。打开失败时取消对应票据，释放等待位和按钮动作。</summary>
        private void Show(RevPopupRequest request)
        {
            RevUI.Open<GameMessageBoxPanel, GameConfirmation>(this, panel =>
            {
                if (panel == null && request.Status == RevPopupStatus.Pending)
                {
                    _queue.Cancel(request);
                }
            });
        }

        /// <summary>队列切换活动票据前撤销在途开窗或关掉当前窗体。</summary>
        private void Hide(RevPopupRequest request)
        {
            RevUI.Close<GameMessageBoxPanel>();
        }

        /// <summary>结案后清除委托再调用业务，避免回调重开窗口或连点造成重复执行。</summary>
        private async RevTask DeliverResultAsync()
        {
            RevPopupStatus status = await _ticket.WaitAsync();
            Action action = status switch
            {
                RevPopupStatus.Confirmed => _confirm,
                RevPopupStatus.Declined => _cancel,
                _ => _dismiss
            };
            _confirm = _cancel = _dismiss = null;
            action?.Invoke();
        }
    }
}
