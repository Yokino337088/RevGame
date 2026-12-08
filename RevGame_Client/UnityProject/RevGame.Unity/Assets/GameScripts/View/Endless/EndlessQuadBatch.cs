#if UNITY_EDITOR || (UNITY_ANDROID && (DEVELOPMENT_BUILD || REV_AUTOMATION))
#define REV_HORDE_RENDER_CHECKS
#endif
using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace RevGame.Endless
{
    /// <summary>无尽外围身体和血条共用的批次。CPU 可在工作线程展开顶点，GPU 路径上传端点，竞技场负责回收。</summary>
    internal sealed partial class EndlessQuadBatch
    {
        /// <summary>主线程提交时临时展开四角。身体和血条依次把数据复制进各自的 Mesh，可共用这份草稿。</summary>
        internal sealed class UploadBuffer
        {
            /// <summary>流 0 的四角或起点，提交完成后即可由另一批覆盖。</summary>
            internal readonly Vector3[] Positions;
            /// <summary>高档设备才有流 2 的端点草稿。两批读同一份容量，各自拥有原生顶点。</summary>
            internal readonly Vector4[] GpuEndpoints;

            /// <summary>按本局总槽位一次准备，整个在场期间不会重新扩容。</summary>
            internal UploadBuffer(int capacity, bool gpuCapable)
            {
                Positions = new Vector3[capacity * 4];
                if (gpuCapable)
                {
                    GpuEndpoints = new Vector4[Positions.Length];
                }
            }
        }

        /// <summary>按绘制顺序存的一枚方块。只在新样本或绘制归属变化时更新。</summary>
        private struct QuadMotion
        {
            /// <summary>插值起始中心，单位棋格。</summary>
            internal Vector2 From;
            /// <summary>本段目标中心，达到终点后使用这个精确值。</summary>
            internal Vector2 To;
            /// <summary>从起点到终点的偏移，更新样本时算一次。</summary>
            internal Vector2 Delta;
            /// <summary>方块的半宽和半高，血条及大体型在建批次时决定。</summary>
            internal Vector2 Extent;
            /// <summary>方块原本的渲染深度，位置补间不改变它。</summary>
            internal float Z;

            /// <summary>两条 CPU 路径共用相同的补间公式。端点帧直接读取目标值。</summary>
            internal Vector2 CenterAt(float blend)
            {
                return blend < 1f ? From + Delta * blend : To;
            }
        }

        /// <summary>顶点的外观流布局。顺序与 Attributes 的流 1 一致，颜色用浮点以保留血条填充精度。</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Appearance
        {
            /// <summary>顶点颜色。血条将剩余生命比例存于 Alpha。</summary>
            public Color Color;
            /// <summary>图集或血条材质使用的归一化纹理坐标。</summary>
            public Vector2 Uv;
        }

        /// <summary>流 0 存位置，可随表现帧上传。流 1 存颜色和 UV，在显示内容变化时上传。</summary>
        private static readonly VertexAttributeDescriptor[] Attributes =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.Float32, 4, stream: 1),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2, stream: 1)
        };

        /// <summary>显卡插值额外读取流 2。前两流保持原布局，让小批次仍能只提交 CPU 位置。</summary>
        private static readonly VertexAttributeDescriptor[] GpuAttributes =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.Float32, 4, stream: 1),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2, stream: 1),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4, stream: 2)
        };

        /// <summary>延续外围网格原有的保守包围盒，包含出生路线、盘外移动、棋盘及血条高度。</summary>
        internal static readonly Bounds ArenaBounds = new Bounds(new Vector3(4, 4, 0), new Vector3(40, 40, 10));

        /// <summary>提交时复用的局部坐标缓冲，单位格。竞技场让两个批次共享同一份草稿。</summary>
        private readonly Vector3[] _positions;
        /// <summary>已紧凑排列的位移数据。普通表现帧无需查询槽身份、血量、材质或大小。</summary>
        private readonly QuadMotion[] _motion;
        /// <summary>同样容量的外观缓冲。稳定的相对顺序允许连续表现帧复用它。</summary>
        private readonly Appearance[] _appearance;

        /// <summary>可选流 2，每顶点保存目标中心 XY 和相对中心的四角偏移 ZW，单位格。低能力设备不分配。</summary>
        private readonly Vector4[] _gpuEndpoints;
        /// <summary>交给同一竞技场的血条批次。队列、外观和网格仍归各批自己持有。</summary>
        internal UploadBuffer Upload { get; }

        /// <summary>上一批的位置含义是否为 GPU 起点。路径切换时强制重写，避免把中心按四角绘制。</summary>
        private bool _submittedOnGpu;

        /// <summary>是否拥有 GPU 所需的流 2。竞技场只有在身体和血条都支持时才允许选择 GPU。</summary>
        internal bool CanInterpolateOnGpu => _gpuEndpoints != null;

        /// <summary>已设置到子网格的方块数。初始化为 -1，保证第一次写入得到空索引范围。</summary>
        private int _submitted = -1;
