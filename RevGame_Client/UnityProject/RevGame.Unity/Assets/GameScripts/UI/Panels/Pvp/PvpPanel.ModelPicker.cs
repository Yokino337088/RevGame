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
        // 透明关闭热区及位于棋盘右侧的选择器。
        private RectTransform _pickerLayer, _drawer;
        // 入场和退场在同一位置接续。
        private Tween _slide;
        // 点击确认前仅保留候选引用。
        private AgentProfile _choice;
        // 联机不能替对方切换。
        private GoSide _pickerSide;
        // 当前被点亮的候选行。
        private AgentLibraryArt _highlight;
        // 确认按钮。
        private Button _applyModel;

        /// <summary>由真实战斗状态驱动，教学、复盘和结算都收起。</summary>
        private void RefreshModelPicker()
        {
            bool available = !IsModalExceptPicker();
            bool black = available && Service.CanChooseModel(GoSide.Black);
            bool white = available && Service.CanChooseModel(GoSide.White);
            if (_blackCard == null && (black || white))
            {
                _blackCard = SeatCard(GoSide.Black, 274, out _blackModel);
                _whiteCard = SeatCard(GoSide.White, 88, out _whiteModel);
            }
            if (_blackCard != null)
            {
                Show(_blackCard.gameObject, black);
                Show(_whiteCard.gameObject, white);
                if (black)
                {
                    Set(_blackModel, Service.SeatProfile(GoSide.Black).model);
                }
                if (white)
                {
                    Set(_whiteModel, Service.SeatProfile(GoSide.White).model);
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

        /// <summary>沿用牌面安全区左侧，给暂停与退出留出位置。</summary>
        private RectTransform SeatCard(GoSide side, float y, out Text label)
        {
            bool black = side == GoSide.Black;
            var card = MenuNode(transform, black ? "changeBlack" : "changeWhite", -753, y, 324, 150);
            Plate(card, Paper, Gold);
            Label(card, _turn.font, black ? "黑方 · 对战模型" : "白方 · 对战模型", 0, 41, 290, 24, true, Green);
            var button = ActionButton(card, _turn.font, "choose", "选择模型", 0, -23, 298, 73, () => OpenModels(side), !black);
            label = button.GetComponentInChildren<Text>();
            return card;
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
            _drawer = MenuNode(_pickerLayer, "drawer", 1260, -15, 531, 830);
            _drawer.gameObject.AddComponent<CanvasGroup>();
            Plate(_drawer, Paper, Green, 32);
            var font = _turn.font;
            Label(_drawer, font, side == GoSide.Black ? "切换黑方模型" : "切换白方模型", -43, 348, 350, 35);
            ActionButton(_drawer, font, "close", "×", 200, 348, 65, 65, () => DismissModels(false));
            // 优先展示当前服务商，打开时即使模型很多也能看见正在使用的配置。
            var groups = Service.AgentSettings.Profiles.GroupBy(p => p.GroupId)
                .OrderByDescending(group => group.Key == _choice.GroupId).ToList();
            var content = ListArea(_drawer, 0, 4, 485, 593, groups.Count * 76 + Service.AgentSettings.Profiles.Count * 83);
            float top = 0;
            foreach (var group in groups)
            {
                var provider = group.First();
                Badge(content, provider.Kind, -208, Row(content, top + 38), 60);
                Label(content, font, provider.Title, 28, Row(content, top + 38), 392, 25, false, Green);
                top += 76;
                foreach (var item in group.OrderByDescending(profile => profile.id == _choice.id))
                {
                    var button = ActionButton(content, font, "option" + top, "", 0, Row(content, top + 38), 465, 69, null);
                    Label(button.transform, font, item.model, -45, 0, 330, 26);
                    var background = (AgentLibraryArt)button.targetGraphic;
                    if (_choice.id == item.id)
                    {
                        _highlight = background;
                        background.color = Mint;
                        Label(button.transform, font, "使用中", 171, 0, 98, 22, true, Green);
                    }
                    button.onClick.AddListener(() =>
                    {
                        _highlight.color = Paper;
                        _highlight = background;
                        background.color = Mint;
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
            _applyModel = ActionButton(_drawer, font, "apply", caption, 0, -350, 460, 80, ApplyModel, true);
            _applyModel.interactable = false;
            _slide = _drawer.DOAnchorPosX(673, .22f).SetEase(Ease.OutCubic).SetUpdate(true).SetLink(gameObject);
        }

        /// <summary>提交前再次检查所属棋色；飞行中的请求和已亮格的位置保持原决定。</summary>
        private void ApplyModel()
        {
            if (Service.ChooseModel(_pickerSide, _choice.id))
            {
                _toast.transform.SetAsLastSibling();
                PopToast(Service.Mode != PvpConnectionMode.Local && !Service.AgentControlsHumanSeat
                    ? "已选择，点击托管后生效" : "下次请求使用 " + _choice.model);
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
                _pickerLayer.gameObject.SetActive(false);
                Destroy(_pickerLayer.gameObject);
                _pickerLayer = null;
                _choice = null;
                return;
            }
            _drawer.GetComponent<CanvasGroup>().interactable = false;
            _slide = _drawer.DOAnchorPosX(1260, .16f).SetEase(Ease.InCubic).SetUpdate(true)
                .SetLink(gameObject).OnComplete(() =>
                {
                    _slide = null;
                    DismissModels(true);
                });
        }
    }
}
