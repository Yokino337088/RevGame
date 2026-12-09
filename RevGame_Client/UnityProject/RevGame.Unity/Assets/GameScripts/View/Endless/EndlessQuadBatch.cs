#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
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

        /// <summary>连续四边形范围，右端不包含在内。默认值表示没有需要重写的数据。</summary>
        private struct QuadRange
        {
            /// <summary>第一个需要提交的四边形序号。</summary>
            internal int First;
            /// <summary>最后一个需要提交的四边形之后的序号。</summary>
            internal int End;
            /// <summary>此范围内的四边形数量。</summary>
            internal int Count => End - First;

            /// <summary>合并待提交范围。隔开的变化合成一次调用，避免为零散顶点多次跨过 Mesh 接口。</summary>
            internal void Include(int first, int end)
            {
                if (first >= end)
                {
                    return;
                }
                if (Count == 0)
                {
                    First = first;
                    End = end;
                    return;
                }
                First = Math.Min(First, first);
                End = Math.Max(End, end);
            }

            /// <summary>把待写范围限制在本帧实际使用的网格内。已撤掉的尾部暂不提交。</summary>
            internal QuadRange KeepPrefix(int count)
            {
                return new QuadRange { First = Math.Min(First, count), End = Math.Min(End, count) };
            }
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
        /// <summary>最近一次提交以来，轨迹、半径或深度变过的范围。</summary>
        private QuadRange _motionChanges;
        /// <summary>最近一次提交以来，图集坐标或颜色变过的范围，含血条编码在透明度中的生命比例。</summary>
        private QuadRange _appearanceChanges;
        /// <summary>当前可画范围内所有非静止轨迹的外接区间。只有插值比例改变时才需要移动这些顶点。</summary>
        private QuadRange _movingQuads;
        /// <summary>计算移动范围时使用的活动数量。增长或收缩后重新核对端点。</summary>
        private int _movingQuadCount = -1;
        /// <summary>有一个槽从移动变为静止或反过来时，重算移动范围。相同轨迹不触发扫描。</summary>
        private bool _movingQuadsDirty;
        /// <summary>上次提交的位置插值比例。位置仍在原处的帧可以沿用原生缓冲。</summary>
        private float _submittedBlend;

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
        /// <summary>本次提交的颜色和 UV 字节数。只包含活动范围内实际上传的区间。</summary>
        internal int LastAppearanceBytes
        {
            get;
            private set;
        }
        /// <summary>上次提交的活动方块数，仅用于开发测试验证实际上传范围。</summary>
        internal int SubmittedCount => _submitted;
        /// <summary>本次位置数据是否来自工作线程任务，只在实际提交后记录。</summary>
        internal bool LastUsedCpuJobs { get; private set; }
        /// <summary>隔离比较旧版整段上传。生产默认关闭，竞技场回收时清除。</summary>
        internal bool ForceFullUploadForChecks { get; set; }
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

        /// <summary>按紧凑绘制序号同步轨迹与外观。精确比较各字段，避免把细微颜色、血条或 UV 变化判成相同。</summary>
        internal void Write(int quad, Vector2 from, Vector2 to, float halfWidth, float halfHeight, float z, Vector4 uv, Color color)
        {
            var extent = new Vector2(halfWidth, halfHeight);
            ref QuadMotion previous = ref _motion[quad];
            if (!previous.From.Equals(from) || !previous.To.Equals(to) || !previous.Extent.Equals(extent) || !previous.Z.Equals(z))
            {
                _movingQuadsDirty |= previous.From.Equals(previous.To) != from.Equals(to);
                previous = new QuadMotion { From = from, To = to, Delta = to - from, Extent = extent, Z = z };
                _motionChanges.Include(quad, quad + 1);
                _parallelMotionDirty = true;
            }

            int start = quad * 4;
            var firstUv = new Vector2(uv.x, uv.y);
            var oppositeUv = new Vector2(uv.z, uv.w);
            if (_appearance[start].Uv.Equals(firstUv) && _appearance[start + 2].Uv.Equals(oppositeUv)
                && _appearance[start].Color.Equals(color))
            {
                return;
            }
            _appearance[start] = new Appearance { Uv = firstUv, Color = color };
            _appearance[start + 1] = new Appearance { Uv = new Vector2(uv.z, uv.y), Color = color };
            _appearance[start + 2] = new Appearance { Uv = oppositeUv, Color = color };
            _appearance[start + 3] = new Appearance { Uv = new Vector2(uv.x, uv.w), Color = color };
            _appearanceChanges.Include(quad, quad + 1);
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

        /// <summary>按变化范围提交实际绘制的数据，切换顶点约定时重写位置流，缩小范围只改索引。</summary>
        internal void Submit(int count, float blend = 1f, bool appearanceChanged = false, bool onGpu = false)
        {
            onGpu = onGpu && CanInterpolateOnGpu;
            bool rangeChanged = _submitted != count;
#if REV_HORDE_RENDER_CHECKS
            LastPositionBytes = 0;
            LastAppearanceBytes = 0;
#endif
            QuadRange positions = onGpu ? GpuPositionChanges(count, appearanceChanged) : CpuPositionChanges(count, blend);
            QuadRange appearance = ActiveChanges(_appearanceChanges, count);
#if REV_HORDE_RENDER_CHECKS
            if (ForceFullUploadForChecks)
            {
                appearance = new QuadRange { End = appearanceChanged || rangeChanged ? count : 0 };
            }
#endif
            // 到提交点才读任务结果。空范围或换 GPU 路径也必须收回同帧任务。
            bool usedCpuJobs = UploadPreparedCpuPositions(onGpu ? default : positions, blend);
#if REV_HORDE_RENDER_CHECKS
            LastUsedCpuJobs = usedCpuJobs;
#endif
            if (positions.Count > 0)
            {
                if (onGpu)
                {
                    UploadGpuEndpoints(positions);
                }
                else if (!usedCpuJobs)
                {
                    // 每个槽只插值一次中心，再沿原绕序展开。端点帧直接使用原目标值。
                    for (int quad = positions.First; quad < positions.End; quad++)
                    {
                        ref readonly QuadMotion motion = ref _motion[quad];
                        Vector2 position = motion.CenterAt(blend);
                        WritePosition(quad, position.x, position.y, motion.Extent.x, motion.Extent.y, motion.Z);
                    }
                }
                if (!usedCpuJobs)
                {
                    // 同步复制进本 Mesh，另一批之后才可覆盖共用草稿。
                    int vertex = positions.First * 4;
                    Mesh.SetVertexBufferData(_positions, vertex, vertex, positions.Count * 4, stream: 0,
                        flags: MeshUpdateFlags.DontRecalculateBounds);
                }
#if REV_HORDE_RENDER_CHECKS
                LastPositionBytes = positions.Count * (PositionBytesPerQuad + (onGpu ? EndpointsBytesPerQuad : 0));
#endif
            }
            if (appearance.Count > 0)
            {
                int vertex = appearance.First * 4;
                Mesh.SetVertexBufferData(_appearance, vertex, vertex, appearance.Count * 4, stream: 1,
                    flags: MeshUpdateFlags.DontRecalculateBounds);
#if REV_HORDE_RENDER_CHECKS
                LastAppearanceBytes = appearance.Count * AppearanceBytesPerQuad;
#endif
            }
            _motionChanges = default;
            _appearanceChanges = default;
            _submittedOnGpu = onGpu && count > 0;
            _submittedBlend = blend;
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

        /// <summary>裁掉没有绘制的尾部。恢复的槽必须随本帧刷新，避免沿用缩小范围之前的原生顶点。</summary>
        private QuadRange ActiveChanges(QuadRange changes, int count)
        {
            QuadRange result = changes.KeepPrefix(count);
            result.Include(Math.Max(0, _submitted), count);
            return result;
        }

        /// <summary>CPU 需要重写更改的轨迹，并在补间系数变化时补上移动的槽。静止区域维持原来的原生顶点。</summary>
        private QuadRange CpuPositionChanges(int count, float blend)
        {
#if REV_HORDE_RENDER_CHECKS
            if (ForceFullUploadForChecks)
            {
                return new QuadRange { End = count };
            }
#endif
            if (_submittedOnGpu)
            {
                return new QuadRange { End = count };
            }
            QuadRange changes = ActiveChanges(_motionChanges, count);
            if (_submittedBlend.Equals(blend))
            {
                return changes;
            }
            if (_movingQuadsDirty || _movingQuadCount != count)
            {
                _movingQuads = default;
                for (int quad = 0; quad < count; quad++)
                {
                    ref readonly QuadMotion motion = ref _motion[quad];
                    if (!motion.From.Equals(motion.To))
                    {
                        _movingQuads.Include(quad, quad + 1);
                    }
                }
                _movingQuadCount = count;
                _movingQuadsDirty = false;
            }
            changes.Include(_movingQuads.First, _movingQuads.End);
            return changes;
        }

        /// <summary>GPU 自己处理帧间补间，只更新改变的端点。首次切 GPU 时将全部四角改成起点和目标。</summary>
        private QuadRange GpuPositionChanges(int count, bool appearanceChanged)
        {
#if REV_HORDE_RENDER_CHECKS
            if (ForceFullUploadForChecks)
            {
                return new QuadRange { End = appearanceChanged || count != _submitted || !_submittedOnGpu ? count : 0 };
            }
#endif
            return !_submittedOnGpu ? new QuadRange { End = count } : ActiveChanges(_motionChanges, count);
        }

        /// <summary>按原四角顺序保存位置起点与端点。显卡先插值中心再加局部偏移，深度、颜色和 UV 与 CPU 路径相同。</summary>
        private void UploadGpuEndpoints(QuadRange range)
        {
            for (int quad = range.First; quad < range.End; quad++)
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
            int vertex = range.First * 4;
            Mesh.SetVertexBufferData(_gpuEndpoints, vertex, vertex, range.Count * 4, stream: 2,
                flags: MeshUpdateFlags.DontRecalculateBounds);
        }
    }
}
