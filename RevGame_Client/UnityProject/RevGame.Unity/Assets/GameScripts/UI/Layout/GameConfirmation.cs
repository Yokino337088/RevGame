using System;
using RevGame.Data;
using RevGame.View;
using Revolution;
using UnityEngine;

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

    /// <summary>单个确认框的可选排版。不传字段就由共用预制体提供默认值。</summary>
    public readonly struct GameMessageBoxLayout
    {
        /// <summary>安全设计框内的卡片宽高，单位为设计像素。</summary>
        internal readonly Vector2? PanelSize;
        /// <summary>确认按钮中心相对卡片中心的偏移，单位为设计像素。</summary>
        internal readonly Vector2? ConfirmPosition;
        /// <summary>取消或单个关闭按钮相对卡片中心的偏移，单位为设计像素。</summary>
        internal readonly Vector2? CancelPosition;
        /// <summary>可选立绘，展示期间使用现有图集租约。</summary>
        internal readonly GamePortraitReference? Portrait;
        /// <summary>立绘在卡片内的归一化矩形，从卡片左下角起算。</summary>
        internal readonly Rect? PortraitArea;
        /// <summary>标题在卡片内的归一化矩形，从卡片左下角起算。</summary>
        internal readonly Rect? TitleArea;
        /// <summary>仅选关入口传入一至六章，零表示保持通用弹窗布局。</summary>
        internal readonly int EntryChapter;
        /// <summary>仅首页退出请求使用告别画面，默认操作是留下。</summary>
        internal readonly bool Quit;
        // 邀请通过原有图集租约借用整张棋子卡面。
        internal readonly bool LanInvite;
        /// <summary>局域网邀请是否直接进入决斗，独立于本机当前的搜索选项。</summary>
        internal readonly bool DuelInvite;

        /// <summary>用可选命名参数调整本次排版。按钮偏移向右和向上为正，安全区仍由窗体约束。</summary>
        public GameMessageBoxLayout(Vector2? panelSize = null, Vector2? confirmPosition = null,
            Vector2? cancelPosition = null, GamePortraitReference? portrait = null, Rect? portraitArea = null, Rect? titleArea = null,
            int entryChapter = 0, bool quit = false, bool lanInvite = false, bool duelInvite = false)
        {
            PanelSize = panelSize;
            ConfirmPosition = confirmPosition;
            CancelPosition = cancelPosition;
            Portrait = portrait;
            PortraitArea = portraitArea;
            TitleArea = titleArea;
            EntryChapter = entryChapter;
            Quit = quit;
            LanInvite = lanInvite;
            DuelInvite = lanInvite && duelInvite;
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
        /// <summary>本次打开持有的立绘图集与 Sprite 副本；等待作废或关窗时归还。</summary>
        private GamePortraitScope _portraitScope;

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
        /// <summary>本次请求的可选布局，与同一队列中的其他请求相互独立。</summary>
        internal GameMessageBoxLayout Layout { get; }
        /// <summary>开窗前已投入本次租约的立绘，不含图片的请求始终为空。</summary>
        internal Sprite Portrait { get; private set; }
        /// <summary>等待或显示时为真，宿主可以据此挡住重复提交和玩法输入。</summary>
        public bool IsOpen => _ticket.Status == RevPopupStatus.Pending;
        /// <summary>窗口已实际交付并且仍在显示本请求，供诊断读取。</summary>
        internal bool IsVisible => RevUI.Get<GameMessageBoxPanel>()?.Displays(this) == true;

        /// <summary>把这次独立的文案和动作送入通用队列。宿主离场时用 Dispose 撤销。</summary>
        public GameConfirmation(string title, string message, string confirmLabel, string cancelLabel,
            Action confirm = null, Action cancel = null, Action dismiss = null, GameMessageBoxLayout layout = default)
        {
            Title = title;
            Message = message;
            ConfirmLabel = confirmLabel;
            CancelLabel = cancelLabel;
            NeedsConfirmation = confirm != null;
            Layout = layout;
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

        /// <summary>队列选中本次请求后，先装配可选立绘，再经框架开窗。</summary>
        private void Show(RevPopupRequest request)
        {
            ShowAsync(request).Forget();
        }

        /// <summary>核对等待中的票据身份，防止退出后迟到的图片重新盖住已切换的画面。</summary>
        private async RevTask ShowAsync(RevPopupRequest request)
        {
            FrontFrameTrace.Mark("dialogRequest");
            using var pending = FrontPanelWarmup.BeginPrefab<GameMessageBoxPanel>();
            if (Layout.Portrait is GamePortraitReference reference)
            {
                _portraitScope = Layout.Quit ? RevUI.Get<HomePanel>()?.TakeQuitPortrait() : null;
                _portraitScope ??= new GamePortraitScope();
                try
                {
                    Sprite sprite = await _portraitScope.WarmAsync(reference);
                    if (ReferenceEquals(request, _queue.Active))
                    {
                        Portrait = sprite;
                    }
                }
                catch (Exception error)
                {
                    if (ReferenceEquals(request, _queue.Active))
                    {
                        ReleasePortrait();
                        RevLog.Warn("确认框立绘未能加载：" + error.Message, "UI");
                    }
                }
            }
            if (!ReferenceEquals(request, _queue.Active))
            {
                return;
            }
            try
            {
                FrontFrameTrace.Mark("dialogArt");
                var ticket = RevUI.OpenTracked<GameMessageBoxPanel, GameConfirmation>(this, deferAssembly: true);
                var panel = await FrontPanelWarmup.OpenAsync<GameMessageBoxPanel>(ticket);
                if (panel == null && ReferenceEquals(request, _queue.Active))
                {
                    _queue.Cancel(request);
                }
            }
            catch (Exception error)
            {
                RevLog.Exception(error, "打开通用确认框失败", "UI");
                _queue.Cancel(request);
            }
        }

        /// <summary>面板首次显示时接管已完成预热的立绘。只有实际显示的面板才能延长租约到退场末帧。</summary>
        internal GamePortraitScope TakePortraitScope()
        {
            GamePortraitScope scope = _portraitScope;
            _portraitScope = null;
            return scope;
        }

        /// <summary>未交付的请求按类型撤销。旧窗口退场期间若已出现下一张卡片，不能按类型把它关闭。</summary>
        private void Hide(RevPopupRequest request)
        {
            try
            {
                GameMessageBoxPanel panel = RevUI.Get<GameMessageBoxPanel>();
                if (panel == null || ReferenceEquals(panel.Data, this))
                {
                    RevUI.Close<GameMessageBoxPanel>();
                }
            }
            finally
            {
                ReleasePortrait();
            }
        }

        /// <summary>仅回收还在请求中的立绘。已交付部分由对应面板在关闭后释放。</summary>
        private void ReleasePortrait()
        {
            Portrait = null;
            _portraitScope?.Dispose();
            _portraitScope = null;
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
