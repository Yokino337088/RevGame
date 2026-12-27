using RevGame.Patches;
using System.Collections.Generic;
using DG.Tweening;
using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
using static RevGame.Pvp.AgentLibraryUI;

namespace RevGame.Pvp
{
    /// <summary>联机侧栏只在棋局显示，尺寸取自当前面板和屏幕安全区。</summary>
    public sealed partial class PvpPanel
    {
        /// <summary>左侧两种状态共用一个锚点，右侧独立显示本人模型。</summary>
        private RectTransform _chatMini, _chatFull, _myModel, _chatRows;
        /// <summary>本人当前使用的模型名称。</summary>
        private Text _myModelName;
        /// <summary>棋子跟随本方执色。</summary>
        private Image _myStone;
        /// <summary>复用按钮原图的箭头局部，展开时单独翻转。</summary>
        private GameObject _upArrow;
        /// <summary>仅换色时重新查询图集。</summary>
        private bool _myStoneBlack = true;
        /// <summary>展开窗口占用左栏时，暂停显示背后的按钮。</summary>
        private bool ChatCoversControls => _expandedChat && Service.CanChat && !IsModalExceptPicker();
        /// <summary>小窗只更新最近三条。</summary>
        private readonly Text[] _recent = new Text[3];
        /// <summary>复用有限行，避免重复销毁滚动列表。</summary>
        private readonly List<(Image Bubble, Text Name, Text Body)> _rowsChat = new List<(Image, Text, Text)>();
        /// <summary>展开聊天的输入、收起和返回由节点级 Part 管理。</summary>
        private PvpChatPart _chatPart;
        /// <summary>桌面和网页沿用设计框，只有移动端展开额外安全区。</summary>
        private static bool DesktopBoard
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return true;
#else
                return !UnityEngine.Device.Application.isMobilePlatform;
#endif
            }
        }
        /// <summary>当前房间和已绘制的消息版本。</summary>
        private int _chatRoom = -1, _painted = -1;
        /// <summary>只持有本窗口的展开动画。</summary>
        private Tween _chatTween;
        /// <summary>记录展开状态。</summary>
        private bool _expandedChat;
        /// <summary>托管和设置的原始位置在离开时恢复。</summary>
        private Vector2 _oldAgent, _oldSettings, _oldChallenge;
        /// <summary>薄荷版按钮共用一张图，托管状态只切换文字。</summary>
        private Sprite _mintButton;
        /// <summary>联机前保存原始尺寸和文字位置，离开后恢复模型赛样式。</summary>
        private Vector2 _oldAgentSize, _oldAgentText;
        /// <summary>模型赛标题颜色。</summary>
        private Color _oldAgentColor;
        /// <summary>模型赛标题字号。</summary>
        private int _oldAgentFontSize;
        /// <summary>模型赛使用预制体自适应字号，联机定稿按固定字号绘制。</summary>
        private bool _oldAgentBestFit;
        /// <summary>当前正在显示联机布局。</summary>
        private bool _onlineVisible;
        /// <summary>与原有顶部、底栏和气泡共用设计框。</summary>
        private GameMobileLayout _chatLayout;
        /// <summary>设置按钮沿用原有配置入口。</summary>
        private RectTransform _settingsChat;

        /// <summary>从棋局图集取现有预制体引用，所有正文均为纯文本。</summary>
        private Sprite ChatSprite(string key)
        {
            return transform.Find("libraryArt/MatchChat" + key).GetComponent<Image>().sprite;
        }

#if UNITY_EDITOR
        /// <summary>离屏对比最短和多行消息底板，使用现有图集，不连接聊天服务。</summary>
        public void PreviewChatFrames()
        {
            var panel = Picture(transform, "MatchChatFull", 0, 0);
            var shortLine = Picture(panel.transform, "MatchChatMe", 170, 180);
            var longLine = Picture(panel.transform, "MatchChatPeer", 0, 30);
            shortLine.rectTransform.sizeDelta = new Vector2(118, 65);
            longLine.rectTransform.sizeDelta = new Vector2(454, 156);
            PvpPanelFrame.Fit(shortLine, 26);
            PvpPanelFrame.Fit(longLine, 26);
        }