#if REV_HORDE_RENDER_CHECKS
        /// <summary>同一布局下每个方块每次提交的位置字节数，供隔离测量读取。</summary>
        internal const int PositionBytesPerQuad = 4 * 3 * sizeof(float);
        /// <summary>同一布局下每个方块每次提交的颜色与 UV 字节数，涵盖四顶点。</summary>
        internal const int AppearanceBytesPerQuad = 4 * 6 * sizeof(float);
        /// <summary>GPU 路径每个四边形新增的端点流字节数，用于量化实际提交。</summary>
        private const int EndpointsBytesPerQuad = 4 * 4 * sizeof(float);
        /// <summary>本次提交的几何字节数，包含按需写入的 GPU 端点。仅更新插值参数时为零。</summary>
        internal int LastPositionBytes
        {
            get;
            private set;
        }
        /// <summary>本次提交的颜色和 UV 字节数。沿用原有外观变化门禁。</summary>
        internal int LastAppearanceBytes
        {
            get;
            private set;
        }
        /// <summary>上次提交的活动方块数，仅用于开发测试验证实际上传范围。</summary>
        internal int SubmittedCount => _submitted;
        /// <summary>本次位置数据是否来自工作线程任务，只在实际提交后记录。</summary>
        internal bool LastUsedCpuJobs { get; private set; }
