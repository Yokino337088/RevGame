using System.Linq;
using DG.Tweening;
using RevGame.Pvp.Agent;
using UnityEngine;
using UnityEngine.UI;
using static RevGame.Pvp.AgentLibraryUI;

namespace RevGame.Pvp
{
    /// <summary>只挂在真实对局 HUD 上，抽屉使用对局外已经授权的模型。</summary>
    public sealed partial class PvpPanel
    {
        // 左侧两张席位卡。
        private RectTransform _blackCard, _whiteCard;
        // 当前模型名跟随分席变化。
        private Text _blackModel, _whiteModel;
        // 卡片内部独立的提示行，避免覆盖模型按钮。
        private Text _blackStatus, _whiteStatus;
        // 仅在本席模型切换后短暂提示。
        private Tween _blackFeedback, _whiteFeedback;
        // 上次显示的实际执行者。
        private string _shownBlack, _shownWhite;
        // 透明关闭热区及位于棋盘右侧的选择器。
        private RectTransform _pickerLayer, _drawer;
        // 入场和退场在同一位置接续。
        private Tween _slide;
        // 点击确认前仅保留候选引用。
        private AgentProfile _choice;
        // 联机不能替对方切换。
        private GoSide _pickerSide;
        // 当前被点亮的候选行。
        private Image _highlight;
        // 确认按钮。
        private Button _applyModel;

        /// <summary>由真实战斗状态驱动，教学、复盘和结算都收起。</summary>
        private void RefreshModelPicker()
        {
            bool available = !IsModalExceptPicker();
            bool online = Service.Mode != PvpConnectionMode.Local;
            RefreshOnlineHud(available && online);
            if (online)
            {
                if (_blackCard != null)
                {
                    Show(_blackCard.gameObject, false);
                    Show(_whiteCard.gameObject, false);
                }
                if (_pickerLayer != null && (!available || !Service.CanChooseModel(_pickerSide)))
                {
                    DismissModels(true);
                }
                return;
            }
            bool black = available && Service.CanChooseModel(GoSide.Black);
            bool white = available && Service.CanChooseModel(GoSide.White);
            if (_blackCard == null && (black || white))
            {
                _blackCard = SeatCard(GoSide.Black, 250, out _blackModel, out _blackStatus);
                _whiteCard = SeatCard(GoSide.White, 46, out _whiteModel, out _whiteStatus);
            }
            if (_blackCard != null)
            {
                Show(_blackCard.gameObject, black);
                Show(_whiteCard.gameObject, white);
                if (black)
                {
                    PaintSeat(GoSide.Black, _blackModel, _blackStatus, ref _shownBlack, ref _blackFeedback);
                }
                if (white)
                {
                    PaintSeat(GoSide.White, _whiteModel, _whiteStatus, ref _shownWhite, ref _whiteFeedback);
                }
            }
            if (_pickerLayer != null && !(_pickerSide == GoSide.Black ? black : white))
            {
                DismissModels(true);
            }
        }

        /// <summary>只在可操作的棋局中接收席位点击。</summary>
        private bool IsModalExceptPicker()
        {
            return _confirmationDialog?.IsOpen == true || (_invite != null && _invite.activeSelf) ||
                (_outcomeBackdrop != null && _outcomeBackdrop.activeSelf) || DefeatVisible || !_battleVisible || _battleTransition;
        }

