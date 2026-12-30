using UnityEngine;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>贴在全景上的单层网格。侧翼的花瓣与光尘在角色之后绘制，不用独立粒子对象，也不接收点击。</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class DuelTerraceAir : MaskableGraphic
    {
        /// <summary>复用审批页逐粒子的固定相位，入场时只计算一遍。</summary>
        private static readonly float[] Seeds = CreateSeeds();
        /// <summary>环境时刻，单位秒。最多每秒重建三十次。</summary>
        private float _clock;
        /// <summary>月蚀时逐渐压低侧翼光尘。</summary>
        private float _shade;
        /// <summary>零档完全清空，一档减半，二档使用原稿全部粒子。</summary>
        private int _level;

        /// <summary>按审稿程序的双精度公式生成散布位置，避免消费战斗随机序列。</summary>
        private static float[] CreateSeeds()
        {
            var seeds = new float[166];
            for (int i = 0; i < seeds.Length; i++)
            {
                double n = System.Math.Sin(i * 882.37 + 1.16) * 21569.13;
                seeds[i] = (float)(n - System.Math.Floor(n));
            }
            return seeds;
        }

        /// <summary>紧贴原画的四边，跟随场景横移、震动和画幅变化。</summary>
        internal void Initialize()
        {
            raycastTarget = false;
            maskable = false;
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.offsetMin = rectTransform.offsetMax = Vector2.zero;
        }

        /// <summary>背景关闭或降档时立即撤掉多余顶点。月蚀深度变化无需等下一次风动。</summary>
        internal void Present(float clock, float shade, int level)
        {
            if (_level == level && (level == 0 || (_shade == shade && clock - _clock < 1f / 30)))
            {
                return;
            }
            _clock = clock;
            _shade = shade;
            _level = level;
            SetVerticesDirty();
        }

        /// <summary>用四边形绘制透明尖角。横、纵轴承担旋转与花瓣翻面的投影缩放。</summary>
        private static void Diamond(VertexHelper mesh, Vector2 center, Vector2 u, Vector2 v, Color color)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(center - u, color, Vector2.zero);
            mesh.AddVert(center + v, color, Vector2.zero);
            mesh.AddVert(center + u, color, Vector2.zero);
            mesh.AddVert(center - v, color, Vector2.zero);
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start, start + 2, start + 3);
        }

        /// <summary>在 2346.6 × 1168 的原画参考矩形中排布，绝不把飘动范围绑到当前屏幕边缘。</summary>
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_level == 0)
            {
                return;
            }
            Rect rect = rectTransform.rect;
            float sx = rect.width / 2346.6f;
            float sy = rect.height / 1168;
            Vector2 origin = new Vector2(rect.center.x, rect.yMax - 66 * sy);
            int dust = _level == 2 ? 54 : 26;
            for (int i = 0; i < dust; i++)
            {
                float side = i % 2 == 0 ? -1 : 1;
                float u = Seeds[i + 1];
                float a = Seeds[75 + i];
                float life = Mathf.Repeat(Seeds[i + 88] + _clock * (.043f + .062f * a), 1);
                float x = side * (408 + 650 * u) + Mathf.Sin(_clock * .49f + a * 40) * 33 + 62 * life;
                float y = 771 - 632 * life + Mathf.Cos(_clock * .82f + u * 6) * 12;
                Vector2 point = origin + new Vector2(x * sx, -y * sy);
                float pulse = .5f + .5f * Mathf.Cos(_clock * 1.26f + a * 16);
                pulse = pulse * pulse * pulse;
                float r = 1.1f + 2.1f * Seeds[i + 44];
                Color tint = _shade > .5f ? new Color(.54f,.9f,1) : new Color(1,.97f,.79f);
                tint.a = (.16f + .76f * pulse) * Mathf.Sin(life * Mathf.PI) * (1 - _shade * .66f);
                Diamond(mesh, point, Vector2.right * (sx * r), Vector2.up * (sy * r), tint);
                if (i % 6 == 0 && pulse > .05f)
                {
                    tint.a *= pulse;
                    Diamond(mesh, point, Vector2.right * (sx * r * 3.4f), Vector2.up * (sy * r * .6f), tint);
                    Diamond(mesh, point, Vector2.right * (sx * r * .6f), Vector2.up * (sy * r * 5), tint);
                }
            }
            // 叶片绕自身长轴翻转，背面色深。两侧留出技能接触和角色走位空间。
            int petals = _level == 2 ? 16 : 8;
            for (int i = 0; i < petals; i++)
            {
                float k = Seeds[i * 11];
                float life = Mathf.Repeat(Seeds[i + 124] + _clock * (.072f + .052f * Seeds[i + 7]), 1);
                float x = (i % 2 == 0 ? -1 : 1) * (560 + k * 572) + Mathf.Sin(life * 8 + k * 21) * 61 + 91 * life;
                Vector2 point = origin + new Vector2(x * sx, -(life * 820 + 99) * sy);
                float a = _clock * (1.05f + k * .44f) + i * 7;
                float angle = .52f + Mathf.Sin(a) * 1.24f;
                float r = .46f + .63f * Seeds[i + 82];
                Vector2 u = new Vector2(Mathf.Cos(angle) * sx, -Mathf.Sin(angle) * sy) * r;
                Vector2 v = new Vector2(Mathf.Sin(angle) * sx, Mathf.Cos(angle) * sy) * (r * (.14f + .86f * Mathf.Cos(2.18f * a)));
                Color tint = i % 3 == 0 ? new Color(1,.95f,.81f) : new Color(1,.74f,.59f);
                tint.a = Mathf.Sin(life * Mathf.PI) * .86f * (1 - _shade * .9f);
                Diamond(mesh, point, 10.5f * u + 2 * v, 5 * v, tint);
                tint.g *= .75f;
                tint.b *= .62f;
                Diamond(mesh, point - 2 * v, 9 * u + 2 * v, 2.7f * v, tint);
            }
        }
    }
}
