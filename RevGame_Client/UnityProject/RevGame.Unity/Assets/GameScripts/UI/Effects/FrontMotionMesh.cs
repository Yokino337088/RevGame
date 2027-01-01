using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>
    /// 在一次动效内复用 uGUI 已生成的网格。只改位置与透明度，不重新计算字体、切片、描边和索引。
    /// 池中只保留数值缓冲，不持有 Graphic、材质或图集。每个正在绘制的图形独占一个缓冲。
    /// </summary>
    internal sealed class FrontMotionMesh
    {
        /// <summary>只为普通局外图形复用。长文本和复杂插画保留 uGUI 原路径。</summary>
        internal const int VertexLimit = 512;
        /// <summary>最多保留一屏设置的常见图形数量，多出的图形继续走原重绘路径。</summary>
        private const int Limit = 64;
        /// <summary>主线程共享的空闲缓冲，大小受 Limit 限制。</summary>
        private static readonly Stack<FrontMotionMesh> Free = new Stack<FrontMotionMesh>(Limit);
        /// <summary>当前会话已创建的网格数，包含使用中的网格。</summary>
        private static int _created;
        /// <summary>会话结束后仍在归还途中的实例不能回到下一轮池。</summary>
        private static int _session;
        /// <summary>该实例所属的会话。</summary>
        private readonly int _generation = _session;
        /// <summary>从 VertexHelper 取得完整通道，UV、索引等只在真实内容变化时更新。</summary>
        private readonly Mesh _mesh = new Mesh { name = "RevGame.FrontMotion", hideFlags = HideFlags.HideAndDontSave };
        /// <summary>初始顶点和透明度。每帧都从这个基准采样，避免累计误差。</summary>
        private Vector4[] _source;
        /// <summary>本次送给 Canvas 的局部坐标。</summary>
        private Vector3[] _positions;
        /// <summary>保留原来的 RGB，只乘图层透明度。</summary>
        private Color32[] _colors;
        /// <summary>本轮原始有效顶点数。</summary>
        private int _count;
        /// <summary>已提交的图层透明度，后半段停止写入颜色。</summary>
        private float _alpha;
        /// <summary>上一帧的实际位移。</summary>
        private Vector3 _offset;
        /// <summary>上一帧的实际缩放。</summary>
        private float _scale;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>开发态用于核对过场结束后的占用量。只显示当前内存代次。</summary>
        internal static int InUse => _created - Free.Count;
        /// <summary>不引用任何场景对象的空闲网格数量。</summary>
        internal static int Idle => Free.Count;
#endif

        /// <summary>空闲池没有合适缓冲时按需创建，超过预算则降级。</summary>
        internal static FrontMotionMesh Rent()
        {
            if (Free.Count > 0)
            {
                return Free.Pop();
            }
            if (_created >= Limit)
            {
                return null;
            }
            var surface = new FrontMotionMesh();
            surface._mesh.MarkDynamic();
            _created++;
            return surface;
        }

        /// <summary>只在图形结束或停用后归还，不能同时供两个图形修改。</summary>
        internal void Return()
        {
            if (_session == _generation)
            {
                Free.Push(this);
            }
            else
            {
                Object.Destroy(_mesh);
            }
        }

        /// <summary>退出游戏或收到内存压力通知时回收所有空闲网格，活跃网格在本次动效结束时回收。</summary>
        internal static void Clear()
        {
            ++_session;
            _created = 0;
            while (Free.Count > 0)
            {
                Object.Destroy(Free.Pop()._mesh);
            }
        }

        /// <summary>在原图形及已有描边生成之后留存完整网格。只在内容重建时重取，动画采样不走此处。</summary>
        internal void Capture(VertexHelper vertices)
        {
            _count = vertices.currentVertCount;
            if (_source == null || _source.Length < _count)
            {
                int size = Mathf.NextPowerOfTwo(_count);
                _source = new Vector4[size];
                _positions = new Vector3[size];
                _colors = new Color32[size];
            }
            vertices.FillMesh(_mesh);
            // 上一轮已提交的是 UI 本身的首帧，下一帧必须完整写入一次。
            _alpha = -1f;
            _offset = Vector3.zero;
            _scale = -1f;
            UIVertex vertex = default;
            for (int i = 0; i < _count; i++)
            {
                vertices.PopulateUIVertex(ref vertex, i);
                Vector3 point = vertex.position;
                _source[i] = new Vector4(point.x, point.y, point.z, vertex.color.a);
                _colors[i] = vertex.color;
            }
        }

        /// <summary>沿用独立顶点流，静止的通道不重复写。只向本图形原有的 CanvasRenderer 提交。</summary>
        internal void Submit(CanvasRenderer renderer, float scale, Vector3 offset, float alpha)
        {
            bool positions = _scale != scale || _offset != offset;
            bool colors = _alpha != alpha;
            if (!positions && !colors)
            {
                return;
            }
            if (positions)
            {
                for (int i = 0; i < _count; i++)
                {
                    _positions[i] = (Vector3)_source[i] * scale + offset;
                }
                _mesh.SetVertices(_positions, 0, _count);
                _scale = scale;
                _offset = offset;
            }
            if (colors)
            {
                for (int i = 0; i < _count; i++)
                {
                    _colors[i].a = (byte)Mathf.RoundToInt(_source[i].w * alpha);
                }
                _mesh.SetColors(_colors, 0, _count);
                _alpha = alpha;
            }
            renderer.SetMesh(_mesh);
        }
    }
}
