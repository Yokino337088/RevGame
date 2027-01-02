using RevGame.UI;
using Revolution;
using UnityEngine.UI;
#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
#endif

namespace RevGame.Pvp
{
    /// <summary>设置只装配和转发。网页使用原生密码输入，关闭时归还浏览器焦点及控件。</summary>
    [RevUIPanel("UI/Panel/Pvp/Menu", RevUILayer.Popup, ExclusiveGroup = "AgentLibrary", CacheMode = RevUICacheMode.DestroyOnClose, Mask = RevUIMaskMode.ClickBlock)]
    public sealed partial class PvpAgentSettingsPanel : RevUIPanel
    {
        /// <summary>只预备模型库的静态结构，未收到真实点击前绝不读取玩家连接、发布面板或切换输入。</summary>
        private sealed class Standby : System.IDisposable
        {
            /// <summary>当前菜单的一张未交割票据，取消精准匹配这一代请求。</summary>
            internal RevUIOpenTicket Ticket;
            /// <summary>准备完毕后挂起，不轮询，不让后台请求穿过发布边界。</summary>
            internal readonly RevTaskCompletionSource<bool> Gate = RevTask<bool>.CreateSource();

            /// <summary>仅当玩家点了同一张票据时交付。</summary>
            internal void Complete(bool clicked)
            {
                if (_standby != this)
                {
                    return;
                }
                _standby = null;
                RevTimer.CancelAllOf(this);
                Gate.SetResult(clicked);
            }

            /// <summary>框架撤销或宿主退出时结束等待。</summary>
            internal void Cancel()
            {
                Complete(false);
            }

            /// <summary>玩家已接管时不撤销真正的面板。过期的空窗不跨菜单保留。</summary>
            public void Dispose()
            {
                if (_standby == this)
                {
                    if (Ticket != null && Ticket.Status == RevUIOpenStatus.Pending)
                    {
                        RevUI.CancelOpen(Ticket.Id);
                    }
                    Cancel();
                }
            }
        }

        /// <summary>同键只有一个框架候选。引用只持续到点击、失效或离开入口。</summary>
        private static Standby _standby;
        /// <summary>真实点击在途期间不再插入准备请求。</summary>
        private static RevUIOpenTicket _requested;