        /// <summary>按矢量切片原始宽高渲染，标记与文字不拦截点击。</summary>
        private Image Picture(Transform parent, string key, float x, float y)
        {
            var sprite = transform.Find("libraryArt/" + key).GetComponent<Image>().sprite;
            var rect = MenuNode(parent, key, x, y, sprite.rect.width, sprite.rect.height);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>按钮底图复用烘焙资源，命中区域与图片一致。</summary>
        private Button PictureButton(Transform parent, string key, string name, float x, float y, UnityEngine.Events.UnityAction click)
        {
            var image = Picture(parent, key, x, y);
            image.raycastTarget = true;
            image.name = name;
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(click);
            return button;
        }

        /// <summary>棋色、模型和状态各占一行。</summary>
        private RectTransform SeatCard(GoSide side, float y, out Text label, out Text status)
        {
            bool black = side == GoSide.Black;
            var card = Picture(transform, "Seat", -770, y).rectTransform;
            card.name = black ? "changeBlack" : "changeWhite";
            string key = black ? "MatchBlack" : "MatchWhite";
            Picture(card, key, 0, 62);
            var button = PictureButton(card, key + "Button", "choose", 0, -6, () => OpenModels(side));
            label = Label(button.transform, _turn.font, "", 0, 4, 250, 26, true, black ? Ink : Paper);
            status = Label(card, _turn.font, "", 0, -63, 274, 21, true, Green);
            return card;
        }

        /// <summary>当前手提交前不冒充已经换模；新的请求接管后再短暂显示完成提示。</summary>
        private void PaintSeat(GoSide side, Text label, Text status, ref string previous, ref Tween feedback)
        {
            var current = Service.CurrentSeat(side);
            var next = Service.SeatProfile(side);
            Set(label, current.model);
            if (current.id != next.id)
            {
                feedback?.Kill();
                feedback = null;
                status.color = new Color32(153,86,30,255);
                Set(status, "下一手 · " + next.model);
                previous = current.id;
                return;
            }
            bool manual = Service.Mode != PvpConnectionMode.Local && !Service.AgentControlsHumanSeat;
            status.color = Green;
            if (previous != null && previous != current.id && !manual)
            {
                feedback?.Kill();
                Set(status, "已切换");
                feedback = DOVirtual.DelayedCall(1.6f, () => Set(status, "本局使用中")).SetLink(gameObject).SetRecyclable(false);
            }
            else if (manual || feedback == null || !feedback.IsActive())
            {
                Set(status, manual ? "点击托管后启用" : "本局使用中");
            }
            previous = current.id;
        }

        /// <summary>打开抽屉时按服务商分组，列表只渲染授权名称。</summary>
        private void OpenModels(GoSide side)
        {
            if (!Service.CanChooseModel(side) || IsModalOpen)
            {
                return;
            }
            _pickerSide = side;
            _choice = Service.SeatProfile(side);
            _pickerLayer = MenuNode(transform, "matchModelPicker", 0, 0, 0, 0);
            _pickerLayer.anchorMin = Vector2.zero;
            _pickerLayer.anchorMax = Vector2.one;
            var outside = MenuNode(_pickerLayer, "dismiss", 0, 0, 0, 0);
            outside.anchorMin = Vector2.zero;
            outside.anchorMax = Vector2.one;
            outside.gameObject.AddComponent<Image>().color = Color.clear;
            outside.gameObject.AddComponent<AgentDropdownDismiss>().Dismiss = () => DismissModels(false);
            _drawer = Picture(_pickerLayer, "MatchDrawer", 1260, -16).rectTransform;
            _drawer.name = "drawer";
            _drawer.GetComponent<Image>().raycastTarget = true;
            _drawer.gameObject.AddComponent<CanvasGroup>();
            var font = _turn.font;
            Label(_drawer, font, side == GoSide.Black ? "●  切换黑方模型" : "○  切换白方模型", -42, 354, 305, 32);
            var close = MenuNode(_drawer, "close", 168, 360, 85, 85);
            close.gameObject.AddComponent<Image>().color = Color.clear;
            close.gameObject.AddComponent<Button>().onClick.AddListener(() => DismissModels(false));
            // 优先展示当前服务商，打开时即使模型很多也能看见正在使用的配置。
            var groups = Service.AgentSettings.Profiles.GroupBy(p => p.GroupId)
                .OrderByDescending(group => group.Key == _choice.GroupId).ToList();
            var content = ListArea(_drawer, 0, 0, 390, 608, groups.Count * 76 + Service.AgentSettings.Profiles.Count * 83);
            float top = 0;
            foreach (var group in groups)
            {
                var provider = group.First();
                string key = provider.Kind == "DeepSeek" ? "whale" : provider.Local ? "home" :
                    provider.Kind == "Claude" ? "sun" : provider.Kind == "OpenAI" ? "flower" : "bridge";
                Picture(content, key, -155, Row(content, top + 38)).transform.localScale = Vector3.one * .43f;
                Label(content, font, provider.Title, 28, Row(content, top + 38), 280, 25, false, Green);
                top += 76;
                foreach (var item in group.OrderByDescending(profile => profile.id == _choice.id))
                {
                    bool current = item.id == Service.CurrentSeat(side).id;
                    // 观战席位持有凭据副本，必须按稳定标识匹配模型库行。
                    bool selected = item.id == _choice.id;
                    var row = Picture(content, selected ? "MatchActive" : "MatchRow", 0, Row(content, top + 38));
                    row.name = "option" + top;
                    row.raycastTarget = true;
                    string name = item.model + (item.id == Service.AgentSettings.Active.id ? " · 默认" : "");
                    Label(row.transform, font, name, -42, 0, 252, 23);
                    if (current)
                    {
                        Label(row.transform, font, "使用中", 133, 0, 85, 21, true, new Color32(153,86,30,255));
                    }
                    var tick = Picture(row.transform, "MatchTick", 143, 0);
                    tick.gameObject.SetActive(!current && selected);
                    if (selected)
                    {
                        _highlight = row;
                    }
                    row.gameObject.AddComponent<Button>().onClick.AddListener(() =>
                    {
                        _highlight.sprite = transform.Find("libraryArt/MatchRow").GetComponent<Image>().sprite;
                        _highlight.transform.Find("MatchTick").gameObject.SetActive(false);
                        _highlight = row;
                        row.sprite = transform.Find("libraryArt/MatchActive").GetComponent<Image>().sprite;
                        tick.gameObject.SetActive(!current);
                        _choice = item;
                        _applyModel.interactable = item.id != Service.SeatProfile(side).id;
                    });
                    top += 83;
                }
            }
            string caption = side == GoSide.Black ? "黑方下一手生效" : "白方下一手生效";
            if (Service.Mode != PvpConnectionMode.Local && !Service.AgentControlsHumanSeat)
            {
                caption = "选择后点击托管生效";
            }
            _applyModel = PictureButton(_drawer, "MatchApply", "apply", 0, -362, ApplyModel);
            Label(_applyModel.transform, font, "仅本局切换 · " + caption, 0, 4, 340, 24, true, Paper);
            _applyModel.interactable = false;
            // 联机抽屉从安全区右侧滑入，给上方的模型按钮和下方的辅助开关留空。
            bool online = Service.Mode != PvpConnectionMode.Local;
            if (online)
            {
                _drawer.localScale = Vector3.one * .76f;
                _drawer.anchoredPosition = new Vector2(_onlineRight + 300, -56);
                _bubble.transform.localScale = Vector3.zero;
            }
            _slide = _drawer.DOAnchorPosX(online ? _onlineRight - 183 : 695, .22f).SetEase(Ease.OutCubic).SetUpdate(true).SetLink(gameObject);
        }

        /// <summary>提交前再次检查所属棋色；飞行中的请求和已亮格的位置保持原决定。</summary>
        private void ApplyModel()
        {
            if (Service.ChooseModel(_pickerSide, _choice.id))
            {
                RefreshModelPicker();
            }
            DismissModels(false);
        }

        /// <summary>关闭前拦截点击，切页时立即销毁且不再引用旧棋局。</summary>
        private void DismissModels(bool immediate)
        {
            _slide?.Kill();
            _slide = null;
            if (_pickerLayer == null)
            {
                return;
            }
            if (immediate)
            {
                _bubble.transform.localScale = Vector3.one;
                _pickerLayer.gameObject.SetActive(false);
                Destroy(_pickerLayer.gameObject);
                _pickerLayer = null;
                _choice = null;
                return;
            }
            _drawer.GetComponent<CanvasGroup>().interactable = false;
            _slide = _drawer.DOAnchorPosX(Mathf.Max(1260, _onlineRight + 300), .16f).SetEase(Ease.InCubic).SetUpdate(true)
                .SetLink(gameObject).OnComplete(() =>
                {
                    _slide = null;
                    DismissModels(true);
                });
        }
    }
}
