using System;
using Revolution;
using UnityEngine;
using UnityEngine.Sprites;

namespace RevGame.View
{
    /// <summary>在短暂的章间合成中保留旧章的原生着色器和几何。前景单独取样，原画与格面始终跟随各自的时钟。</summary>
    public sealed partial class ChapterPassage
    {
        /// <summary>已结算的单位、星位和其它前景，透明处留给实时地表。</summary>
        private static readonly int ForegroundId = RevShader.Id("_Foreground");
        /// <summary>世界背景原有的非缩放场景时间，以秒计。</summary>
        private static readonly int EffectTimeId = RevShader.Id("_EffectTime");
        /// <summary>固定取景时间只供编辑器逐帧输出，正常游玩使用原材质时钟。</summary>
        private static readonly int PreviewTimeId = RevShader.Id("_PreviewTime");
        /// <summary>棋子和格面装饰仅在换章时拍一次，使用透明底保存已经混合的颜色。</summary>
        private RenderTexture _foreground;
        /// <summary>正式换章时接管旧章租约，确保清理零引用包时仍可读取上一章的原图。</summary>
        private ChapterBackgroundLease _retainedBackground;
        /// <summary>额外持有实际格面的原材质，避免棋盘换绑后其纹理或 Shader 被卸载。</summary>
        private RevResLease _retainedSurface;
        /// <summary>旧章独立材质，保留项目写入的原画、图集矩形和设备覆盖值。</summary>
        private RevShaderMaterial _landscape;
        /// <summary>所有格子共用同一份旧章材质，保留场景使用的关键字与参数。</summary>
        private RevShaderMaterial _tiles;
        /// <summary>来自真实 Sprite 的三角形和采样坐标，第四章保留水流细分。</summary>
        private Mesh _backgroundMesh;
        /// <summary>换章前已经完成等比适配的背景姿态。</summary>
        private Matrix4x4 _backgroundPose;
        /// <summary>把原战场的格面合为一次绘制，保留每格的世界位置。</summary>
        private Mesh _surfaceMesh;

#if UNITY_EDITOR
        /// <summary>离屏序列指定的取景时刻。负数表示由真实战场提供时钟。</summary>
        private float _editorTime = -1f;
#endif

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>开始揭幕后首次传给旧章的时刻。负值表示还在等新场地。</summary>
        private float _firstSourceTime = -1f;
        /// <summary>在两次实际剔除前回调里，旧景着色器收到过不同时间。GM 用它检查消散期间的时间提交。</summary>
        internal bool SourceClockAdvanced { get; private set; }
#endif

        /// <summary>场景接管新原画后把旧租约交给过场。开发预览另行保留原场景的租约。</summary>
        internal void RetainBackground(ChapterBackgroundLease source)
        {
            _retainedBackground = source;
        }

        /// <summary>在真实切章或编辑取景之前记录绘制输入，避免新章的材质替换污染旧章。</summary>
        private void PrepareScenery(SpriteRenderer background, SpriteRenderer[] cells, int source)
        {
            if (Application.isPlaying)
            {
                _retainedSurface = BoardView.BorrowPassageSurface(source);
            }
            _landscape = RevShader.OwnMaterial(background.sharedMaterial);
            _tiles = RevShader.OwnMaterial(cells[0].sharedMaterial);
            _tiles.Material.SetTexture("_MainTex", cells[0].sprite.texture);
            _backgroundPose = background.localToWorldMatrix;
            Sprite sprite = background.sprite;
            Material material = _landscape.Material;
            var inputs = new MaterialPropertyBlock();
            background.GetPropertyBlock(inputs);
            material.SetTexture("_ChapterTex", sprite.texture);
            if (source == 1)
            {
                Vector4 uv = DataUtility.GetOuterUV(sprite);
                material.SetVector("_ArtUvRect", new Vector4(uv.x, uv.y, uv.z - uv.x, uv.w - uv.y));
            }
            else
            {
                material.SetFloat(AspectId, sprite.rect.width / sprite.rect.height);
                material.SetFloat("_Transition", 1f);
                if (inputs.HasVector(BoardRectId))
                {
                    material.SetVector(BoardRectId, inputs.GetVector(BoardRectId));
                }
            }
            // 材质副本已有全部静态参数。额外继承原 Renderer 的动态选择，保留第四章顶点流场等平台路径。
            foreach (string name in new[] { "_BoardProtection", "_SwampVertexFlow", "_MotionBakeEnabled", "_Speed", "_Strength", "_PreviewTime" })
            {
                if (inputs.HasFloat(name) && material.HasProperty(name))
                {
                    material.SetFloat(name, inputs.GetFloat(name));
                }
            }
            Vector2[] positions = sprite.vertices;
            var vertices = new Vector3[positions.Length];
            var colors = new Color32[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                vertices[i] = positions[i];
                colors[i] = background.color;
            }
            _backgroundMesh = new Mesh { name = "远征旧章动态原画", vertices = vertices, colors32 = colors, uv = sprite.uv };
            _backgroundMesh.SetIndices(sprite.triangles, MeshTopology.Triangles, 0);
            _backgroundMesh.UploadMeshData(true);
            _surfaceMesh = CreateSurfaceMesh(cells);
            CaptureForeground(background, cells);
            _previous = RenderTexture.GetTemporary(_foreground.width, _foreground.height, 0, RenderTextureFormat.ARGB32);
            _previous.filterMode = FilterMode.Bilinear;
            _previous.wrapMode = TextureWrapMode.Clamp;
        }

