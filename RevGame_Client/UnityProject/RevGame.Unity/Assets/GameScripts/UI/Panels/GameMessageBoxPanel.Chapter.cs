using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>只描述选关确认的显示内容。读取、重开与写档时机仍由 GameFlow 决定。</summary>
    internal readonly struct ChapterEntryPrompt
    {
        /// <summary>根据本次读取结果提示玩家下一步会从哪里开始。</summary>
        internal readonly string Title;
        /// <summary>保存状态及覆盖时机，保留业务所需的换行。</summary>
        internal readonly string Message;
        /// <summary>优先操作总是读取可用存档，只有没有续档时才直接开局。</summary>
        internal readonly string Confirm;
        /// <summary>续档时左侧为重新开始，关闭窗口另走撤销入口。</summary>
        internal readonly string Cancel;
        /// <summary>卡片尺寸和按钮位置以项目安全设计框为准。</summary>
        internal readonly GameMessageBoxLayout Layout;

        /// <summary>有可用备份时以实际恢复的回合为准，不把主档损坏误报成无法继续。</summary>
        internal ChapterEntryPrompt(int chapter, int round, bool damaged)
        {
            bool resume = round > 0;
            Title = resume ? $"继续第 {round} 回合？" : damaged ? "存档无法读取" : "准备好出发了吗？";
            Message = resume ? "读取存档将回到本回合的备战阶段。\n若重新开始，第 1 回合就绪后会替换原存档。"
                : damaged ? "可以从第 1 回合重新挑战，或取消并返回选关。" : "本章暂无存档，将从第 1 回合开始。";
            Confirm = resume ? "读取存档" : "开始挑战";
            Cancel = resume ? "重新开始" : "取消";
            Layout = new GameMessageBoxLayout(panelSize: new Vector2(880, 548),
                confirmPosition: new Vector2(174, -182), cancelPosition: new Vector2(-174, -182),
                titleArea: new Rect(.05f, .415f, .9f, .125f), entryChapter: chapter);
        }
    }

    /// <summary>共用弹窗中按需装配的选章外观。关窗时解除借用的图像并恢复原按钮和文字。</summary>
    public sealed partial class GameMessageBoxPanel
    {
        /// <summary>只在首次打开时设置安全焦点，刷新正文不会打断键盘选择。</summary>
        private bool _focusChapter;
        /// <summary>本实例首次展示选章请求时才创建的装饰背景。</summary>
        private RectTransform _chapterSurface;
        /// <summary>临时借用当前选关页已持有的章节原图，不持有额外资源租约。</summary>
        private Image _chapterScene;
        /// <summary>横幅使用点击卡片对应的实际标题。</summary>
        private Text _chapterName;
        /// <summary>关闭只撤销当前票据，续玩时不能触发重新开始。</summary>
        private Button _chapterClose;
        /// <summary>确认按钮上的青玉底色。</summary>
        private SettingsInk _chapterConfirm;
        /// <summary>次选按钮上的暖白底色。</summary>
        private SettingsInk _chapterCancel;
        /// <summary>保留原卡片正文锚点，普通消息和退出提示重新使用。</summary>
        private Rect _messageArea;
        /// <summary>记住原标题、正文和主操作字色，离开选章请求时恢复。</summary>
        private Color _titleInk, _bodyInk, _confirmInk;
        /// <summary>普通提示的正文字号上限。</summary>
        private int _bodyMax;
        /// <summary>记录两枚原按钮各自的底色，复用时逐一恢复。</summary>
        private Color _confirmBase, _cancelBase;
        /// <summary>保留原遮罩亮度，不改变后续提示。</summary>
        private Color _veilColor;

        /// <summary>在指定的父节点下创建居中图层。坐标使用设计像素，默认不接管原按钮的射线。</summary>
        private static T EntryLayer<T>(Transform parent, string name, Vector2 at, Vector2 size) where T : Graphic
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchoredPosition = at;
            rect.sizeDelta = size;
            var layer = rect.gameObject.AddComponent<T>();
            layer.raycastTarget = false;
            return layer;
        }

        /// <summary>创建独立背景、章节横幅和关闭按钮。沿用共用面板现有的两个业务按钮和事件。</summary>
        private void BuildChapterSurface()
        {
            _chapterSurface = new GameObject("ChapterSurface", typeof(RectTransform)).GetComponent<RectTransform>();
            _chapterSurface.SetParent(_card, false);
            _chapterSurface.SetAsFirstSibling();
            GameMobileLayout.StretchToParent(_chapterSurface);

            // 只裁切横幅的上下两侧，图片始终等比。文字与关闭按钮在裁切区域之外各自绘制。
            var window = new GameObject("ChapterWindow", typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
            window.SetParent(_chapterSurface, false);
            window.sizeDelta = new Vector2(856, 188);
            window.anchoredPosition = new Vector2(0, 168);
            _chapterScene = EntryLayer<Image>(window, "ChapterPicture", Vector2.zero, window.sizeDelta);
            var frame = EntryLayer<SettingsInk>(_chapterSurface, "JadeFrame", Vector2.zero, _card.sizeDelta);
            frame.ConfigureEntryFrame(window);
            // 原卡片底图隐藏时由新底板挡住面板内空白处的点击。
            frame.raycastTarget = true;
            _chapterName = EntryLayer<Text>(_chapterSurface, "ChapterName", new Vector2(0, 171), new Vector2(668, 86));
            _chapterName.font = _title.font;
            _chapterName.alignment = TextAnchor.MiddleCenter;
            _chapterName.fontSize = _chapterName.resizeTextMaxSize = 50;
            _chapterName.resizeTextMinSize = 30;
            _chapterName.resizeTextForBestFit = true;
            _chapterName.supportRichText = false;
            _chapterName.color = new Color32(255, 252, 231, 255);
            var shadow = _chapterName.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color32(9, 53, 47, 210);
            shadow.effectDistance = new Vector2(0, -3);

            var cross = EntryLayer<SettingsInk>(_chapterSurface, "closeChapter", new Vector2(380, 217), new Vector2(70, 70));
            cross.Configure(SettingsInk.Style.Close);
            cross.raycastTarget = true;
            _chapterClose = cross.gameObject.AddComponent<Button>();
            _chapterClose.targetGraphic = cross;
            _chapterClose.onClick.AddListener(DismissChapter);
        }

        /// <summary>静态图层保存在通用预制体中。初始化一次，保留旧包回退和默认文本参数。</summary>
        private void BindDialogArt()
        {
            RectTransform message = _message.rectTransform;
            _messageArea = Rect.MinMaxRect(message.anchorMin.x, message.anchorMin.y, message.anchorMax.x, message.anchorMax.y);
            _titleInk = _title.color;
            _bodyInk = _message.color;
            _bodyMax = _message.resizeTextMaxSize;
            _confirmInk = _confirmLabel.color;
            _confirmBase = _confirm.image.color;
            _cancelBase = _cancel.image.color;
            _veilColor = transform.Find("veil").GetComponent<Image>().color;
            _dialogArt = SettingsInk.Face(_card, "DialogInk", SettingsInk.Style.Dialog);
            _chapterConfirm = SettingsInk.Face(_confirm.transform, "EntryButton", SettingsInk.Style.Choice, true);
            _chapterCancel = SettingsInk.Face(_cancel.transform, "EntryButton", SettingsInk.Style.Choice);
        }

        /// <summary>通用卡片与退出专用的山景装饰，选关使用独立的横幅卡片。</summary>
        private SettingsInk _dialogArt;

        /// <summary>退出时强调左侧留下按钮，确认退出仍在右侧，保持既有焦点与回调。</summary>
        private void ShowDialogArt(bool quit, bool twoButtons)
        {
            _card.GetComponent<Image>().color = Color.clear;
            _dialogArt.gameObject.SetActive(true);
            _dialogArt.Configure(SettingsInk.Style.Dialog, quit);
            _dialogArt.raycastTarget = true;
            _chapterConfirm.Configure(SettingsInk.Style.Choice, !quit);
            _chapterCancel.Configure(SettingsInk.Style.Choice, quit || !twoButtons);
            SetEntryButton(_confirm, _chapterConfirm, true, _confirmBase);
            SetEntryButton(_cancel, _chapterCancel, true, _cancelBase);
            _title.color = new Color32(22, 68, 61, 255);
            _confirmLabel.color = quit ? _title.color : Color.white;
            _cancelLabel.color = quit || !twoButtons ? Color.white : _title.color;
            if (quit)
            {
                transform.Find("veil").GetComponent<Image>().color = new Color32(6, 32, 30, 170);
                SetArea(_message.rectTransform, new Rect(.37f, .375f, .62f, .13f));
                _message.resizeTextMaxSize = 29;
                _message.color = new Color32(63, 94, 82, 255);
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>开发态只向真实指针入口开放当前选章弹窗，不让同名请求选中其他业务窗口。</summary>
        internal bool ShowingChapterEntry => IsOpened && Data != null && Data.Layout.EntryChapter > 0 &&
            _chapterSurface != null && _chapterSurface.gameObject.activeInHierarchy;
#endif

        /// <summary>只取当前数据，避免回池后仍然操作上一次请求。</summary>
        private void DismissChapter()
        {
            if (Data != null && Data.Layout.EntryChapter > 0)
            {
                Data.Dismiss();
            }
        }

        /// <summary>入场前切换样式。只借用选关页仍在展示的图像，缺图时显示纯青色横幅。</summary>
        private void PresentChapter(LevelSelectPanel levels, int chapter)
        {
            if (_chapterSurface == null)
            {
                BuildChapterSurface();
            }
            _dialogArt.gameObject.SetActive(false);
            _chapterConfirm.Configure(SettingsInk.Style.Choice, true);
            _chapterCancel.Configure(SettingsInk.Style.Choice);
            _cancelLabel.color = _titleInk;
            _chapterSurface.gameObject.SetActive(true);
            _card.GetComponent<Image>().enabled = false;
            transform.Find("veil").GetComponent<Image>().color = new Color32(7, 34, 32, 164);
            SetArea(_message.rectTransform, new Rect(.045f, .275f, .91f, .16f));
            _title.color = new Color32(22, 68, 61, 255);
            _message.color = new Color32(66, 89, 79, 255);
            _message.resizeTextMaxSize = 28;
            _confirmLabel.color = new Color32(255, 252, 230, 255);
            SetEntryButton(_confirm, _chapterConfirm, true, _confirmBase);
            SetEntryButton(_cancel, _chapterCancel, true, _cancelBase);
            var info = levels != null ? levels.ChapterHeading(chapter) : default;
            _chapterName.text = info.title ?? $"第 {chapter} 章";
            Sprite image = info.picture;
            _chapterScene.sprite = image;
            _chapterScene.color = image != null ? Color.white : new Color32(33, 112, 93, 255);
            Vector2 size = ((RectTransform)_chapterScene.transform.parent).sizeDelta;
            if (image != null)
            {
                Vector2 original = image.rect.size;
                size = original * Mathf.Max(size.x / original.x, size.y / original.y);
            }
            _chapterScene.rectTransform.sizeDelta = size;

            // 方向键向上可关闭，向下回到主操作。不会以“重新开始”作为默认焦点。
            var nav = _confirm.navigation;
            nav.selectOnUp = _chapterClose;
            _confirm.navigation = nav;
            nav = _cancel.navigation;
            nav.selectOnUp = _chapterClose;
            _cancel.navigation = nav;
            _chapterClose.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnDown = _confirm };
            if (_focusChapter)
            {
                _focusChapter = false;
                _events.SetSelectedGameObject(_chapterClose.gameObject);
            }
        }

        /// <summary>借用共用按钮时保留原 Image 的点击区域，颜色反馈只发送到当前可见图层。</summary>
        private static void SetEntryButton(Button button, SettingsInk ink, bool active, Color original)
        {
            Image image = button.GetComponent<Image>();
            // 点击还在缩放时就可能完成关窗，归还目标前先清除矢量层的瞬时状态。
            if (!active)
            {
                ink.rectTransform.localScale = Vector3.one;
                ink.CrossFadeColor(Color.white, 0f, true, true);
            }
            ink.gameObject.SetActive(active);
            ink.raycastTarget = false;
            image.color = active ? Color.clear : original;
            image.canvasRenderer.cullTransparentMesh = true;
            button.targetGraphic = active ? (Graphic)ink : image;
        }

        /// <summary>面板关闭或换成其他请求时清除图集引用，并把共用面板恢复到预制体的外观。</summary>
        private void ClearChapter()
        {
            if (_dialogArt == null)
            {
                return;
            }
            if (_chapterSurface != null)
            {
                _chapterScene.sprite = null;
                _chapterSurface.gameObject.SetActive(false);
            }
            var cardImage = _card.GetComponent<Image>();
            cardImage.enabled = true;
            cardImage.overrideSprite = null;
            cardImage.type = _originalCardType;
            transform.Find("veil").GetComponent<Image>().color = _veilColor;
            _title.color = _titleInk;
            _message.color = _bodyInk;
            _message.resizeTextMaxSize = _bodyMax;
            _confirmLabel.color = _confirmInk;
            SetArea(_message.rectTransform, _messageArea);
            SetEntryButton(_confirm, _chapterConfirm, false, _confirmBase);
            SetEntryButton(_cancel, _chapterCancel, false, _cancelBase);
        }
    }
}
