using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>通用提示与二次确认视图。覆盖剧情引导和普通面板，只渲染队列交付的当前请求。</summary>
    [RevUIPanel("UI/Panel", RevUILayer.Top)]
    public sealed partial class GameMessageBoxPanel : RevUIPanel<GameConfirmation>
    {
        /// <summary>自定义尺寸至少留出两枚按钮，最大仍放在横屏安全设计框内。</summary>
        private static readonly Vector2 MinimumPanelSize = new Vector2(740f, 340f);
        /// <summary>卡片在 1920×1080 安全设计框内能够占用的最大宽高。</summary>
        private static readonly Vector2 MaximumPanelSize = new Vector2(1720f, 940f);
        /// <summary>未指定区域时，立绘按原比例显示在卡片左侧。</summary>
        private static readonly Rect DefaultPortraitArea = new Rect(.04f, .07f, .30f, .86f);
        /// <summary>预制体标题文字。</summary>
        [RevBind("card/title")] private Text _title;
        /// <summary>预制体正文文字。</summary>
        [RevBind("card/message")] private Text _message;
        /// <summary>右侧确认按钮，只在有确认动作时出现。</summary>
        [RevBind("card/confirm")] private Button _confirm;
        /// <summary>左侧取消按钮，单按钮提示时移到中央。</summary>
        [RevBind("card/cancel")] private Button _cancel;
        /// <summary>确认动作的按钮文案。</summary>
        [RevBind("card/confirm/label")] private Text _confirmLabel;
        /// <summary>取消或关闭动作的按钮文案。</summary>
        [RevBind("card/cancel/label")] private Text _cancelLabel;
        /// <summary>从预制体获得的主卡片，使用安全框中心坐标。</summary>
        private RectTransform _card;
        /// <summary>预制体给立绘预留的非交互区域。兼容未带立绘槽位的上一版资源包。</summary>
        private RectTransform _portraitSlot;
        /// <summary>第一次展示立绘时装配的 Image。回池前清空 Sprite，避免持有过期图集。</summary>
        private Image _portrait;
        /// <summary>本次开窗接管的导航系统，关窗后清空。</summary>
        private EventSystem _events;
        /// <summary>开窗之前的选中对象，仍可用时在关窗时恢复。</summary>
        private GameObject _previousSelection;
        /// <summary>无尺寸覆盖时使用的预制体宽高。</summary>
        private Vector2 _defaultSize;
        /// <summary>无位置覆盖时，确认按钮的预制体中心偏移。</summary>
        private Vector2 _defaultConfirmPosition;
        /// <summary>无位置覆盖时，取消按钮的预制体中心偏移。</summary>
        private Vector2 _defaultCancelPosition;
        /// <summary>无标题覆盖时的预制体归一化文字范围。</summary>
        private Rect _defaultTitleArea;
        // 回池时恢复原卡片的绘制方式。
        private Image.Type _originalCardType;

        /// <summary>当前请求交付的图集租约。队列可以先发布下一条，但旧立绘要保留到旧卡片消失。</summary>
        private GamePortraitScope _visiblePortrait;

        /// <summary>先按真实票据摆好立绘、选章横幅与按钮，避免复用实例入场时闪过上一张卡片。</summary>
        protected override void PlayOpenTransition(System.Action onDone)
        {
            FrontFrameTrace.Mark("dialogLayout");
            RefreshView();
            FrontMotion.Open(transform, "dialog", onDone);
        }

        /// <summary>只收起当前实例。选项由原队列立即结案，动画完成不再提交选择。</summary>
        protected override void PlayCloseTransition(System.Action onDone)
        {
            FrontMotion.Close(transform, "dialog", onDone);
        }

        /// <summary>覆盖实际视口，并保留安全区内的卡片和原有按钮反馈。</summary>
        protected override void OnBindView()
        {
            GameMobileLayout.EnableSafePanel(transform, "veil");
            ButtonFeedback.Attach(_confirm);
            ButtonFeedback.Attach(_cancel);
            RememberLayout();
        }

        /// <summary>在改变任何尺寸前记录预制体的默认排版，编辑器的隔离副本也用同一入口。</summary>
        private void RememberLayout()
        {
            _card = (RectTransform)_title.transform.parent;
            _originalCardType = _card.GetComponent<Image>().type;
            _portraitSlot = _card.Find("portrait") as RectTransform;
            _defaultSize = _card.sizeDelta;
            _defaultConfirmPosition = ReadCenterOffset((RectTransform)_confirm.transform);
            _defaultCancelPosition = ReadCenterOffset((RectTransform)_cancel.transform);
            _defaultTitleArea = Rect.MinMaxRect(_title.rectTransform.anchorMin.x, _title.rectTransform.anchorMin.y,
                _title.rectTransform.anchorMax.x, _title.rectTransform.anchorMax.y);
            BindDialogArt();
        }

        /// <summary>优先聚焦安全的退出操作。选章时等专用关闭按钮创建后再交接焦点。</summary>
        protected override void OnOpen()
        {
            _events = EventSystem.current;
            if (_events != null)
            {
                _previousSelection = _events.currentSelectedGameObject;
                _focusChapter = Data != null && Data.Layout.EntryChapter > 0;
                if (!_focusChapter)
                {
                    _events.SetSelectedGameObject(_cancel.gameObject);
                }
            }
        }

        /// <summary>应用这次请求的布局、文字与立绘。未传参数时从预制体默认值重新开始。</summary>
        protected override void OnRefreshView()
        {
            if (Data == null)
            {
                return;
            }
            // 框架在转场结束后还会刷新一次，空移交不能覆盖刚取得的租约。
            GamePortraitScope incoming = Data.TakePortraitScope();
            if (incoming != null)
            {
                ReleaseVisiblePortrait();
                _visiblePortrait = incoming;
            }
            var levels = Data.Layout.EntryChapter > 0 ? RevUI.Get<LevelSelectPanel>() : null;
            RenderRequest(Data.Title, Data.Message, Data.ConfirmLabel, Data.CancelLabel, Data.NeedsConfirmation,
                Data.Layout, Data.Portrait, levels);
        }

        /// <summary>先恢复通用排版，再按本次请求选择章节横幅或对应玩法的邀请样式。</summary>
        private void RenderRequest(string title, string message, string primary, string secondary, bool twoButtons,
            GameMessageBoxLayout layout, Sprite portrait, LevelSelectPanel levels)
        {
            if (layout.EntryChapter == 0)
            {
                ClearChapter();
            }
            _title.text = title;
            _message.text = message;
            _confirmLabel.text = primary;
            _cancelLabel.text = secondary;
            _confirm.gameObject.SetActive(twoButtons);
            Vector2 size = layout.PanelSize ?? _defaultSize;
            _card.sizeDelta = new Vector2(ClampFinite(size.x, MinimumPanelSize.x, MaximumPanelSize.x, _defaultSize.x),
                ClampFinite(size.y, MinimumPanelSize.y, MaximumPanelSize.y, _defaultSize.y));
            SetArea(_title.rectTransform, layout.TitleArea ?? _defaultTitleArea);
            SetPortrait(layout.LanInvite ? null : portrait, layout.PortraitArea ?? DefaultPortraitArea);
            Vector2 confirm = PlaceButton(_confirm, layout.ConfirmPosition ?? _defaultConfirmPosition);
            Vector2 cancel = PlaceButton(_cancel, layout.CancelPosition ?? (twoButtons
                ? _defaultCancelPosition : new Vector2(0f, _defaultCancelPosition.y)));
            _cancel.navigation = twoButtons
                ? LinkButton(confirm - cancel, _confirm)
                : new Navigation { mode = Navigation.Mode.None };
            _confirm.navigation = LinkButton(cancel - confirm, _cancel);
            if (layout.EntryChapter > 0)
            {
                PresentChapter(levels, layout.EntryChapter);
            }
            else
            {
                ShowDialogArt(layout.Quit, twoButtons);
                if (layout.LanInvite)
                {
                    ShowLanInvite(portrait, layout.DuelInvite);
                }
            }
        }

        /// <summary>决斗用栗色标题和暖色卡面，围棋恢复青绿和原图。旧包缺图时仍可凭标题辨别玩法。</summary>
        private void ShowLanInvite(Sprite paper, bool duel)
        {
            SetArea(_message.rectTransform, new Rect(.06f, .465f, .88f, .14f));
            _title.color = duel ? new Color32(139, 56, 25, 255) : new Color32(22, 68, 61, 255);
            _message.color = duel ? new Color32(107, 64, 38, 255) : _title.color;
            _message.resizeTextMaxSize = 30;
            if (paper != null)
            {
                _dialogArt.gameObject.SetActive(false);
                var image = _card.GetComponent<Image>();
                image.overrideSprite = paper;
                image.type = Image.Type.Simple;
                image.color = duel ? new Color32(255, 235, 208, 255) : Color.white;
            }
        }

        /// <summary>把预制体按钮的原始锚点和偏移换算成相对卡片中心的设计像素。</summary>
        private Vector2 ReadCenterOffset(RectTransform button)
        {
            return button.anchoredPosition + Vector2.Scale(button.anchorMin - Vector2.one * .5f, _defaultSize);
        }

        /// <summary>忽略非有限的布局输入，并把可用值夹到卡片或安全区边缘。</summary>
        private static float ClampFinite(float value, float min, float max, float fallback)
        {
            return Mathf.Clamp(float.IsNaN(value) || float.IsInfinity(value) ? fallback : value, min, max);
        }

        /// <summary>定位按钮中心，给边框留出最小距离，保证自定义位置仍有完整点击区域。</summary>
        private Vector2 PlaceButton(Button button, Vector2 position)
        {
            var rect = (RectTransform)button.transform;
            Vector2 edge = (_card.sizeDelta - rect.sizeDelta) * .5f - Vector2.one * 20f;
            rect.anchorMin = rect.anchorMax = Vector2.one * .5f;
            rect.anchoredPosition = new Vector2(ClampFinite(position.x, -edge.x, edge.x, 0f),
                ClampFinite(position.y, -edge.y, edge.y, 0f));
            return rect.anchoredPosition;
        }

        /// <summary>按实际摆放建立键盘或手柄方向连线，按钮交换左右或改为竖排后仍可选中。</summary>
        private static Navigation LinkButton(Vector2 direction, Button target)
        {
            var navigation = new Navigation { mode = Navigation.Mode.Explicit };
            if (Mathf.Abs(direction.x) >= Mathf.Abs(direction.y))
            {
                navigation.selectOnRight = direction.x >= 0f ? target : null;
                navigation.selectOnLeft = direction.x < 0f ? target : null;
            }
            else
            {
                navigation.selectOnUp = direction.y > 0f ? target : null;
                navigation.selectOnDown = direction.y < 0f ? target : null;
            }
            return navigation;
        }

        /// <summary>归一化区域跟随窗体尺寸，并确保立绘和文字留在卡片内。</summary>
        private static void SetArea(RectTransform rect, Rect area)
        {
            rect.anchorMin = new Vector2(ClampFinite(area.xMin, 0f, 1f, 0f), ClampFinite(area.yMin, 0f, 1f, 0f));
            rect.anchorMax = new Vector2(ClampFinite(area.xMax, rect.anchorMin.x, 1f, 1f),
                ClampFinite(area.yMax, rect.anchorMin.y, 1f, 1f));
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        /// <summary>只在请求需要时装配立绘，使用原比例且不接管按钮射线。</summary>
        private void SetPortrait(Sprite sprite, Rect area)
        {
            if (sprite != null && _portraitSlot != null && _portrait == null)
            {
                _portrait = _portraitSlot.gameObject.AddComponent<Image>();
                _portrait.preserveAspect = true;
                _portrait.raycastTarget = false;
            }
            if (_portrait != null)
            {
                _portrait.sprite = sprite;
                _portrait.enabled = sprite != null;
                SetArea(_portrait.rectTransform, area);
            }
        }

        /// <summary>确认按钮只交付这个窗口持有的票据。</summary>
        [RevButtonClick("confirm")]
        private void Confirm()
        {
            Data?.Choose(true);
        }

        /// <summary>取消及单按钮关闭共用拒绝出口。</summary>
        [RevButtonClick("cancel")]
        private void Cancel()
        {
            Data?.Choose(false);
        }

        /// <summary>返回栈关闭或退场时撤销当前票据，并让宿主继续使用原来的焦点。</summary>
        protected override void OnClose()
        {
            FrontMotion.Reset(transform);
            GameObject selection = _events == null ? null : _events.currentSelectedGameObject;
            if (selection != null && selection.transform.IsChildOf(transform))
            {
                _events.SetSelectedGameObject(_previousSelection != null && _previousSelection.activeInHierarchy ? _previousSelection : null);
            }
            _events = null;
            _previousSelection = null;
            _focusChapter = false;
            ClearChapter();
            SetPortrait(null, DefaultPortraitArea);
            ReleaseVisiblePortrait();
            Data?.Dismiss();
        }

        /// <summary>提前销毁或候选页被撤销时也要停止局部动效并回收本实例的立绘。</summary>
        protected override void OnRelease()
        {
            FrontMotion.Reset(transform);
            ReleaseVisiblePortrait();
        }

        /// <summary>正常关闭和强制释放可以连续调用，先断开字段再归还 Sprite 副本。</summary>
        private void ReleaseVisiblePortrait()
        {
            GamePortraitScope scope = _visiblePortrait;
            _visiblePortrait = null;
            scope?.Dispose();
        }

#if UNITY_EDITOR
        /// <summary>离屏预览只读取原有节点，不连接弹窗队列。</summary>
        private void BindPreview()
        {
            _title = transform.Find("card/title").GetComponent<Text>();
            _message = transform.Find("card/message").GetComponent<Text>();
            _confirm = transform.Find("card/confirm").GetComponent<Button>();
            _cancel = transform.Find("card/cancel").GetComponent<Button>();
            _confirmLabel = _confirm.transform.Find("label").GetComponent<Text>();
            _cancelLabel = _cancel.transform.Find("label").GetComponent<Text>();
            RememberLayout();
        }

        /// <summary>使用正式退出布局与原立绘，不会退出游戏。</summary>
        public void PreviewQuit(Sprite portrait)
        {
            BindPreview();
            RenderRequest(HomePanel.QuitTitle, HomePanel.QuitMessage, "退出游戏", "留下来吧", true, HomePanel.QuitLayout, portrait, null);
        }

        /// <summary>仅在离屏副本里装配示例存档，不操作玩家文件。</summary>
        public void PreviewChapterEntry(LevelSelectPanel levels, int chapter, int round, bool damaged)
        {
            BindPreview();
            var prompt = new ChapterEntryPrompt(chapter, round, damaged);
            RenderRequest(prompt.Title, prompt.Message, prompt.Confirm, prompt.Cancel, true, prompt.Layout, null, levels);
        }
#endif

        /// <summary>只有已打开且正在画对应请求才判定可见。</summary>
        internal bool Displays(GameConfirmation request)
        {
            return IsOpened && ReferenceEquals(Data, request);
        }

        /// <summary>队列仍显示本次下载时才更新进度，避免覆盖下一张提示卡。</summary>
        internal void ShowDownload(GameConfirmation request, int percent)
        {
            if (Displays(request))
            {
                _message.text = $"正在下载资源 {percent}%";
            }
        }
    }
}
