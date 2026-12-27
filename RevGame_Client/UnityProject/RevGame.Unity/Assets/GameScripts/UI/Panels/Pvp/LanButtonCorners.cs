using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>局域网决斗按钮复用窄底图时按高度等比绘制两端。只改当前图片的网格，随按钮一起回收。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class LanButtonCorners : BaseMeshEffect
    {
        /// <summary>在图片重建时插入两列顶点，保留原图集坐标和顶点颜色。没有底图时沿用原网格。</summary>
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || mesh.currentVertCount != 4 || !(graphic is Image image) || image.overrideSprite == null)
            {
                return;
            }
            // Simple 图片从左下角开始按顺时针排列，分别沿上下两条边采样。
            UIVertex bottomLeft = default, topLeft = default, topRight = default, bottomRight = default;
            mesh.PopulateUIVertex(ref bottomLeft, 0);
            mesh.PopulateUIVertex(ref topLeft, 1);
            mesh.PopulateUIVertex(ref topRight, 2);
            mesh.PopulateUIVertex(ref bottomRight, 3);
            float width = bottomRight.position.x - bottomLeft.position.x;
            float height = topLeft.position.y - bottomLeft.position.y;
            Rect source = image.overrideSprite.rect;
            if (height <= 0 || width <= height || source.width <= source.height)
            {
                return;
            }
            // 左右各保留半个图高，覆盖圆角和下沿阴影。中间区域没有弧线，可以独立拉宽。
            float uvInset = .5f * source.height / source.width;
            float inset = .5f * height / width;
            mesh.Clear();
            for (int column = 0; column < 4; column++)
            {
                float x = column switch { 0 => 0, 1 => inset, 2 => 1 - inset, _ => 1 };
                float u = column switch { 0 => 0, 1 => uvInset, 2 => 1 - uvInset, _ => 1 };
                AddPoint(mesh, bottomLeft, bottomRight, x, u);
                AddPoint(mesh, topLeft, topRight, x, u);
                if (column > 0)
                {
                    int left = (column - 1) * 2;
                    mesh.AddTriangle(left, left + 1, left + 3);
                    mesh.AddTriangle(left, left + 3, left + 2);
                }
            }
        }

        /// <summary>位置按按钮实际宽度分段，纹理按原图宽度分段，避免圆角随按钮一起横向拉伸。</summary>
        private static void AddPoint(VertexHelper mesh, UIVertex left, UIVertex right, float x, float u)
        {
            left.position = Vector3.Lerp(left.position, right.position, x);
            left.uv0 = Vector4.Lerp(left.uv0, right.uv0, u);
            mesh.AddVert(left);
        }
    }
}