#endif

        /// <summary>只在首次进入可聊天房间时创建控件。</summary>
        private void BuildChat()
        {
            _chatLayout = GetComponent<GameMobileLayout>();
            _settingsChat = (RectTransform)transform.Find("controls/agentSettings");
            var font = _turn.font;
            _myModel = (RectTransform)PictureButton(transform, "MatchChatModel", "myModel", 0, 0, ChooseMine).transform;
            // 裁切到箭头内部，保留原按钮描边、下沿以及标题方向。
            var arrow = MenuNode(_myModel, "arrowUp", 183, 3, 34, 22);
            arrow.gameObject.AddComponent<RectMask2D>();
            var icon = Picture(arrow, "MatchChatModel", -183, 3);
            icon.rectTransform.localScale = new Vector3(1, -1, 1);
            _upArrow = arrow.gameObject;
            Show(_upArrow, false);
            _myStone = Picture(_myModel, "MatchChatBlack", -183, 1);
            Label(_myModel, font, "我的模型", -96, 2, 114, 26, true, new Color32(134,84,35,255));
            _myModelName = Label(_myModel, font, "", 70, 2, 190, 28, true);
            _chatMini = (RectTransform)PictureButton(transform, "MatchChatMini", "chatMini", 0, 0, () => SetChat(true)).transform;
            Label(_chatMini, font, "对局聊天", -31, 87, 200, 33, false, Paper);
            for (int i = 0; i < 3; i++)
            {
                var tag = Picture(_chatMini, "MatchChatPeerTag", -162, 16 - i * 51);
                Label(tag.transform, font, "", 0, 0, 76, 25, true);
                _recent[i] = Label(tag.transform, font, "", 210, 0, 312, 27);
            }
            _chatFull = Picture(transform, "MatchChatFull", 0, 0).rectTransform;
            _chatFull.name = "chatFull";
            _chatFull.GetComponent<Image>().raycastTarget = true;
            var head = MenuNode(_chatFull, "collapse", 0, 322, 518, 80);
            head.gameObject.AddComponent<Image>().color = Color.clear;
            head.gameObject.AddComponent<Button>();
            Label(head, font, "对局聊天", -83, 0, 180, 33, false, Paper);
            Label(head, font, "", 56, 0, 235, 23, true, Paper).name = "notice";
            _chatRows = ListArea(_chatFull, 0, 19, 494, 526, 526);
            var field = MenuNode(_chatFull, "message", -71, -302, 340, 68);
            var hit = field.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            var body = Label(field, font, "", 0, 0, 306, 29);
            body.resizeTextForBestFit = false;
            var input = field.gameObject.AddComponent<InputField>();
            input.targetGraphic = hit;
            input.textComponent = body;
            input.placeholder = Label(field, font, "说点什么…", 0, 0, 306, 27, false, Color.gray);
            var send = Picture(_chatFull, "MatchChatSend", 177, -304);
            send.name = "send";
            send.raycastTarget = true;
            send.gameObject.AddComponent<Button>().targetGraphic = send;
            Label(send.transform, font, "发送", 0, 3, 110, 30, true, Paper);
            _chatPart = RevUIPart.Attach<PvpChatPart>(this, _chatFull.gameObject);
        }

        /// <summary>重复点击本人模型收起抽屉，未配置时进入设置页。</summary>
        private void ChooseMine()
        {
            if (_pickerLayer != null)
            {
                DismissModels(false);
                return;
            }
            if (!Service.AgentSettings.Ready)
            {
                OpenAgentSettings();
                return;
            }
            OpenModels(Service.MySide);
        }

        /// <summary>从左下角向上展开，切换时停止旧动画并释放输入焦点。</summary>
        private void SetChat(bool expanded)
        {
            _chatTween?.Kill();
            _expandedChat = expanded;
            if (expanded)
            {
                _chatFull.SetAsLastSibling();
            }
            _chatPart.ReleaseFocus();
            _painted = -1;
            RefreshView();
            var target = expanded ? _chatFull : _chatMini;
            target.localScale *= .91f;
            _chatTween = target.DOScale(1f, .18f).SetEase(Ease.OutCubic).SetUpdate(true).SetLink(gameObject);
        }

        /// <summary>按设计稿摆放联机侧栏，移动端共享棋盘安全区偏移。</summary>
        private void RefreshOnlineHud(bool available)
        {
            if (!available || !Service.CanChat)
            {
                ResetOnlineHud();
                return;
            }
            if (_chatMini == null)
            {
                BuildChat();
            }
            if (!_onlineVisible)
            {
                var rect = (RectTransform)_agent.transform;
                _oldAgent = rect.anchoredPosition;
                _oldAgentSize = rect.sizeDelta;
                _oldAgentText = _agentLabel.rectTransform.anchoredPosition;
                _oldAgentColor = _agentLabel.color;
                _oldAgentFontSize = _agentLabel.fontSize;
                _oldAgentBestFit = _agentLabel.resizeTextForBestFit;
                _agentLabel.resizeTextForBestFit = false;
                _agent.image.overrideSprite = _mintButton;
                rect.sizeDelta = new Vector2(288, 98);
                _agentLabel.rectTransform.anchoredPosition = new Vector2(38.5f, 4);
                _agentLabel.color = new Color32(10, 73, 69, 255);
                _oldSettings = _settingsChat.anchoredPosition;
                _oldChallenge = ((RectTransform)_duelButton.transform).anchoredPosition;
                _onlineVisible = true;
            }
            if (_chatRoom != Service.ChatRoom)
            {
                _chatRoom = Service.ChatRoom;
                _chatPart.Configure(Service, () => SetChat(false));
                _chatPart.ClearDraft();
                _expandedChat = false;
                _painted = -1;
            }
            // 棋盘已经由 GameMobileLayout 内接安全框，不能再把屏幕像素当成设计坐标扣一次刘海。
            _chatLayout.KeepBoardDesignEdges(DesktopBoard);
            var edges = Vector2.zero;
            if (!DesktopBoard)
            {
                var safe = GameBattleLayout.SafeViewport();
                var frame = GameBattleLayout.FitBoardViewport(new Vector2(Screen.width, Screen.height), safe);
                edges = GameBattleLayout.SidebarOffsets(safe, frame);
            }
            // 设计稿底图各带两像素透明出血，按可见轮廓对齐 x=32、1440。
            float left = -930 + edges.x;
            _chatMini.anchoredPosition = new Vector2(left + 221, -225);
            _chatFull.anchoredPosition = new Vector2(left + 263, 12);
            _myModel.anchoredPosition = new Vector2(701 + edges.y, 337.5f);
            if (_modelPart != null)
            {
                _modelPart.Align(_myModel);
            }
            if (_chatTween == null || !_chatTween.IsActive())
            {
                _chatMini.localScale = _chatFull.localScale = Vector3.one;
            }
            // 左栏常驻时依次排托管、设置、测试、挑战和消息。展开时只留返回大厅。
            // 从聊天框左缘和模型菜单中心线计算绝对坐标，屏幕重排时不累计安全区偏移。
            var agentRect = (RectTransform)_agent.transform;
            agentRect.anchoredPosition = new Vector2(left + agentRect.rect.width * .5f, _myModel.anchoredPosition.y);
            _agentLabel.fontSize = Service.AgentControlsHumanSeat ? 33 : 37;
            _settingsChat.anchoredPosition = new Vector2(left + 178, 225);
            ((RectTransform)_duelButton.transform).anchoredPosition = new Vector2(edges.x, 362);
            Show(_chatMini.gameObject, !_expandedChat);
            if (_expandedChat && !_chatPart.IsOpened)
            {
                RevUIPart.Attach<PvpChatPart>(this, _chatFull.gameObject);
            }
            else if (!_expandedChat && _chatPart.IsOpened)
            {
                _chatPart.ClosePart(false);
            }
            Show(_chatFull.gameObject, _expandedChat);
            Show(_myModel.gameObject, true);
            bool black = Service.MySide == GoSide.Black;
            if (_myStoneBlack != black)
            {
                _myStoneBlack = black;
                _myStone.sprite = ChatSprite(black ? "Black" : "White");
            }
            Set(_myModelName, Service.AgentSettings.Ready ? Service.CurrentSeat(Service.MySide).model : "选择模型");
            if (_painted != Service.ChatRevision)
            {
                PaintChat();
                _painted = Service.ChatRevision;
            }
        }

        /// <summary>按气泡实际高度向下避让，保留教学布局原有锚点。</summary>
        private void FitSpeechBelowModel()
        {
            if (!_onlineVisible)
            {
                return;
            }
            var bubble = (RectTransform)_bubble.transform;
            float top = (bubble.anchorMax.y - .5f) * ((RectTransform)transform).rect.height + bubble.sizeDelta.y;
            float limit = _myModel.anchoredPosition.y - 45 - 16;
            bubble.anchoredPosition = new Vector2(bubble.anchoredPosition.x, Mathf.Min(0, limit - top));
        }

        /// <summary>只对显示副本标注缺字。代理对合并为一个码点，原消息与网络传输保持原文。</summary>
        private string ChatDisplayText(string body)
        {
            System.Text.StringBuilder result = null;
            for (int i = 0; i < body.Length; i++)
            {
                char value = body[i];
                if (!char.IsSurrogate(value) && _turn.font.HasCharacter(value))
                {
                    result?.Append(value);
                    continue;
                }
                result ??= new System.Text.StringBuilder(body.Length + 10).Append(body, 0, i);
                int code = value;
                if (char.IsSurrogatePair(body, i))
                {
                    code = char.ConvertToUtf32(body, i);
                    i++;
                }
                result.Append("[U+").Append(code.ToString("X4")).Append(']');
            }
            return result?.ToString() ?? body;
        }

        /// <summary>小窗折叠长句，展开后按正文排版高度换行，列表默认停在最新一条。</summary>
        private void PaintChat()
        {
            var lines = Service.ChatLines;
            _chatPart.RefreshStatus();
            for (int i = 0; i < 3; i++)
            {
                int index = Mathf.Max(0, lines.Count - 3) + i;
                var tag = _recent[i].transform.parent.GetComponent<Image>();
                Show(tag.gameObject, index < lines.Count);
                if (index >= lines.Count)
                {
                    continue;
                }
                var line = lines[index];
                tag.sprite = ChatSprite(line.Mine ? "MeTag" : "PeerTag");
                var name = tag.transform.GetChild(0).GetComponent<Text>();
                name.color = line.Mine ? Green : new Color32(134,84,35,255);
                Set(name, line.Mine ? "我" : "对手");
                string preview = ChatDisplayText(line.Body);
                Set(_recent[i], preview.Length > 10 ? preview.Substring(0, 10) + "…" : preview);
            }
            if (!_expandedChat)
            {
                return;
            }
            float y = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                if (i == _rowsChat.Count)
                {
                    var bg = Picture(_chatRows, "MatchChatPeer", 0, 0);
                    // 同一行会在两种发言底图之间复用。保留各自的圆角与下沿，换行只增加直边长度。
                    PvpPanelFrame.Fit(bg, 26);
                    var title = Label(bg.transform, _turn.font, "", 0, 0, 100, 24);
                    var text = Label(bg.transform, _turn.font, "", 0, 0, 400, 29);
                    text.resizeTextForBestFit = false;
                    _rowsChat.Add((bg, title, text));
                }
                var row = _rowsChat[i];
                var line = lines[i];
                Show(row.Bubble.gameObject, true);
                Set(row.Body, ChatDisplayText(line.Body));
                // 仅按本机的实际字宽布局；聊天内容和联机协议始终保持原样。
                float width = Mathf.Clamp(GameRulesPatch.BubbleWidth(row.Body.preferredWidth, line.Mine), 118, 454);
                row.Body.rectTransform.sizeDelta = new Vector2(width - 40, 56);
                float height = Mathf.Max(65, row.Body.preferredHeight + 26);
                row.Body.rectTransform.sizeDelta = new Vector2(width - 40, height - 12);
                int sign = line.Mine ? 1 : -1;
                row.Bubble.sprite = ChatSprite(line.Mine ? "Me" : "Peer");
                var box = row.Bubble.rectTransform;
                box.anchorMin = box.anchorMax = new Vector2(.5f, 1);
                box.sizeDelta = new Vector2(width, height);
                box.anchoredPosition = new Vector2(sign * (235 - width / 2), -y - 38 - height / 2);
                row.Name.rectTransform.anchoredPosition = new Vector2(sign * (width / 2 - 51), height / 2 + 20);
                row.Name.alignment = line.Mine ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
                row.Name.color = line.Mine ? Green : new Color32(134,84,35,255);
                Set(row.Name, line.Mine ? "我" : "对手");
                y += height + 48;
            }
            for (int i = lines.Count; i < _rowsChat.Count; i++)
            {
                Show(_rowsChat[i].Bubble.gameObject, false);
            }
            _chatRows.sizeDelta = new Vector2(494, Mathf.Max(526, y));
            _chatRows.anchoredPosition = new Vector2(0, Mathf.Max(0, y - 526));
        }

        /// <summary>离场或弹出确认框时让出焦点并还原原控件。</summary>
        private void ResetOnlineHud()
        {
            if (!_onlineVisible)
            {
                return;
            }
            _onlineVisible = false;
            _chatTween?.Kill();
            _chatTween = null;
            _expandedChat = false;
            _painted = -1;
            Show(_chatMini.gameObject, false);
            _chatPart.ClosePart(false);
            Show(_myModel.gameObject, false);
            var rect = (RectTransform)_agent.transform;
            rect.anchoredPosition = _oldAgent;
            rect.sizeDelta = _oldAgentSize;
            _agent.image.overrideSprite = null;
            _agentLabel.rectTransform.anchoredPosition = _oldAgentText;
            _agentLabel.color = _oldAgentColor;
            _agentLabel.fontSize = _oldAgentFontSize;
            _agentLabel.resizeTextForBestFit = _oldAgentBestFit;
            _settingsChat.anchoredPosition = _oldSettings;
            ((RectTransform)_duelButton.transform).anchoredPosition = _oldChallenge;
            _chatLayout.KeepBoardDesignEdges(false);
            var bubble = (RectTransform)_bubble.transform;
            bubble.anchoredPosition = new Vector2(bubble.anchoredPosition.x, 0);
        }

        /// <summary>GM 走实际按钮逻辑并输出可核对的布局状态。</summary>
        internal string ChatControls(int action)
        {
            if (!_onlineVisible)
            {
                return "未进入联机棋局";
            }
            if (action == 0 || action == 1)
            {
                SetChat(action == 1);
            }
            else if (action == 3)
            {
                PresentSpeech("好好想一想，这一步落在哪里呢？", _idlePortrait, 60);
                FitSpeechBelowModel();
            }
            else if (action == 4 && _agent.IsActive() && _agent.IsInteractable() && !IsModalOpen)
            {
                ToggleAgent();
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            else if (action == 5 && _duelTestButton.gameObject.activeInHierarchy && _duelTestButton.IsInteractable())
            {
                TestDuelFromPanel();
            }
#endif
            else if (action == 2)
            {
                ChooseMine();
            }
            var button = _myModel.rect;
            bool aligned = _drawer != null && Mathf.Abs(_drawer.rect.width - button.width) < .01f &&
                Mathf.Abs(_drawer.anchoredPosition.x - _myModel.anchoredPosition.x) < .01f;
            return $"托管={_agentLabel.text} 显示={_agent.gameObject.activeInHierarchy} 消息={Service.ChatLines.Count} 展开={_expandedChat} 模型={_myModelName.text} 抽屉={_pickerLayer != null} 按钮宽={button.width} 抽屉宽={(_drawer == null ? 0 : _drawer.rect.width)} 两边对齐={aligned} 屏幕={Screen.width}x{Screen.height}";
        }
    }
}
