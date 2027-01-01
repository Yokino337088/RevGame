using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>只修改 uGUI 本次生成的顶点。动画结束后下一次重建直接使用原图，不写 RectTransform。</summary>
    [DisallowMultipleComponent]
    internal sealed class FrontMotionInk : BaseMeshEffect
    {
        /// <summary>新开的局部动画可以接管原面板的图形。</summary>
        private FrontMotionPlayer _owner;
        /// <summary>所在层的同步位移和透明度。</summary>
        private FrontMotionPlayer.Layer _layer;

        /// <summary>绑定当前图形的表现层，不增加 UI 节点。</summary>
        internal void Bind(FrontMotionPlayer owner, FrontMotionPlayer.Layer layer)
        {
            _owner = owner;
            _layer = layer;
        }

        /// <summary>只在可见并且仍归当前播放器时请求更新。</summary>
        internal void Refresh(FrontMotionPlayer owner)
        {
            if (_owner == owner && isActiveAndEnabled && graphic != null)
            {
                graphic.SetVerticesDirty();
            }
        }

        /// <summary>还原未变换的网格，不覆盖更新的子页状态。</summary>
        internal void Release(FrontMotionPlayer owner)
        {
            if (_owner != owner)
            {
                return;
            }
            Refresh(owner);
            _layer = null;
            _owner = null;
        }

        /// <summary>把层中心与偏移向量换算到自身局部空间，确保图标和文字随同一面层运动。</summary>
        public override void ModifyMesh(VertexHelper vertices)
        {
            if (_layer == null || _layer.Pivot == null || !IsActive())
            {
                return;
            }
            RectTransform pivot = _layer.Pivot;
            Vector3 center = transform.InverseTransformPoint(pivot.TransformPoint(pivot.rect.center));
            float rest = 1f - _layer.Position;
            Vector3 offset = transform.InverseTransformVector(pivot.TransformVector(_layer.Offset)) * rest;
            float scale = 1f - _layer.Shrink * rest;
            Vector3 translation = offset + center * (1f - scale);
            UIVertex vertex = default;
            for (int index = 0; index < vertices.currentVertCount; index++)
            {
                vertices.PopulateUIVertex(ref vertex, index);
                vertex.position = vertex.position * scale + translation;
                vertex.color.a = (byte)Mathf.RoundToInt(vertex.color.a * _layer.Alpha);
                vertices.SetUIVertex(vertex, index);
            }
        }
    }
}
