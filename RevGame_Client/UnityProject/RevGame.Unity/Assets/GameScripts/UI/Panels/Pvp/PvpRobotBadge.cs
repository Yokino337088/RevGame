using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>托管按钮上的机器人徽标，使用同一张 UI 网格绘制天线、耳机和双眼。</summary>
    [RequireComponent(typeof(Image))]
    internal sealed class PvpRobotBadge : BaseMeshEffect
    {
        /// <summary>以中心为原点绘制 56 单位图形，随按钮等比缩放。</summary>
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive())
            {
                return;
            }
            mesh.Clear();
            Color32 jade = new Color32(10, 106, 96, 255);
            Color32 gold = new Color32(236, 152, 44, 255);
            Color32 cream = new Color32(255, 250, 222, 255);
            Plate(mesh, 0, 16, 5, 14, 2, jade);
            Plate(mesh, 0, 22, 10, 10, 5, gold);
            Plate(mesh, 0, -4, 54, 17, 5, gold);
            Plate(mesh, 0, -4, 44, 35, 11, jade);
            Plate(mesh, 0, -3, 34, 22, 8, cream);
            Plate(mesh, -7, -3, 6, 11, 3, jade);
            Plate(mesh, 7, -3, 6, 11, 3, jade);
        }

        /// <summary>每个圆角取四段，用中心扇形连接封闭轮廓。</summary>
        private static void Plate(VertexHelper mesh, float x, float y, float width, float height, float radius, Color32 tint)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(new Vector2(x, y), tint, Vector2.zero);
            for (int corner = 0; corner < 4; corner++)
            {
                float cx = x + (corner == 0 || corner == 3 ? 1 : -1) * (width * .5f - radius);
                float cy = y + (corner < 2 ? 1 : -1) * (height * .5f - radius);
                for (int step = 0; step <= 4; step++)
                {
                    float angle = (corner + step * .25f) * Mathf.PI * .5f;
                    var point = new Vector2(cx + radius * Mathf.Cos(angle), cy + radius * Mathf.Sin(angle));
                    mesh.AddVert(point, tint, Vector2.zero);
                    int current = mesh.currentVertCount - 1;
                    if (current > start + 1)
                    {
                        mesh.AddTriangle(start, current, current - 1);
                    }
                }
            }
            mesh.AddTriangle(start, start + 1, mesh.currentVertCount - 1);
        }
    }
}
