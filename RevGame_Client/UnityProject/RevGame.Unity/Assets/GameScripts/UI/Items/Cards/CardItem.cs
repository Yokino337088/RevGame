// ============================================================
// CardItem.cs —— 手牌栏中的一个按钮，只负责显示牌和转发点击。
// 六个固定槽位复用预制体，刷新时换内容，避免每次选牌都创建/销毁按钮。
// ============================================================
using System;
using DG.Tweening;
using RevGame.Battle;
using RevGame.Core;
using RevGame.Data;
using RevGame.View;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>复用准备阶段的真实手牌槽，显示当前牌、操作许可和动画。</summary>
    public sealed class CardItem : MonoBehaviour, IPointerDownHandler, IPointerClickHandler
    {
        /// <summary>保存按钮，供本模块读取。</summary>
        [SerializeField]
        private Button button;
        /// <summary>负责绘制背景的图像控件。</summary>
        [SerializeField]
        private Image background;
        /// <summary>负责绘制立绘的图像控件。</summary>
        [SerializeField]
        private Image portrait;
        /// <summary>负责显示标题的文字控件。</summary>
        [SerializeField]
        private Text title;
        /// <summary>负责显示统计的文字控件。</summary>
        [SerializeField]
        private Text stats;
        /// <summary>保存常规精灵图，供本模块读取。</summary>
        [SerializeField]
        private Sprite normalSprite;
        /// <summary>保存已选精灵图，供本模块读取。</summary>
        [SerializeField]
        private Sprite selectedSprite;
        /// <summary>保存插画配置，供本模块读取。</summary>
        [SerializeField]
        private PieceArtConfig artConfig;
        // 每个常驻槽位只持有自己的翻牌序列。禁止 KillAll，否则会把其他卡和战斗飘字一起停掉。
        private Tween _flip;
        // 点击与刷新分别持有句柄；开始翻牌前先停止点击反馈，避免两个动画同时修改同一张牌的姿态。
        private Tween _press;
        /// <summary>由准备面板首次绑定，回收和换牌前复位当前鼠标透视。</summary>
        private CardFoilInteraction _foil;
        // 数据已在服务里更新，但正面需等转到 90 度才换；期间普通刷新只更新这份待显示内容。
        private HandCard _pendingCard;
        /// <summary>保存待处理选择态，供本模块读取。</summary>
        private int _pendingSelection;
        /// <summary>当前槽位的业务选择许可，重置回合时恢复。翻牌期间仍需等待动画结束。</summary>
        private bool _selectionAllowed = true;
        /// <summary>拒绝触摸的反馈入口，由准备面板持有；普通手牌和回合重置时为空。</summary>
        private Action<int> _rejectedClick;
        /// <summary>本次触摸按下时是否受限。有效点击推进教学后，不能把同一次点击重新判为拒绝。</summary>
        private bool _pressedWhileBlocked;
        /// <summary>保存上次布局尺寸，供本模块读取。</summary>
        private Vector2 _lastLayoutSize;
        /// <summary>卡牌默认保留预制体内的肖像和文字布局，不因运行时槽位尺寸变化偷偷重排。</summary>
        [Tooltip("旧版内部重排（默认关闭）。通常应直接在预制体里设置锚点和文字布局。")]
        [SerializeField] private bool useLegacyLayout;
        /// <summary>标记是否翻动中。</summary>
        public bool IsFlipping
        {
            get
            {
                return _flip != null && _flip.IsActive();
            }
        }
        /// <summary>在真实远征手牌槽中装配共享流光。相同 CardItem 在其它宿主中的行为不变。</summary>
        internal void BindFoil()
        {
            _foil = CardFoilInteraction.Attach(button, background, portrait);
        }
        /// <summary>读取当前手牌标识，由所属对象在状态变化时更新。</summary>
        public int CardId
        {
            get; private set;
        }
        /// <summary>空槽位隐藏；选中框只比较唯一编号，不比较同名牌。</summary>
        public void Show(HandCard card, int selectedId)
        {
            if (IsFlipping)
            {
                _pendingCard = card;
                _pendingSelection = selectedId;
                return;
            }
            RenderCard(card, selectedId);
        }
        /// <summary>同步牌面。只在卡牌身份变化时写入数值与具体兵种定位。</summary>
        private void RenderCard(HandCard card, int selectedId)
        {
            gameObject.SetActive(card != null);

            if (card == null)
            {
                CardId = 0;
                return;
            }
            PieceDef def = PieceCatalog.Get(card.Kind, card.Star);
            if (CardId != card.Id)
            {
                CardId = card.Id;
                title.text = def.DisplayName;
                // 在原来的两行空间内并列保留数值，第二行解释这张牌的用处。
                stats.text = "生命 " + def.MaxHp + " · 攻击 " + def.Attack + "\n" + RoleText(def.Kind);
            }
            background.sprite = selectedId == card.Id ? selectedSprite : normalSprite;
            var art = artConfig.Find(card.Kind, card.Star, GameSide.Player);
            portrait.sprite = art != null && art.idleFrames.Length > 0 ? art.idleFrames[0] : null;
            portrait.enabled = portrait.sprite != null;
        }

        /// <summary>用一行描述各兵种在盘面上的用途，区分同职业里的输出和承伤。</summary>
        private static string RoleText(PieceKind kind)
        {
            return kind switch
            {
                PieceKind.Swordman => "近战守位",
                PieceKind.Shield => "前排承伤",
                PieceKind.HeavySword => "近战重击",
                PieceKind.Archer => "远程输出",
                PieceKind.Crossbow => "直线穿透",
                PieceKind.MageWater => "连锁输出",
                PieceKind.MageFire => "群体爆发",
                PieceKind.Priest => "续航支援",
                PieceKind.Assassin => "收割残血",
                _ => string.Empty
            };
        }
        /// <summary>先保留旧正面，转到侧面时才换数据，再回弹到正面；动画只影响显示。</summary>
        public void FlipTo(HandCard card, int selectedId, float delay, Action completed)
        {
            StopFlip();

            if (card == null)
            {
                RenderCard(null, 0);
                return;
            }
            _pendingCard = card;
            _pendingSelection = selectedId;
            _foil?.SnapRest();
            button.interactable = false;
            float angle = 0f;
            Sequence sequence = DOTween.Sequence().SetUpdate(true);
            sequence.AppendInterval(delay);
            sequence.Append(DOTween.To(() => angle, value =>
            {
                angle = value;
                transform.localRotation = Quaternion.Euler(0f, value, 0f);
            }, 90f, 0.18f).SetEase(Ease.InQuad));
            sequence.AppendCallback(() =>
            {
                RenderCard(_pendingCard, _pendingSelection);
                angle = -90f;
                transform.localRotation = Quaternion.Euler(0f, angle, 0f);
            });
            sequence.Append(DOTween.To(() => angle, value =>
            {
                angle = value;
                transform.localRotation = Quaternion.Euler(0f, value, 0f);
            }, 0f, 0.32f).SetEase(Ease.OutBack));
            sequence.Join(DOTween.To(() => transform.localScale, value => transform.localScale = value, Vector3.one * 1.08f, 0.15f));
            sequence.Append(DOTween.To(() => transform.localScale, value => transform.localScale = value, Vector3.one, 0.12f));
            _flip = sequence.OnComplete(() =>
            {
                _flip = null;
                _pendingCard = null;
                button.interactable = _selectionAllowed;
                completed?.Invoke();
            });
        }
        /// <summary>停止旧翻牌并恢复正面。按钮回到当前业务许可，避免停动画时解开教学门禁。</summary>
        private void StopFlip()
        {
            StopPress();
            // 关闭准备面板也会走这里：不执行旧完成回调，恢复姿态，下一回合不会从半张牌开始。
            Tween previous = _flip;
            _flip = null;
            previous?.Kill(false);
            transform.localRotation = Quaternion.identity;
            transform.localScale = Vector3.one;
            button.interactable = _selectionAllowed;
            _pendingCard = null;
        }
        /// <summary>组件停用时撤销本次启用留下的状态。</summary>
        private void OnDisable()
        {
            StopFlip();
        }
        /// <summary>收到矩形变换 Dimensions 变化后把操作转交 LayoutContents，由它统一推进本模块。</summary>
        private void OnRectTransformDimensionsChange()
        {
            LayoutContents();
        }
        /// <summary>组件启用时恢复本次可见期间需要的处理。</summary>
        private void OnEnable()
        {
            LayoutContents();
        }
        /// <summary>牌内的肖像和文字一起适配槽位，不能只缩小底板而让固定宽度的文字伸到相邻牌上。</summary>
        private void LayoutContents()
        {
            RectTransform rect = transform as RectTransform;

            if (!useLegacyLayout || rect == null || title == null || stats == null || portrait == null)
            {
                return;
            }
            Vector2 size = rect.rect.size;

            if (size == _lastLayoutSize || size.x < 1f || size.y < 1f)
            {
                return;
            }
            _lastLayoutSize = size;

            // 设计分辨率的卡牌内部布局已经保存到 CardItem.prefab，保留美术在预制体中调整的结果。
            if (Mathf.Abs(size.x - 162.93528f) < 0.01f && Mathf.Abs(size.y - 217.24704f) < 0.01f)
            {
                return;
            }
            SetContentRect(portrait.rectTransform, new Vector2(0f, size.y * 0.18f), Vector2.one * Mathf.Min(size.x * 0.70f, size.y * 0.48f));
            SetContentRect(title.rectTransform, new Vector2(0f, -size.y * 0.16f), new Vector2(size.x * 0.94f, size.y * 0.18f));
            // 两行属性独占底部区域；先预留实际高度，再让 BestFit 在小范围内缩放，不能让粗体越出卡底。
            SetContentRect(stats.rectTransform, new Vector2(0f, -size.y * 0.365f), new Vector2(size.x * 0.94f, size.y * 0.23f));
            title.resizeTextForBestFit = stats.resizeTextForBestFit = true;
            title.resizeTextMinSize = stats.resizeTextMinSize = 14;
            title.resizeTextMaxSize = 24;
            stats.resizeTextMaxSize = 20;
        }
        /// <summary>设置内容矩形。</summary>
        private static void SetContentRect(RectTransform rect, Vector2 center, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = Vector2.one * 0.5f;
            rect.anchoredPosition = center;
            rect.sizeDelta = size;
        }
        /// <summary>回合交接主动复位；即使旧翻牌被暂停，也不允许旧内容覆盖新回合。</summary>
        public void ResetForRound()
        {
            _selectionAllowed = true;
            _rejectedClick = null;
            _pressedWhileBlocked = false;
            _foil?.SnapRest();
            StopFlip();
            CardId = 0;
        }

        /// <summary>将准备面板提供的操作许可同步到真实按钮；禁用槽位保留轻触提示。</summary>
        internal void SetSelectionAllowed(bool allowed, Action<int> rejectedClick)
        {
            _selectionAllowed = allowed;
            _rejectedClick = rejectedClick;
            button.interactable = allowed && !IsFlipping;
            if (!allowed)
            {
                _foil?.SnapRest();
            }
        }

        /// <summary>记录按下时的许可，即使按钮先处理抬手并换了教学步骤，也能识别本次点击。</summary>
        void IPointerDownHandler.OnPointerDown(PointerEventData eventData)
        {
            _pressedWhileBlocked = eventData.button == PointerEventData.InputButton.Left && !_selectionAllowed && !IsFlipping;
        }

        /// <summary>禁用牌的点击仅转发提示，有效牌继续由 PreparePanel 的正式按钮事件处理。</summary>
        void IPointerClickHandler.OnPointerClick(PointerEventData eventData)
        {
            bool rejected = _pressedWhileBlocked;
            _pressedWhileBlocked = false;
            if (rejected && !_selectionAllowed && CardId != 0 && !IsFlipping)
            {
                _rejectedClick?.Invoke(CardId);
            }
        }
        /// <summary>点击由 PreparePanel 的反射标注接收；卡片只保留表现动画，不自行注册控件事件。</summary>
        public void PlayClickFeedback()
        {
            if (CardId != 0)
            {
                PlayPressFeedback();
            }
        }

        /// <summary>点击时先轻微压下，再左右衰减摆动；不改落子规则或手牌数据，连点也只保留最后一次反馈。</summary>
        private void PlayPressFeedback()
        {
            if (IsFlipping)
            {
                return;
            }
            StopPress();
            float progress = 0f;
            _press = DOTween.To(() => progress, value =>
            {
                progress = value;
                // 正弦负责左右摆，(1-progress)让幅度自然收敛；首尾角度都为零，不积累旋转误差。
                float swing = Mathf.Sin(value * Mathf.PI * 6f) * (1f - value);
                transform.localRotation = Quaternion.Euler(0f, swing * 5f, swing * 6f);
                transform.localScale = Vector3.one * (1f - Mathf.Sin(value * Mathf.PI) * 0.045f);
            }, 1f, 0.42f).SetUpdate(true).SetEase(Ease.Linear).OnComplete(() =>
            {
                _press = null;
                transform.localRotation = Quaternion.identity;
                transform.localScale = Vector3.one;
            });
        }
        /// <summary>关闭、切回合和刷新都取消旧抖动；Kill(false)不会执行旧的完成回调。</summary>
        private void StopPress()
        {
            Tween previous = _press;
            _press = null;
            previous?.Kill(false);
            transform.localRotation = Quaternion.identity;
            transform.localScale = Vector3.one;
        }
        /// <summary>归还当前本模块。</summary>
        public void Release()
        {
            StopFlip();
        }
    }
}
