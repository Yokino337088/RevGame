using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>大厅五个入口与设置页共用圆角、青玉色和棋子图形。一次绑定一张矢量底图。</summary>
    public sealed partial class SettingsInk
    {
        /// <summary>选项名称和进入游戏的行为留给原按钮，样式只表达入口层级。</summary>
        internal static void DressLobby(Transform panel)
        {
            DressEntry(panel, "btnPlay", Style.Campaign);
            DressEntry(panel, "btnEndless", Style.Hourglass);
            DressEntry(panel, "btnPvP", Style.Match);
            DressEntry(panel, "btnQuit", Style.Exit);
            DressEntry(panel, "btnProjectOpenSource", Style.Source);
        }

        /// <summary>沿用入口尺寸、字体、点击和加载提示。保留旧图引用以兼容原预制体，只让新底图参与绘制。</summary>
        private static void DressEntry(Transform panel, string path, Style style)
        {
            var entry = panel.Find(path);
            if (entry == null || !entry.TryGetComponent(out Button button) || button.targetGraphic is SettingsInk ||
                !entry.TryGetComponent(out Image old) || !(entry.Find("label")?.GetComponent<Text>() is Text label))
            {
                return;
            }

            var rect = new GameObject("LobbyInk", typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(entry, false);
            rect.SetAsFirstSibling();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var face = rect.gameObject.AddComponent<SettingsInk>();
            face.Configure(style);
            // 输入始终落在原矩形上。悬停和按压只缩放子图，透明旧图由画布剔除。
            face.raycastTarget = false;
            old.raycastTarget = true;
            old.color = Color.clear;
            old.canvasRenderer.cullTransparentMesh = true;
            button.targetGraphic = face;

            // 为较长的“正在打开…”留出缩字号空间。次级入口仍由 GameLobbyLayout 缩放。
            bool compact = style == Style.Exit || style == Style.Source;
            label.color = style == Style.Campaign ? Cream : Ink;
            // 旧插画上的浅色描边会与亮色文字叠加，统一使用字体自身的字重。
            foreach (var effect in label.GetComponents<Shadow>())
            {
                effect.enabled = false;
            }
            label.fontStyle = FontStyle.Normal;
            label.fontSize = label.resizeTextMaxSize = compact ? 44 : 50;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 26;
            label.alignment = TextAnchor.MiddleCenter;
            label.raycastTarget = false;
            label.rectTransform.anchorMin = new Vector2(compact ? .21f : .19f, .05f);
            label.rectTransform.anchorMax = new Vector2(compact ? .85f : .81f, .95f);
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
        }

        /// <summary>入口的整体轮廓适应按钮宽高。主入口突出金色前进标记，次级入口减少装饰。</summary>
        private void DrawLobby(VertexHelper vh, Vector2 size)
        {
            bool primary = _style == Style.Campaign;
            bool compact = _style == Style.Exit || _style == Style.Source;
            float radius = size.y * .45f;
            float left = -size.x * .5f + size.y * .56f;
            float right = size.x * .5f - size.y * .52f;
            var shadow = new Color32(21, 55, 48, 105);
            var softGold = new Color32(255, 217, 138, 255);
            var rim = primary ? softGold : new Color32(228, 206, 158, 255);
            var bottom = primary ? new Color32(16, 99, 87, 255) : new Color32(251, 240, 207, 255);
            var top = primary ? new Color32(36, 140, 112, 255) : new Color32(255, 255, 242, 255);

            // 只画外轮廓的窄边。文字与插画之间保留稳定的净色区域。
            Box(vh, Vector2.down * 6, size, radius, shadow, rim: 11);
            Box(vh, Vector2.down * 3, size, radius, Ink, rim: 10);
            Box(vh, Vector2.zero, size - Vector2.one * 3, radius - 2, rim, Cream, 6);
            Box(vh, Vector2.zero, size - Vector2.one * 9, radius - 5, bottom, top);
            if (primary)
            {
                Ridge(vh, left + 37, left + 123, -size.y * .43f, 23, new Color32(152, 219, 170, 84), 1);
                Ridge(vh, right - 125, right - 19, -size.y * .43f, 25, new Color32(157, 230, 193, 80), 3);
                Disc(vh, right, 0, 27, softGold);
                Triangle(vh, new Vector2(right - 6, 13), new Vector2(right + 13, 0), new Vector2(right - 6, -13), Ink);
            }
            else if (!compact)
            {
                Line(vh, right - 5, 12, right + 7, 0, 5, Jade);
                Line(vh, right - 5, -12, right + 7, 0, 5, Jade);
            }

            // 图标以独立局部坐标绘制，仅在生成网格时平移一次，不需要额外的 Canvas 或贴图。
            int first = vh.currentVertCount;
            if (!compact)
            {
                Disc(vh, 0, 0, 35, primary ? Cream : _style == Style.Match ?
                    new Color32(255, 226, 178, 255) : new Color32(208, 236, 220, 255));
            }
            DrawEmblem(vh);
            UIVertex vertex = default;
            for (int i = first; i < vh.currentVertCount; i++)
            {
                vh.PopulateUIVertex(ref vertex, i);
                vertex.position.x += left;
                vh.SetUIVertex(vertex, i);
            }
        }

        /// <summary>小尺寸下先保留能读懂的剪影。远征用山旗，无尽用沙漏，对战用黑白棋。</summary>
        private void DrawEmblem(VertexHelper vh)
        {
            switch (_style)
            {
                case Style.Campaign:
                    Disc(vh, 15, 7, 6, Amber);
                    Line(vh, -6, 3, -6, 24, 3, Ink);
                    Triangle(vh, new Vector2(-5, 24), new Vector2(12, 18), new Vector2(-5, 13), new Color32(232, 139, 52, 255));
                    Triangle(vh, new Vector2(-25, -15), new Vector2(-6, 11), new Vector2(13, -15), Jade);
                    Triangle(vh, new Vector2(-5, -15), new Vector2(11, 2), new Vector2(26, -15), Ink);
                    Line(vh, -15, -21, 12, -21, 2, Jade);
                    break;
                case Style.Hourglass:
                    Triangle(vh, new Vector2(-16, 19), new Vector2(16, 19), new Vector2(0, -4), Jade);
                    Triangle(vh, new Vector2(-16, -19), new Vector2(0, 4), new Vector2(16, -19), Jade);
                    Triangle(vh, new Vector2(-10, 15), new Vector2(10, 15), new Vector2(0, 2), Cream);
                    Triangle(vh, new Vector2(-9, -15), new Vector2(0, -4), new Vector2(9, -15), Amber);
                    Box(vh, Vector2.up * 21, new Vector2(39, 5), 2, Ink);
                    Box(vh, Vector2.down * 21, new Vector2(39, 5), 2, Ink);
                    Spark(vh, new Vector2(19, 4), 6, new Color32(221, 141, 40, 255));
                    break;
                case Style.Match:
                    Disc(vh, -9, 6, 16, Ink);
                    Disc(vh, -14, 11, 5, new Color32(89, 133, 115, 255));
                    Disc(vh, 9, -7, 16, Ink);
                    Disc(vh, 9, -7, 13, Cream);
                    Disc(vh, 5, -3, 4, Color.white);
                    Spark(vh, new Vector2(15, 16), 8, new Color32(207, 122, 32, 255));
                    break;
                case Style.Exit:
                    Box(vh, Vector2.left * 7, new Vector2(31, 46), 7, Jade);
                    Box(vh, Vector2.left * 7, new Vector2(20, 35), 3, Cream);
                    Box(vh, Vector2.right * 9, new Vector2(13, 22), 1, Cream);
                    Line(vh, -3, 0, 24, 0, 5, Jade);
                    Line(vh, 13, 12, 25, 0, 5, Jade);
                    Line(vh, 13, -12, 25, 0, 5, Jade);
                    break;
                case Style.Source:
                    Line(vh, -13, 14, -27, 0, 5, Jade);
                    Line(vh, -13, -14, -27, 0, 5, Jade);
                    Line(vh, 13, 14, 27, 0, 5, Jade);
                    Line(vh, 13, -14, 27, 0, 5, Jade);
                    Line(vh, -6, -21, 6, 21, 5, new Color32(199, 125, 30, 255));
                    break;
            }
        }
    }
}
