using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>只变形此 Graphic 的已生成顶点。留给 Button 的 RectTransform 和图集采样坐标保持原值。</summary>
    internal sealed class CardFoilMesh : BaseMeshEffect
    {
        /// <summary>金边在圣坛设计尺寸下向外留出的光晕宽度，手牌按实际宽度换算。</summary>
        internal const float GlowPadding = 14f;
        /// <summary>父级卡片持有唯一的鼠标姿态和投影中心。</summary>
        private CardFoilInteraction _owner;
        /// <summary>普通底板和选阵金底共用木漆反光，棋子和文字仍用各自材质。</summary>
        private bool _face;
        /// <summary>只在金底层向外补一圈网格，避免重复描边或染亮文字。</summary>
        private bool _frame;
        /// <summary>插画层的深度是卡片短边的比例。正值使插画随倾角比木板多移动一点。</summary>
        private float _relief;

        /// <summary>标记选中层和普通层。木纹 UV 由 ArcaneImageCoordinates 写入，不改变图集地址。</summary>
        internal void Bind(CardFoilInteraction owner, Graphic layer, bool raised)
        {
            _owner = owner;
            _frame = layer == owner.Highlight;
            _face = _frame || layer == owner.Face;
            _relief = raised ? 0.12f : 0f;
            layer.SetVerticesDirty();
        }

        /// <summary>先按指针姿态投影，再绕卡心放大并整体抬升。离开指针后选中牌仍保留金边。</summary>
        public override void ModifyMesh(VertexHelper vertices)
        {
            if (_owner == null || !IsActive() || vertices.currentVertCount == 0 ||
                (!_owner.IsHand && _owner.Weight <= 0f && _owner.Selection <= 0f))
            {
                return;
            }

            RectTransform card = _owner.Card;
            RectTransform layer = graphic.rectTransform;
            Rect rect = card.rect;
            Vector2 center = rect.center;
            Quaternion rotation = _owner.Rotation;
            // 焦距以卡片尺寸为单位，牌面缩放后仍有同样的近大远小比例。
            float focal = Mathf.Max(1f, Mathf.Max(rect.width, rect.height) * 2.05f);
            Vector3 relief = rotation * new Vector3(0f, 0f, Mathf.Min(rect.width, rect.height) * _relief);
            bool sameTransform = layer == card;
            Matrix4x4 toCard = sameTransform ? Matrix4x4.identity : card.worldToLocalMatrix * layer.localToWorldMatrix;
            Matrix4x4 toLayer = sameTransform ? Matrix4x4.identity : layer.worldToLocalMatrix * card.localToWorldMatrix;
            Vector2 sheen = _face ? SheenInput() : Vector2.zero;
            int artCount = vertices.currentVertCount;
            if (_frame)
            {
                AppendGoldFrame(vertices, rect, graphic.color, _owner.FrameScale);
            }
            int count = vertices.currentVertCount;
            _owner.GetDisplayPose(rect, focal, out float displayScale, out float lift);
            UIVertex vertex = default;
            for (int i = 0; i < count; i++)
            {
                vertices.PopulateUIVertex(ref vertex, i);
                Vector3 original = toCard.MultiplyPoint3x4(vertex.position);
                Vector3 rotated = rotation * new Vector3(original.x - center.x, original.y - center.y, 0f);
                float scale = displayScale * focal / (focal - rotated.z);
                // 木板用完整投影。肖像的额外位移来自图层高出木板后的旋转，原始图集 UV 不参与计算。
                var projected = new Vector3(center.x + (rotated.x + relief.x) * scale,
                    center.y + lift + (rotated.y + relief.y) * scale, original.z);
                vertex.position = toLayer.MultiplyPoint3x4(projected);
                if (_face && i < artCount)
                {
                    // UV1.xy 保持牌面坐标。悬停时 z 直接传光轴位置，w 控制反光淡入淡出。
                    vertex.uv1.z = sheen.x;
                    vertex.uv1.w = sheen.y;
                }
                vertices.SetUIVertex(vertex, i);
            }
        }

        /// <summary>金线始终按统一设计宽度计算，顶点折回真实槽位尺寸后再与底图一起投影。</summary>
        private static void AppendGoldFrame(VertexHelper vertices, Rect rect, Color32 color, float frameScale)
        {
            int first = vertices.currentVertCount;
            Vector2 extent = rect.size * (.5f / frameScale);
            for (int i = 0; i < 4; i++)
            {
                // 每个角先外后内，外侧给柔光留出 14 像素，内侧只画到木框内沿。
                Vector2 corner = new Vector2(i < 2 ? -1f : 1f, i == 0 || i == 3 ? -1f : 1f);
                for (int edge = 0; edge < 2; edge++)
                {
                    Vector2 local = Vector2.Scale(corner, extent + Vector2.one * (edge == 0 ? GlowPadding : -10f));
                    UIVertex vertex = UIVertex.simpleVert;
                    vertex.position = rect.center + local * frameScale;
                    vertex.color = color;
                    // 牌内坐标随形变插值。负半宽只属于金边，和木面非负的指针光轴分开。
                    vertex.uv1 = new Vector4(local.x, local.y, -extent.x, extent.y);
                    vertices.AddVert(vertex);
                }
            }
            for (int i = 0; i < 4; i++)
            {
                int start = first + i * 2;
                int next = first + (i + 1) % 4 * 2;
                vertices.AddTriangle(start, next, next + 1);
                vertices.AddTriangle(start, next + 1, start + 1);
            }
        }

        /// <summary>把指针投到木牌统一光轴，负权重与静置时写入的正宽高比区分开。</summary>
        private Vector2 SheenInput()
        {
            Vector2 pointer = _owner.Tilt * 0.5f + Vector2.one * 0.5f;
            // 纵向系数与 CardWood 的斜轴一致，保证反光中心跟随指针。
            return new Vector2(pointer.x + pointer.y * 0.42f, -_owner.Weight);
        }
    }
}
