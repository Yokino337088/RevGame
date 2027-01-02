using System;
using DG.Tweening;
using RevGame.Core;
using RevGame.Data;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>远征章末星箔奖励。背景跨出安全框，卡包和按钮共同留在 1920×1080 设计框内。</summary>
    public sealed partial class RewardPanel
    {
        /// <summary>含湖面、树冠和棋盘的整幅星瀑棋台。</summary>
        [SerializeField] private Texture2D rewardVista;
        /// <summary>三列两行的包装，文字和图标独立于底图。</summary>
        [SerializeField] private Texture2D rewardWrap;
        /// <summary>通关与领取标题、说明、对勾、投影和闪光共用一张图。</summary>
        [SerializeField] private Texture2D rewardTrim;
        /// <summary>图标合图由此材质持有，运行时每个袋子持有自己的参数副本。</summary>
        [SerializeField] private Material rewardFoil;
        /// <summary>三只固定槽位内的交互组件，旧版资源没有新图时为空。</summary>
        private RewardFoilBag[] _bags;
        /// <summary>加成数值独立于标签排版，保留配置里的百分号与气数单位。</summary>
        private readonly Text[] _values = new Text[3];
        /// <summary>淡出只作用于已结束的奖励演出，避免遮挡下一章。</summary>
        private CanvasGroup _curtain;
        /// <summary>领取前后切换的双行标题。</summary>
        private RawImage _caption;
        /// <summary>底部操作说明，开袋时隐去。</summary>
        private RawImage _hint;
        /// <summary>成功后才显示的对勾。</summary>
        private RawImage _stamp;
        /// <summary>领奖时压暗背景，始终在袋面下方。</summary>
        private Image _shade;
        /// <summary>三个投影跟随各袋退场。</summary>
        private readonly RawImage[] _shadows = new RawImage[3];
        /// <summary>封口弹出的星光，所有选择复用一组。</summary>
        private readonly RawImage[] _sparks = new RawImage[12];
        /// <summary>入场与领取演出共用非缩放时钟，离场时回收。</summary>
        private Tween _motion;

        /// <summary>建立和预制体同层的显示节点，统一使用居中对齐的设计坐标。</summary>
        private static RectTransform Part(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            PlacePart(rect, x, y, w, h);
            return rect;
        }

        /// <summary>子节点与手势原点均设在各自矩形中心。</summary>
        private static void PlacePart(RectTransform rect, float x, float y, float w, float h)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(w, h);
        }

        /// <summary>将装饰图左上角像素坐标换到 Unity 的左下角 UV。</summary>
        private static Rect TrimUv(float x, float y, float w, float h)
        {
            return new Rect(x / 1024, 1 - (y + h) / 752, w / 1024, h / 752);
        }

        /// <summary>装饰只负责显示，不截获鼠标与触摸。</summary>
        private RawImage Trim(Transform parent, string name, Rect uv, float x, float y, float width, float height)
        {
            var image = Part(parent, name, x, y, width, height).gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = rewardTrim;
            image.uvRect = uv;
            return image;
        }

        /// <summary>沿用旧按钮与原奖励编号。旧包没有四份新资源时，整个面板回到原有图文布局。</summary>
        private void BuildFoil()
        {
            transform.Find("heading").gameObject.SetActive(false);
            transform.Find("background").gameObject.SetActive(false);
            var vista = Part(transform, "RewardVista", 0, 0, 1920, 1080).gameObject.AddComponent<RawImage>();
            vista.texture = rewardVista;
            vista.raycastTarget = false;
            vista.transform.SetAsFirstSibling();
            _shade = Part(transform, "RewardShade", 0, 0, 1920, 1080).gameObject.AddComponent<Image>();
            _shade.raycastTarget = false;
            _shade.color = Color.clear;
            _shade.transform.SetSiblingIndex(1);
            GameMobileLayout.EnableSafePanel(transform, GameMobileLayout.ViewportVeil, "RewardVista", "RewardShade");
            _caption = Trim(transform, "Victory", TrimUv(0, 0, 1024, 206), 0, 437, 1024, 206);
            _hint = Trim(transform, "TouchHint", TrimUv(0, 430, 780, 88), 0, -465, 780, 88);
            for (int i = 0; i < 3; i++)
            {
                _shadows[i] = Trim(transform, "Shadow", TrimUv(0, 544, 516, 90), (i - 1) * 502, -379, 516, 90);
            }
            // 预览副本可能没有宿主透明度组件，按实际组件存在性决定是否创建。
            if (!TryGetComponent(out _curtain))
            {
                _curtain = gameObject.AddComponent<CanvasGroup>();
            }
            _bags = new[] { BindBag(_choice0, 0), BindBag(_choice1, 1), BindBag(_choice2, 2) };
            for (int i = 0; i < _sparks.Length; i++)
            {
                _sparks[i] = Trim(transform, "SealSpark", TrimUv(544, 548, 160, 160), 0, 0, 100, 100);
                _sparks[i].enabled = false;
            }
            _stamp = Trim(transform, "Received", TrimUv(828, 422, 150, 150), 0, 270, 132, 132);
            _stamp.enabled = false;
        }

        /// <summary>按钮只收输入。图案和标题都在独立子层上运动，以免高光追逐自己的点击位置。</summary>
        private RewardFoilBag BindBag(Button button, int i)
        {
            var slot = (RectTransform)button.transform;
            slot.SetAsLastSibling();
            PlacePart(slot, (i - 1) * 502, i == 1 ? -24 : -42, 428, 700);
            slot.localRotation = Quaternion.identity;
            button.transition = Selectable.Transition.None;
            GameMobileLayout.ClearInputSurface(button.targetGraphic);
            var face = Part(slot, "Foil", 0, 0, 428, 700);
            var glow = Trim(face, "Glow", TrimUv(723, 603, 128, 128), 0, 0, 745, 1150);
            var film = Part(face, "Wrapper", 0, 0, 428, 700).gameObject.AddComponent<RewardFoilSurface>();
            film.texture = rewardWrap;
            film.raycastTarget = false;
            var bag = button.gameObject.AddComponent<RewardFoilBag>();
            bag.Bind(i, face, film, glow, rewardFoil);
            var card = _cards[i];
            card.Icon.gameObject.SetActive(false);
            SetLine(card.Title, face, -87, 376, 86, 56, new Color32(255, 248, 214, 255));
            var outline = card.Title.gameObject.AddComponent<Outline>();
            outline.effectDistance = new Vector2(4, -4);
            outline.effectColor = new Color32(24, 48, 55, 255);
            SetLine(card.Scope, face, -155, 175, 43, 25, new Color32(255, 248, 221, 255));
            SetLine(card.Detail, face, -217, 302, 82, 36, new Color32(21, 60, 62, 255));
            _values[i] = Instantiate(card.Detail, face, false);
            _values[i].name = "RewardAmount";
            _values[i].enabled = false;
            return bag;
        }

        /// <summary>保留原字体和动态数值。旧版文字的暗色阴影不再压住浅色纸签。</summary>
        private static void SetLine(Text text, Transform parent, float y, float w, float h, int size, Color color)
        {
            text.rectTransform.SetParent(parent, false);
            PlacePart(text.rectTransform, 0, y, w, h);
            foreach (var effect in text.GetComponents<Shadow>())
            {
                effect.enabled = false;
            }
            text.fontStyle = FontStyle.Normal;
            text.fontSize = text.resizeTextMaxSize = size;
            text.resizeTextMinSize = 20;
            text.lineSpacing = .95f;
            text.color = color;
        }

        /// <summary>加成完全取自当前奖励表，重复牌和新棋子跟随实际抽取结果。眼位石分两行保留使用条件。</summary>
        private void RefreshBag(int index, RewardDef reward)
        {
            _bags[index].SetReward(reward.Kind, (int)reward.PieceKind, reward.Boost);
            var card = _cards[index];
            if (reward.Kind == RewardKind.DuplicateCard || reward.Kind == RewardKind.NewPiece)
            {
                string name = PieceCatalog.Get(reward.PieceKind, StarTier.One).DisplayName;
                card.Detail.text = reward.Kind == RewardKind.DuplicateCard ? name + " ×1" : "解锁「" + name + "」";
            }
            else if (reward.Kind == RewardKind.EyeStone)
            {
                card.Detail.text = "保留 1 颗 · 准备阶段使用\n点金色格子补成一个眼";
            }
            FormatEffect(index, reward.Kind, reward.Boost);
        }

        /// <summary>强化量仍来自本次抽中的完整说明。没有数值分隔符时整行显示，不猜测加成量。</summary>
        private void FormatEffect(int index, RewardKind kind, BoostKind boost)
        {
            var card = _cards[index];
            int split = kind == RewardKind.TeamBoost ? card.Detail.text.IndexOf('+') : -1;
            var amount = _values[index];
            amount.enabled = split > 0;
            PlacePart(card.Detail.rectTransform, amount.enabled ? -65 : 0, -217, amount.enabled ? 142 : 302, 82);
            if (amount.enabled)
            {
                amount.text = card.Detail.text.Substring(split).Trim();
                card.Detail.text = card.Detail.text.Substring(0, split).Trim();
                PlacePart(amount.rectTransform, 69, -217, 121, 82);
                amount.fontSize = amount.resizeTextMaxSize = 46;
                amount.color = boost == BoostKind.Liberty ? new Color32(33, 98, 50, 255) : new Color32(177, 52, 22, 255);
            }
            card.Detail.resizeTextMaxSize = amount.enabled ? 31 : kind == RewardKind.EyeStone ? 24 : 36;
            card.Detail.color = kind == RewardKind.TeamBoost && boost != BoostKind.Liberty
                ? new Color32(154, 51, 29, 255) : new Color32(18, 60, 64, 255);
        }

        /// <summary>三张卡依次进场。关闭时覆盖此动画，使早按的玩家仍能及时看到自己的选择。</summary>
        private void EnterBags(float t)
        {
            for (int i = 0; i < 3; i++)
            {
                float v = Mathf.Clamp01((t - i * .08f) / .84f) - 1;
                _bags[i].Enter(1 + 2.15f * v * v * v + 1.15f * v * v);
            }
        }

        /// <summary>锁定单次选择后移动至中央，揭封、亮起对勾并在换章前淡出。</summary>
        private void OpenSeal(Action onDone)
        {
            _motion?.Kill(false);
            BeginReceipt();
            _motion = DOVirtual.Float(0, 1, 1.04f, AnimateReceipt).SetEase(Ease.Linear)
                .SetUpdate(true).SetRecyclable(false).OnComplete(() =>
                {
                    _motion = null;
                    onDone();
                });
        }

        /// <summary>选中袋移到其他卡上方，标题与对勾最后绘制，避免袋后金光冲淡文字。</summary>
        private void BeginReceipt()
        {
            _bags[_selected].transform.SetAsLastSibling();
            _caption.transform.SetAsLastSibling();
            _stamp.transform.SetAsLastSibling();
            _hint.enabled = false;
            _caption.uvRect = TrimUv(0, 208, 1024, 206);
        }

        /// <summary>只读领取下标，不再请求发奖。星点的飞行以同一个非缩放时钟计算。</summary>
        private void AnimateReceipt(float t)
        {
            float move = Mathf.SmoothStep(0, 1, t / .36f);
            float pop = Mathf.Clamp01((t - .26f) / .5f);
            for (int i = 0; i < 3; i++)
            {
                _bags[i].Receipt(i == _selected, t);
                _shadows[i].color = new Color(1, 1, 1, i == 1 ? 1 : 1 - move);
            }
            _curtain.alpha = 1 - Mathf.SmoothStep(0, 1, (t - .85f) / .15f);
            _shade.color = new Color(.04f, .14f, .14f, .65f * move);
            _stamp.enabled = t > .55f;
            _stamp.rectTransform.localScale = Vector3.one * Mathf.SmoothStep(0, 1, (t - .55f) / .16f);
            for (int j = 0; j < _sparks.Length; j++)
            {
                var point = _sparks[j];
                point.enabled = pop > 0 && pop < 1;
                float side = j % 2 == 0 ? 1 : -1;
                point.rectTransform.anchoredPosition = new Vector2(side * (80 + j * 9 + pop * (245 + j * 9)),
                    220 + (310 + j % 3 * 136) * pop - 683 * pop * pop);
                point.rectTransform.localScale = Vector3.one * (Mathf.Sin(pop * Mathf.PI) * (1 + j % 4 * .2f));
            }
        }

