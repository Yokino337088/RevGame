using System;
using RevGame.Core;
using Revolution;
using UnityEngine;
using UnityEngine.Rendering;

namespace RevGame.View
{
    /// <summary>远征章间的一次纸片消散。旧章背景与格面每帧重绘，已经结算的棋子保留在独立前景。</summary>
    public sealed partial class ChapterPassage : IDisposable
    {
        /// <summary>从旧景完整覆盖到最后的星尘淡去所用的非缩放秒数。</summary>
        public const float Duration = 2.55f;
        /// <summary>均匀散布在整幅画上的碎片槽数，同一时刻仅前缘附近的槽会展开。</summary>
        private const int LandscapeCount = 9408;
        /// <summary>每格追加的纸片和星尘槽数，与实际格号配对。</summary>
        private const int PerCell = 14;
        /// <summary>传给 Shader 的全幅槽数和每格槽数，避免两端分别推断分界。</summary>
        private static readonly int PopulationId = RevShader.Id("_Population");
        /// <summary>上一章的实时背景和格面颜色，仅在本次过场内有效。</summary>
        private static readonly int PreviousId = RevShader.Id("_Previous");
        /// <summary>从零到一的共享进度，驱动旧画、格面及碎片。</summary>
        private static readonly int ProgressId = RevShader.Id("_Progress");
        /// <summary>本次相机的宽高比，粒子尺寸以画面高度为基准。</summary>
        private static readonly int AspectId = RevShader.Id("_Aspect");
        /// <summary>棋盘在相机画幅内的归一化范围，左下角为原点。</summary>
        private static readonly int BoardRectId = RevShader.Id("_BoardRect");
        /// <summary>新景落定时闪过的主题色。</summary>
        private static readonly int BloomId = RevShader.Id("_BloomColor");
        /// <summary>上一章纸片反面的暖色，和新景的冷暖相呼应。</summary>
        private static readonly int PaperId = RevShader.Id("_PaperColor");
        /// <summary>按目标章节取林地紫光、村落日光、湖蓝、沼泽萤光、冰晶及神殿鎏金。</summary>
        private static readonly Color32[] ArrivalColors =
        {
            new Color32(215, 159, 255, 255), new Color32(255, 219, 105, 255), new Color32(86, 239, 255, 255),
            new Color32(183, 255, 136, 255), new Color32(150, 216, 255, 255), new Color32(255, 211, 99, 255)
        };
        /// <summary>只向发起本次转换的棋盘相机绘制，避免覆盖场景外的相机。</summary>
        private Camera _camera;
        /// <summary>旧章两次绘制的共用目标。新章由相机的原有 Renderer 正常绘制。</summary>
        private RenderTexture _previous;
        /// <summary>模板由外部持有，副本仅服务于本次过场。</summary>
        private RevShaderMaterial _paint;
        /// <summary>同一张只读网格的两个子网格分别画纸面和碎片。</summary>
        private Mesh _mesh;
        /// <summary>只在过场期间附着。退场必须先从相机摘下再释放其余对象。</summary>
        private CommandBuffer _draw;

        /// <summary>检查录制时的画幅和纹理是否还可用。窗口变化或丢失图形上下文时直接交还实景。</summary>
        public bool Available => _camera != null && _foreground != null && _foreground.IsCreated() &&
            _previous != null && _previous.IsCreated() &&
            _camera.pixelWidth == _previous.width && _camera.pixelHeight == _previous.height;