#endif

        /// <summary>由竞技场挂到既有 MeshFilter 上。材质、排序与对象池归属都由竞技场维护。</summary>
        internal Mesh Mesh
        {
            get;
        }

        /// <summary>初始化固定容量缓冲。只有设备和实际材质都允许时预留端点流，索引始终使用 16 位原有布局。</summary>
        internal EndlessQuadBatch(int capacity, string name, bool gpuCapable = false, UploadBuffer upload = null)
        {
            ushort[] indices = CreateIndices(capacity);
            Upload = upload ?? new UploadBuffer(capacity, gpuCapable);
            _positions = Upload.Positions;
            _gpuEndpoints = gpuCapable ? Upload.GpuEndpoints : null;
            if (_positions.Length != capacity * 4 || (gpuCapable && _gpuEndpoints == null))
            {
                throw new ArgumentException("共用提交缓冲与外围网格容量或布局不一致", nameof(upload));
            }
            _motion = new QuadMotion[capacity];
            _appearance = new Appearance[capacity * 4];
            Mesh = new Mesh { name = name };
            try
            {
                Mesh.MarkDynamic();
                Mesh.SetVertexBufferParams(_positions.Length, gpuCapable ? GpuAttributes : Attributes);
                Mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt16);
                Mesh.SetIndexBufferData(indices, 0, 0, indices.Length);
                Mesh.subMeshCount = 1;
                Submit(0);
                Mesh.bounds = ArenaBounds;
            }
            catch
            {
                // 初始化时还没有竞技场接管 Mesh。原生缓冲创建失败时由本构造入口释放，再交给场景装配报错。
                UnityEngine.Object.Destroy(Mesh);
                throw;
            }
        }

        /// <summary>构造固定容量的四角索引。敌潮和局部效果沿用相同绕序，绘制时只需截取实际范围。</summary>
        internal static ushort[] CreateIndices(int capacity)
        {
            if (capacity <= 0 || capacity > ushort.MaxValue / 4)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity));
            }
            var indices = new ushort[capacity * 6];
            for (int quad = 0; quad < capacity; quad++)
            {
                int vertex = quad * 4;
                int index = quad * 6;
                indices[index] = (ushort)vertex;
                indices[index + 1] = (ushort)(vertex + 1);
                indices[index + 2] = (ushort)(vertex + 2);
                indices[index + 3] = (ushort)vertex;
                indices[index + 4] = (ushort)(vertex + 2);
                indices[index + 5] = (ushort)(vertex + 3);
            }
            return indices;
        }

        /// <summary>重建时从槽 0 连续写入轨迹、大小和外观。后续补间直接消费这份紧凑队列。</summary>
        internal void Write(int quad, Vector2 from, Vector2 to, float halfWidth, float halfHeight, float z, Vector4 uv, Color color)
        {
            _motion[quad] = new QuadMotion { From = from, To = to, Delta = to - from, Extent = new Vector2(halfWidth, halfHeight), Z = z };
            _parallelMotionDirty = true;
            int start = quad * 4;
            _appearance[start] = new Appearance { Uv = new Vector2(uv.x, uv.y), Color = color };
            _appearance[start + 1] = new Appearance { Uv = new Vector2(uv.z, uv.y), Color = color };
            _appearance[start + 2] = new Appearance { Uv = new Vector2(uv.z, uv.w), Color = color };
            _appearance[start + 3] = new Appearance { Uv = new Vector2(uv.x, uv.w), Color = color };
        }

        /// <summary>生成一枚方块四角的位置顶点，保持原有绕序。</summary>
        private void WritePosition(int quad, float x, float y, float halfWidth, float halfHeight, float z)
        {
            int start = quad * 4;
            _positions[start] = new Vector3(x - halfWidth, y - halfHeight, z);
            _positions[start + 1] = new Vector3(x + halfWidth, y - halfHeight, z);
            _positions[start + 2] = new Vector3(x + halfWidth, y + halfHeight, z);
            _positions[start + 3] = new Vector3(x - halfWidth, y + halfHeight, z);
        }

        /// <summary>主线程提交当前帧的顶点。CPU 优先消费同帧作业写出的四角，GPU 继续只在样本或路径变化时上传端点。</summary>
        internal void Submit(int count, float blend = 1f, bool appearanceChanged = false, bool onGpu = false)
        {
            onGpu = onGpu && CanInterpolateOnGpu;
            bool rangeChanged = _submitted != count;
#if REV_HORDE_RENDER_CHECKS
            LastPositionBytes = 0;
            LastAppearanceBytes = 0;
#endif
            // 同一批数据至此才被 Mesh 读取。清空或切换路径时也要收回任务，避免下帧覆盖仍在写的缓冲。
            bool usedCpuJobs = UploadPreparedCpuPositions(onGpu ? 0 : count, blend);
#if REV_HORDE_RENDER_CHECKS
            LastUsedCpuJobs = usedCpuJobs;
#endif
            if (count > 0 && (!onGpu || appearanceChanged || rangeChanged || !_submittedOnGpu))
            {
                if (onGpu)
                {
                    UploadGpuEndpoints(count);
                }
                else if (!usedCpuJobs)
                {
                    // 每个槽只插值一次中心，再沿原绕序展开。端点帧直接使用原目标值。
                    for (int quad = 0; quad < count; quad++)
                    {
                        ref readonly QuadMotion motion = ref _motion[quad];
                        Vector2 position = motion.CenterAt(blend);
                        WritePosition(quad, position.x, position.y, motion.Extent.x, motion.Extent.y, motion.Z);
                    }
                }
                if (!usedCpuJobs)
                {
                    // 同步复制进本 Mesh，另一批之后才可覆盖共用草稿。
                    Mesh.SetVertexBufferData(_positions, 0, 0, count * 4, stream: 0, flags: MeshUpdateFlags.DontRecalculateBounds);
                }
#if REV_HORDE_RENDER_CHECKS
                LastPositionBytes = count * (PositionBytesPerQuad + (onGpu ? EndpointsBytesPerQuad : 0));
#endif
            }
            if (count > 0 && (appearanceChanged || rangeChanged))
            {
                Mesh.SetVertexBufferData(_appearance, 0, 0, count * 4, stream: 1, flags: MeshUpdateFlags.DontRecalculateBounds);
#if REV_HORDE_RENDER_CHECKS
                LastAppearanceBytes = count * AppearanceBytesPerQuad;
#endif
            }
            _submittedOnGpu = onGpu && count > 0;
            if (!rangeChanged)
            {
                return;
            }
            var range = new SubMeshDescriptor(0, count * 6)
            {
                firstVertex = 0,
                vertexCount = count * 4,
                bounds = ArenaBounds
            };
            Mesh.SetSubMesh(0, range, MeshUpdateFlags.DontRecalculateBounds);
            _submitted = count;
        }

        /// <summary>按原四角顺序保存位置起点与端点。显卡先插值中心再加局部偏移，深度、颜色和 UV 与 CPU 路径相同。</summary>
        private void UploadGpuEndpoints(int count)
        {
            for (int quad = 0; quad < count; quad++)
            {
                ref readonly QuadMotion motion = ref _motion[quad];
                int start = quad * 4;
                var center = new Vector3(motion.From.x, motion.From.y, motion.Z);
                _positions[start] = _positions[start + 1] = _positions[start + 2] = _positions[start + 3] = center;
                float x = motion.To.x, y = motion.To.y;
                float w = motion.Extent.x, h = motion.Extent.y;
                _gpuEndpoints[start] = new Vector4(x, y, -w, -h);
                _gpuEndpoints[start + 1] = new Vector4(x, y, w, -h);
                _gpuEndpoints[start + 2] = new Vector4(x, y, w, h);
                _gpuEndpoints[start + 3] = new Vector4(x, y, -w, h);
            }
            Mesh.SetVertexBufferData(_gpuEndpoints, 0, 0, count * 4, stream: 2, flags: MeshUpdateFlags.DontRecalculateBounds);
        }
    }
}
