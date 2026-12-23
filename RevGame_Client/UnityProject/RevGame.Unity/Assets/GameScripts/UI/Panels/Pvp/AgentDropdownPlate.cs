using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>按实际列表高度绘制奶白矢量底板，圆角半径与行数无关。</summary>
    internal sealed class AgentDropdownPlate : MaskableGraphic
    {
        // 每个四分之一圆等分为十二段。
        private const int Steps = 12;
        // 顶部奶白和底部暖白保留少量背景透光。
        private static readonly Color32 Top = new Color32(255, 254, 244, 242);
        private static readonly Color32 Bottom = new Color32(255, 245, 216, 232);

        /// <summary>相邻轮廓间组成单层色带，透明部分避免重复叠色。</summary>
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            if (rect.width < 68 || rect.height < 68)
            {
                return;
            }
            mesh.AddVert(rect.center, Color.Lerp(Bottom, Top, .5f), Vector2.zero);
            for (int corner = 0; corner < 4; corner++)
            {
                var center = new Vector2(corner == 0 || corner == 3 ? rect.xMax - 34 : rect.xMin + 34,
                    corner < 2 ? rect.yMax - 34 : rect.yMin + 34);
                for (int step = 0; step <= Steps; step++)
                {
                    float angle = (corner + step / (float)Steps) * Mathf.PI * .5f;
                    var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    var point = center + direction * 30;
                    Color fill = Color.Lerp(Bottom, Top, (point.y - rect.yMin) / rect.height);
                    mesh.AddVert(point, fill, Vector2.zero);
                    mesh.AddVert(center + direction * 31, new Color32(189, 151, 99, 192), Vector2.zero);
                    mesh.AddVert(center + direction * 33, new Color32(189, 151, 99, 192), Vector2.zero);
                    mesh.AddVert(center + direction * 34, new Color32(189, 151, 99, 0), Vector2.zero);
                }
            }
            // 最后一列接回首列，渐隐外缘平滑过渡到背景。
            for (int i = 1; i < mesh.currentVertCount; i += 4)
            {
                int next = i + 4 < mesh.currentVertCount ? i + 4 : 1;
                mesh.AddTriangle(0, next, i);
                for (int band = 0; band < 3; band++)
                {
                    int a = i + band;
                    int b = next + band;
                    mesh.AddTriangle(a, b, b + 1);
                    mesh.AddTriangle(a, b + 1, a + 1);
                }
            }
        }
    }
}
