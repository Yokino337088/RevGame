using System;
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Flow;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.U2D;

namespace RevGame.UI
{
    /// <summary>纯引导浮层：没有棋盘、棋子或代替手牌的按钮。所有Graphic不拦截点击，玩家直接操作下层真实界面。</summary>
    [RevUIPanel("UI/Panel/Story", RevUILayer.Guide, InBackStack = false, Mask = RevUIMaskMode.None)]
    public sealed class TutorialPanel : RevUIPanel
    {
        /// <summary>由面板绑定阶段填入的 instruction 控件引用。</summary>
        [RevBind] private Text _instruction;
        /// <summary>由面板绑定阶段填入的进度控件引用。</summary>
        [RevBind] private Text _progress;
        /// <summary>由面板绑定阶段填入的气控件引用。</summary>
        [RevBind] private Text _liberty;
        /// <summary>由面板绑定阶段填入的焦点控件引用。</summary>
        [RevBind] private Image _focus;
        /// <summary>已在场景交接中预载的公共 UI 图集名。</summary>
        private const string HintAtlasName = "UIMenus";
        /// <summary>从项目现有图集中取用的深色提示底图。</summary>
        private const string HintSpriteName = "InkCommonToast";
        /// <summary>预制体中提示框的背景 Image，由绑定阶段缓存。</summary>
        private Image _hintBackground;
        /// <summary>本次打开从图集取得的 Sprite 副本，关闭后释放。</summary>
        private Sprite _hintSprite;
        /// <summary>棋格专用共享材质，增强闪烁和淡色底光；由编辑器装配，不在运行时new材质。</summary>
        [SerializeField] private Material boardFocusMaterial;
        /// <summary>剧情面板为界面焦点材质使用的材质。</summary>
        private Material _uiFocusMaterial;
        // 复用布局查询缓冲，所有权属于本面板；不修改真实按钮的位置。
        private readonly List<RectTransform> _controls = new List<RectTransform>();
        /// <summary>收集剧情面板当前使用的已占用条目。</summary>
        private readonly List<Rect> _occupied = new List<Rect>();

        /// <summary>保存角的一组值，由剧情面板按索引使用。</summary>
        private readonly Vector3[] _corners = new Vector3[4];

        /// <summary>装配深色卡片对应的粗体亮字，兼容已发布的教学面板预制体。</summary>
        protected override void OnBindView()
        {
            GameMobileLayout.StretchToParent((RectTransform)transform);
            _hintBackground = _instruction.transform.parent.GetComponent<Image>();
            _hintBackground.color = Color.white;
            // 旧底板的外圈闪光在深色底图上会抢过文字对比。棋盘的目标提示仍由 focus 绘制。
            var hintGlow = _hintBackground.transform.Find("hintGlow");
            if (hintGlow != null)
            {
                hintGlow.gameObject.SetActive(false);
            }

            Color gold = new Color(1f, .91f, .67f);
            StyleHintText(_progress, new Vector2(.07f, .70f), new Vector2(.65f, .94f), gold, 26, TextAnchor.MiddleLeft);
            StyleHintText(_liberty, new Vector2(.66f, .70f), new Vector2(.93f, .94f), gold, 22, TextAnchor.MiddleRight);
            StyleHintText(_instruction, new Vector2(.07f, .10f), new Vector2(.93f, .68f), new Color(1f, .98f, .92f), 30, TextAnchor.UpperLeft);
            _instruction.supportRichText = false;
            _uiFocusMaterial = _focus.material;
        }

        /// <summary>统一提示文字颜色、粗体和最小字号，窄侧栏按当前高度适配。</summary>
        private static void StyleHintText(Text label, Vector2 min, Vector2 max, Color color, int size, TextAnchor alignment)
        {
            RectTransform rect = label.rectTransform;
            rect.anchorMin = min;
            rect.anchorMax = max;
            label.color = color;
            label.fontStyle = FontStyle.Bold;
            label.alignment = alignment;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 20;
            label.resizeTextMaxSize = size;
        }

