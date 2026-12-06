using System.Runtime.InteropServices;
using DG.Tweening;
using RevGame.Battle;
using RevGame.Core;
using RevGame.Data;
using UnityEngine;
using UnityEngine.Rendering;

namespace RevGame.View
{
    /// <summary>本部分集中实现首领技能特效视图中的地格相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class BossSkillFxView
    {
        /// <summary>动态流的一个顶点。颜色的 R 是格面启动延迟，G 是格内细节的固定相位。</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct TileVertex
        {
            /// <summary>相对技能 pivot 的位置，和原格面使用同一个世界中心。</summary>
            public Vector3 Position;

            /// <summary>以 0～255 存每格的数据，同一格的四个角完全一致。</summary>
            public Color32 Phase;
        }

        /// <summary>位置和相位随覆盖范围写入，第二流的四个角坐标只初始化一次。</summary>
        private static readonly VertexAttributeDescriptor[] TileAttributes =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2, stream: 1)
        };

        /// <summary>索引按棋盘容量预建。提交时只修改本次需要绘制的连续前缀和包围盒。</summary>
        private const MeshUpdateFlags TileMeshFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

        /// <summary>每组网格的四角坐标与索引完全相同。场景多次预热时复用这一份 CPU 数据。</summary>
        private static readonly (Vector2[] Uv, ushort[] Indices) TileGeometry = CreateTileGeometry();

        /// <summary>显式选用不采集图集的格面分支，仅写给批量 Renderer。</summary>
        private static readonly int BoardTilesId = Shader.PropertyToID("_BoardTiles");

        /// <summary>用正式材质上的调节值核验当前加载的是否是新版资产包。</summary>
        private static readonly int BoardImpactStrengthId = Shader.PropertyToID("_BoardImpactStrength");

        /// <summary>本组唯一的格面顶点缓冲，池实例持有到销毁。</summary>
        private TileVertex[] _tileVertices;

        /// <summary>本组唯一的格面网格。所有技能共用本文件预建的索引规则。</summary>
        private Mesh _tileMesh;

        /// <summary>和原格面在同一透明排序层级，独立的中心形态仍由 SpriteRenderer 绘制。</summary>
        private MeshRenderer _tileRenderer;

        /// <summary>格面的常量在接单时写入，随后每帧只更新一次进度。</summary>
        private MaterialPropertyBlock _tileBlock;

        /// <summary>本段写入连续网格的有效格数，一到八十一，零表示当前没有格面。</summary>
        private int _tileCount;

        /// <summary>由现有 Sequence 驱动，和暂停及回池沿用同一套时间语义。</summary>
        private float _tileProgress;

        /// <summary>一次生成整盘的 UV 四角和三角形连线。渲染时按当前格数使用前缀。</summary>
        private static (Vector2[], ushort[]) CreateTileGeometry()
        {
            const int cells = Consts.BoardSize * Consts.BoardSize;
            var uv = new Vector2[cells * 4];
            var indices = new ushort[cells * 6];
            for (int i = 0; i < cells; i++)
            {
                int v = i * 4;
                int t = i * 6;
                uv[v] = Vector2.zero;
                uv[v + 1] = Vector2.right;
                uv[v + 2] = Vector2.one;
                uv[v + 3] = Vector2.up;
                indices[t] = (ushort)v;
                indices[t + 1] = (ushort)(v + 2);
                indices[t + 2] = (ushort)(v + 1);
                indices[t + 3] = (ushort)v;
                indices[t + 4] = (ushort)(v + 3);
                indices[t + 5] = (ushort)(v + 2);
            }
            return (uv, indices);
        }

        /// <summary>池对象创建时预留整盘容量，技能开始时只填写真实命中格的数据。</summary>
        private void CreateTileBatch()
        {
            var (uv, indices) = TileGeometry;
            _tileVertices = new TileVertex[uv.Length];
            _tileBlock = new MaterialPropertyBlock();
            _tileMesh = new Mesh { name = "Boss 棋盘技能格面" };
            _tileMesh.MarkDynamic();
            _tileMesh.SetVertexBufferParams(_tileVertices.Length, TileAttributes);
            _tileMesh.SetVertexBufferData(uv, 0, 0, uv.Length, stream: 1, flags: TileMeshFlags);
            _tileMesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt16);
            _tileMesh.SetIndexBufferData(indices, 0, 0, indices.Length, TileMeshFlags);
            _tileMesh.subMeshCount = 1;
            _tileMesh.SetSubMesh(0, new SubMeshDescriptor(0, 0), TileMeshFlags);

            GameObject child = new GameObject("BossSkillTiles");
            child.transform.SetParent(_pivot, false);
            child.AddComponent<MeshFilter>().sharedMesh = _tileMesh;
            _tileRenderer = child.AddComponent<MeshRenderer>();
            _tileRenderer.enabled = false;
            _tileRenderer.sharedMaterial = material;
            _tileRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _tileRenderer.receiveShadows = false;
            _tileRenderer.lightProbeUsage = LightProbeUsage.Off;
            _tileRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _tileRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        /// <summary>预警取现有规则覆盖的并集，命中只取实际段。按相同坐标绘制，地面动画不参与结算。</summary>
        private void BuildTileBatch(BossSkillInfo info, bool warning, FxMode mode, Color tint, BoardPos focus, int order, float duration)
        {
            var plan = new BossSkillPlan { Kind = info.Kind, A = info.A, B = info.B, C = info.C };
            bool expanded = BossSkillCatalog.IsExpanded(info.Kind);
            bool exclusive = BossSkillCatalog.IsSpecial(info.Kind);
            int first = warning ? 0 : info.Index;
            int end = warning ? info.Count : info.Index + 1;
            float size = _cellSize * (warning ? .94f : .98f);
            Bounds bounds = default;

            for (int y = 0; y < Consts.BoardSize; y++)
            {
                for (int x = 0; x < Consts.BoardSize; x++)
                {
                    var cell = new BoardPos(x, y);
                    for (int index = first; index < end; index++)
                    {
                        bool affected = expanded
                            ? BossExpandedGeometry.Contains(info.Kind, info.A, info.B, info.C, info.Radius, index, cell)
                            : exclusive
                                ? BossExclusiveGeometry.Contains(info.Kind, info.A, info.B, info.C, info.Radius, index, cell)
                                : BossPatternGeometry.Contains(info.Kind, info.Origin, info.OriginSize, plan, info.Radius, index, cell);
                        if (affected)
                        {
                            WriteTile(cell, focus, size, ref bounds);
                            break;
                        }
                    }
                }
            }

            if (_tileCount == 0)
            {
                return;
            }

            // 一个有效顶点段、一个子网格、一个参数块。动画期间不再上传顶点或查询图集。
            int vertexCount = _tileCount * 4;
            _tileMesh.SetVertexBufferData(_tileVertices, 0, 0, vertexCount, flags: TileMeshFlags);
            _tileMesh.SetSubMesh(0, new SubMeshDescriptor(0, _tileCount * 6)
            {
                vertexCount = vertexCount,
                bounds = bounds
            }, TileMeshFlags);
            _tileMesh.bounds = bounds;
            _tileBlock.SetFloat(BoardTilesId, 1f);
            _tileBlock.SetFloat(ModeId, (float)(warning ? FxMode.Telegraph : mode));
            _tileBlock.SetFloat(ShapeId, 1f);
            _tileBlock.SetFloat(AdditiveId, warning ? .15f : .12f);
            _tileBlock.SetColor(TintId, tint);
            _tileBlock.SetVector(SkillPatternId, _skillPattern);
            _tileRenderer.sortingOrder = order;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _tileWarning = warning;
#endif
            ApplyTileProgress(0f);
            _tileRenderer.enabled = true;
            _sequence.Insert(0f, DOTween.To(() => _tileProgress, ApplyTileProgress, 1f, Mathf.Max(.01f, duration)).SetEase(Ease.Linear));
        }

        /// <summary>向连续槽写一格。进度偏移来自到落点的格距，种子来自棋盘坐标，重播不会跳相位。</summary>
        private void WriteTile(BoardPos cell, BoardPos focus, float size, ref Bounds bounds)
        {
            Vector3 center = _pivot.InverseTransformPoint(Center(cell, 1));
            float half = size * .5f;
            int distance = Mathf.Abs(cell.X - focus.X) + Mathf.Abs(cell.Y - focus.Y);
            byte delay = (byte)Mathf.Min(255, distance * 255 / (2 * (Consts.BoardSize - 1)));
            byte seed = (byte)((cell.X * 61 + cell.Y * 103) & 255);
            Color32 phase = new Color32(delay, seed, 0, 255);
            int v = _tileCount * 4;
            _tileVertices[v] = new TileVertex { Position = center + new Vector3(-half, -half, 0), Phase = phase };
            _tileVertices[v + 1] = new TileVertex { Position = center + new Vector3(half, -half, 0), Phase = phase };
            _tileVertices[v + 2] = new TileVertex { Position = center + new Vector3(half, half, 0), Phase = phase };
            _tileVertices[v + 3] = new TileVertex { Position = center + new Vector3(-half, half, 0), Phase = phase };
            var cellBounds = new Bounds(center, new Vector3(size, size, .1f));
            if (_tileCount == 0)
            {
                bounds = cellBounds;
            }
            else
            {
                bounds.Encapsulate(cellBounds);
            }
            _tileCount++;
        }

        /// <summary>每段每帧只提交一次参数块，棋盘远近格在 Shader 内依次响应。</summary>
        private void ApplyTileProgress(float progress)
        {
            _tileProgress = progress;
            _tileBlock.SetFloat(ProgressId, progress);
            _tileRenderer.SetPropertyBlock(_tileBlock);
        }

        /// <summary>先撤掉整批绘制，再清本段标记。归池后的已分配缓冲仍可供下一招复用。</summary>
        private void ResetTiles()
        {
            if (_tileCount == 0)
            {
                return;
            }

            _tileRenderer.enabled = false;
            _tileRenderer.SetPropertyBlock(null);
            _tileCount = 0;
        }

        /// <summary>离开池所属战斗域时，显式释放运行时创建的 Mesh。</summary>
        private void OnDestroy()
        {
            if (_tileMesh != null)
            {
                Destroy(_tileMesh);
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>当前确实启用绘制的格数。测试读取同一批网格，不重新推算几何。</summary>
        internal int RenderedTileCount => _tileRenderer != null && _tileRenderer.enabled ? _tileCount : 0;

        /// <summary>当前这批格面是预警。命中与预警可能在同一帧同时存在。</summary>
        internal bool IsTileWarning => _tileWarning;

        /// <summary>实际绑定材质具有新版属性，真 AB 验收时用它防止误测旧包。</summary>
        internal bool HasBoardImpactShader => material != null && material.HasProperty(BoardImpactStrengthId);

        /// <summary>为开发态查询记住当前阶段，范围和进度仍使用实际提交值。</summary>
        private bool _tileWarning;
#endif
    }
}
