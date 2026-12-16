using UnityEditor;
using UnityEngine;
using Layout = RevGame.View.ChapterBackgroundMotionBake;

namespace RevGame.Editor
{
    /// <summary>只在制作阶段计算波形和格纹，运行时由两张线性数据图驱动画面。</summary>
    internal static class EndlessSurfaceBake
    {
        /// <summary>每格含左右各四像素保护边，和棋盘 Shader 的寻址保持一致。</summary>
        private const int TileSize = 200;
        /// <summary>三种釉面从左到右排列，与地貌编号一致。</summary>
        internal const string Tiles = GameResourceBuild.EndlessLandRoot + "EndlessTiles.png";

        /// <summary>按章节图集的行列和保护边生成循环帧，棋盘另存为单行三格。</summary>
        internal static void Generate()
        {
            // 直接在半尺寸像素中心计算波形。每格 132×76，压缩块不会跨帧，四周各复制两列或两行。
            const int border = Layout.Padding / Layout.EndlessScaleDivisor;
            const int w = Layout.FrameWidth / Layout.EndlessScaleDivisor + 2 * border;
            const int h = Layout.FrameHeight / Layout.EndlessScaleDivisor + 2 * border;
            Write(GameResourceBuild.EndlessArenaMotion, w * Layout.Columns, h * Layout.Rows, (x, y) =>
            {
                int frame = x / w + y / h * Layout.Columns;
                float phase = 2 * Mathf.PI * frame / (Layout.Columns * Layout.Rows);
                return Waves(Local(x, w, border), Local(y, h, border), phase);
            });
            Write(Tiles, TileSize * 3, TileSize, (x, y) =>
                Enamel(x / TileSize, Local(x, TileSize) - .5f, Local(y, TileSize) - .5f));
        }

        /// <summary>棋格仍用四像素保护边，循环帧传入缩放后的边宽。重复边缘像素，使双线性过滤在帧边界也只读本帧。</summary>
        private static float Local(int pixel, int stride, int padding = Layout.Padding)
        {
            int size = stride - 2 * padding;
            return (Mathf.Clamp(pixel % stride - padding, 0, size - 1) + .5f) / size;
        }

        /// <summary>红为麦浪，绿为热流，蓝为潮汐。时间仅以整数倍相位进入三角函数，回绕时速度连续。</summary>
        private static Color Waves(float x, float y, float t)
        {
            float wind = .70f * Mathf.Sin(13*x + 8*y - 2*t + Mathf.Sin(13*y + t))
                + .30f * Mathf.Sin(32*x + 16*y - 3*t);
            float heat = .68f * Mathf.Sin(88*y + 11*x - 4*t + Mathf.Sin(21*x + t))
                + .32f * Mathf.Sin(43*x + 31*y - 3*t);
            float tide = .80f * Mathf.Sin(12*y - 6*x - 2*t + .78f*Mathf.Sin(8*x + t))
                + .20f * Mathf.Sin(19*x + 31*y + 2*t);
            return new Color(.5f + .5f*wind, .5f + .5f*heat, .5f + .5f*tide);
        }

        /// <summary>给线条留约一个棋格显示像素的羽化宽度，缩小后仍能看清。</summary>
        private static float Stroke(float distance, float width)
        {
            return Mathf.SmoothStep(1, 0, (Mathf.Abs(distance) - width) / .014f);
        }

        /// <summary>在格心坐标绘制麦穗、山脊或双层水环，线性颜色沿用局内三地配色。</summary>
        private static Color Enamel(int theme, float x, float y)
        {
            float u = Mathf.Abs(x);
            float v = Mathf.Abs(y);
            float edge = Mathf.Max(u, v);
            float diamond = Stroke(u + v - .36f, .004f);
            Color body, seam, gold;
            float mark;
            if (theme == 0)
            {
                body = new Color(.96f,.59f,.165f);
                seam = new Color(.40f,.164f,.027f);
                gold = new Color(1,.88f,.465f);
                float bud = Mathf.Repeat((y + .25f) * 6, 1) - .5f;
                float leaf = new Vector2((u - .071f - bud * .09f) * 1.5f, bud / 6).magnitude;
                mark = Stroke(leaf,.048f) * Stroke(v,.23f) + diamond*.46f + Stroke(u,.004f)*Stroke(v,.25f);
            }
            else if (theme == 1)
            {
                body = new Color(.87f,.325f,.126f);
                seam = new Color(.235f,.054f,.045f);
                gold = new Color(1,.64f,.29f);
                mark = Stroke(v - .095f - .62f*Mathf.Abs(u - .175f),.011f) * Stroke(u,.25f) + diamond*.69f;
            }
            else
            {
                body = new Color(.17f,.655f,.695f);
                seam = new Color(.017f,.18f,.264f);
                gold = new Color(.61f,1,.95f);
                float radius = Mathf.Sqrt(x*x + y*y);
                mark = Stroke(radius - .265f,.010f)*(.64f + .35f*Mathf.Sin(7*x))
                    + Stroke(radius - .157f,.009f)*(.58f + .40f*Mathf.Cos(10*y));
            }
            // 压暗背光边，沿缝镶金，在四角留出拼合的铆钉。
            float rim = Stroke(edge - .431f,.038f);
            Color color = Color.Lerp(body * (.955f + .12f*(y-x)), gold, .37f*mark + .15f*rim);
            color *= 1 - .13f*Mathf.SmoothStep(0,1,(edge-.28f)/.17f) - .21f*rim*Mathf.Clamp01((x-y)*1.7f);
            color = Color.Lerp(color,seam,.35f*Stroke(edge-.410f,.004f) + .92f*Stroke(edge-.5f,.021f));
            color += gold * (.12f*rim*Mathf.Clamp01(1.8f*(y-x)) + .22f*Stroke(edge-.456f,.006f));
            color = Color.Lerp(color,seam,Stroke(1-u-v,.09f));
            color = Color.Lerp(color,gold,Stroke(1-u-v,.062f));
            color.a = 1;
            return color;
        }

        /// <summary>按 Unity 左下原点输出不透明 PNG；即使导入失败也释放临时纹理。</summary>
        private static void Write(string path, int width, int height, System.Func<int,int,Color> sample)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false, true);
            try
            {
                var pixels = new Color32[width * height];
                for (int i = 0; i < pixels.Length; ++i)
                {
                    pixels[i] = sample(i % width, i / width);
                }
                texture.SetPixels32(pixels);
                texture.Apply(false);
                System.IO.File.WriteAllBytes(path, texture.EncodeToPNG());
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }
    }
}
