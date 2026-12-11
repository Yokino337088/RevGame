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
        /// <summary>仅有独立肖像的手牌底板启用虹彩和后景视差。整图按钮沿用定向箔光。</summary>
        private bool _iridescent;
        /// <summary>插画层的深度是卡片短边的比例，正值使它随倾角比纸面多移动一点。</summary>
        private float _relief;

        /// <summary>装配阶段记录图层用途。底板坐标由已有 ArcaneImageCoordinates 写入，不改变 UV0。</summary>
        internal void Bind(CardFoilInteraction owner, Graphic layer, bool raised, bool iridescent)
        {
            _owner = owner;
            _foil = layer == owner.Face;
            _iridescent = _foil && iridescent;
            _relief = raised ? 0.12f : 0f;
            layer.SetVerticesDirty();
        }

        /// <summary>由 UGUI 在需要重建本图层时调用。只在悬停时投影，并给底板提交对应的反光参数。</summary>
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
            Vector2 foil = _foil ? FoilInput() : Vector2.zero;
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
                    // UV1.xy 保留牌面坐标。另两个分量负责悬停强度和这张卡的反光位置。
                    vertex.uv1.z = foil.x;
                    vertex.uv1.w = foil.y;
                }
                vertices.SetUIVertex(vertex, i);
            }
        }

        /// <summary>给底板编码已平滑的 0～1 指针。虹彩使用已有 UV1，不给整张 Canvas 增加顶点通道。</summary>
        private Vector2 FoilInput()
        {
            Vector2 pointer = _owner.Tilt * 0.5f + Vector2.one * 0.5f;
            if (_iridescent)
            {
                // 纵向量化为 128 档并占偶数整数段，横向保留在段起点后的 [0,1] 内。
                // 虹彩权重存入 UV1.w 的 -3 到 -2，和原箔光的 -1 到 0 留出插值误差空间。
                float row = Mathf.Round(pointer.y * 127f);
                return new Vector2(row * 2f + pointer.x, -2f - _owner.Weight);
            }
            return new Vector2(pointer.x + pointer.y * 0.48f, -_owner.Weight);
        }
    }
}
