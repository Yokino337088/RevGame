using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>按晨光棋院设计像素绘制圆角底板和供应商图标，避免不同尺寸的卡片拉伸。</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class AgentLibraryArt : MaskableGraphic
    {
        // 空名称绘制底板，非空绘制对应服务商徽标。
        internal string Icon;
        // 底板轮廓。
        internal Color32 Edge;
        // 设计圆角。
        internal float Radius;
        // 当前重建期间借用的网格。
        private VertexHelper _mesh;
        // 图标统一使用中心原点和 140 像素画布。
        private float _scale;

        /// <summary>将十六进制设计色转换为不透明顶点颜色。</summary>
        private static Color32 Ink(int rgb)
        {
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }

        /// <summary>线段由两个三角形组成。</summary>
        private void Line(float x, float y, float u, float v, float width, int rgb)
        {
            var start = new Vector2(x, y) * _scale;
            var end = new Vector2(u, v) * _scale;
            var normal = new Vector2(y - v, u - x).normalized * (width * _scale / 2);
            int i = _mesh.currentVertCount;
            var tint = Ink(rgb);
            _mesh.AddVert(start + normal, tint, Vector2.zero);
            _mesh.AddVert(end + normal, tint, Vector2.zero);
            _mesh.AddVert(end - normal, tint, Vector2.zero);
            _mesh.AddVert(start - normal, tint, Vector2.zero);
            _mesh.AddTriangle(i, i + 1, i + 2);
            _mesh.AddTriangle(i, i + 2, i + 3);
        }

        /// <summary>圆角矩形退化为圆时也用于图标中的圆点。</summary>
        private void Round(float x, float y, float w, float h, float radius, Color32 tint)
        {
            int first = _mesh.currentVertCount;
            _mesh.AddVert(new Vector2(x, y) * _scale, tint, Vector2.zero);
            for (int corner = 0; corner < 4; corner++)
            {
                float cx = x + (corner == 0 || corner == 3 ? 1 : -1) * (w / 2 - radius);
                float cy = y + (corner < 2 ? 1 : -1) * (h / 2 - radius);
                for (int j = 0; j <= 8; j++)
                {
                    float a = (corner + j / 8f) * Mathf.PI / 2;
                    var pos = new Vector2(cx + radius * Mathf.Cos(a), cy + radius * Mathf.Sin(a));
                    _mesh.AddVert(pos * _scale, tint, Vector2.zero);
                    int last = _mesh.currentVertCount - 1;
                    if (last > first + 1)
                    {
                        _mesh.AddTriangle(first, last, last - 1);
                    }
                }
            }
            _mesh.AddTriangle(first, first + 1, _mesh.currentVertCount - 1);
        }

        /// <summary>徽标里的小圆片。</summary>
        private void Dot(float x, float y, float radius, int rgb)
        {
            Round(x, y, radius * 2, radius * 2, radius, Ink(rgb));
        }

        /// <summary>按徽标类型绘制鲸鱼、小屋、桥梁、花瓣和太阳。</summary>
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            _mesh = mesh;
            var rect = rectTransform.rect;
            _scale = 1;
            if (string.IsNullOrEmpty(Icon))
            {
                float r = Mathf.Min(Radius, Mathf.Min(rect.width, rect.height) / 2);
                if (Edge.a > 0)
                {
                    Round(0, -3, rect.width, rect.height, r, new Color32(122, 90, 40, 58));
                    Round(0, 0, rect.width, rect.height, r, Edge);
                    Round(0, 0, rect.width - 5, rect.height - 5, Mathf.Max(0, r - 2.5f), color);
                }
                else
                {
                    Round(0, 0, rect.width, rect.height, r, color);
                }
                return;
            }
            _scale = rect.width / 140;
            const int dark = 0x174d49, green = 0x178475, yellow = 0xffc455;
            Dot(0, 0, 59, Icon == "Claude" ? 0xffeacb : 0xb4e9dc);
            if (Icon == "Claude" || Icon == "OpenAI")
            {
                int count = Icon == "Claude" ? 16 : 6;
                for (int i = 0; i < count; i++)
                {
                    float angle = i * 2 * Mathf.PI / count;
                    float x = Mathf.Cos(angle), y = Mathf.Sin(angle);
                    if (count == 16)
                    {
                        Line(x * 8, y * 8, x * 45, y * 45, 8, 0xd76e40);
                    }
                    else
                    {
                        Dot(x * 27, y * 27, 18, green);
                        Dot(x * 27, y * 27, 14, 0xfffbed);
                    }
                }
                Dot(0, 0, 12, count == 16 ? 0xd76e40 : yellow);
            }
            else if (Icon == "DeepSeek")
            {
                Round(-9, -13, 89, 54, 27, Ink(0x216089));
                Round(-9, -15, 81, 44, 22, Ink(0xfffced));
                Round(-9, -7, 83, 38, 19, Ink(0x378fc7));
                Line(24, -15, 39, 23, 18, 0x287ab1);
                Line(38, 19, 18, 33, 13, 0x287ab1);
                Line(38, 18, 53, 37, 13, 0x287ab1);
                Dot(-31, -4, 4, dark);
                Line(-14, 18, -24, 32, 4, 0xffffff);
                Line(-14, 18, -6, 36, 4, 0xffffff);
            }
            else if (Icon == "本机网关")
            {
                Round(0, -14, 60, 51, 6, Ink(dark));
                Round(0, -14, 53, 44, 4, Ink(0xffedbe));
                Round(0, -24, 21, 28, 8, Ink(0xc98344));
                Line(-40, -3, 2, 32, 13, dark);
                Line(-2, 32, 40, -3, 13, dark);
                Line(-37, -2, 0, 29, 8, green);
                Line(0, 29, 37, -2, 8, green);
                Dot(0, 41, 4, green);
            }
            else
            {
                Dot(18, 25, 14, 0xfff3c0);
                for (int x = -50; x < 50; x += 10)
                {
                    float y = 5 - x * x / 100f;
                    float next = 5 - (x + 10) * (x + 10) / 100f;
                    Line(x, y, x + 10, next, 15, dark);
                    Line(x, y, x + 10, next, 9, yellow);
                    Line(x, y + 16, x + 10, next + 16, 4, 0xab5429);
                    if (x % 20 == 0)
                    {
                        Line(x, y, x, y + 23, 5, 0xab5429);
                    }
                }
                Line(-32, -27, 32, -27, 4, 0xffffff);
                Line(-12, -36, 16, -36, 4, 0xffffff);
            }
            Line(44, 32, 44, 58, 5, yellow);
            Line(33, 45, 55, 45, 5, yellow);
        }
    }
}
