using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;

namespace RevGame.Pvp
{
    /// <summary>模型库和局内选择器共用的设计像素布局。</summary>
    internal static class AgentLibraryUI
    {
        // 棋院文字与强调色。
        internal static readonly Color32 Ink = new Color32(16, 63, 62, 255);
        // 当前选中项的底色。
        internal static readonly Color32 Mint = new Color32(222, 245, 232, 255);
        // 奶白信息卡。
        internal static readonly Color32 Paper = new Color32(255, 252, 241, 255);
        // 主操作底色。
        internal static readonly Color32 Green = new Color32(18, 119, 101, 255);
        // 暖金色细边。
        internal static readonly Color32 Gold = new Color32(205, 164, 106, 255);

        /// <summary>以父控件中心为基准，向上为正。</summary>
        internal static void Place(Transform target, float x, float y, float w, float h)
        {
            var rect = (RectTransform)target;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(w, h);
            rect.anchoredPosition = new Vector2(x, y);
        }

        /// <summary>继承当前面板图层和缩放。</summary>
        internal static RectTransform MenuNode(Transform parent, string name, float x = 0, float y = 0, float w = 1920, float h = 1080)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            Place(rect, x, y, w, h);
            return rect;
        }

        /// <summary>销毁动态子项之前先撤掉交互。</summary>
        internal static void Clear(Transform parent)
        {
            foreach (Transform child in parent)
            {
                child.gameObject.SetActive(false);
                Object.Destroy(child.gameObject);
            }
        }

        /// <summary>纯色圆角底与线框由同一网格提交。</summary>
        internal static AgentLibraryArt Plate(RectTransform rect, Color fill, Color edge, float radius = 21)
        {
            var art = rect.gameObject.AddComponent<AgentLibraryArt>();
            art.Edge = edge;
            art.Radius = radius;
            art.color = fill;
            return art;
        }

        /// <summary>不解析玩家和网关提供的富文本。</summary>
        internal static Text Label(Transform parent, Font font, string text, float x, float y, float w, int size = 28,
            bool centered = false, Color? tint = null)
        {
            var label = MenuNode(parent, "label", x, y, w, size + 16).gameObject.AddComponent<Text>();
            label.font = font;
            label.fontSize = size;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 15;
            label.resizeTextMaxSize = size;
            label.supportRichText = false;
            label.raycastTarget = false;
            label.alignment = centered ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
            label.color = tint ?? Ink;
            label.text = text;
            return label;
        }

        /// <summary>徽标不拦截按钮。</summary>
        internal static void Badge(Transform parent, string kind, float x, float y, float size)
        {
            var icon = MenuNode(parent, "badge", x, y, size, size).gameObject.AddComponent<AgentLibraryArt>();
            icon.Icon = kind;
            icon.raycastTarget = false;
        }

        /// <summary>主次按钮统一触发，并保持点击区与底板相同。</summary>
        internal static Button ActionButton(Transform parent, Font font, string name, string text, float x, float y,
            float w, float h, UnityAction click, bool primary = false)
        {
            var rect = MenuNode(parent, name, x, y, w, h);
            var art = Plate(rect, primary ? Green : Paper, primary ? Ink : Gold);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = art;
            if (click != null)
            {
                button.onClick.AddListener(click);
            }
            if (!string.IsNullOrEmpty(text))
            {
                Label(rect, font, text, 0, 1, w - 20, 28, true, primary ? Paper : Ink);
            }
            return button;
        }

        /// <summary>固定视口，内容顶部对齐，触摸拖动和滚轮共用。</summary>
        internal static RectTransform ListArea(Transform parent, float x, float y, float w, float h, float total)
        {
            var area = MenuNode(parent, "viewport", x, y, w, h);
            area.gameObject.AddComponent<Image>().color = Color.clear;
            area.gameObject.AddComponent<RectMask2D>();
            var scroll = area.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.scrollSensitivity = 70;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            var content = MenuNode(area, "rows", 0, 0, w, Mathf.Max(h, total));
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(.5f, 1);
            content.anchoredPosition = Vector2.zero;
            scroll.viewport = area;
            scroll.content = content;
            return content;
        }

        /// <summary>将行号换算为内容中心坐标。</summary>
        internal static float Row(RectTransform parent, float top)
        {
            return parent.sizeDelta.y / 2 - top;
        }
    }
}
