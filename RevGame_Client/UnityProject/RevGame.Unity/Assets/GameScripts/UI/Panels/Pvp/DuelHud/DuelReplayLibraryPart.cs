using System;
using System.Globalization;
using RevGame.Flow;
using RevGame.Pvp;
using RevGame.Pvp.Duel;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>回放列表由当前对战入口或结算 HUD 持有，使用实存元数据和固定高虚拟滚动。</summary>
    internal sealed class DuelReplayLibraryPart : RevUIPart
    {
        /// <summary>按参考设计框的像素定义一行，占用高度也用于滚轮步长。</summary>
        private const float RowHeight = 84f;
        /// <summary>本次打开使用的虚拟列表，关闭时释放行与监听。</summary>
        private RevUIVirtualList<DuelReplayInfo> _rows;
        /// <summary>已构建的滚动区域，可随当前宿主重复打开。</summary>
        private ScrollRect _scroll;
        /// <summary>供虚拟列表复制的现有美术行。</summary>
        private RectTransform _template;
        /// <summary>空列表或读档失败的人话说明。</summary>
        private Text _message;

        /// <summary>直接复用宿主的图和按钮，由框架托管返回与退场。</summary>
        public static void Open(RevUIPanel owner, Image background, Button theme, bool dark)
        {
            var part = owner.FindPart<DuelReplayLibraryPart>();
            if (part == null)
            {
                RectTransform root = PvpTutorialControls.Rect("DuelReplayLibrary", owner.transform, 0, 0, 1, 1);
                root.gameObject.layer = owner.gameObject.layer;
                part = Attach<DuelReplayLibraryPart>(owner, root.gameObject);
                part.Build(background, theme, dark);
            }
            part.transform.SetAsLastSibling();
            part.Show();
        }

        /// <summary>本部件的控件由宿主提供素材后创建。</summary>
        protected override void OnBindView()
        {
        }

        /// <summary>宿主首次打开时先隐藏列表，玩家发出请求后才读取。</summary>
        protected override void OnPartOpen()
        {
            gameObject.SetActive(false);
        }

        /// <summary>用原菜单或结算的图、字体与按钮搭出安全区内的记录列表。</summary>
        private void Build(Image background, Button theme, bool dark)
        {
            var veil = gameObject.AddComponent<Image>();
            veil.color = new Color(.045f, .04f, .045f, .88f);
            RectTransform frame = PvpTutorialControls.Rect("SafeFrame", transform, 0, 0, 1, 1);
            frame.gameObject.AddComponent<RevUIAdaptiveLayout>()
                .Configure(RevUIAdaptiveLayoutMode.FitDesignFrame, GameBattleLayout.DesignResolution);
            Image panel = Instantiate(background, frame, false);
            panel.name = "Card";
            panel.gameObject.SetActive(true);
            panel.raycastTarget = true;
            PvpTutorialControls.SetRect(panel.rectTransform, .12f, .09f, .88f, .91f);
            Font font = theme.GetComponentInChildren<Text>(true).font;
            Color ink = dark ? new Color(1f, .92f, .75f) : new Color(.16f, .12f, .08f);
            AddLabel("Heading", panel.transform, font, "决斗对局回放", ink, 45, .09f, .84f, .78f, .97f);
            PvpTutorialControls.Button("Close", theme, panel.transform, "关闭", .80f, .85f, .95f, .95f, Hide);
            _message = AddLabel("Message", panel.transform, font, "", ink, 25, .07f, .04f, .93f, .14f);
            _scroll = PvpTutorialControls.Rect("Replays", panel.transform, .09f, .16f, .91f, .82f).gameObject.AddComponent<ScrollRect>();
            var hitArea = _scroll.gameObject.AddComponent<Image>();
            hitArea.color = new Color(0, 0, 0, .04f);
            _scroll.horizontal = false;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = RowHeight;
            _scroll.viewport = PvpTutorialControls.Rect("Viewport", _scroll.transform, 0, 0, 1, 1);
            _scroll.viewport.gameObject.AddComponent<RectMask2D>();
            _scroll.content = PvpTutorialControls.Rect("Content", _scroll.viewport, 0, 1, 1, 1);
            _scroll.content.pivot = new Vector2(.5f, 1f);
            Button row = PvpTutorialControls.Button("Row", theme, _scroll.content, "", 0, 1, 1, 1, () => { });
            row.onClick.RemoveAllListeners();
            _template = (RectTransform)row.transform;
            // 列表以行顶部定位。沿用按钮的中心轴会让首行一半落到裁剪区之外。
            _template.pivot = new Vector2(.5f, 1f);
            _template.sizeDelta = new Vector2(0, RowHeight - 6f);
            Text caption = row.GetComponentInChildren<Text>(true);
            caption.supportRichText = false;
            caption.fontSize = 28;
            caption.resizeTextForBestFit = true;
            caption.resizeTextMinSize = 18;
            caption.resizeTextMaxSize = 28;
            _template.gameObject.SetActive(false);
        }

        /// <summary>打开时读取目录最新状态。列表只创建视口需要的行。</summary>
        private void Show()
        {
            gameObject.SetActive(true);
            try
            {
                var items = DuelReplayStore.List();
                _rows ??= new RevUIVirtualList<DuelReplayInfo>(_scroll, _template, RowHeight, item => item.id, Bind);
                _rows.SetItems(items);
                _message.text = items.Count == 0 ? "还没有保存的决斗回放" : "点击记录，观看对应的决斗";
            }
            catch (Exception error)
            {
                _message.text = "读取回放列表失败：" + error.Message;
            }
        }

        /// <summary>一行可换绑多条记录。回收前解绑对应点击，按稳定文件编号发起播放。</summary>
        private Action Bind(RevUIVirtualRow row, DuelReplayInfo item)
        {
            var button = row.Root.GetComponent<Button>();
            var date = new DateTime(item.endedUtc, DateTimeKind.Utc).ToLocalTime();
            var duration = TimeSpan.FromMilliseconds((long)item.frames * DuelConfig.FrameMs);
            button.GetComponentInChildren<Text>(true).text =
                date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "    " + item.Outcome + "    " +
                duration.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture) + "    " + item.black + " / " + item.white;
            int binding = row.BindingVersion;
            UnityEngine.Events.UnityAction click = () =>
            {
                if (row.IsCurrent(binding))
                {
                    Play(item.id);
                }
            };
            button.onClick.AddListener(click);
            return () => button.onClick.RemoveListener(click);
        }

        /// <summary>只向 GameFlow 提交文件键，读取失败留在当前列表。</summary>
        private void Play(string id)
        {
            var flow = RevServices.GetRequired<GameFlow>();
            if (flow.OpenDuelReplay(id))
            {
                Hide();
                return;
            }
            _message.text = flow.LastError;
        }

        /// <summary>局部关闭并释放虚拟行，原宿主继续工作。</summary>
        internal void Hide()
        {
            _rows?.Dispose();
            _rows = null;
            gameObject.SetActive(false);
        }

        /// <summary>宿主关闭或正常退场时执行相同的行及监听回收。</summary>
        protected override void OnPartClose()
        {
            Hide();
        }

        /// <summary>返回优先关闭当前列表。</summary>
        protected override bool OnPartBack()
        {
            Hide();
            return true;
        }

        /// <summary>动态文字沿用宿主已加载的字体，关闭富文本。</summary>
        internal static Text AddLabel(string name, Transform parent, Font font, string value, Color color, int size,
            float x0, float y0, float x1, float y1)
        {
            var text = PvpTutorialControls.Rect(name, parent, x0, y0, x1, y1).gameObject.AddComponent<Text>();
            text.font = font;
            text.text = value;
            text.color = color;
            text.fontSize = size;
            text.alignment = TextAnchor.MiddleCenter;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 15;
            text.resizeTextMaxSize = size;
            text.supportRichText = false;
            text.raycastTarget = false;
            return text;
        }
    }
}
