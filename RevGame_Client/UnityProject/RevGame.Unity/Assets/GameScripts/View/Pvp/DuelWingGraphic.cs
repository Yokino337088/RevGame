using UnityEngine;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>鸦宴专用后景层。羽翼和地面法阵排在两名角色背后，前景粒子仍使用同一时钟。</summary>
    [ExecuteAlways]
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class DuelWingGraphic : MaskableGraphic
    {
        // 双席共用的施法数据来源，与舞台一同创建和回收。
        private DuelRavenGraphic _owner;
        // 两席都结束鸦宴后只需清空一次。
        private bool _visible;

        // 在角色之前插入，复用前景的坐标和材质。
        internal void Initialize(DuelRavenGraphic owner, Transform firstActor)
        {
            _owner = owner;
            useLegacyMeshGeneration = false;
            raycastTarget = false;
            material = owner.material;
            rectTransform.SetParent(firstActor.parent, false);
            rectTransform.SetSiblingIndex(firstActor.GetSiblingIndex());
            rectTransform.anchorMin = rectTransform.anchorMax = owner.rectTransform.anchorMin;
            rectTransform.anchoredPosition = Vector2.zero;
            rectTransform.sizeDelta = owner.rectTransform.sizeDelta;
        }

        // 仅在羽翼可见或刚消失时重交网格。
        internal void Present(bool visible)
        {
            if (_visible || visible)
            {
                SetVerticesDirty();
            }
            _visible = visible;
        }

        // 每个画布周期按相同的角色锚点绘制两席羽翼。
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_visible && _owner != null)
            {
                _owner.DrawWings(mesh);
            }
        }
    }
}
