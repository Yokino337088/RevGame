using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>按晨光棋院标题源稿绘制圆角描边和下方的深色厚度。</summary>
    internal sealed class AgentHeadingOutline : Shadow
    {
        /// <summary>先绘制下移六像素的深青底边，再叠加正面绿边，最后保留原始双色字面。</summary>
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || mesh.currentVertCount == 0)
            {
                return;
            }
            using (ListPool<UIVertex>.Get(out var vertices))
            {
                mesh.GetUIVertexStream(vertices);
                int count = vertices.Count;
                const int samples = 12;
                vertices.Capacity = Mathf.Max(vertices.Capacity, count * (samples * 2 + 1));
                for (int layer = 0; layer < 2; layer++)
                {
                    float radius = layer == 0 ? 5.5f : 5f;
                    float offset = layer == 0 ? -6f : 0f;
                    Color32 ink = layer == 0 ? new Color32(16, 62, 57, 255) : new Color32(22, 99, 85, 255);
                    for (int i = 0; i < samples; i++)
                    {
                        float angle = 2 * Mathf.PI * i / samples;
                        // 每次只复制末尾的原字形，避免描边层相互重复扩张。
                        ApplyShadowZeroAlloc(vertices, ink, vertices.Count - count, vertices.Count,
                            radius * Mathf.Cos(angle), offset + radius * Mathf.Sin(angle));
                    }
                }
                mesh.Clear();
                mesh.AddUIVertexTriangleStream(vertices);
            }
        }
    }
}
