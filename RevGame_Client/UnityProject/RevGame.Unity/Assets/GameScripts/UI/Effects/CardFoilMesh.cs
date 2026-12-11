using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>只变形此 Graphic 的已生成顶点。留给 Button 的 RectTransform 和图集采样坐标保持原值。</summary>
    internal sealed class CardFoilMesh : BaseMeshEffect
    {
        /// <summary>与 CardWood 共享的静置相位档数。悬停时把相位档放进 UV1.z 的整数部分。</summary>
        private const float WoodPhaseCount = 32f;
        /// <summary>父级卡片持有唯一的鼠标姿态和投影中心。</summary>
        private CardFoilInteraction _owner;
        /// <summary>只有底板顶点携带流光参数，插画和文字仍用各自材质。</summary>
        private bool _face;
        /// <summary>插画层的深度是卡片短边的比例。正值使插画随倾角比木板多移动一点。</summary>
        private float _relief;

        /// <summary>装配阶段记录图层用途。底板坐标由已有 ArcaneImageCoordinates 写入，不改变 UV0。</summary>
        internal void Bind(CardFoilInteraction owner, Graphic layer, bool raised)
        {
            _owner = owner;
            _face = layer == owner.Face;
            _relief = raised ? 0.12f : 0f;
            layer.SetVerticesDirty();
        }

        /// <summary>由 UGUI 在需要重建本图层时调用。只在悬停时投影，木面底板保留原扫光相位并携带鼠标投影。</summary>
        public override void ModifyMesh(VertexHelper vertices)
        {
            if (_owner == null || !IsActive() || vertices.currentVertCount == 0)
            {
                return;
            }
            if (_owner.Weight <= 0f)
            {
                if (_face && !_owner.WoodFinish)
                {
                    MarkRestingFormation(vertices);
                }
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
            int count = vertices.currentVertCount;
            UIVertex vertex = default;
            for (int i = 0; i < count; i++)
            {
                vertices.PopulateUIVertex(ref vertex, i);
                Vector3 original = toCard.MultiplyPoint3x4(vertex.position);
                Vector3 rotated = rotation * new Vector3(original.x - center.x, original.y - center.y, 0f);
                float scale = focal / (focal - rotated.z);
                // 木板用完整投影。肖像的额外位移来自图层高出木板后的旋转，原始图集 UV 不参与计算。
                var projected = new Vector3(center.x + (rotated.x + relief.x) * scale,
                    center.y + (rotated.y + relief.y) * scale, original.z);
                vertex.position = toLayer.MultiplyPoint3x4(projected);
                if (_face)
                {
                    // 木面悬停时把指针斜轴的一半写进小数部分。轴最大为 1.42，乘半后不会进位。
                    // 整数部分保留原槽位相位，进入悬停和退出时，经过卡面的扫光不会突然跳到另一边。
                    vertex.uv1.z = _owner.WoodFinish
                        ? Mathf.Floor(vertex.uv1.z * WoodPhaseCount) + sheen.x * 0.5f
                        : sheen.x;
                    vertex.uv1.w = sheen.y;
                }
                vertices.SetUIVertex(vertex, i);
            }
        }

        /// <summary>圣坛卡归位后保留底图生成的原扫光相位，用 -2 标记圣坛材质分支。</summary>
        private static void MarkRestingFormation(VertexHelper vertices)
        {
            UIVertex vertex = default;
            for (int i = 0; i < vertices.currentVertCount; i++)
            {
                vertices.PopulateUIVertex(ref vertex, i);
                vertex.uv1.w = -2f;
                vertices.SetUIVertex(vertex, i);
            }
        }

        /// <summary>把平滑后的指针投影到各自光轴。手牌的负权重是 0 至 -1，圣坛额外偏移 -2。</summary>
        private Vector2 SheenInput()
        {
            Vector2 pointer = _owner.Tilt * 0.5f + Vector2.one * 0.5f;
            // 纵向权重和 Shader 对应分支的斜轴一致，保证反光中心跟随指针。
            float slope = _owner.WoodFinish ? 0.42f : 0.48f;
            float modeOffset = _owner.WoodFinish ? 0f : -2f;
            return new Vector2(pointer.x + pointer.y * slope, modeOffset - _owner.Weight);
        }
    }
}
