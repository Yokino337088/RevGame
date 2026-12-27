using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>为没有切片或切片边距不足的面板提供九宫格。仅重建当前图片，原图集和交互区域保持不变。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class PvpPanelFrame : BaseMeshEffect
    {
        /// <summary>当前底板四角需要保护的原图像素数，包含外描边和下沿。</summary>
        private float _border;
        /// <summary>绘制时的边角宽度，可让高分辨率底图的完整圆角缩小到面板设计尺寸。</summary>
        private float _displayEdge;

        /// <summary>装配时按原图选择保护范围。已有九宫格的底图只在显式指定新边距时接管。</summary>
        internal static void Fit(Image image, float border, float displayEdge = 0)
        {
            if (image.sprite == null || (displayEdge == 0 && image.sprite.border != Vector4.zero))
            {
                return;
            }
            if (!image.TryGetComponent<PvpPanelFrame>(out var frame))
            {
                frame = image.gameObject.AddComponent<PvpPanelFrame>();
            }
            frame._border = border;
            frame._displayEdge = displayEdge > 0 ? displayEdge : border;
            image.SetVerticesDirty();
        }

        /// <summary>尺寸或发言人变化时重新读取图集坐标，四角共用同一缩放比例，只有中间区域跟随文本伸缩。</summary>
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || _border <= 0 || !(graphic is Image image) || image.overrideSprite == null)
            {
                return;
            }
            Sprite sprite = image.overrideSprite;
            Rect box = image.GetPixelAdjustedRect();
            Rect source = sprite.rect;
            float edge = Mathf.Min(_border, .5f * Mathf.Min(source.width, source.height));
            float inset = Mathf.Min(_displayEdge, .5f * Mathf.Min(box.width, box.height));
            Vector4 uv = DataUtility.GetOuterUV(sprite);
            mesh.Clear();
            // 四行四列共享十六个顶点，相邻格子使用相同的边界，避免半像素接缝。
            for (int row = 0; row < 4; row++)
            {
                float y = Cut(row, box.yMin, box.yMax, inset);
                float v = Cut(row, uv.y, uv.w, edge * (uv.w - uv.y) / source.height);
                for (int col = 0; col < 4; col++)
                {
                    float x = Cut(col, box.xMin, box.xMax, inset);
                    float u = Cut(col, uv.x, uv.z, edge * (uv.z - uv.x) / source.width);
                    mesh.AddVert(new Vector3(x, y), image.color, new Vector2(u, v));
                    if (row > 0 && col > 0)
                    {
                        int corner = row * 4 + col;
                        mesh.AddTriangle(corner - 5, corner - 1, corner);
                        mesh.AddTriangle(corner - 5, corner, corner - 4);
                    }
                }
            }
        }

        /// <summary>依次返回外沿、近端内沿、远端内沿和另一侧外沿，位置与纹理使用相同切分顺序。</summary>
        private static float Cut(int index, float min, float max, float margin)
        {
            return index switch { 0 => min, 1 => min + margin, 2 => max - margin, _ => max };
        }
    }
}