        /// <summary>新章改变棋盘前记录当前场景的材质与几何。编辑态预览由调用者持有源素材，运行时额外借住旧格面。</summary>
        public ChapterPassage(Camera camera, Material template, int destination, Rect board, SpriteRenderer background,
            SpriteRenderer[] surfaces, int source)
        {
            if (camera == null || template == null || template.shader == null || !template.shader.isSupported ||
                template.passCount < 2 || destination < 1 || destination > Consts.ChapterCount || board.width <= 0 || board.height <= 0)
            {
                throw new ArgumentException("远征转场缺少相机、有效章节、格面或绘制材质");
            }
            _camera = camera;
            try
            {
                _mesh = CreateMesh();
                _paint = RevShader.OwnMaterial(template);
                PrepareScenery(background, surfaces, source);
                Material material = _paint.Material;
                material.SetTexture(ForegroundId, _foreground);
                material.SetTexture(PreviousId, _previous);
                material.SetFloat(ProgressId, 0);
                material.SetFloat(AspectId, (float)_previous.width / _previous.height);
                material.SetVector(BoardRectId, new Vector4(board.x, board.y, board.width, board.height));
                material.SetVector(PopulationId, new Vector4(LandscapeCount, PerCell, Consts.BoardSize, 0));
                material.SetColor(BloomId, ArrivalColors[destination - 1]);
                material.SetColor(PaperId, destination == 6 ? new Color32(170, 232, 255, 255) : new Color32(255, 187, 84, 255));

                // 先把旧章的着色结果更新到纹理，随后回到棋盘相机，叠加纸面和碎片。
                _draw = new CommandBuffer { name = "RevGame Chapter Passage" };
                _draw.SetRenderTarget(_previous);
                _draw.ClearRenderTarget(false, true, Color.clear);
                _draw.DrawMesh(_backgroundMesh, _backgroundPose, _landscape.Material, 0, 0);
                _draw.DrawMesh(_surfaceMesh, Matrix4x4.identity, _tiles.Material, 0, 0);
                _draw.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                _draw.DrawMesh(_mesh, Matrix4x4.identity, material, 0, 0);
                _draw.DrawMesh(_mesh, Matrix4x4.identity, material, 1, 1);
                camera.AddCommandBuffer(CameraEvent.AfterEverything, _draw);
                Camera.onPreCull += UpdateSceneryClock;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>四角只记录局部坐标和槽号，原点、飞行轨迹与翻转都在 GPU 上计算。顶点数小于 65536。</summary>
        private static Mesh CreateMesh()
        {
            const int Count = 1 + LandscapeCount + Consts.BoardSize * Consts.BoardSize * PerCell;
            var mesh = new Mesh { name = "远征章间纸片" };
            var buffer = Mesh.AllocateWritableMeshData(1);
            try
            {
                var data = buffer[0];
                data.SetVertexBufferParams(Count * 4, new VertexAttributeDescriptor(VertexAttribute.Position));
                data.SetIndexBufferParams(Count * 6, IndexFormat.UInt16);
                var points = data.GetVertexData<Vector3>();
                var indices = data.GetIndexData<ushort>();
                for (int slot = 0; slot < Count; slot++)
                {
                    int v = slot * 4;
                    int start = slot * 6;
                    // 第一个方块覆盖画幅，余下的编号从零开始，粒子彼此不共享顶点。
                    points[v] = new Vector3(-1, -1, slot - 1);
                    points[v + 1] = new Vector3(1, -1, slot - 1);
                    points[v + 2] = new Vector3(1, 1, slot - 1);
                    points[v + 3] = new Vector3(-1, 1, slot - 1);
                    indices[start] = (ushort)v;
                    indices[start + 1] = (ushort)(v + 1);
                    indices[start + 2] = (ushort)(v + 2);
                    indices[start + 3] = (ushort)v;
                    indices[start + 4] = (ushort)(v + 2);
                    indices[start + 5] = (ushort)(v + 3);
                }
                data.subMeshCount = 2;
                data.SetSubMesh(0, new SubMeshDescriptor(0, 6));
                data.SetSubMesh(1, new SubMeshDescriptor(6, (Count - 1) * 6));
            }
            catch
            {
                buffer.Dispose();
                DestroyMesh(mesh);
                throw;
            }
            Mesh.ApplyAndDisposeWritableMeshData(buffer, mesh);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>只推进消散区域。背景时间由相机渲染时单独更新，装配等待期间仍有动效。</summary>
        public void SetProgress(float progress)
        {
            _paint.Material.SetFloat(ProgressId, Mathf.Clamp01(progress));
        }

        /// <summary>正式战场在帧尾销毁，编辑态离屏预览立即归还临时网格。</summary>
        private static void DestroyMesh(Mesh mesh)
        {
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(mesh);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        /// <summary>中断、退场和自然结束共用释放顺序，重复调用安全。</summary>
        public void Dispose()
        {
            Camera.onPreCull -= UpdateSceneryClock;
            if (_camera != null && _draw != null)
            {
                _camera.RemoveCommandBuffer(CameraEvent.AfterEverything, _draw);
            }
            _camera = null;
            _draw?.Release();
            _draw = null;
            _paint?.Dispose();
            _paint = null;
            ReleaseScenery();
            if (_previous != null)
            {
                RenderTexture.ReleaseTemporary(_previous);
                _previous = null;
            }
            if (_mesh != null)
            {
                DestroyMesh(_mesh);
                _mesh = null;
            }
        }
    }
}
