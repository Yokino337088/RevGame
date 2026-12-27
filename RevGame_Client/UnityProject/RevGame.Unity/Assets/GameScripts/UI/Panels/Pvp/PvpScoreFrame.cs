using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>数子卡只取原图的直边、渐变和中央棋子，保留图集与点击区域，随面板回收。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class PvpScoreFrame : BaseMeshEffect
    {
        /// <summary>用原图直线段绘制直角金框。中间一列等比保留星标和棋子，左右只延展空白渐变。</summary>
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || !(graphic is Image image) || image.overrideSprite == null)
            {
                return;
            }
            Rect box = image.GetPixelAdjustedRect();
            Vector4 uv = DataUtility.GetOuterUV(image.overrideSprite);
            float unit = Mathf.Min(box.width, box.height) / 432f;
            float left = box.xMin + 3 * unit;
            float right = box.xMax - 3 * unit;
            float bottom = box.yMin + 4 * unit;
            float top = box.yMax - 4 * unit;
            mesh.Clear();
            // 取底部阴影与外框的实色像素铺底，避免外层再次采到圆角透明区。
            Strip(mesh, uv, left, right, bottom, top, .36f, .36f, .014f, .014f);
            Strip(mesh, uv, left, right, bottom + 8 * unit, top, .36f, .36f, .977f, .977f);
            left += 4 * unit;
            right -= 4 * unit;
            bottom += 12 * unit;
            top -= 4 * unit;
            // 底部补齐同色留白，给棋子分隔线与确认按钮留出间距。
            Strip(mesh, uv, left, right, bottom, bottom + 44 * unit, .5f, .5f, .10f, .10f);
            bottom += 44 * unit;
            // 原图上下边线以外的纵向渐变贯通整个内框。保留中央 32% 原图，横线等距延伸。
            float half = image.overrideSprite.rect.width * .16f * (top - bottom) / (image.overrideSprite.rect.height * .865f);
            float mid = box.center.x;
            Strip(mesh, uv, left, mid - half, bottom, top, .34f, .34f, .10f, .965f);
            Strip(mesh, uv, mid - half, mid + half, bottom, top, .34f, .66f, .10f, .965f);
            Strip(mesh, uv, mid + half, right, bottom, top, .66f, .66f, .10f, .965f);
        }

        /// <summary>按精灵内部的归一化位置取样，图集重新排版后仍以当前精灵边界为准。</summary>
        private void Strip(VertexHelper mesh, Vector4 uv, float left, float right, float bottom, float top,
            float u0, float u1, float v0, float v1)
        {
            int start = mesh.currentVertCount;
            Color32 color = graphic.color;
            float x0 = Mathf.Lerp(uv.x, uv.z, u0);
            float x1 = Mathf.Lerp(uv.x, uv.z, u1);
            float y0 = Mathf.Lerp(uv.y, uv.w, v0);
            float y1 = Mathf.Lerp(uv.y, uv.w, v1);
            mesh.AddVert(new Vector3(left, bottom), color, new Vector2(x0, y0));
            mesh.AddVert(new Vector3(left, top), color, new Vector2(x0, y1));
            mesh.AddVert(new Vector3(right, top), color, new Vector2(x1, y1));
            mesh.AddVert(new Vector3(right, bottom), color, new Vector2(x1, y0));
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start, start + 2, start + 3);
        }
    }
}