        /// <summary>把不可拆的实例化调度到入口空闲帧。框架的交割超时仍保持原值，预备只用其中六成。</summary>
        internal static System.IDisposable PrepareShell()
        {
            if (_standby != null || _requested?.Status == RevUIOpenStatus.Pending || RevUI.IsOpen<PvpAgentSettingsPanel>())
            {
                return null;
            }
            var standby = _standby = new Standby();
            try
            {
                standby.Ticket = RevUI.OpenTracked<PvpAgentSettingsPanel>(deferAssembly: true);
                RevTimer.After(RevUISetting.HandoffTimeoutSeconds * .6f, standby.Dispose, domain: RevTimeDomain.Unscaled, owner: standby);
                return standby;
            }
            catch
            {
                standby.Dispose();
                throw;
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>仅用于区分已缓存的资源、隐藏的候选与正式打开的面板。</summary>
        internal static bool ShellPending => _standby?.Ticket?.Status == RevUIOpenStatus.Pending;
#endif

        /// <summary>首次AB加载必须异步；迟到回调核对流程，离开PVP后不允许弹出设置。</summary>
        public static void OpenSettings()
        {
            OpenLibraryAsync().Forget();
        }

        /// <summary>即使预制体已驻留也让装配队列接手。入口换代时撤销未发布的候选，避免点返回后迟到。</summary>
        private static async RevTask OpenLibraryAsync()
        {
            var flow = RevServices.GetRequired<RevGame.Flow.GameFlow>();
            var origin = flow.Screen;
            var entry = RevUI.Get<PvpEntryPanel>();
            if (flow.IsTransitioning || (origin != RevGame.Core.GameScreen.Pvp &&
                (origin != RevGame.Core.GameScreen.Home || entry == null || !entry.IsOpened)))
            {
                return;
            }
            FrontFrameTrace.Mark("agentRequest");
            if (_requested?.Status == RevUIOpenStatus.Pending)
            {
                return;
            }
            var ticket = _requested = RevUI.OpenTracked<PvpAgentSettingsPanel>(deferAssembly: true);
            if (_standby != null)
            {
                _standby.Complete(ReferenceEquals(_standby.Ticket, ticket));
            }
            while (ticket.Status == RevUIOpenStatus.Pending)
            {
                if (flow.IsTransitioning || flow.Screen != origin || (origin == RevGame.Core.GameScreen.Home &&
                    (entry == null || !entry.IsOpened || RevUI.Get<PvpEntryPanel>() != entry)))
                {
                    RevUI.CancelOpen(ticket.Id);
                    return;
                }
                await RevTask.Yield();
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            FrontPanelWarmup.Record(ticket);
#endif
            if (ticket.Status == RevUIOpenStatus.Failed)
            {
                RevLog.Warn("Agent设置加载失败，请返回重试 " + ticket.Reason, "Pvp");
            }
        }

        /// <summary>预制体中 key 对应的键节点，由面板在绑定阶段取得。</summary>
        [RevBind("key")] private InputField _key;
        /// <summary>预制体中 keyLabel 的文字控件，用来显示键标签。</summary>
        [RevBind("keyLabel")] private Text _keyLabel;
        /// <summary>预制体中 disclosure 的文字控件，用来显示展示明细。</summary>
        [RevBind("disclosure")] private Text _disclosure;
        /// <summary>预制体中 model 对应的数据模型节点，由面板在绑定阶段取得。</summary>
        [RevBind("model")] private InputField _model;
        /// <summary>预制体中 state 的文字控件，用来显示状态。</summary>
        [RevBind("state")] private Text _state;
#if UNITY_WEBGL && !UNITY_EDITOR
        /// <summary>测量 Key 输入框的四角，在窗口尺寸或安全框变化时复用。</summary>
        private readonly Vector3[] _keyCorners = new Vector3[4];
        /// <summary>标记当前面板拥有浏览器密码输入框。</summary>
        private bool _browserKeyOpen;
        /// <summary>面板打开前的全页键盘捕获状态，关闭时归还给 Unity。</summary>
        private bool _previousKeyboardCapture;
        /// <summary>最近一次对齐所用 Viewport。窗口尺寸变化才重新测量。</summary>
        private Vector2Int _keyViewport;
        /// <summary>Unity 安全框或布局变化后，在下一次 UI 更新时对齐一次。</summary>
        private bool _keyLayoutDirty;
#endif
        /// <summary>让藏书阁铺满屏幕，控件在安全框内保持设计比例。</summary>
        protected override void OnBindView()
        {
            RevGame.UI.ButtonFeedback.Attach(transform, "enable", "disable", "back");
            RevGame.UI.GameMobileLayout.EnableFramedPanel(transform, new[] { "screenBackground" }, "westBorder");
            _key.contentType = InputField.ContentType.Password;
            FrontFrameTrace.Mark("agentBind");
        }

        /// <summary>等当前宿主的存储读取完成再填充控件，避免迟到的恢复结果覆盖玩家输入。</summary>
        protected override async RevTask<bool> PrepareFirstScreenAsync(RevCancellationToken token)
        {
            await RevTask.Yield();
            if (token.IsCancelled || this == null)
            {
                return false;
            }
            BuildProfiles();
            FrontFrameTrace.Mark("agentFields");
            var standby = _standby;
            if (standby != null)
            {
                token.Register(standby.Cancel);
                if (!await standby.Gate.Task || token.IsCancelled || this == null)
                {
                    return false;
                }
            }
            var service = RevServices.GetRequired<PvpService>();
            do
            {
                await RevTask.Yield();
            }
            while (!token.IsCancelled && service.AgentStorageBusy);
            if (token.IsCancelled || this == null)
            {
                return false;
            }

            // 原菜单保持可见。每一批都检查取消，所有文本、标签和监听齐备后再由框架一次性交接。
            foreach (int completed in LibraryBatches())
            {
                await RevTask.Yield();
                if (token.IsCancelled || this == null)
                {
                    return false;
                }
            }
            var entry = RevUI.Get<PvpEntryPanel>();
            if (entry != null && (!entry.IsOpened || entry.IsCovered ||
                entry.FindPart<DuelReplayLibraryPart>()?.IsOpened == true))
            {
                return false;
            }
            FrontFrameTrace.Mark("agentReady");
            return true;
        }

        /// <summary>模型库由打开流程动态创建，首帧就绪后再逐层展开。</summary>
        protected override void PlayOpenTransition(System.Action onDone)
        {
            onDone?.Invoke();
            if (this != null && IsOpened)
            {
                FrontMotion.Open(transform, "page", null);
            }
        }

        /// <summary>先归还浏览器输入焦点。关闭期间已隐藏的密钥不参加离场。</summary>
        protected override void PlayCloseTransition(System.Action onDone)
        {
            HidePassword();
            StopProbe();
            FrontMotion.Close(transform, "page", onDone);
        }

        /// <summary>表单错误与网络进度只在当前页面显示。</summary>
        protected override void OnRefreshView()
        {
            _state.text = _notice ?? "";
        }

        /// <summary>按页面栈逐级返回，保存提交中禁止重复操作。</summary>
        [RevButtonClick("back")]
        private void Back()
        {
            if (Service.AgentStorageBusy)
            {
                return;
            }
            if (_page == Page.Library)
            {
                CloseSelf();
            }
            else if (_page == Page.Connection && !_existing)
            {
                Providers();
            }
            else if (_page == Page.SeatOptions && _choosingSeat)
            {
                RefreshSeats();
            }
            else
            {
                Library();
            }
        }

        /// <summary>关页或退域时销毁网页控件、归还键盘焦点并清除控件里的密码。</summary>
        protected override void OnClose()
        {
            HidePassword();
            StopProbe();
        }

        /// <summary>退出连接页时同步移除浏览器输入层。</summary>
        private void HidePassword()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (_browserKeyOpen)
            {
                _browserKeyOpen = false;
                RevGame_CloseAgentKey();
                WebGLInput.captureAllKeyboardInput = _previousKeyboardCapture;
            }
#endif
            _key.SetTextWithoutNotify("");
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        /// <summary>让真实 HTML 密码控件接收浏览器键盘。Unity 保留输入框原有美术背景。</summary>
        private void OpenBrowserKey(string value)
        {
            _previousKeyboardCapture = WebGLInput.captureAllKeyboardInput;
            WebGLInput.captureAllKeyboardInput = false;
            _key.enabled = false;
            _key.textComponent.enabled = false;
            if (_key.placeholder != null)
            {
                _key.placeholder.enabled = false;
            }
            RevGame_SetAgentKey(value);
            _browserKeyOpen = true;
            _keyLayoutDirty = true;
            Canvas.ForceUpdateCanvases();
            LateUpdate();
        }

        /// <summary>布局事件只标脏。真正的坐标在通过布局更新后写给浏览器。</summary>
        private void OnRectTransformDimensionsChange()
        {
            _keyLayoutDirty = true;
        }

        /// <summary>仅在窗口尺寸或 RectTransform 布局变化时对齐 DOM 控件，不逐帧读写文本。</summary>
        private void LateUpdate()
        {
            if (!_browserKeyOpen)
            {
                return;
            }
            var viewport = new Vector2Int(Screen.width, Screen.height);
            if (!_keyLayoutDirty && _keyViewport == viewport)
            {
                return;
            }
            _keyViewport = viewport;
            _keyLayoutDirty = false;
            // 浏览器密码框跟随正文区域，避免掩码压住左侧钥匙。同步读取布局，不读取密码。
            _key.textComponent.rectTransform.GetWorldCorners(_keyCorners);
            Canvas canvas = _key.targetGraphic.canvas.rootCanvas;
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, _keyCorners[0]);
            Vector2 max = RectTransformUtility.WorldToScreenPoint(camera, _keyCorners[2]);
            if (viewport.x > 0 && viewport.y > 0 && max.x > min.x && max.y > min.y)
            {
                RevGame_LayoutAgentKey(min.x / viewport.x, 1f - max.y / viewport.y,
                    (max.x - min.x) / viewport.x, (max.y - min.y) / viewport.y);
            }
        }

        /// <summary>提交时读取有界 UTF-8 字节。读取完成即清零临时缓冲，业务服务持有授权后的字符串。</summary>
        private static string ReadBrowserKey()
        {
            // 浏览器输入最多 512 个 UTF-16 代码单元，2048 字节足以容纳其 UTF-8 表示。
            var bytes = new byte[2048];
            try
            {
                int length = RevGame_CopyAgentKey(bytes, bytes.Length);
                return length > 0 && length <= bytes.Length ? Encoding.UTF8.GetString(bytes, 0, length) : "";
            }
            finally
            {
                Array.Clear(bytes, 0, bytes.Length);
            }
        }

        /// <summary>创建或重设当前画布的浏览器密码输入。</summary>
        [DllImport("__Internal")]
        private static extern void RevGame_SetAgentKey(string value);

        /// <summary>以画布归一化坐标对齐 HTML 输入框，顶部为浏览器坐标原点。</summary>
        [DllImport("__Internal")]
        private static extern void RevGame_LayoutAgentKey(float left, float top, float width, float height);

        /// <summary>提交时从浏览器复制密码到托管缓冲，返回有效 UTF-8 字节数。</summary>
        [DllImport("__Internal")]
        private static extern int RevGame_CopyAgentKey([Out] byte[] buffer, int capacity);

        /// <summary>清空并移除密码控件。</summary>
        [DllImport("__Internal")]
        private static extern void RevGame_CloseAgentKey();
#endif
    }
}
