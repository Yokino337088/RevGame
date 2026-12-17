using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>选关页只绘制卡框和导航，六章原图继续由预制体与独立悬停框持有。</summary>
    public sealed partial class SettingsInk
    {
        /// <summary>图片静止的裁切框。放大只改变里面的图片，不改变开窗范围。</summary>
        private RectTransform _previewFrame;

        /// <summary>横幅开窗复用选关卡框的几何结构。图像和文字都由当前弹窗持有。</summary>
        internal void ConfigureEntryFrame(RectTransform window)
        {
            _previewFrame = window;
            Configure(Style.EntryFrame);
        }

        /// <summary>用渐变托住明暗不同的章节名，在画面与正文之间放置黑白棋和两侧金线。</summary>
        private void DrawEntryFrame(VertexHelper vh, Vector2 size)
        {
            if (_previewFrame == null)
            {
                return;
            }
            var window = _previewFrame.rect;
            window.position += (Vector2)_previewFrame.localPosition;
            Box(vh, Vector2.down * 7, size, 20, new Color32(6, 43, 37, 132), rim: 11);
            Box(vh, window.center, window.size, 12, new Color32(5, 37, 36, 203), new Color32(7, 51, 43, 81));
            DrawMat(vh, size, window, Cream);
            Box(vh, Vector2.zero, size, 20, Ink, Jade, 5);
            Box(vh, Vector2.zero, size - Vector2.one * 9, 16, new Color32(225, 179, 102, 255), Cream, 2);

            // 沿用大厅的浅山剪影，收在按钮下方，不占用存档说明的空间。
            Ridge(vh, -426, 96, -266, 45, new Color32(114, 179, 147, 102), 1);
            Ridge(vh, -205, 427, -266, 51, new Color32(83, 161, 138, 103), 2);
            Ridge(vh, -424, -30, -266, 32, new Color32(57, 138, 123, 95), 3);
            float seam = window.yMin;
            for (int side = -1; side <= 1; side += 2)
            {
                Triangle(vh, new Vector2(41 * side, seam + 3), new Vector2(41 * side, seam - 3),
                    new Vector2(212 * side, seam), Amber);
                Spark(vh, new Vector2(268 * side, window.center.y), 11, new Color32(255, 216, 123, 255));
            }
            Disc(vh, 0, seam, 41, new Color32(218, 176, 103, 255));
            Disc(vh, 0, seam, 38, Cream);
            Disc(vh, -9, seam + 6, 19, Ink);
            Disc(vh, -14, seam + 12, 5, new Color32(109, 151, 126, 255));
            Disc(vh, 10, seam - 7, 18, Ink);
            Disc(vh, 10, seam - 7, 15, new Color32(249, 231, 179, 255));
            Disc(vh, 10, seam - 5, 13, Cream);
            Spark(vh, new Vector2(16, seam + 17), 8, Amber);
        }

        /// <summary>标题、设置和返回沿用大厅的字体效果与按钮着色，提示独立衬底以避开台阶上的亮纹。</summary>
        internal static void DressChapterPage(Transform panel, Text hint)
        {
            DressTitle(panel, true);
            DressEntry(panel, "btnSettings", Style.Gear);
            DressEntry(panel, "btnHome", Style.Back);
            var back = (RectTransform)panel.Find("btnHome");
            back.sizeDelta = new Vector2(308, 76);
            ((RectTransform)panel.Find("btnSettings")).sizeDelta = new Vector2(86, 86);
            var note = new GameObject("ChapterNote", typeof(RectTransform)).GetComponent<RectTransform>();
            note.SetParent(panel, false);
            note.SetSiblingIndex(hint.transform.GetSiblingIndex());
            note.sizeDelta = new Vector2(810, 94);
            note.anchoredPosition = new Vector2(0, -324);
            note.gameObject.AddComponent<SettingsInk>().Configure(Style.Note);
            hint.rectTransform.anchoredPosition = note.anchoredPosition;
            hint.rectTransform.sizeDelta = new Vector2(740, 86);
            hint.color = Cream;
            hint.lineSpacing = 1.13f;
            foreach (var effect in hint.GetComponents<Shadow>())
            {
                effect.enabled = false;
            }
        }

        /// <summary>外框与按钮同尺寸。新图层位于原画框上方、文字下方，保留图片悬停与整卡点击。</summary>
        internal static SettingsInk DressChapter(Button button, RectTransform frame, Text label, Text status)
        {
            var root = button.transform;
            var face = root.Find("cardFace");
            if (face != null && face.TryGetComponent(out Image backing))
            {
                backing.enabled = false;
            }
            var rect = new GameObject("ChapterInk", typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(root, false);
            rect.SetSiblingIndex(frame.GetSiblingIndex() + 1);
            GameMobileLayout.StretchToParent(rect);
            var ink = rect.gameObject.AddComponent<SettingsInk>();
            ink._previewFrame = frame;
            ink.raycastTarget = false;
            var original = button.image;
            original.color = Color.clear;
            original.canvasRenderer.cullTransparentMesh = true;
            button.targetGraphic = ink;
            // 锁定卡片有自己的灰绿色与锁形，不再叠乘默认的半透明禁用色。
            var colors = ColorBlock.defaultColorBlock;
            colors.disabledColor = Color.white;
            button.colors = colors;
            SetChapterLabel(label, 25, 30, -54, 42);
            SetChapterLabel(status, 53, 23, -88, 34);
            return ink;
        }

        /// <summary>按设计像素对齐两行字，给左侧状态符号和右侧动作圆章留白。只调整文字框。</summary>
        private static void SetChapterLabel(Text label, float inset, int fontSize, float y, float height)
        {
            label.alignment = TextAnchor.MiddleLeft;
            label.fontSize = label.resizeTextMaxSize = fontSize;
            label.resizeTextForBestFit = true;
            var rect = label.rectTransform;
            rect.anchorMin = new Vector2(0, .5f);
            rect.anchorMax = new Vector2(1, .5f);
            rect.offsetMin = new Vector2(inset, y - height * .5f);
            rect.offsetMax = new Vector2(-85, y + height * .5f);
            foreach (var effect in label.GetComponents<Shadow>())
            {
                effect.enabled = false;
            }
        }

        /// <summary>从原面板提供的通关和解锁结果决定画面，不改变章节的进入许可。</summary>
        internal void ShowChapter(Text label, Text status, bool available, bool completed, bool next)
        {
            Configure(!available ? Style.Locked : next ? Style.Recommended : completed ? Style.Cleared : Style.Ready);
            label.color = next ? Cream : available ? Ink : new Color32(69, 91, 82, 255);
            status.color = next ? new Color32(255, 221, 139, 255) : available ? Jade : new Color32(87, 106, 97, 255);
        }

        /// <summary>说明和返回均使用低饱和度底色，文字及指针响应仍由原控件提供。</summary>
        private void DrawChapterNavigation(VertexHelper vh, Vector2 size)
        {
            if (_style == Style.Note)
            {
                Box(vh, Vector2.zero, size, 28, new Color32(16, 59, 54, 226));
                for (int side = -1; side <= 1; side += 2)
                {
                    Spark(vh, new Vector2((size.x * .5f - 38) * side, 0), 9, Amber);
                }
                return;
            }
            Box(vh, Vector2.down * 4, size, 38, Ink, rim: 11);
            Box(vh, Vector2.zero, size, 38, new Color32(226, 182, 98, 255), Cream, 6);
            Box(vh, Vector2.zero, size - Vector2.one * 7, 35, new Color32(252, 238, 201, 255), Cream);
            Line(vh, -121, 0, -90, 0, 5, Jade);
            Line(vh, -108, 13, -122, 0, 5, Jade);
            Line(vh, -108, -13, -122, 0, 5, Jade);
        }

        /// <summary>先在原画外围铺窄边，再放状态符号。星标、对勾、锁与箭头分别可见，颜色只作辅助。</summary>
        private void DrawChapter(VertexHelper vh, Vector2 size)
        {
            if (_previewFrame == null || size.x < 1 || size.y < 1)
            {
                return;
            }
            bool focus = _style == Style.Recommended;
            bool locked = _style == Style.Locked;
            var frame = _previewFrame.rect;
            frame.position += (Vector2)_previewFrame.localPosition;
            Color paper = focus ? Jade : locked ? new Color32(228, 235, 222, 255) : Cream;
            Color edge = focus ? new Color32(255, 203, 94, 255) : locked ? new Color32(159, 181, 163, 255) : new Color32(230, 199, 140, 255);
            Box(vh, Vector2.up * (17 - size.y * .5f), new Vector2(size.x, 42), 20, new Color32(17, 61, 52, 185), rim: 8);
            DrawMat(vh, size, frame, paper);
            Box(vh, Vector2.zero, size, 20, edge, focus ? Cream : edge, focus ? 4 : 2);
            float x = size.x * .5f - 48;
            float y = (frame.yMin - size.y * .5f) * .5f;
            float mark = 35 - size.x * .5f;
            float baseline = 25 - size.y * .5f;
            if (locked)
            {
                Disc(vh, x, y, 26, new Color32(202, 216, 200, 255));
                Disc(vh, x, y + 5, 10, Ink);
                Disc(vh, x, y + 5, 6, new Color32(202, 216, 200, 255));
                Box(vh, new Vector2(x, y - 5), new Vector2(26, 19), 4, Ink);
                Disc(vh, x, y - 4, 3, Cream);
                Disc(vh, mark, baseline, 4, Ink);
                return;
            }
            Disc(vh, x, y - 2, 26, focus ? Ink : new Color32(182, 209, 183, 255));
            Disc(vh, x, y, 25, focus ? edge : new Color32(215, 238, 218, 255));
            var arrow = focus ? Ink : Jade;
            Line(vh, x - 4, y + 10, x + 6, y, 4, arrow);
            Line(vh, x - 4, y - 10, x + 6, y, 4, arrow);
            if (_style == Style.Cleared)
            {
                Line(vh, mark - 9, baseline, mark - 3, baseline - 6, 4, Jade);
                Line(vh, mark - 3, baseline - 6, mark + 9, baseline + 7, 4, Jade);
            }
            else if (focus)
            {
                Spark(vh, new Vector2(mark, baseline), 11, edge);
            }
            else
            {
                Triangle(vh, new Vector2(mark - 5, baseline + 8), new Vector2(mark + 7, baseline), new Vector2(mark - 5, baseline - 8), Jade);
            }
        }

        /// <summary>在按钮外轮廓与原图矩形之间连接两圈圆角，中央不开面，避免整张底板覆盖章节画面。</summary>
        private static void DrawMat(VertexHelper vh, Vector2 size, Rect window, Color color)
        {
            const int Segments = 10;
            int start = vh.currentVertCount;
            Color fade = color;
            fade.a = 0;
            for (int quadrant = 0; quadrant < 4; quadrant++)
            {
                var sign = new Vector2(quadrant == 0 || quadrant == 3 ? 1 : -1, quadrant < 2 ? 1 : -1);
                var outer = Vector2.Scale(sign, size * .5f - Vector2.one * 20);
                var inner = window.center + Vector2.Scale(sign, window.size * .5f - Vector2.one * 14);
                for (int i = 0; i <= Segments; i++)
                {
                    float angle = (quadrant + (float)i / Segments) * Mathf.PI * .5f;
                    var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    Point(vh, outer + dir * 20, color);
                    Point(vh, inner + dir * 14, color);
                    Point(vh, inner + dir * 13, fade);
                }
            }
            const int Count = 4 * (Segments + 1);
            for (int i = 0; i < Count; i++)
            {
                int here = start + 3 * i;
                int next = start + 3 * ((i + 1) % Count);
                vh.AddTriangle(here, here + 1, next);
                vh.AddTriangle(next, here + 1, next + 1);
                vh.AddTriangle(here + 1, here + 2, next + 1);
                vh.AddTriangle(next + 1, here + 2, next + 2);
            }
        }
    }
}
