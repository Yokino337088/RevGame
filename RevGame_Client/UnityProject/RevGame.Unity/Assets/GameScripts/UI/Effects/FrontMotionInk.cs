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

        /// <summary>只有原图形内容不变时才能直接重投影。真正的 uGUI 重建会在 ModifyMesh 中重新拍快照。</summary>
        private FrontMotionMesh _surface;
        /// <summary>超出顶点预算、带后置修改器或池已满时继续由原有顶点链绘制。</summary>
        private bool _fallback;

        /// <summary>解除上次持有的网格，避免隐藏的图面占用预算。</summary>
        private void ReturnMesh()
        {
            _surface?.Return();
            _surface = null;
        }

        /// <summary>在下一次激活之前让出缓存；重新显示会随 uGUI 的正常重建重新捕获。</summary>
        protected override void OnDisable()
        {
            ReturnMesh();
            base.OnDisable();
        }

        /// <summary>复用同一播放器在隐藏阶段取得的源顶点，不为正式入场再要求一次排字。</summary>
        internal bool BelongsTo(FrontMotionPlayer owner)
        {
            return _owner == owner && _layer != null;
        }

        /// <summary>绑定当前图形的表现层，不增加 UI 节点。</summary>
        internal void Bind(FrontMotionPlayer owner, FrontMotionPlayer.Layer layer)
        {
            ReturnMesh();
            _owner = owner;
            _layer = layer;
            _fallback = false;
            graphic.SetVerticesDirty();
        }

        /// <summary>原图未变时只更新顶点通道，避免 Text、九宫格和 Shadow 每帧重新生成。</summary>
        internal void Refresh(FrontMotionPlayer owner)
        {
            if (_owner != owner || !isActiveAndEnabled || graphic == null || !graphic.isActiveAndEnabled)
            {
                return;
            }
            if (_surface != null && _layer.Pivot != null)
            {
                Projection(out float scale, out Vector3 translation);
                _surface.Submit(graphic.canvasRenderer, scale, translation, _layer.Alpha);
            }
            else if (_fallback)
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
            if (graphic != null && graphic.isActiveAndEnabled)
            {
                if (_surface != null)
                {
                    // CanvasRenderer 像接收 uGUI 共用工作网格一样接收数据副本，随后即可归还缓存。
                    // 有文字或切片更新排在这一帧时，原有重建仍会照常覆盖这一份静止图。
                    _surface.Submit(graphic.canvasRenderer, 1f, Vector3.zero, 1f);
                }
                else
                {
                    graphic.SetVerticesDirty();
                }
            }
            ReturnMesh();
            _layer = null;
            _owner = null;
        }

        /// <summary>把层中心与方向换算到当前图形坐标，随父布局变化更新。纯淡入不用变换坐标。</summary>
        private void Projection(out float scale, out Vector3 translation)
        {
            float rest = 1f - _layer.Position;
            scale = 1f - _layer.Shrink * rest;
            if (_layer.Fixed)
            {
                translation = Vector3.zero;
                return;
            }
            RectTransform pivot = _layer.Pivot;
            Transform node = transform;
            translation = pivot == node
                ? (Vector3)_layer.Offset * rest + (Vector3)pivot.rect.center * (1f - scale)
                : node.InverseTransformPoint(_layer.WorldCenter) * (1f - scale)
                    + node.InverseTransformVector(_layer.WorldOffset) * rest;
        }

        /// <summary>首次绘制和文字、图集、布局、按压等正常刷新时重取源数据。不得跳过排在本效果之后的修改器。</summary>
        public override void ModifyMesh(VertexHelper vertices)
        {
            if (_layer == null || _layer.Pivot == null || !IsActive())
            {
                return;
            }
            if (vertices.currentVertCount == 0)
            {
                ReturnMesh();
                return;
            }
            if (!_fallback && vertices.currentVertCount <= FrontMotionMesh.VertexLimit && _owner.CanCache(graphic))
            {
                _surface ??= FrontMotionMesh.Rent();
                _surface?.Capture(vertices);
            }
            else
            {
                ReturnMesh();
            }
            _fallback = _surface == null;
            // 首次重建可能发生在布局更新之后，不能沿用提交之前的坐标。
            _layer.Project();
            Projection(out float scale, out Vector3 translation);
            UIVertex vertex = default;
            for (int index = 0; index < vertices.currentVertCount; index++)
            {
                vertices.PopulateUIVertex(ref vertex, index);
                _surface?.Remember(index, in vertex);
                vertex.position = vertex.position * scale + translation;
                vertex.color.a = (byte)Mathf.RoundToInt(vertex.color.a * _layer.Alpha);
                vertices.SetUIVertex(vertex, index);
            }
        }
    }
}
