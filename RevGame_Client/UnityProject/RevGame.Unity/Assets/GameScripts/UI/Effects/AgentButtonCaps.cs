using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>为没有九宫格边界的晨光棋院返回键底图保留左右端帽。</summary>
    internal sealed class AgentButtonCaps : BaseMeshEffect
    {
        // 原图宽 216，左右各保留 42 像素，包含圆角、下沿和短高光的端点。
        private const float CapFraction = 42f / 216f;

        /// <summary>沿用图集实际顶点和按压缩放，四列共八个顶点组成连续的三段。</summary>
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || mesh.currentVertCount != 4)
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
            float cap = Mathf.Min(height * (42f / 96f), width * .5f);
            mesh.Clear();
            AddColumn(mesh, bottom, top, right, 0, 0);
            AddColumn(mesh, bottom, top, right, cap, CapFraction);
            AddColumn(mesh, bottom, top, right, width - cap, 1 - CapFraction);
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
