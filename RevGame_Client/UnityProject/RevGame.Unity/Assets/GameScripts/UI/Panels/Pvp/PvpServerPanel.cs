using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
namespace RevGame.Pvp
{
    /// <summary>服务器匹配独立面板：队列秒数来自Service真实排队起点，不靠界面假倒计时。</summary>
    [RevUIPanel("UI/Panel/Pvp/Menu", RevUILayer.Popup, ExclusiveGroup = "PvpMenu", Mask = RevUIMaskMode.None)]
    public sealed class PvpServerPanel : RevUIPanel
    {
        /// <summary>大厅入口与配置页共用的标题，表明需要由玩家提供地址。</summary>
        internal const string PageTitle = "连接自定义服务器";
        /// <summary>服务允许匹配或取消队列时的青绿色金边。</summary>
        [SerializeField] private Sprite matchReady;
        /// <summary>未连通时以灰色棋子提示，文字保持足够对比。</summary>
        [SerializeField] private Sprite matchLocked;
        /// <summary>服务器地址字段的正式名称，旧资源包打开时也使用此文案。</summary>
        public const string ServerAddressLabel = "服务器地址";
        /// <summary>未连接时显示的填写说明，填写示意不会进入输入值。</summary>
        public const string ServerAddressHint = "填入房主提供的域名或 IP 和端口，连接成功后再匹配";
        /// <summary>输入框上限容纳最长域名、末尾点、冒号和五位端口。</summary>
        public const int ServerAddressLimit = 260;
        /// <summary>首次装配时适配安全框，并更新旧资源包中的服务器输入控件。</summary>
        protected override void OnBindView()
        {
            FrontFrameTrace.Mark("serverBind");
            RevGame.UI.GameMobileLayout.EnableFramedPanel(transform, new[] { "screenBackground" }, "westBorder");
            transform.Find("heading").GetComponent<Text>().text = PageTitle;
            _endpointLabel.text = ServerAddressLabel;
            _endpoint.characterLimit = ServerAddressLimit;
            _endpoint.onValueChanged.AddListener(ClearAddressError);
        }

        /// <summary>预制体中 nickname 对应的昵称节点，由面板在绑定阶段取得。</summary>
        [RevBind("nickname")] private InputField _nickname;
        /// <summary>玩家可编辑的服务器域名或 IP 和端口，没有成功记录时保持空白。</summary>
        [RevBind("endpoint")] private InputField _endpoint;
        /// <summary>已有预制体内的地址字段标签，兼容旧 AB 的节点名称。</summary>
        [RevBind("endpointLabel")] private Text _endpointLabel;
        /// <summary>预制体中 state 的文字控件，用来显示状态。</summary>
        [RevBind("state")] private Text _state;
        /// <summary>预制体中 duration 的文字控件，用来显示时长。</summary>
        [RevBind("duration")] private Text _duration;
        /// <summary>预制体中 connect 对应的连接按钮，面板绑定时装配。</summary>
        [RevBind("connect")] private Button _connect;
        /// <summary>预制体中 match 对应的匹配按钮，面板绑定时装配。</summary>
        [RevBind("match")] private Button _match;
        /// <summary>已连线或已入房时按快照锁定场次切换。</summary>
        [RevBind("mode")] private Button _mode;
        /// <summary>退房进行中禁用重复返回。</summary>
        [RevBind("back")] private Button _back;
        /// <summary>使用现有按钮标题显示连接、等待和取消，兼容旧资源包。</summary>
        [RevBind("connect/label")] private Text _connectLabel;
        /// <summary>未连通的握手期间显示取消，结束握手后恢复返回。</summary>
        [RevBind("back/label")] private Text _backLabel;
        /// <summary>预制体中 match/label 的文字控件，用来显示匹配标签。</summary>
        [RevBind("match/label")] private Text _matchLabel;
        /// <summary>预制体中 mode/label 的文字控件，用来显示模式标签。</summary>
        [RevBind("mode/label")] private Text _modeLabel;
        /// <summary>本次输入的拒绝原因，修改地址或重新打开面板后清除。</summary>
        private string _addressError;
        /// <summary>上次显示给玩家的返回按钮意图，握手恰好结束时也按这次所见处理。</summary>
        private bool _showingCancel;
        /// <summary>供对战界面执行业务操作和读取状态的服务引用。</summary>
        private PvpService Service { get { return RevServices.GetRequired<PvpService>(); } }
        /// <summary>地址、握手状态与可用动作先落位，入场时不触发连接。</summary>
        protected override void PlayOpenTransition(System.Action onDone)
        {
            onDone?.Invoke();
            if (this != null && IsOpened)
            {
                FrontMotion.Open(transform, "page", null);
            }
        }

