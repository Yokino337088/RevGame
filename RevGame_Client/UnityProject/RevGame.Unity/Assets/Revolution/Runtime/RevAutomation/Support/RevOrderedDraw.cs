#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Revolution
{
    /// <summary>编辑器离屏实验共用的保序网格。由调用者提供原始顺序，跨外部对象必须显式断开。只合并相邻兼容段。</summary>
    public sealed class RevOrderedDraw : IDisposable
    {
        /// <summary>一个材质段。不同段独占网格，防止下一段覆盖已经交给命令缓冲的顶点。</summary>
        private sealed class Segment
        {
            /// <summary>只在首次扩容时创建，归整个绘制器所有。</summary>
            internal readonly Mesh Geometry = new Mesh { name = "保序绘制实验", hideFlags = HideFlags.HideAndDontSave };
            /// <summary>世界坐标顶点。</summary>
            internal readonly List<Vector3> Positions = new List<Vector3>();
            /// <summary>原图集纹理坐标。</summary>
            internal readonly List<Vector2> Uvs = new List<Vector2>();
            /// <summary>每个顶点独立保留原颜色与透明度。</summary>
            internal readonly List<Color> Colors = new List<Color>();
            /// <summary>按加入顺序写入的三角形。</summary>
            internal readonly List<int> Indices = new List<int>();
            /// <summary>仅用于本段的纹理与局部图集矩形。</summary>
            internal readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();
            /// <summary>渲染状态绑定到原共享材质。</summary>
            internal Material Material;
            /// <summary>当前纹理页，换页必须断开。</summary>
            internal Texture Page;
            /// <summary>共享材质的局部纹理参数。</summary>
            internal Vector4 Region;
            /// <summary>上次完整提交的顶点数。未上传的中间帧不能把旧网格标成有效。</summary>
            internal int Uploaded;
            /// <summary>本地纹理坐标偏离显卡内容后，直到成功上传才复位。</summary>
            internal bool UvDirty;

            /// <summary>只更新改变的角，保留高水位容量以便下一批复用。</summary>
            internal void SetUv(int index, Vector2 value)
            {
                if (index == Uvs.Count)
                {
                    Uvs.Add(value);
                }
                else if (Uvs[index].Equals(value))
                {
                    return;
                }
                else
                {
                    Uvs[index] = value;
                }
                UvDirty = true;
            }

            /// <summary>释放本次输入的引用并保留容量。</summary>
            internal void Reset()
            {
                Positions.Clear();
                Colors.Clear();
                Properties.Clear();
                Material = null;
                Page = null;
            }
        }

        /// <summary>仅限本窗口复用，结束时释放所有原生网格。</summary>
        private readonly List<Segment> _segments = new List<Segment>();
        /// <summary>可追加的最后一段，遇到屏障立即清空。</summary>
        private Segment _last;
        /// <summary>本批有效段数，也是显式提交次数。</summary>
        public int Count { get; private set; }
        /// <summary>本轮实际写入的四边形数量。</summary>
        public int Quads { get; private set; }
        /// <summary>允许同一段复用上一批的索引和纹理坐标，默认关闭以便成对测量。</summary>
        public bool ReuseGeometry { get; set; }
        /// <summary>上一批无需重传静态通道的段数。</summary>
        public int Reused { get; private set; }

        /// <summary>上一轮 GPU 查询已完成后才能复用。清除本批所有材质和贴图引用。</summary>
        public void Begin()
        {
            for (int i = 0; i < Count; i++)
            {
                _segments[i].Reset();
            }
            Reused = Count = Quads = 0;
            Break();
        }

        /// <summary>遇到不能合并的图层、外部渲染器或不同排序组时调用。</summary>
        public void Break()
        {
            _last = null;
        }

        /// <summary>按左下、右下、右上、左上提交世界坐标和对应 UV。业务保证无其他未编码的实例属性。</summary>
        public void Quad(Material material, Texture page, Vector4 region, Color color, Vector3 bl, Vector3 br, Vector3 tr, Vector3 tl,
            Vector2 uvBl, Vector2 uvBr, Vector2 uvTr, Vector2 uvTl)
        {
            if (material == null || page == null)
            {
                throw new ArgumentException("绘制段需要材质和纹理");
            }
            if (_last == null || _last.Material != material || _last.Page != page || !_last.Region.Equals(region) || _last.Positions.Count > 65530)
            {
                if (Count == _segments.Count)
                {
                    _segments.Add(new Segment());
                }
                _last = _segments[Count++];
                _last.Material = material;
                _last.Page = page;
                _last.Region = region;
                _last.Properties.SetTexture("_MainTex", page);
                if (material.HasProperty("_SpriteUV"))
                {
                    _last.Properties.SetVector("_SpriteUV", region);
                }
            }
            int first = _last.Positions.Count;
            _last.Positions.Add(bl);
            _last.Positions.Add(br);
            _last.Positions.Add(tr);
            _last.Positions.Add(tl);
            _last.SetUv(first, uvBl);
            _last.SetUv(first + 1, uvBr);
            _last.SetUv(first + 2, uvTr);
            _last.SetUv(first + 3, uvTl);
            for (int i = 0; i < 4; i++)
            {
                _last.Colors.Add(color);
            }
            // 同一段的四角绕序固定，只追加容量不够的后缀。
            if (_last.Indices.Count == first / 4 * 6)
            {
                _last.Indices.Add(first);
                _last.Indices.Add(first + 2);
                _last.Indices.Add(first + 1);
                _last.Indices.Add(first);
                _last.Indices.Add(first + 3);
                _last.Indices.Add(first + 2);
            }
            Quads++;
        }

        /// <summary>在时间戳之前准备网格，调用方单独记录 CPU 构建成本。</summary>
        public void Upload()
        {
            for (int i = 0; i < Count; i++)
            {
                var segment = _segments[i];
                var mesh = segment.Geometry;
                int count = segment.Positions.Count;
                bool same = ReuseGeometry && segment.Uploaded == count;
                if (!same)
                {
                    mesh.Clear();
                }
                mesh.SetVertices(segment.Positions);
                mesh.SetColors(segment.Colors);
                if (!same || segment.UvDirty)
                {
                    mesh.SetUVs(0, segment.Uvs, 0, count);
                }
                else
                {
                    Reused++;
                }
                if (!same)
                {
                    mesh.SetTriangles(segment.Indices, 0, count / 4 * 6, 0);
                }
                segment.UvDirty = false;
                segment.Uploaded = count;
            }
        }

        /// <summary>按原段顺序绘制，调用前由宿主指定离屏目标和相机矩阵。</summary>
        public void Draw(CommandBuffer commands)
        {
            for (int i = 0; i < Count; i++)
            {
                var segment = _segments[i];
                commands.DrawMesh(segment.Geometry, Matrix4x4.identity, segment.Material, 0, 0, segment.Properties);
            }
        }

        /// <summary>停止并清空所有临时网格，允许重复退出。</summary>
        public void Dispose()
        {
            Begin();
            foreach (var segment in _segments)
            {
                UnityEngine.Object.Destroy(segment.Geometry);
            }
            _segments.Clear();
        }
    }
}
#endif