        /// <summary>沿用棋盘无边框九宫格的真实外框与图集 UV。顶点直接存世界坐标，让原 Shader 保留每格不同的相位。</summary>
        private static Mesh CreateSurfaceMesh(SpriteRenderer[] cells)
        {
            var vertices = new Vector3[cells.Length * 4];
            var colors = new Color32[vertices.Length];
            var coords = new Vector2[vertices.Length];
            var indices = new int[cells.Length * 6];
            for (int i = 0; i < cells.Length; i++)
            {
                SpriteRenderer cell = cells[i];
                Vector4 uv = DataUtility.GetOuterUV(cell.sprite);
                Bounds box = cell.localBounds;
                int v = i * 4;
                Matrix4x4 world = cell.localToWorldMatrix;
                for (int corner = 0; corner < 4; corner++)
                {
                    bool right = corner == 1 || corner == 2;
                    bool top = corner >= 2;
                    var point = new Vector3(right ? box.max.x : box.min.x, top ? box.max.y : box.min.y, box.center.z);
                    vertices[v + corner] = world.MultiplyPoint3x4(point);
                    coords[v + corner] = new Vector2(right ? uv.z : uv.x, top ? uv.w : uv.y);
                    colors[v + corner] = cell.color;
                }
                int k = i * 6;
                indices[k] = v;
                indices[k + 1] = v + 1;
                indices[k + 2] = v + 2;
                indices[k + 3] = v;
                indices[k + 4] = v + 2;
                indices[k + 5] = v + 3;
            }
            var mesh = new Mesh { name = "远征旧章动态格面", vertices = vertices, colors32 = colors, uv = coords, triangles = indices };
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>只拍即将回池的旧棋与装饰，临时关闭底格和原画绘制。无论拍摄成败，原相机和所有渲染器都会复位。</summary>
        private void CaptureForeground(SpriteRenderer background, SpriteRenderer[] cells)
        {
            RenderTexture target = _camera.targetTexture;
            RenderTexture active = RenderTexture.active;
            Color clear = _camera.backgroundColor;
            CameraClearFlags flags = _camera.clearFlags;
            bool hidden = background.forceRenderingOff;
            var cellStates = new bool[cells.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                cellStates[i] = cells[i].forceRenderingOff;
            }
            try
            {
                _foreground = RenderTexture.GetTemporary(_camera.pixelWidth, _camera.pixelHeight, 24, RenderTextureFormat.ARGB32);
                _foreground.filterMode = FilterMode.Bilinear;
                _foreground.wrapMode = TextureWrapMode.Clamp;
                background.forceRenderingOff = true;
                foreach (var cell in cells)
                {
                    cell.forceRenderingOff = true;
                }
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = Color.clear;
                _camera.targetTexture = _foreground;
                _camera.Render();
            }
            finally
            {
                _camera.targetTexture = target;
                _camera.backgroundColor = clear;
                _camera.clearFlags = flags;
                RenderTexture.active = active;
                background.forceRenderingOff = hidden;
                for (int i = 0; i < cells.Length; i++)
                {
                    cells[i].forceRenderingOff = cellStates[i];
                }
            }
        }

        /// <summary>旧章与新章共用实际的场景秒数，预加载、慢速预览和揭幕进度都不会改变原有播放速度。</summary>
        private void UpdateSceneryClock(Camera camera)
        {
            if (camera == _camera)
            {
                float seconds = Time.unscaledTime;
#if UNITY_EDITOR
                if (_editorTime >= 0)
                {
                    seconds = _editorTime;
                }
#endif
                _landscape.Material.SetFloat(EffectTimeId, seconds);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                if (!SourceClockAdvanced && _paint.Material.GetFloat(ProgressId) > 0)
                {
                    if (_firstSourceTime < 0)
                    {
                        _firstSourceTime = seconds;
                    }
                    SourceClockAdvanced = seconds > _firstSourceTime;
                }
#endif
            }
        }

#if UNITY_EDITOR
        /// <summary>编辑态逐帧取景时给旧章原画和格面同一采样时间，单位秒。</summary>
        public void SetSceneryPreviewTime(float seconds)
        {
            _editorTime = seconds;
            _landscape.Material.SetFloat(PreviewTimeId, -1f);
            _tiles.Material.SetFloat(PreviewTimeId, seconds);
        }
#endif

        /// <summary>相机命令撤下后归还材质、网格和租约。重复清理时不影响当前战场。</summary>
        private void ReleaseScenery()
        {
            _landscape?.Dispose();
            _tiles?.Dispose();
            if (_backgroundMesh != null)
            {
                DestroyMesh(_backgroundMesh);
                _backgroundMesh = null;
            }
            if (_surfaceMesh != null)
            {
                DestroyMesh(_surfaceMesh);
                _surfaceMesh = null;
            }
            if (_foreground != null)
            {
                RenderTexture.ReleaseTemporary(_foreground);
                _foreground = null;
            }
            _retainedSurface?.Dispose();
            _retainedBackground?.Dispose();
            _retainedSurface = null;
            _retainedBackground = null;
        }
    }
}