        /// <summary>从场景已预载的公共图集取得底图，再启动教学提示刷新。</summary>
        protected override void OnOpen()
        {
            // GamePresentation 先把 UIMenus 交付给战斗画面；这里只借用图集，不另持全局资源或复制贴图。
            var atlas = RevResManager.Get(RevResPath.Atlases, HintAtlasName).Content as SpriteAtlas;
            _hintSprite = atlas == null ? null : atlas.GetSprite(HintSpriteName);
            if (_hintSprite == null)
            {
                throw new InvalidOperationException("教学提示底图未随 UIMenus 图集就绪");
            }
            _hintBackground.overrideSprite = _hintSprite;
            FrontMotion.Enter(_hintBackground.transform, "talk");
            // 焦点动画由共享Shader的时间驱动，不克隆材质，也不对原按钮做缩放或透明度动画。
            RevTimer.Every(0.1f, RefreshView, owner: this);
        }
        /// <summary>读取当前教学状态和目标。点错时换成当前操作提示，并保留真实目标高亮。</summary>
        protected override void OnRefreshView()
        {
            var lesson = RevLogic.Get<TutorialLogic>();

            if (lesson == null || !lesson.Active)
            {
                _focus.enabled = false;
                return;
            }
            var flow = RevServices.GetRequired<GameFlow>();
            bool waitingForBattle = lesson.Step == TutorialStep.Ready;
            _instruction.text = waitingForBattle ? "教学完成，1 秒后自动开战。" : string.IsNullOrEmpty(lesson.LastError)
                ? flow.StoryContent.Find("lesson").Lines[(int)lesson.Step].Text
                : lesson.LastError;
            _progress.text = "鸦鸦的教学  " + ((int)lesson.Step + 1) + " / 5";
            _liberty.text = "敌气 " + lesson.EnemyLiberties + (lesson.EnemyLocked ? " · 封锁" : "");
            // 查询当前可见控件的实际边界，利用最大空隙放大提示；不覆盖手工调整过的真实UI布局。
            RectTransform root = (RectTransform)transform;
            var areas = GameBattleLayout.Calculate(root.rect.size, GameBattleLayout.BoardViewport(root.rect.size));
            Rect box = FindHintSpace(root, areas.Right);
            var hint = (RectTransform)_instruction.transform.parent;
            hint.anchorMin = hint.anchorMax = Vector2.zero;
            hint.pivot = Vector2.zero;
            hint.anchoredPosition = box.position;
            hint.sizeDelta = box.size;
            if (waitingForBattle)
            {
                // 结束步骤只播报倒计时，隐藏目标框，避免引导玩家再点按钮或格子。
                _focus.enabled = false;
                return;
            }
            var prepare = RevUI.Get<PreparePanel>();
            bool uiTarget = lesson.Step == TutorialStep.SelectCard;
            Transform target = prepare == null || !uiTarget ? null : FindTarget(prepare.transform, "card0");
            Material targetMaterial = uiTarget ? _uiFocusMaterial : boardFocusMaterial;

            if (_focus.material != targetMaterial)
            {
                _focus.material = targetMaterial;
            }
            _focus.enabled = uiTarget ? target != null : Camera.main != null;

            if (!_focus.enabled)
            {
                return;
            }
            // 把真实按钮的世界四角换算到本浮层坐标；窗口尺寸变化后也能准确跟随，不写死屏幕像素。
            if (!uiTarget)
            {
                // 同一张透明魔法框投影到真实棋格上；只画提示，不创建第二张棋盘或拦截棋子点击。
                Vector3 world = lesson.Target.ToWorldPosition(Consts.CellSize, Consts.BoardOriginOffset);
                Camera camera = Camera.main;
                Canvas canvas = GetComponentInParent<Canvas>();
                Camera uiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                Vector2 lower, upper;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(root, camera.WorldToScreenPoint(world - new Vector3(1f, 1f, 0f) * Consts.CellSize * 0.48f), uiCamera, out lower);
                RectTransformUtility.ScreenPointToLocalPointInRectangle(root, camera.WorldToScreenPoint(world + Vector3.one * Consts.CellSize * 0.48f), uiCamera, out upper);
                SetFocus(root, lower, upper);
                return;
            }
            ((RectTransform)target).GetWorldCorners(_corners);
            Vector3 min = root.InverseTransformPoint(_corners[0]);
            Vector3 max = root.InverseTransformPoint(_corners[2]);
            SetFocus(root, min, max);
        }
        /// <summary>把目标边界扩出少量留白；中心透明，文字/棋子仍然可见且可以点击。</summary>
        private void SetFocus(RectTransform root, Vector2 min, Vector2 max)
        {
            _focus.rectTransform.anchorMin = _focus.rectTransform.anchorMax = root.pivot;
            _focus.rectTransform.pivot = Vector2.zero;
            _focus.rectTransform.anchoredPosition = (Vector2)min - Vector2.one * 5f;
            _focus.rectTransform.sizeDelta = (max - min) + Vector2.one * 10f;
        }
        /// <summary>在右栏寻找最大的连续竖向空隙，最多使用29%栏高，并为外缘特效留出安全间距。</summary>
        private Rect FindHintSpace(RectTransform root, Rect right)
        {
            _occupied.Clear();
            CollectOccupied(root, right, RevUI.Get<PreparePanel>());
            CollectOccupied(root, right, RevUI.Get<BattleHudPanel>());
            _occupied.Sort((a, b) => a.yMin.CompareTo(b.yMin));
            float cursor = right.yMin;
            float bestBottom = cursor, bestTop = cursor;
            for (int i = 0; i <= _occupied.Count; i++)
            {
                float next = i == _occupied.Count ? right.yMax : _occupied[i].yMin;

                if (next - cursor > bestTop - bestBottom)
                {
                    bestBottom = cursor;
                    bestTop = next;
                }
                if (i < _occupied.Count)
                {
                    cursor = Mathf.Max(cursor, _occupied[i].yMax);
                }
            }
            float padding = right.height * 0.018f;
            float height = Mathf.Min(right.height * 0.29f, Mathf.Max(0f, bestTop - bestBottom - padding * 2f));
            float center = Mathf.Clamp(right.yMin + right.height * 0.50f, bestBottom + padding + height * 0.5f, bestTop - padding - height * 0.5f);
            return new Rect(right.center.x - right.width * 0.49f, center - height * 0.5f, right.width * 0.98f, height);
        }
        /// <summary>只读实际按钮和状态面板的矩形；停用按钮不占空间，不通过猜测旧版锚点来避让。</summary>
        private void CollectOccupied(RectTransform root, Rect right, Component panel)
        {
            if (panel == null)
            {
                return;
            }
            _controls.Clear();
            panel.GetComponentsInChildren<RectTransform>(false, _controls);
            foreach (var rect in _controls)
            {
                if (!rect.gameObject.activeInHierarchy || (rect.GetComponent<Button>() == null && rect.name != "infoPlate"))
                {
                    continue;
                }
                rect.GetWorldCorners(_corners);
                Vector2 min = (Vector2)root.InverseTransformPoint(_corners[0]) + Vector2.Scale(root.rect.size, root.pivot);
                Vector2 max = (Vector2)root.InverseTransformPoint(_corners[2]) + Vector2.Scale(root.rect.size, root.pivot);

                if (max.x <= right.xMin || min.x >= right.xMax || max.y <= right.yMin || min.y >= right.yMax)
                {
                    continue;
                }
                _occupied.Add(Rect.MinMaxRect(min.x, Mathf.Max(min.y, right.yMin), max.x, Mathf.Min(max.y, right.yMax)));
            }
        }
        /// <summary>查找目标。</summary>
        private static Transform FindTarget(Transform parent, string name)
        {
            if (parent.name == name)
            {
                return parent;
            }
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform found = FindTarget(parent.GetChild(i), name);

                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }
        /// <summary>关窗时撤销刷新计时并释放本次取得的底图副本。</summary>
        protected override void OnClose()
        {
            StopEffects();
        }
        /// <summary>销毁缓存面板时幂等清理本面板持有的显示资源。</summary>
        protected override void OnRelease()
        {
            StopEffects();
        }
        /// <summary>先断开 Image 引用再销毁 Sprite 副本，公共图集仍由场景负责。</summary>
        private void StopEffects()
        {
            RevTimer.CancelAllOf(this);
            if (_hintSprite != null)
            {
                _hintBackground.overrideSprite = null;
                Destroy(_hintSprite);
                _hintSprite = null;
            }
        }
    }
}
