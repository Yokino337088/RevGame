using System;
using System.Collections.Generic;
using RevGame.Pvp.Networking;
using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>局域网发现页。围棋和决斗各自发起搜索，列表与邀请按钮只展示服务确认的本轮模式。</summary>
    [RevUIPanel("UI/Panel/Pvp/Menu", RevUILayer.Popup, ExclusiveGroup = "PvpMenu", Mask = RevUIMaskMode.None)]
    public sealed partial class PvpLanPanel : RevUIPanel
    {
        /// <summary>竖向行距，与预制体上下留白一并计入，单位为 UI 本地坐标。</summary>
        private const float RowHeight = 119;
        /// <summary>决斗邀请沿用同一组暖杏底色和深栗色字，围棋保持原有青绿。</summary>
        internal static readonly Color DuelPaper = new Color32(255, 211, 173, 255);
        /// <summary>设备昵称、决斗按钮和来邀正文使用同一深色，浅底下依旧清晰。</summary>
        internal static readonly Color32 DuelInk = new Color32(126, 55, 29, 255);
        /// <summary>从棋友昵称区沿用的青绿色正文，用于池化行从决斗切回围棋。</summary>
        internal static readonly Color32 GoInk = new Color32(18, 63, 61, 255);
        /// <summary>设备列表为空时显示的飞信，不拦截输入。</summary>
        [RevBind("background")] private Image _mail;
        /// <summary>当前允许接收邀请时的开信封。</summary>
        [SerializeField] private Sprite presenceOn;
        /// <summary>未授权或正在连接时的封蜡信封。</summary>
        [SerializeField] private Sprite presenceOff;
        /// <summary>可以发送邀请的薄荷绿行。</summary>
        [SerializeField] private Sprite peerReady;
        /// <summary>忙碌设备的沙漏行，回收复用后重新判断。</summary>
        [SerializeField] private Sprite peerBusy;
        /// <summary>这一轮发现页的虚拟列表，关闭和销毁时释放。</summary>
        private RevUIVirtualList<PeerRow> _devices;
        /// <summary>只随展示事实改变而替换的设备快照。</summary>
        private PeerRow[] _snapshot = Array.Empty<PeerRow>();
        /// <summary>昵称输入框。</summary>
        [RevBind("nickname")] private InputField _nickname;
        /// <summary>搜索状态文字。</summary>
        [RevBind("state")] private Text _state;
        /// <summary>允许或撤回大厅发现的入口提示。</summary>
        [RevBind("presence/label")] private Text _presenceLabel;
        /// <summary>使用平台的发现通道，网页通过同网桥接入。</summary>
        [RevBind("search")] private Button _searchButton;
        /// <summary>面板装配时复用同页搜索按钮并单独接线，关闭复用时不再追加监听。</summary>
        private Button _duelSearchButton;
        /// <summary>空闲宣告与接收邀请的按钮，只在支持发现的平台可用。</summary>
        [RevBind("presence")] private Button _presenceButton;
        /// <summary>本次页面显示的空闲接收授权，成功打开原生发现或收到网页登记回执后才保存。</summary>
        private bool _presenceAllowed;
        /// <summary>首次打开网页接收时，先等真实桥接回执再保存本机授权。</summary>
        private bool _waitingForBridge;
        /// <summary>已显示的搜索数量，-1 表示界面尚未落屏。</summary>
        private int _shownPeerCount = -1;
        /// <summary>已显示的网络状态，用于判断同值刷新。</summary>
        private string _shownSearchStatus;
        /// <summary>上一帧显示的底层网络错误，只有变化才改状态文字。</summary>
        private string _shownLanError;
        /// <summary>即使重新搜索后人数没有变化，也要更新模式和提示色。</summary>
        private bool _shownDuel;
        /// <summary>发出邀请未获回应时，提示玩家切换搜索会撤回。</summary>
        private bool _shownPending;
        /// <summary>实际使用的竖向滚动容器。</summary>
        [RevBind("scroll")] private ScrollRect _scroll;
        /// <summary>保持隐藏的现有行预制原型。</summary>
        [RevBind("scroll/viewport/content/item")] private RectTransform _template;

        /// <summary>单个设备的只读显示数据，不借用可在网络轮询中变化的数据对象。</summary>
        private readonly struct PeerRow : IEquatable<PeerRow>
        {
            /// <summary>设备稳定身份，用于邀请及行复用校验。</summary>
            public readonly string Id;
            /// <summary>设备上的玩家昵称。</summary>
            public readonly string Name;
            /// <summary>局域网设备名称。</summary>
            public readonly string Device;
            /// <summary>设备型号。</summary>
            public readonly string Model;
            /// <summary>展示用地址。</summary>
            public readonly string Address;
            /// <summary>绑定时的邀请模式，不能用点击瞬间的新模式解释旧按钮。</summary>
            public readonly bool Duel;
            /// <summary>不可邀请的具体原因。为空表示可向该玩家发送当前模式的邀请。</summary>
            public readonly string BlockedReason;
            /// <summary>忙碌、等待对方和版本不支持的设备都没有发送入口。</summary>
            public bool Busy => BlockedReason != null;

            /// <summary>一次复制值，用于列表跨帧保持相同的显示和邀请身份。</summary>
            public PeerRow(string id, string name, string device, string model, string address, bool duel, string blockedReason)
            {
                Id = id;
                Name = name;
                Device = device;
                Model = model;
                Address = address;
                Duel = duel;
                BlockedReason = blockedReason;
            }

            /// <summary>同一组可见字段无变化时不重新绑定。</summary>
            public bool Equals(PeerRow other)
            {
                return Id == other.Id && Name == other.Name && Device == other.Device
                    && Model == other.Model && Address == other.Address && Duel == other.Duel && BlockedReason == other.BlockedReason;
            }
        }

        /// <summary>权威设备发现和邀请服务。</summary>
        private PvpService Service => RevServices.GetRequired<PvpService>();

        /// <summary>先完成双入口装配，再由原有安全区和点击反馈接管全部按钮。</summary>
        protected override void OnBindView()
        {
            FrontFrameTrace.Mark("lanBind");
            _template.gameObject.SetActive(false);
        }

        /// <summary>昵称与接收开关放左列，两种邀请在右列等宽排列，沿用原面板已加载的底板、图标和字库。</summary>
        private void BindSearchButtons()
        {
            Text goTitle = _searchButton.transform.Find("label").GetComponent<Text>();
            goTitle.text = "围棋 · 搜索同网设备";
            // 让预制体的自动字号同时检查高度。最长昵称与状态合并时不能挤到第一条设备行。
            _state.verticalOverflow = VerticalWrapMode.Truncate;
            _duelSearchButton = Instantiate(_searchButton, transform, false);
            _duelSearchButton.name = "duelSearch";
            // 原按钮已经由框架绑定围棋搜索，复制后须使用独立事件，避免一次点击触发两轮搜索。
            _duelSearchButton.onClick = new Button.ButtonClickedEvent();
            _duelSearchButton.onClick.AddListener(SearchDuel);
            Text title = _duelSearchButton.transform.Find("label").GetComponent<Text>();
            title.text = "决斗模式邀请";
            var duel = (RectTransform)_duelSearchButton.transform;
            var search = (RectTransform)_searchButton.transform;
            var presence = (RectTransform)_presenceButton.transform;
            Transform indicator = presence.Find("westSwitch");
            if (indicator == null)
            {
                // 旧版面板的第二行右边是状态文字，兼容时把新入口放在底部返回按钮旁。
                duel.anchoredPosition = new Vector2(search.anchoredPosition.x, ((RectTransform)transform.Find("back")).anchoredPosition.y);
                return;
            }

            // 两列沿用原来的昵称和搜索宽度，列表的视口与空状态插画保持不动。
            goTitle.rectTransform.anchoredPosition = new Vector2(32, 3);
            duel.anchoredPosition = new Vector2(search.anchoredPosition.x, presence.anchoredPosition.y);
            var nickname = (RectTransform)_nickname.transform;
            presence.anchoredPosition = new Vector2(nickname.anchoredPosition.x, presence.anchoredPosition.y);
            presence.sizeDelta = new Vector2(nickname.sizeDelta.x, presence.sizeDelta.y);
            // 原底板由整行缩到半行时也要保持两端圆角，开关与信封仍按各自尺寸显示。
            PvpRoundedSprite.Fit(_presenceButton.image);
            var envelope = presence.Find("westIcon").GetComponent<Image>();
            envelope.rectTransform.anchoredPosition = new Vector2(-204, 4);
            ((RectTransform)indicator).anchoredPosition = new Vector2(186, 4);
            _presenceLabel.rectTransform.anchoredPosition = new Vector2(-18, 4);
            _presenceLabel.rectTransform.sizeDelta = new Vector2(296, 62);
            _presenceLabel.resizeTextMaxSize = 29;
            _presenceLabel.verticalOverflow = VerticalWrapMode.Truncate;
            _presenceLabel.alignment = TextAnchor.MiddleCenter;

            // 返回键底图没有九宫格边距。保留搜索按钮的完整点击区，只横向延伸底图中间的直边。
            Image plate = _duelSearchButton.image;
            plate.sprite = transform.Find("back").GetComponent<Image>().sprite;
            plate.type = Image.Type.Simple;
            plate.useSpriteMesh = false;
            plate.preserveAspect = false;
            plate.color = DuelPaper;
            plate.gameObject.AddComponent<LanButtonCorners>();
            _duelSearchButton.transform.Find("westIcon").GetComponent<Image>().sprite = envelope.sprite;
            title.color = DuelInk;
        }

        /// <summary>只在首次交付列表时播放菜单入场，新发现的设备不重播全页。</summary>
        protected override void PlayOpenTransition(Action onDone)
        {
            onDone?.Invoke();
            if (this != null && IsOpened)
            {
                FrontMotion.Open(transform, "page", null);
            }
        }

        /// <summary>交接前停止列表惯性，保留真实搜索和取消状态。</summary>
        protected override void PlayCloseTransition(Action onDone)
        {
            _scroll.StopMovement();
            FrontMotion.Close(transform, "page", onDone);
        }

        /// <summary>只在实际选中 LAN 页时读取接收许可，不在预热或候选取消时启用监听。</summary>
        private void PrepareList()
        {
            _shownPeerCount = -1;
            _shownSearchStatus = null;
            _shownLanError = null;
            _waitingForBridge = false;
            _presenceAllowed = LanPeerTransport.SupportsDiscovery && PvpService.LobbyLanAllowed;
            RefreshPresenceLabel();
            _nickname.text = _presenceAllowed || string.IsNullOrEmpty(Service.Nickname) ? PvpService.LobbyLanNickname : Service.Nickname;
            _devices = new RevUIVirtualList<PeerRow>(_scroll, _template, RowHeight, peer => peer.Id, BindPeer);
            RevTimer.Every(.2f, RefreshView, domain: RevTimeDomain.Unscaled, owner: this);
        }

        /// <summary>等待实际视口有稳定尺寸，再为这一帧准备可见行。</summary>
        protected override async RevTask<bool> PrepareFirstScreenAsync(RevCancellationToken token)
        {
            await RevTaskScheduler.NextFrame();
            if (token.IsCancelled || this == null)
            {
                return false;
            }
            if (_duelSearchButton == null)
            {
                BindSearchButtons();
                ButtonFeedback.Attach(transform, "search", "duelSearch", "presence", "back");
                GameMobileLayout.EnableFramedPanel(transform, new[] { "screenBackground" }, "westBorder");
                _searchButton.interactable = _duelSearchButton.interactable = _presenceButton.interactable = LanPeerTransport.SupportsDiscovery;
                await RevTaskScheduler.NextFrame();
                if (token.IsCancelled || this == null)
                {
                    return false;
                }
            }
            PrepareList();
            RefreshView();
            FrontFrameTrace.Mark("lanReady");
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (_rejectNextFirstScreen)
            {
                _rejectNextFirstScreen = false;
                return false;
            }
#endif
            _devices.RefreshViewport();
            return true;
        }

        /// <summary>原有搜索入口始终重新查询围棋棋友，包括从决斗切回时。</summary>
        [RevButtonClick("search")]
        private void Search()
        {
            RestartSearch(false);
        }

        /// <summary>独立按钮只发起决斗搜索，发现阶段不创建房间。</summary>
        private void SearchDuel()
        {
            RestartSearch(true);
        }

        /// <summary>重复搜索和模式切换共用服务的撤回、重新发现流程，同帧撤下失效设备行。</summary>
        private void RestartSearch(bool duel)
        {
            if (!LanPeerTransport.SupportsDiscovery || Service.Lan?.CanSearch == false)
            {
                return;
            }
            if (duel)
            {
                Service.StartLanDuel(_nickname.text);
            }
            else
            {
                Service.StartLan(_nickname.text);
            }
            RefreshView();
        }

        /// <summary>页面交接完成后启用接收；若从大厅转交了邀请，沿用原来处理该邀请的监听。</summary>
        internal void StartListeningIfAllowed()
        {
            if (LanPeerTransport.SupportsDiscovery && _presenceAllowed && Service.Lan?.IsDiscovering != true)
            {
                Service.StartLan(_nickname.text, loopbackOnly: false, listenOnly: true);
            }
        }

        /// <summary>尝试打开系统接收后才保存授权。撤回会关闭空闲会话，正在搜索或对局的会话沿原流程收尾。</summary>
        [RevButtonClick("presence")]
        private void ToggleLobbyPresence()
        {
            if (!LanPeerTransport.SupportsDiscovery)
            {
                return;
            }
            if (_presenceAllowed || _waitingForBridge)
            {
                _waitingForBridge = false;
                _presenceAllowed = false;
                PvpService.SetLobbyLanPermission(false, _nickname.text);
                if (Service.Lan?.IsSearching != true && Service.Lan?.IsConnected != true)
                {
                    Service.LeaveRoom();
                }
            }
            else
            {
                if (Service.Lan?.IsDiscovering != true)
                {
                    Service.StartLan(_nickname.text, loopbackOnly: false, listenOnly: true);
                }
                _waitingForBridge = Application.platform == RuntimePlatform.WebGLPlayer && Service.Lan?.BridgePending == true;
                _presenceAllowed = !_waitingForBridge && Service.Lan?.IsDiscovering == true;
                if (_presenceAllowed)
                {
                    PvpService.SetLobbyLanPermission(true, _nickname.text);
                }
            }
            RefreshPresenceLabel();
            RefreshView();
        }

        /// <summary>开关本身表达授权状态，文字只说明它控制的功能。旧面板没有开关时保留动作提示。</summary>
        private void RefreshPresenceLabel()
        {
            if (_presenceLabel != null)
            {
                var indicator = _presenceButton.transform.Find("westSwitch");
                Image target = indicator == null ? _presenceButton.image : indicator.GetComponent<Image>();
                target.sprite = _presenceAllowed && !_waitingForBridge ? presenceOn : presenceOff;
                _presenceLabel.text = !LanPeerTransport.SupportsDiscovery ? "当前平台不支持同网发现"
                    : _waitingForBridge ? "取消连接局域网桥"
                    : indicator != null ? "跨界面接收邀请"
                    : _presenceAllowed ? "关闭跨界面接收邀请" : "允许在各界面接收邀请";
            }
        }

        /// <summary>释放搜索会话，再提交返回菜单。</summary>
        [RevButtonClick("back")]
        private void Back()
        {
            Service.LeaveRoom();
            RevUI.Get<PvpPanel>()?.ShowDestination("Entry");
        }

        /// <summary>只读当前发现会话。等待回信时可重新搜索，已收到邀请或正在握手时锁住模式。</summary>
        protected override void OnRefreshView()
        {
            if (_devices == null)
            {
                return;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (_benchmarkRunning)
            {
                return;
            }
            if (_fixtureRows != null)
            {
                _mail.enabled = _fixtureRows.Length == 0;
                _devices.SetItems(_fixtureRows);
                return;
            }
#endif
            LanPeerTransport lan = Service.Lan;
            if (_waitingForBridge && lan?.BridgePending != true)
            {
                _waitingForBridge = false;
                _presenceAllowed = lan?.BridgeReady == true;
                if (_presenceAllowed)
                {
                    PvpService.SetLobbyLanPermission(true, _nickname.text);
                }
                RefreshPresenceLabel();
            }
            bool canSearch = LanPeerTransport.SupportsDiscovery && lan?.CanSearch != false;
            _searchButton.interactable = _duelSearchButton.interactable = _presenceButton.interactable = canSearch;
            // 搜索围棋时也能收到决斗邀请。接受后收起原列表，握手提示只认双方确认的票据。
            bool joining = lan != null && !lan.CanSearch && lan.IncomingInvitation == null;
            bool duel = joining ? lan.DuelInvitation : lan?.SearchDuel == true;
            bool pending = lan?.PendingOutgoingInvitation == true;
            IReadOnlyList<LanPeerInfo> peers = !joining && lan?.IsSearching == true ? lan.Peers : null;
            int count = peers?.Count ?? 0;
            _mail.enabled = count == 0;
            // 设备行和待机插画共用同一片空间，列表出现时把提示移到上沿。
            if (_shownPeerCount != count && transform.Find("westPanel") != null)
            {
                _state.rectTransform.anchoredPosition = new Vector2(0, count == 0 ? -245 : -7);
                _state.rectTransform.sizeDelta = new Vector2(997, count == 0 ? 101 : 90);
            }
            string searchStatus = lan == null ? null : Service.Status;
            string networkError = lan == null || string.IsNullOrEmpty(lan.AnnouncementError) ? lan?.LastError : lan.AnnouncementError;
            if (_shownPeerCount != count || _shownSearchStatus != searchStatus || _shownLanError != networkError
                || _shownDuel != duel || _shownPending != pending)
            {
                string text = !LanPeerTransport.SupportsDiscovery ? "当前平台不支持同网发现"
                    : lan == null ? "选择围棋或决斗，搜索同网棋友"
                    : pending ? searchStatus + "\n重新搜索将撤回本次邀请"
                    : joining ? (duel ? "决斗对局" : "九路围棋") + "\n" + searchStatus
                    : count == 0 ? searchStatus
                    : (duel ? "决斗邀请" : "围棋邀请") + " · 已发现 " + count + " 台设备\n" + searchStatus;
                if (LanPeerTransport.SupportsDiscovery && count == 0 && !pending && !joining)
                {
                    string hint = string.IsNullOrEmpty(networkError) ? LanPeerTransport.DiscoveryHint : networkError;
                    if (hint != text)
                    {
                        text += "\n" + hint;
                    }
                }
                _state.color = duel ? DuelInk : GoInk;
                _state.text = text;
                _shownPeerCount = count;
                _shownSearchStatus = searchStatus;
                _shownLanError = networkError;
                _shownDuel = duel;
                _shownPending = pending;
            }
            // 状态刷新频率高于名片变化，仅实际展示数据变化时分配新快照。
            bool changed = count != _snapshot.Length;
            for (int i = 0; !changed && i < count; i++)
            {
                changed = !CopyPeer(lan, peers[i]).Equals(_snapshot[i]);
            }
            if (changed)
            {
                var snapshot = new PeerRow[count];
                for (int i = 0; i < count; i++)
                {
                    snapshot[i] = CopyPeer(lan, peers[i]);
                }
                _snapshot = snapshot;
                _devices.SetItems(_snapshot);
            }
        }

        /// <summary>把模式和发送资格一起冻结。旧版仍可下棋，决斗入口提示对方更新。</summary>
        private static PeerRow CopyPeer(LanPeerTransport lan, LanPeerInfo peer)
        {
            string blocked = lan.PendingPeerId == peer.Id ? "等待回应"
                : lan.SearchDuel && !peer.SupportsDuelInvitation ? "对方需更新"
                : peer.Busy ? "忙碌"
                : lan.PendingOutgoingInvitation || !lan.CanSearch ? "暂不可邀" : null;
            return new PeerRow(peer.Id, peer.Name, peer.DeviceName, peer.DeviceModel, peer.Address, lan.SearchDuel, blocked);
        }

        /// <summary>用同一套颜色和文字绘制正式设备行与编辑器示例，绑定时覆盖回收前的全部显示值。</summary>
        private Button PaintPeer(RectTransform root, PeerRow peer)
        {
            Button button = root.GetComponent<Button>();
            // 暖色底板自带深色按钮区。复用行每次完整写回颜色，避免围棋设备残留决斗配色。
            button.image.sprite = peer.Busy || peer.Duel ? peerBusy : peerReady;
            button.image.color = peer.Duel ? DuelPaper : Color.white;
            Text nickname = root.Find("name").GetComponent<Text>();
            nickname.color = peer.Duel ? DuelInk : GoInk;
            nickname.text = peer.Name;
            Text detail = root.Find("detail").GetComponent<Text>();
            detail.color = peer.Duel ? new Color32(111, 71, 49, 255) : new Color32(74, 111, 103, 255);
            detail.text = peer.Device + "  /  " + peer.Model + "    " + peer.Address;
            Text action = root.Find("action").GetComponent<Text>();
            action.text = peer.BlockedReason ?? (peer.Duel ? "邀请决斗" : "邀请下棋");
            // 禁用时底图会自动变浅，深色字仍能看清“等待回应”和“对方需更新”。
            action.color = peer.Busy ? Color.black : Color.white;
            button.interactable = !peer.Busy;
            return button;
        }

#if UNITY_EDITOR
        /// <summary>仅供编辑器离屏副本展示双入口及示例设备。复用正式排版和行样式，不读玩家授权或打开端口。</summary>
        public void PreviewInvitations(string mode)
        {
            _searchButton = transform.Find("search").GetComponent<Button>();
            _presenceButton = transform.Find("presence").GetComponent<Button>();
            _presenceLabel = transform.Find("presence/label").GetComponent<Text>();
            _nickname = transform.Find("nickname").GetComponent<InputField>();
            _state = transform.Find("state").GetComponent<Text>();
            _template = (RectTransform)transform.Find("scroll/viewport/content/item");
            BindSearchButtons();
            RefreshPresenceLabel();
            bool listed = mode == "duel" || mode == "go";
            _template.gameObject.SetActive(listed);
            if (!listed)
            {
                _state.text = "选择围棋或决斗，搜索同网棋友\n" + LanPeerTransport.DiscoveryHint;
                return;
            }
            // 测试数据只写临时实例，卡片上的示例地址不参与实际邀请。
            transform.Find("background").GetComponent<Image>().enabled = false;
            bool duel = mode == "duel";
            _state.color = duel ? DuelInk : GoInk;
            _state.rectTransform.anchoredPosition = new Vector2(0, -7);
            _state.rectTransform.sizeDelta = new Vector2(997, 90);
            _state.text = duel ? "决斗邀请 · 已发现 1 台设备" : "围棋邀请 · 已发现 1 台设备";
            PaintPeer(_template, new PeerRow("preview", "小满", "棋友", "Android", "192.168.1.8", duel, null));
        }
#endif

        /// <summary>绑定虚拟行，点击时复核行版本和玩法，回收时解除该次监听。</summary>
        private Action BindPeer(RevUIVirtualRow row, PeerRow peer)
        {
            RectTransform root = row.Root;
            root.name = "device" + row.Index;
            Button button = PaintPeer(root, peer);
            ButtonFeedback.AttachFront(button);
            int version = row.BindingVersion;
            // 滚动复用同一按钮时，旧绑定的回调不得向原先的玩家发送邀请。
            UnityEngine.Events.UnityAction listener = () =>
            {
                if (row.IsCurrent(version) && !peer.Busy)
                {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                    if (_fixtureRows != null)
                    {
                        _fixtureClicked = peer.Id;
                        return;
                    }
#endif
                    // 回调排队时玩家可能已经换了搜索模式，不能把已看见的邀请改成另一种。
                    LanPeerTransport lan = Service.Lan;
                    if (lan?.IsSearching == true && lan.SearchDuel == peer.Duel && lan.CanSearch && !lan.PendingOutgoingInvitation)
                    {
                        Service.Invite(peer.Id);
                        RefreshView();
                    }
                }
            };
            button.onClick.AddListener(listener);
            // 虚拟列表在行退场或换人时调用，保持每个可见按钮只有一份订阅。
            return () =>
            {
                if (button != null)
                {
                    button.onClick.RemoveListener(listener);
                }
            };
        }

        /// <summary>菜单关闭之后归还列表。只有仍挂在本页的邀请控件才从本页移走。</summary>
        protected override void OnClose()
        {
            RevUI.Get<PvpPanel>()?.UnmountInvitation(transform);
            ReleaseList();
        }

        /// <summary>面板销毁时解绑动态按钮。普通关窗会复用按钮，只需要收回行和刷新任务。</summary>
        protected override void OnRelease()
        {
            if (_duelSearchButton != null)
            {
                _duelSearchButton.onClick.RemoveListener(SearchDuel);
            }
            ReleaseList();
        }

        /// <summary>清理这一轮设备行、滚动订阅和快照。</summary>
        private void ReleaseList()
        {
            RevTimer.CancelAllOf(this);
            _devices?.Dispose();
            _devices = null;
            _snapshot = Array.Empty<PeerRow>();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _fixtureRows = null;
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>仅授权的回归用例拒绝下一次真实列表首屏。</summary>
        private static bool _rejectNextFirstScreen;
        /// <summary>合成的只读设备快照，不写入网络发现列表。</summary>
        private PeerRow[] _fixtureRows;
        /// <summary>走真实行按钮后观察的设备键。</summary>
        private string _fixtureClicked = string.Empty;

        /// <summary>让已经取得真实预制体的下一次候选返回首屏拒绝。</summary>
        internal static void RejectNextFirstScreenForCheck()
        {
            _rejectNextFirstScreen = true;
        }

        /// <summary>验收收尾清掉尚未消费的缺陷注入。</summary>
        internal static void ClearFirstScreenCheck()
        {
            _rejectNextFirstScreen = false;
        }

        /// <summary>复用真实滚轮入口，验证列表裁剪和绑定都随滚动更新。</summary>
        public void ScrollForCheck()
        {
            _scroll.OnScroll(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current)
            {
                scrollDelta = new Vector2(0, -40)
            });
        }

        /// <summary>读回真实滚动行、搜索模式及首行的文字、颜色和可点击状态，供双端验收识别切换残留。</summary>
        public object ScrollStateForCheck()
        {
            int first = _devices?.FirstVisibleIndex ?? -1;
            RevUIVirtualRow row = null;
            _devices?.TryGetRow(first, out row);
            Button firstButton = row?.Root.GetComponent<Button>();
            RevUIVirtualRow target = null;
            _devices?.TryGetRow(first + 1, out target);
            return new Dictionary<string, object>
            {
                ["rows"] = _devices?.Count ?? 0,
                ["active"] = _devices?.ActiveCount ?? 0,
                ["instances"] = _devices?.InstanceCount ?? 0,
                ["contentHeight"] = _scroll.content.rect.height,
                ["viewportHeight"] = _scroll.viewport.rect.height,
                ["position"] = _scroll.verticalNormalizedPosition,
                ["first"] = first,
                ["firstKey"] = row?.Key ?? string.Empty,
                ["duelSearch"] = _shownDuel,
                ["state"] = _state.text,
                ["firstAction"] = row?.Root.Find("action").GetComponent<Text>().text ?? string.Empty,
                ["firstInvitable"] = firstButton != null && firstButton.IsInteractable(),
                ["firstColor"] = firstButton == null ? string.Empty : ColorUtility.ToHtmlStringRGB(firstButton.image.color),
                ["clickQuery"] = target == null ? string.Empty : "PvpLanPanel/scroll/viewport/content/" + target.Root.name,
                ["clickKey"] = target?.Key ?? string.Empty,
                ["clicked"] = _fixtureClicked
            };
        }

        /// <summary>加载一千条可邀请的围棋测试行，实际邀请分支只记录点击键。</summary>
        internal void LoadListFixture()
        {
            _fixtureClicked = string.Empty;
            _fixtureRows = new PeerRow[1000];
            for (int i = 0; i < _fixtureRows.Length; i++)
            {
                _fixtureRows[i] = new PeerRow("peer-" + i, "棋友 " + i, "测试设备", "观察组", "loopback", false, null);
            }
            _devices.SetItems(_fixtureRows);
        }

        /// <summary>跳到指定视口位置，真实节点随后由绑定窗口呈现。</summary>
        internal void MoveListFixture(float normalized)
        {
            _scroll.StopMovement();
            _scroll.verticalNormalizedPosition = normalized;
            _devices.RefreshViewport();
        }

        /// <summary>删除当前顶部条目并反转排序，用于核对滚动锚点和回收后的输入身份。</summary>
        internal void ReorderListFixture()
        {
            int previous = _devices.FirstVisibleIndex;
            var next = new PeerRow[_fixtureRows.Length - 1];
            int cursor = 0;
            for (int i = _fixtureRows.Length - 1; i >= 0; i--)
            {
                if (i != previous)
                {
                    next[cursor++] = _fixtureRows[i];
                }
            }
            _fixtureRows = next;
            _devices.SetItems(_fixtureRows);
        }

        /// <summary>只供测试捕获一份真实行版本，之后验证迟到回调被识别为旧绑定。</summary>
        internal RevUIVirtualRow GetFirstFixtureRow()
        {
            _devices.TryGetRow(_devices.FirstVisibleIndex, out RevUIVirtualRow row);
            return row;
        }
#endif
    }
}
