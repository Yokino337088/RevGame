using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>只变形此 Graphic 的已生成顶点。留给 Button 的 RectTransform 和图集采样坐标保持原值。</summary>
    internal sealed class CardFoilMesh : BaseMeshEffect
    {
        /// <summary>父级卡片持有唯一的鼠标姿态和投影中心。</summary>
        private CardFoilInteraction _owner;
        /// <summary>同卡底板的顶点额外携带流光需要的参数，原图和文字仍用各自材质。</summary>
        private bool _foil;
        /// <summary>插画层的深度是卡片短边的比例，正值使它随倾角比纸面多移动一点。</summary>
        private float _relief;

        /// <summary>装配阶段记录图层用途。底板坐标由已有 ArcaneImageCoordinates 写入，不改变 UV0。</summary>
        internal void Bind(CardFoilInteraction owner, Graphic layer, bool raised)
        {
            _owner = owner;
            _foil = layer == owner.Face;
            _relief = raised ? 0.075f : 0f;
            layer.SetVerticesDirty();
        }

        /// <summary>由 UGUI 在需要重建本图层时调用。静止且没有悬停时保留资产中原有的顶点。</summary>
        public override void ModifyMesh(VertexHelper vertices)
        {
            if (_owner == null || !IsActive() || _owner.Weight <= 0f || vertices.currentVertCount == 0)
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
            Vector2 tilt = _owner.Tilt;
            float foilAxis = (tilt.x * 0.5f + 0.5f) + (tilt.y * 0.5f + 0.5f) * 0.48f;
            int count = vertices.currentVertCount;
            UIVertex vertex = default;
            for (int i = 0; i < count; i++)
            {
                vertices.PopulateUIVertex(ref vertex, i);
                Vector3 original = toCard.MultiplyPoint3x4(vertex.position);
                Vector3 rotated = rotation * new Vector3(original.x - center.x, original.y - center.y, 0f);
                float scale = focal / (focal - rotated.z);
                // 纸面用完整投影。肖像的额外位移来自图层高出纸面后的旋转，原始图集 UV 不参与计算。
                var projected = new Vector3(center.x + (rotated.x + relief.x) * scale,
                    center.y + (rotated.y + relief.y) * scale, original.z);
                vertex.position = toLayer.MultiplyPoint3x4(projected);
                if (_foil)
                {
                    // UV1.xy 仍是原牌面坐标。悬停时 z 写反射轴位置，w 的负号区分旧材质的静止输入。
                    vertex.uv1.z = foilAxis;
                    vertex.uv1.w = -_owner.Weight;
                }
                vertices.SetUIVertex(vertex, i);
            }
        }
    }
}
