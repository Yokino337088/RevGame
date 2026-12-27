using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>为没有九宫格边界的横向按钮保留左右端帽。编辑器预览和正式界面使用相同网格。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    internal sealed class AgentButtonCaps : BaseMeshEffect
    {
        /// <summary>每端保护宽度相对于原图高度的比例。默认兼容原有的返回键。</summary>
        private float _capHeight = 42f / 96f;

        /// <summary>只为指定的普通底图装配一次。九宫格、等比图片和旧版缺失节点保持原样。</summary>
        internal static void Fit(Transform target, float capHeight)
        {
            if (target == null || !target.TryGetComponent<Image>(out var image) ||
                image.type != Image.Type.Simple || image.preserveAspect || image.sprite == null)
            {
                return;
            }
            if (!image.TryGetComponent<AgentButtonCaps>(out var caps))
            {
                caps = image.gameObject.AddComponent<AgentButtonCaps>();
            }
            caps._capHeight = capHeight;
            image.SetVerticesDirty();
        }

        /// <summary>沿用图集实际顶点和按压缩放，四列共八个顶点组成连续的三段。</summary>
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || mesh.currentVertCount != 4 || !(graphic is Image image) || image.overrideSprite == null)
            {
                return;
            }

            // Simple 图片按左下、左上、右上、右下生成顶点。
            UIVertex bottom = default;
            UIVertex top = default;
            UIVertex right = default;
            mesh.PopulateUIVertex(ref bottom, 0);
            mesh.PopulateUIVertex(ref top, 1);
            mesh.PopulateUIVertex(ref right, 3);
            float width = right.position.x - bottom.position.x;
            float height = top.position.y - bottom.position.y;
            // 读取当前状态的精灵尺寸。按压换图或侧栏改宽时，只让两端之间的直边伸缩。
            Rect source = image.overrideSprite.rect;
            float fraction = Mathf.Min(.49f, source.height * _capHeight / source.width);
            float cap = Mathf.Min(height * _capHeight, width * .5f);
            mesh.Clear();
            AddColumn(mesh, bottom, top, right, 0, 0);
            AddColumn(mesh, bottom, top, right, cap, fraction);
            AddColumn(mesh, bottom, top, right, width - cap, 1 - fraction);
            AddColumn(mesh, bottom, top, right, width, 1);
        }

        /// <summary>左右共用交界顶点，避免半透明描边接缝。</summary>
        private static void AddColumn(VertexHelper mesh, UIVertex bottom, UIVertex top, UIVertex right, float offset, float fraction)
        {
            int index = mesh.currentVertCount;
            bottom.position.x += offset;
            top.position.x += offset;
            bottom.uv0.x = top.uv0.x = Mathf.Lerp(bottom.uv0.x, right.uv0.x, fraction);
            mesh.AddVert(bottom);
            mesh.AddVert(top);
            if (index > 0)
            {
                mesh.AddTriangle(index - 2, index - 1, index + 1);
                mesh.AddTriangle(index + 1, index, index - 2);
            }
        }
    }
}