        /// <summary>离场时保留网络层已作出的取消或退出决定。</summary>
        protected override void PlayCloseTransition(System.Action onDone)
        {
            FrontMotion.Close(transform, "page", onDone);
        }

        /// <summary>回填上次握手成功的地址，玩家可修改后主动连接。</summary>
        protected override void OnOpen()
        {
            _nickname.text = string.IsNullOrEmpty(Service.Nickname) ? "棋友" : Service.Nickname;
            _addressError = null;
            _endpoint.SetTextWithoutNotify(Service.LastSuccessfulServerAddress);
        }

        /// <summary>旧页一直可用到地址、按钮反馈和首屏就绪。装配不会主动握手。</summary>
        protected override async RevTask<bool> PrepareFirstScreenAsync(RevCancellationToken token)
        {
            await RevTask.Yield();
            if (token.IsCancelled || this == null)
            {
                return false;
            }
            ButtonFeedback.Attach(transform, "connect", "match", "mode", "back");
            RevTimer.Every(.2f, RefreshView, domain: RevTimeDomain.Unscaled, owner: this);
            FrontFrameTrace.Mark("serverReady");
            return true;
        }
        /// <summary>根据同一份房间快照显示握手、取消与队列状态，并锁定在途请求的输入。</summary>
        protected override void OnRefreshView()
        {
            PvpService.PvpRoomSnapshot room = Service.RoomSnapshot;
            _state.text = _addressError ?? room.ServerStatusText;
            _duration.text = room.IsConnecting ? "可取消本次连接，再修改服务器地址"
                : Service.Connected && _addressError == null ? room.QueueText : ServerAddressHint;
            _connectLabel.text = room.IsConnecting ? "正在连接…" : "连接 / 重连";
            _showingCancel = room.IsConnecting;
            _backLabel.text = _showingCancel ? "取消连接" : "返回";
            _nickname.interactable = _endpoint.interactable = !room.IsConnecting;
            // 匹配资格与外观共用同一帧的许可，取消排队时也沿用可点击样式。
            bool ready = room.Allows(PvpRoomAction.Match);
            _match.interactable = ready;
            _match.image.sprite = ready ? matchReady : matchLocked;
            // 禁用使用锁图标，可匹配及排队状态显示棋子。
            _match.transform.Find("westIcon")?.gameObject.SetActive(!ready);
            _match.transform.Find("westReady")?.gameObject.SetActive(ready);
            _matchLabel.color = ready ? new Color32(255, 247, 218, 255) : new Color32(57, 54, 50, 255);
            _connect.interactable = room.Allows(PvpRoomAction.Connect);
            _mode.interactable = room.Allows(PvpRoomAction.ChangeMode);
            _back.interactable = room.Allows(PvpRoomAction.Leave);
            _matchLabel.text = room.MatchLabel;
            _modeLabel.text = room.ModeLabel;
        }
        /// <summary>只提交玩家当前填写的地址，立即展示输入拒绝或正在连接的状态。</summary>
        [RevButtonClick("connect")]
        private void Connect()
        {
            _addressError = Service.StartServer(_endpoint.text, _nickname.text) ? null : Service.Status;
            RefreshView();
        }
        /// <summary>地址有改动时撤下上一次输入对应的错误。</summary>
        private void ClearAddressError(string value)
        {
            _addressError = null;
        }
        /// <summary>匹配当前对战界面。</summary>
        [RevButtonClick("match")]
        private void Match()
        {
            Service.Match();
        }
        /// <summary>把模式操作交给 Service.SetRookie，复用对战界面的原有处理。</summary>
        [RevButtonClick("mode")]
        private void Mode()
        {
            Service.SetRookie(!Service.Config.rookie);
        }
        /// <summary>握手时撤销请求并留在当前页，其余情况沿正常退房路径回到对战菜单。</summary>
        [RevButtonClick("back")]
        private void Back()
        {
            if (_showingCancel)
            {
                Service.CancelServerConnection();
                RefreshView();
                return;
            }
            Service.LeaveRoom();
            RevUI.Get<PvpPanel>().ShowDestination("Entry");
        }
        /// <summary>面板关闭时收尾本页持有的显示状态和监听。</summary>
        protected override void OnClose()
        {
            RevTimer.CancelAllOf(this);
        }
        /// <summary>已绑定过输入框才需要退订，资源回收测试也会销毁尚未装配的面板实例。</summary>
        protected override void OnRelease()
        {
            if (_endpoint != null)
            {
                _endpoint.onValueChanged.RemoveListener(ClearAddressError);
            }
        }
    }
}
