using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>设置页纸面、玉色按钮和棋子纹章共用 UGUI 白图。只在布局或选择变化时重建顶点。</summary>
    [ExecuteAlways, RequireComponent(typeof(CanvasRenderer))]
    public sealed class SettingsInk : MaskableGraphic
    {
        /// <summary>控件外观，四种开关分别使用独立图标。</summary>
        public enum Style
        {
            /// <summary>半透明纸面。</summary>
            Paper,
            /// <summary>玉色或未选中的按钮。</summary>
            Choice,
            /// <summary>强调操作。</summary>
            Gold,
            /// <summary>滑动开关。</summary>
            Switch,
            /// <summary>黑白棋子。</summary>
            Stones,
            /// <summary>山景。</summary>
            Mountain,
            /// <summary>星光。</summary>
            Star,
            /// <summary>伤害字。</summary>
            Number,
            /// <summary>震动。</summary>
            Shake,
            /// <summary>同步。</summary>
            Sync,
            /// <summary>分隔线。</summary>
            Rule
        }

        /// <summary>由创建方指定的图形种类。</summary>
        private Style _style;
        /// <summary>控件当前是否点亮。</summary>
        private bool _selected;
        /// <summary>轮廓深色墨线。</summary>
        private static readonly Color Ink = new Color32(46, 61, 54, 255);
        /// <summary>青玉描边。</summary>
        private static readonly Color Jade = new Color32(25, 100, 83, 255);
        /// <summary>纸张高光。</summary>
        private static readonly Color Cream = new Color32(255, 247, 215, 255);
        /// <summary>金色装饰。</summary>
        private static readonly Color Amber = new Color32(224, 161, 70, 255);

        /// <summary>纸面与开关共享引擎白色纹理，不依赖相邻图集的透明边。</summary>
        public override Texture mainTexture => Texture2D.whiteTexture;

        /// <summary>静态图形不拦截点按；按钮仅在选中变化时标脏。</summary>
        public void Configure(Style style, bool selected = false)
        {
            _style = style;
            _selected = selected;
            raycastTarget = style == Style.Choice || style == Style.Gold;
            SetVerticesDirty();
        }

        /// <summary>在中心锚点坐标系内绘制，图标均为矢量，可以跟随安全区缩放。</summary>
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Vector2 size = rectTransform.rect.size;
            Vector2 origin = Vector2.zero;
            switch (_style)
            {
                case Style.Paper:
                    Box(vh, origin, size, 20, new Color32(255, 244, 211, 178));
                    break;
                case Style.Gold:
                case Style.Choice:
                    bool gold = _style == Style.Gold;
                    Color edge = gold ? new Color32(145, 81, 29, 255) : _selected ? Ink : new Color32(176, 131, 83, 210);
                    Color fill = gold ? new Color32(252, 193, 91, 255) : _selected ? Jade : new Color32(255, 238, 198, 255);
                    Box(vh, Vector2.down * 3, size, 15, edge);
                    Box(vh, origin, size, 15, edge);
                    Box(vh, origin, size - Vector2.one * 4, 13, fill);
                    Line(vh, -size.x / 2 + 15, size.y / 2 - 5, size.x / 2 - 15, size.y / 2 - 5, 2,
                        new Color(1f, 1f, .9f, _selected ? .26f : .75f));
                    if (_selected)
                    {
                        Spark(vh, new Vector2(-size.x / 2 + 21, 0), 8, Amber);
                    }
                    break;
                case Style.Switch:
                    Box(vh, origin, size, size.y / 2, _selected ? Ink : new Color32(135, 103, 76, 255));
                    Box(vh, origin, size - Vector2.one * 4, size.y / 2 - 2, _selected ? Jade : new Color32(179, 149, 115, 255));
                    Disc(vh, _selected ? 22 : -22, -1, 19, new Color32(100, 72, 45, 130));
                    Disc(vh, _selected ? 22 : -22, 1, 17, Cream);
                    if (_selected)
                    {
                        Line(vh, -30, 0, -24, -6, 4, Cream);
                        Line(vh, -24, -6, -13, 7, 4, Cream);
                    }
                    break;
                case Style.Rule:
                    Line(vh, -size.x / 2, 0, -12, 0, 2, new Color32(127, 80, 32, 110));
                    Line(vh, 12, 0, size.x / 2, 0, 2, new Color32(127, 80, 32, 110));
                    Spark(vh, origin, 9, new Color32(150, 92, 34, 240));
                    break;
                case Style.Stones:
                    Disc(vh, -9, 6, 23, Ink);
                    Disc(vh, -15, 13, 7, new Color32(101, 125, 108, 255));
                    Disc(vh, 12, -8, 22, Ink);
                    Disc(vh, 12, -8, 19, Cream);
                    Disc(vh, 7, -2, 6, Color.white);
                    Spark(vh, new Vector2(22, 21), 10, new Color32(182, 106, 31, 255));
                    break;
                case Style.Mountain:
                    Disc(vh, 10, 12, 5, new Color32(203, 120, 37, 255));
                    Line(vh, -18, -11, -5, 12, 4, Jade);
                    Line(vh, -5, 12, 8, -11, 4, Jade);
                    Line(vh, 2, -1, 9, 6, 4, Jade);
                    Line(vh, 9, 6, 18, -11, 4, Jade);
                    Line(vh, -19, -12, 19, -12, 4, Jade);
                    break;
                case Style.Star:
                    Spark(vh, new Vector2(-4, 1), 18, Jade);
                    Spark(vh, new Vector2(12, 11), 7, new Color32(195, 117, 28, 255));
                    Spark(vh, new Vector2(10, -9), 6, Jade);
                    break;
                case Style.Number:
                    for (int i = -1; i <= 1; i += 2)
                    {
                        Line(vh, -16, 6*i, 16, 6*i, 4, Jade);
                        Line(vh, 6*i - 3, -16, 6*i + 3, 16, 4, Jade);
                    }
                    break;
                case Style.Shake:
                    for (int i = -2; i <= 2; i++)
                    {
                        float h = 17 - Mathf.Abs(i)*5;
                        Line(vh, 8*i, -h, 8*i, h, 4, Jade);
                    }
                    break;
                case Style.Sync:
                    Line(vh, -16, 7, 15, 7, 4, Jade);
                    Line(vh, 7, 15, 16, 6, 4, Jade);
                    Line(vh, 16, -7, -15, -7, 4, Jade);
                    Line(vh, -7, -15, -16, -6, 4, Jade);
                    break;
            }
        }

        /// <summary>顶点色和按钮的原生 ColorTint 使用同一绘制通道。</summary>
        private static void Point(VertexHelper vh, Vector2 p, Color tint)
        {
            vh.AddVert(p, tint, Vector2.zero);
        }

        /// <summary>同一个圆角矩形也可画圆形旋钮。</summary>
        private static void Disc(VertexHelper vh, float x, float y, float radius, Color tint)
        {
            Box(vh, new Vector2(x,y), Vector2.one * radius * 2, radius, tint);
        }

        /// <summary>每角取六段圆弧，中心扇形填充，避免多张遮罩贴图。</summary>
        private static void Box(VertexHelper vh, Vector2 center, Vector2 size, float radius, Color tint)
        {
            int start = vh.currentVertCount;
            Point(vh, center, tint);
            Vector2 half = size * .5f - Vector2.one * radius;
            for (int quadrant = 0; quadrant < 4; quadrant++)
            {
                Vector2 corner = center + new Vector2(quadrant == 0 || quadrant == 3 ? half.x : -half.x, quadrant < 2 ? half.y : -half.y);
                for (int i = 0; i <= 6; i++)
                {
                    float a = (quadrant + i / 6f) * Mathf.PI * .5f;
                    Point(vh, corner + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, tint);
                }
            }
            for (int i = 0; i < 28; i++)
            {
                vh.AddTriangle(start, start + 1 + (i + 1) % 28, start + 1 + i);
            }
        }

        /// <summary>绘制指定画布宽度的实线。</summary>
        private static void Line(VertexHelper vh, float x, float y, float tx, float ty, float width, Color tint)
        {
            Vector2 a = new Vector2(x, y), b = new Vector2(tx, ty);
            Vector2 n = new Vector2(y - ty, tx - x).normalized * (width * .5f);
            int index = vh.currentVertCount;
            Point(vh, a + n, tint);
            Point(vh, b + n, tint);
            Point(vh, b - n, tint);
            Point(vh, a - n, tint);
            vh.AddTriangle(index, index + 1, index + 2);
            vh.AddTriangle(index, index + 2, index + 3);
        }

        /// <summary>四角星用于标记选中项，让选择状态也能靠形状识别。</summary>
        private static void Spark(VertexHelper vh, Vector2 center, float radius, Color tint)
        {
            int index = vh.currentVertCount;
            Point(vh, center, tint);
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4;
                Point(vh, center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (i % 2 == 0 ? radius : radius * .4f), tint);
            }
            for (int i = 0; i < 8; i++)
            {
                vh.AddTriangle(index, index + (i + 1) % 8 + 1, index + i + 1);
            }
        }
    }
}
