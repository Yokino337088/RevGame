using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>在固定的正视 UI 矩形内画满幅纸底和卷动内页，开合结束后由演出播放器停用。</summary>
    internal sealed class GameBookOpeningGraphic : MaskableGraphic
    {
        /// <summary>从书脊到自由边的细分数。每次只为正在翻的纸生成带明暗的顶点。</summary>
        private const int CurlSegments = 18;

        /// <summary>共用书本已有的纸纹，不另外申请材质、贴图或渲染目标。</summary>
        private Texture _texture;

        /// <summary>由开合播放器更新的正向时间，网格重建只读这个值。</summary>
        private float _time;

        /// <summary>uGUI 将当前纸纹作为此绘制的主贴图。</summary>
        public override Texture mainTexture => _texture == null ? s_WhiteTexture : _texture;

        /// <summary>借用正式纸纹。演出期间让满幅网格挡住底下的链接和翻页按钮。</summary>
        internal void Bind(Texture texture)
        {
            _texture = texture;
            raycastTarget = true;
            SetAllDirty();
        }

        /// <summary>只在页姿态变化时请求重建，封面仍在停留时共用上一张纸面。</summary>
        internal void Pose(float seconds)
        {
            if (_time == seconds)
            {
                return;
            }

            _time = seconds;
            SetVerticesDirty();
        }

        /// <summary>用画布本地坐标提交满幅纸底和正在弯折的纸页。书底四角一直同阅读框重合。</summary>
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            if (rect.width <= 0f || rect.height <= 0f || _texture == null)
            {
                return;
            }

            AddPaper(mesh, rect);
            for (int index = GameBookOpening.LeafCount - 1; index >= 0; index--)
            {
                float progress = GameBookOpening.LeafProgress(_time, index);
                if (progress > 0f && progress < 1f)
                {
                    AddLeaf(mesh, rect, index, progress);
                }
            }
        }

        /// <summary>画原纸面四角和完整 UV，保持封面下方的书本轮廓铺满阅读区。</summary>
        private static void AddPaper(VertexHelper mesh, Rect rect)
        {
            mesh.AddVert(new Vector3(rect.xMin, rect.yMin), Color.white, Vector2.zero);
            mesh.AddVert(new Vector3(rect.xMin, rect.yMax), Color.white, Vector2.up);
            mesh.AddVert(new Vector3(rect.xMax, rect.yMin), Color.white, Vector2.right);
            mesh.AddVert(new Vector3(rect.xMax, rect.yMax), Color.white, Vector2.one);
            mesh.AddTriangle(0, 1, 2);
            mesh.AddTriangle(2, 1, 3);
        }

        /// <summary>按书脊局部弧长画弯折纸页。明暗与纸角只发生在活动纸页，纸底、画布与相机皆为固定坐标。</summary>
        private static void AddLeaf(VertexHelper mesh, Rect rect, int index, float progress)
        {
            float lift = Mathf.Sin(Mathf.PI * progress);
            float angle = Mathf.PI * GameBookOpening.Smooth(0f, 1f, progress);
            float curl = -(.76f - index * .065f) * lift;
            float halfHeight = .468f - index * .003f;
            float width = .464f - index * .004f;
            float opacity = GameBookOpening.Smooth(0f, .09f, progress) * (1f - GameBookOpening.Smooth(.89f, 1f, progress));
            int start = mesh.currentVertCount;

            for (int segment = 0; segment <= CurlSegments; segment++)
            {
                float u = segment / (float)CurlSegments;
                float halfArc = curl * u * .5f;
                // 积分圆弧后的弦长。当弯曲接近零时直接取直线长度，避免零除。
                float length = width * u * (Mathf.Abs(halfArc) < .0001f ? 1f : Mathf.Sin(halfArc) / halfArc);
                float centerAngle = angle + halfArc;
                // 自由边先卷起一角。两端共享书脊，中间只做纸面的水平投影。
                float twist = lift * u * .14f;
                float x0 = length * Mathf.Cos(centerAngle - twist);
                float x1 = length * Mathf.Cos(centerAngle + twist * .5f);
                float light = .74f + .26f * Mathf.Abs(Mathf.Cos(angle + halfArc * 2f));
                float textureU = .508f + .465f * u;
                mesh.AddVert(new Vector3(rect.center.x + rect.width * x0, rect.center.y - rect.height * halfHeight),
                    new Color(light * .96f, light * .93f, light * .88f, opacity), new Vector2(textureU, .032f));
                mesh.AddVert(new Vector3(rect.center.x + rect.width * x1, rect.center.y + rect.height * halfHeight),
                    new Color(light, light, light, opacity), new Vector2(textureU, .968f));

                if (segment > 0)
                {
                    int vertex = start + segment * 2;
                    mesh.AddTriangle(vertex - 2, vertex - 1, vertex);
                    mesh.AddTriangle(vertex, vertex - 1, vertex + 1);
                }
            }
        }
    }
}
