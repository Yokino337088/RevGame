using System.Collections.Generic;
using DG.Tweening;
using RevGame.UI;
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
        /// <summary>模型名和发送状态。</summary>
        private Text _myModelName, _chatNotice;
        /// <summary>棋子跟随本方执色。</summary>
        private Image _myStone;
        /// <summary>仅换色时重新查询图集。</summary>
        private bool _myStoneBlack = true;
        /// <summary>展开窗口占用左栏时，暂停显示背后的按钮。</summary>
        private bool ChatCoversControls => _expandedChat && Service.CanChat && !IsModalExceptPicker();
        /// <summary>单行输入，收起保留草稿。</summary>
        private InputField _chatInput;
        /// <summary>小窗只更新最近三条。</summary>
        private readonly Text[] _recent = new Text[3];
        /// <summary>复用有限行，避免重复销毁滚动列表。</summary>
        private readonly List<(Image Bubble, Text Name, Text Body)> _rowsChat = new List<(Image, Text, Text)>();
        /// <summary>安全区内右边界和统一缩放。</summary>
        private float _onlineRight;
        /// <summary>当前房间和已绘制的消息版本。</summary>
        private int _chatRoom = -1, _painted = -1;
        /// <summary>只持有本窗口的展开动画。</summary>
        private Tween _chatTween;
        /// <summary>记录展开状态。</summary>
        private bool _expandedChat;
        /// <summary>托管和设置的原始位置在离开时恢复。</summary>
        private Vector2 _oldAgent, _oldSettings, _oldChallenge;
        /// <summary>当前正在显示联机布局。</summary>
        private bool _onlineVisible;
        /// <summary>设置按钮沿用原有配置入口。</summary>
        private RectTransform _settingsChat;

        /// <summary>从棋局图集取现有预制体引用，所有正文均为纯文本。</summary>
        private Sprite ChatSprite(string key)
        {
            return transform.Find("libraryArt/MatchChat" + key).GetComponent<Image>().sprite;
        }

        /// <summary>只在首次进入可聊天房间时创建控件。</summary>
        private void BuildChat()
        {
            _settingsChat = (RectTransform)transform.Find("controls/agentSettings");
            var font = _turn.font;
            _myModel = (RectTransform)PictureButton(transform, "MatchChatModel", "myModel", 0, 0, ChooseMine).transform;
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
            head.gameObject.AddComponent<Button>().onClick.AddListener(() => SetChat(false));
            Label(head, font, "对局聊天", -83, 0, 180, 33, false, Paper);
            _chatNotice = Label(head, font, "", 56, 0, 235, 23, true, Paper);
            _chatRows = ListArea(_chatFull, 0, 19, 494, 526, 526);
            var field = MenuNode(_chatFull, "message", -71, -302, 340, 68);
            var hit = field.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            var body = Label(field, font, "", 0, 0, 306, 29);
            body.resizeTextForBestFit = false;
            _chatInput = field.gameObject.AddComponent<InputField>();
            _chatInput.targetGraphic = hit;
            _chatInput.textComponent = body;
            _chatInput.placeholder = Label(field, font, "说点什么…", 0, 0, 306, 27, false, Color.gray);
            _chatInput.characterLimit = 80;
            var send = PictureButton(_chatFull, "MatchChatSend", "send", 177, -304, SubmitChat);
            Label(send.transform, font, "发送", 0, 3, 110, 30, true, Paper);
        }

        /// <summary>未配置时仍可进入原设置页。</summary>
        private void ChooseMine()
        {
            if (!Service.AgentSettings.Ready)
            {
                OpenAgentSettings();
                return;
            }
            OpenModels(Service.MySide);
        }

        /// <summary>仅在提交成功后清空输入，限速时保留原文。</summary>
        private void SubmitChat()
        {
            if (Service.SendChat(_chatInput.text))
            {
                _chatInput.text = "";
                Set(_chatNotice, Service.ChatStatus);
            }
            else
            {
                Set(_chatNotice, "请检查内容或稍后再试");
            }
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
            _chatInput.DeactivateInputField();
            _painted = -1;
            RefreshView();
            var target = expanded ? _chatFull : _chatMini;
            target.localScale *= .91f;
            _chatTween = target.DOScale(1f, .18f).SetEase(Ease.OutCubic).SetUpdate(true).SetLink(gameObject);
        }

        /// <summary>用面板实际宽高换算刘海边距，窄屏先缩侧栏，给棋盘保留中央区域。</summary>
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
                _oldAgent = ((RectTransform)_agent.transform).anchoredPosition;
                _oldSettings = _settingsChat.anchoredPosition;
                _oldChallenge = ((RectTransform)_duelButton.transform).anchoredPosition;
                _onlineVisible = true;
            }
            if (_chatRoom != Service.ChatRoom)
            {
                _chatRoom = Service.ChatRoom;
                _chatInput.text = "";
                _expandedChat = false;
                _painted = -1;
            }
            // 棋盘已经由 GameMobileLayout 内接安全框，不能再把屏幕像素当成设计坐标扣一次刘海。
            var safe = GameBattleLayout.SafeViewport();
            var frame = GameBattleLayout.FitBoardViewport(new Vector2(Screen.width, Screen.height), safe);
            var edges = GameBattleLayout.SidebarOffsets(safe, frame);
            float left = -928 + edges.x;
            _onlineRight = 922 + edges.y;
            _chatMini.anchoredPosition = new Vector2(left + 221, -225);
            _chatFull.anchoredPosition = new Vector2(left + 263, 12);
            _myModel.anchoredPosition = new Vector2(_onlineRight - 223, 335);
            if (_chatTween == null || !_chatTween.IsActive())
            {
                _chatMini.localScale = _chatFull.localScale = Vector3.one;
            }
            // 左栏常驻时依次排托管、设置、测试、挑战和消息。展开时只留返回大厅。
            ((RectTransform)_agent.transform).anchoredPosition = new Vector2(left + 178, 310);
            _settingsChat.anchoredPosition = new Vector2(left + 178, 201);
            ((RectTransform)_duelButton.transform).anchoredPosition = new Vector2(edges.x, 362);
            Show(_chatMini.gameObject, !_expandedChat);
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

        /// <summary>小窗折叠长句，展开后按正文排版高度换行，列表默认停在最新一条。</summary>
        private void PaintChat()
        {
            var lines = Service.ChatLines;
            Set(_chatNotice, Service.ChatStatus);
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
                int end = line.Body.Length > 10 && char.IsHighSurrogate(line.Body[9]) ? 9 : 10;
                Set(_recent[i], line.Body.Length > 10 ? line.Body.Substring(0, end) + "…" : line.Body);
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
                    var title = Label(bg.transform, _turn.font, "", 0, 0, 100, 24);
                    var text = Label(bg.transform, _turn.font, "", 0, 0, 400, 29);
                    text.resizeTextForBestFit = false;
                    _rowsChat.Add((bg, title, text));
                }
                var row = _rowsChat[i];
                var line = lines[i];
                Show(row.Bubble.gameObject, true);
                Set(row.Body, line.Body);
                float width = Mathf.Clamp(row.Body.preferredWidth + 46, 118, 454);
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
            _chatInput.DeactivateInputField();
            Show(_chatMini.gameObject, false);
            Show(_chatFull.gameObject, false);
            Show(_myModel.gameObject, false);
            ((RectTransform)_agent.transform).anchoredPosition = _oldAgent;
            _settingsChat.anchoredPosition = _oldSettings;
            ((RectTransform)_duelButton.transform).anchoredPosition = _oldChallenge;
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
            else if (action == 2)
            {
                ChooseMine();
            }
            return $"消息={Service.ChatLines.Count} 展开={_expandedChat} 模型={_myModelName.text} 抽屉={_pickerLayer != null} 屏幕={Screen.width}x{Screen.height}";
        }
    }
}
