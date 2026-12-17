using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>给大厅和选关标题排出轻微弧度。保留 Text、原有字库和字形采样，随画布重建一次。</summary>
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Text))]
    public sealed class LobbyTitleInk : BaseMeshEffect
    {
        /// <summary>按较长的大厅标题预留五个字。其他文案、缺字或字体尚未就绪时仍保留正常排版。</summary>
        private const int MaxLetters = 5;

        /// <summary>复用五个原字形的四角数据，让描边与字面共享同一套变换。</summary>
        private readonly UIVertex[] _corners = new UIVertex[MaxLetters * 4];

        /// <summary>左右字向外微倾，大厅强调中间的“大”字，选关强调“章节”。用青玉外沿隔开背景与笔画。</summary>
        public override void ModifyMesh(VertexHelper vertices)
        {
            string text = ((Text)graphic).text;
            bool chapters = text == "选择章节";
            int count = chapters ? 4 : MaxLetters;
            if (!IsActive() || vertices.currentVertCount != count * 4 || (!chapters && text != "围棋大作战"))
            {
                return;
            }

            for (int i = 0; i < count * 4; i++)
            {
                vertices.PopulateUIVertex(ref _corners[i], i);
            }
            for (int i = 0; i < count; i++)
            {
                ShapeLetter(i, chapters);
            }

            vertices.Clear();
            float scale = chapters ? 78f / 104f : 1f;
            // 先沿下沿绘制深色厚度，再在字面外画一圈青玉描边。所有字共用原字体材质。
            for (int i = -1; i <= 1; i++)
            {
                Stamp(vertices, count, new Vector2(5 * i, -12 + 2 * i * i) * scale, new Color32(13, 52, 49, 255));
            }
            for (int i = 0; i < 10; i++)
            {
                float angle = i * Mathf.PI / 5;
                Stamp(vertices, count, new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (7 * scale), new Color32(15, 84, 74, 255));
            }
            Stamp(vertices, count, Vector2.zero, null);
        }

        /// <summary>用字形自身的中心旋转，避免动态字体切换分辨率后出现字距偏移。</summary>
        private void ShapeLetter(int index, bool chapters)
        {
            int start = index * 4;
            float side = index - (chapters ? 1.5f : 2f);
            bool gold = chapters ? index >= 2 : side == 0;
            Vector3 center = (_corners[start].position + _corners[start + 2].position) * .5f;
            var turn = Quaternion.Euler(0, 0, -side * 3.5f);
            var pivot = new Vector3(side * (chapters ? 88 : 118), 4 - side * side * 4, 0);
            Color32 light = gold ? new Color32(255, 234, 134, 255) : Color.white;
            Color32 warm = gold ? new Color32(255, 162, 44, 255) : new Color32(255, 236, 176, 255);
            for (int corner = start; corner < start + 4; corner++)
            {
                Vector3 local = _corners[corner].position - center;
                _corners[corner].position = pivot + turn * (local * (side == 0 ? 1.16f : 1f));
                _corners[corner].color = local.y > 0 ? light : warm;
            }
        }

        /// <summary>描边用统一颜色，最后一层使用各字的渐变。每个字单独成面，保留字形的原始 UV。</summary>
        private void Stamp(VertexHelper vertices, int count, Vector3 offset, Color32? tint)
        {
            int first = vertices.currentVertCount;
            for (int i = 0; i < count * 4; i++)
            {
                var vertex = _corners[i];
                vertex.position += offset;
                vertex.color = tint ?? vertex.color;
                vertices.AddVert(vertex);
                if (i % 4 == 3)
                {
                    int end = first + i;
                    vertices.AddTriangle(end - 3, end - 2, end - 1);
                    vertices.AddTriangle(end - 1, end, end - 3);
                }
            }
        }
    }
}
