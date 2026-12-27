using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>按高度等比缩放圆角，仅调整中间段的宽度，复用图集原图。</summary>
    [ExecuteAlways]
    internal sealed class PvpRoundedSprite : BaseMeshEffect
    {
        /// <summary>只给普通圆角底板补上横向分段。克隆按钮可能已带本组件，九宫格则交给 Image 自己绘制。</summary>
        internal static void Fit(Image image)
        {
            if (image != null && image.type == Image.Type.Simple && !image.TryGetComponent<PvpRoundedSprite>(out _))
            {
                image.gameObject.AddComponent<PvpRoundedSprite>();
            }
        }

        /// <summary>以三段重建图形，保留原图两端的圆角、描边和下沿。</summary>
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || !(graphic is Image image) || image.overrideSprite == null)
            {
                return;
            }

            var sprite = image.overrideSprite;
            var rect = image.GetPixelAdjustedRect();
            var uv = DataUtility.GetOuterUV(sprite);
            float cap = Mathf.Min(sprite.rect.height * .5f, sprite.rect.width * .5f);
            float width = Mathf.Min(rect.width * .5f, rect.height * cap / sprite.rect.height);
            float uvWidth = (uv.z - uv.x) * cap / sprite.rect.width;
            mesh.Clear();
            AddStrip(mesh, rect, rect.xMin, rect.xMin + width, uv.x, uv.x + uvWidth, uv, image.color);
            AddStrip(mesh, rect, rect.xMin + width, rect.xMax - width, uv.x + uvWidth, uv.z - uvWidth, uv, image.color);
            AddStrip(mesh, rect, rect.xMax - width, rect.xMax, uv.z - uvWidth, uv.z, uv, image.color);
        }

        /// <summary>追加一个共享同一贴图和色调的水平区段。</summary>
        private static void AddStrip(VertexHelper mesh, Rect rect, float left, float right,
            float uLeft, float uRight, Vector4 uv, Color32 color)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(new Vector3(left, rect.yMin), color, new Vector2(uLeft, uv.y));
            mesh.AddVert(new Vector3(left, rect.yMax), color, new Vector2(uLeft, uv.w));
            mesh.AddVert(new Vector3(right, rect.yMax), color, new Vector2(uRight, uv.w));
            mesh.AddVert(new Vector3(right, rect.yMin), color, new Vector2(uRight, uv.y));
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start + 2, start + 3, start);
        }
    }
}