#if UNITY_EDITOR
        /// <summary>只在独立相机的预览副本上排版。使用固定样例，不读取或写入运行中的奖励和存档。</summary>
        public void PreviewRewardBags(string sample)
        {
            _choice0 = transform.Find("choice0").GetComponent<Button>();
            _choice1 = transform.Find("choice1").GetComponent<Button>();
            _choice2 = transform.Find("choice2").GetComponent<Button>();
            OnBindView();
            if (_bags == null)
            {
                throw new InvalidOperationException("缺少星箔奖励包的贴图或着色器");
            }
            bool alternate = sample == "stone";
            _bags[0].SetReward(alternate ? RewardKind.EyeStone : RewardKind.DuplicateCard, (int)PieceKind.Archer, BoostKind.Attack);
            _bags[1].SetReward(RewardKind.TeamBoost, 0, alternate ? BoostKind.Speed : BoostKind.Attack);
            _bags[2].SetReward(RewardKind.NewPiece, (int)PieceKind.MageWater, BoostKind.Attack);
            _cards[0].Title.text = alternate ? "眼位石" : "同名牌";
            _cards[0].Scope.text = alternate ? "消耗道具" : "下一章获得";
            _cards[0].Detail.text = alternate ? "保留 1 颗 · 准备阶段使用\n点金色格子补成一个眼" : "弓箭手 ×1";
            _cards[0].Detail.resizeTextMaxSize = alternate ? 24 : 36;
            _cards[1].Title.text = "全队强化";
            _cards[1].Scope.text = "远征永久强化";
            _cards[1].Detail.text = alternate ? "攻速永久 +6%" : "攻击永久 +6%";
            FormatEffect(1, RewardKind.TeamBoost, alternate ? BoostKind.Speed : BoostKind.Attack);
            _cards[2].Title.text = "新棋子";
            _cards[2].Scope.text = "加入手牌池";
            _cards[2].Detail.text = "解锁「水法师」";
            EnterBags(1);
            if (sample == "receipt")
            {
                _selected = 1;
                _cards[1].Scope.text = "已领取";
                BeginReceipt();
                AnimateReceipt(.68f);
            }
        }

        /// <summary>离屏相机销毁之前，主动还清预览材质。</summary>
        public void ReleaseRewardPreview()
        {
            OnRelease();
        }
#endif

        /// <summary>场景强制回收也停止未完成的 DOTween，并销毁三个模板副本。</summary>
        protected override void OnRelease()
        {
            ClearFoil();
        }

        /// <summary>外部直接销毁界面时也回收不属于框架动画表的补间。</summary>
        protected override void OnDestroy()
        {
            ClearFoil();
            base.OnDestroy();
        }

        /// <summary>回收过程允许 OnRelease 和 OnDestroy 先后进入。</summary>
        private void ClearFoil()
        {
            _motion?.Kill(false);
            _motion = null;
            if (_bags != null)
            {
                foreach (var bag in _bags)
                {
                    if (bag != null)
                    {
                        bag.Release();
                    }
                }
                _bags = null;
            }
        }
    }
}
