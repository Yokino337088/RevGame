using Revolution;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Sprites;

namespace RevGame.View
{
    /// <summary>普通远征棋盘的背景深度遮挡。棋盘只在当前相机与静止格面成立时持有这一份合并缓冲。</summary>
    public sealed partial class BoardView
    {
        /// <summary>深度材质沿用 Material/Board 的逻辑目录，只在当前战斗内借用。</summary>
        private const string BackgroundDepthMaterial = "BackgroundDepthMask";

        /// <summary>在格芯内再收 3%，使切片边界、细缝和相邻透明区继续由原背景渲染。</summary>
        private const float BackgroundDepthInset = 0.03f;

        /// <summary>没有切片边框的格面只在实际图集边缘内留半个 texel。深度 Shader 仍确认像素完全不透明。</summary>
        private const float ExpandedBackgroundDepthTexelInset = 0.5f;

        /// <summary>接收预通道的 Built-in 正交相机；只给显式绑定的章节相机提交。</summary>
        private Camera _backgroundDepthCamera;

        /// <summary>世界 Z 平面，靠近背景且仍在前景之后，避免改变之前靠排序显示的棋盘效果。</summary>
        private float _backgroundDepthPlane;

        /// <summary>深度材质的当前租约，离场或失效时先摘命令再归还。</summary>
        private RevResLease _backgroundDepthLease;

        /// <summary>所有 Sliced 格面的可用遮挡区合并成一个 Mesh。生成后镜头移动只重投影，不重算几何。</summary>
        private Mesh _backgroundDepthMesh;

        /// <summary>相机在普通不透明绘制前执行的单条命令。由本棋盘创建并回收。</summary>
        private CommandBuffer _backgroundDepthCommand;

        /// <summary>记录命令是否已挂在相机，重复演出回调不会重复登记。</summary>
        private bool _backgroundDepthAttached;
        /// <summary>实际是否已在相机登记，供剧情回归区分普通格子剔除和独立深度绘制。</summary>
        internal bool BackgroundDepthAttached => _backgroundDepthAttached;

        /// <summary>当前合并网格是否采用半 texel 留边，由网格重建与释放更新。</summary>
        private bool _backgroundDepthExpanded;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>隔离第一章对照临时关闭遮挡。挂接时继续遵守该开关，场景释放时清零。</summary>
        private bool _backgroundDepthDiagnosticDisabled;
#endif

        /// <summary>胜利演出移动可见格层，暂时交给正常背景绘制，恢复静止格面再打开。</summary>
        private bool _backgroundDepthSuspended;
        /// <summary>当前实际离开静止位置的格面数。只在每格开始、复位时更新。</summary>
        private int _liftedSurfaces;
        /// <summary>供开发态检查格面离地与深度遮罩的同帧关系。</summary>
        internal bool HasLiftedSurfaces => _liftedSurfaces > 0;

        /// <summary>首格离地停用旧深度，最后一格恢复后再根据剧情、胜利和退场状态恢复。</summary>
        internal void OnCellSurfaceLiftChanged(bool lifted)
        {
            int before = _liftedSurfaces;
            _liftedSurfaces = Mathf.Max(0, before + (lifted ? 1 : -1));
            if (before == 0 || _liftedSurfaces == 0)
            {
                SetBackgroundDepthAttached(!_backgroundDepthSuspended);
            }
        }

        /// <summary>背景交接完成后绑定真实相机。给不符合正交前向约束的场景传空，保留原来渲染。</summary>
        internal void BindBackgroundDepth(Camera camera, float backgroundPlane)
        {
            ReleaseBackgroundDepth();
            if (camera == null || GraphicsSettings.currentRenderPipeline != null || camera.actualRenderingPath != RenderingPath.Forward
                || (camera.targetTexture != null && camera.targetTexture.depth <= 0) || !camera.orthographic
                || Vector3.Dot(camera.transform.forward, Vector3.forward) < 0.999999f)
            {
                return;
            }

            // 与背景相隔一小段，比相等深度可预测。同时比棋子、棋盘和局内反馈靠后。
            _backgroundDepthCamera = camera;
            _backgroundDepthPlane = backgroundPlane - 0.125f;
            TryPrepareBackgroundDepth();
        }

        /// <summary>场景相机、81 格和章节格面谁最后就绪，谁启动一次可选的深度装配。</summary>
        private void TryPrepareBackgroundDepth()
        {
            if (_released || !_cellsReady || !_surfaceReady || _backgroundDepthCamera == null || _backgroundDepthLease != null)
            {
                return;
            }

            RevResLease lease = RevResManager.LoadOwnedAsync(SurfaceRoot, BackgroundDepthMaterial, typeof(Material),
                nameof(BoardView), group: RevResGroup.Scene);
            _backgroundDepthLease = lease;
            PrepareBackgroundDepthAsync(lease).Forget();
        }

        /// <summary>用真实图集和便宜材质提交深度。失败维持原画，迟到的任务不能接管新一局的相机。</summary>
        private async RevTask PrepareBackgroundDepthAsync(RevResLease lease)
        {
            bool prepared = false;
            try
            {
                // 租约先交给棋盘。等待时遇到退场，释放只按原租约所属的那一代进行。
                while (ReferenceEquals(lease, _backgroundDepthLease) && (lease.Handle.IsLoading || HasLiftedSurfaces
                    || StoryPresentationHidden || _backgroundDepthSuspended))
                {
                    await RevTask.Yield();
                }
                if (_released || !ReferenceEquals(lease, _backgroundDepthLease) || _backgroundDepthCamera == null)
                {
                    return;
                }

                prepared = TryReplaceBackgroundDepthDraw(lease.Handle.Content as Material, allowExpansion: true);
            }
            finally
            {
                if (!prepared && ReferenceEquals(lease, _backgroundDepthLease))
                {
                    ReleaseBackgroundDepth();
                }
            }
        }

        /// <summary>录好新的单次绘制后才摘除旧命令。新网格无法生成时保留已有遮挡。</summary>
        private bool TryReplaceBackgroundDepthDraw(Material material, bool allowExpansion)
        {
            if (material == null || !material.shader.isSupported
                || !TryBuildBackgroundDepthMesh(allowExpansion, out Mesh mesh, out Texture texture, out bool expanded))
            {
                return false;
            }

            // 背景在 Background 队列。命令仍在 ForwardOpaque 之前提交，格面共用一笔深度绘制。
            var command = new CommandBuffer { name = "RevGame Board Background Depth" };
            try
            {
                var properties = new MaterialPropertyBlock();
                properties.SetTexture("_MainTex", texture);
                command.DrawMesh(mesh, Matrix4x4.identity, material, 0, 0, properties);
            }
            catch
            {
                command.Release();
                Destroy(mesh);
                throw;
            }

            ClearBackgroundDepthDraw();
            _backgroundDepthMesh = mesh;
            _backgroundDepthCommand = command;
            _backgroundDepthExpanded = expanded;
            SetBackgroundDepthAttached(!_backgroundDepthSuspended);
            return true;
        }

        /// <summary>只采纳同一批静止 Sliced 格面。带切片的格面使用安全内框，无边框时按实际图集尺寸扩展。</summary>
        private bool TryBuildBackgroundDepthMesh(bool allowExpansion, out Mesh mesh, out Texture texture, out bool expanded)
        {
            mesh = null;
            texture = null;
            expanded = false;
            if (_cells.Count == 0)
            {
                return false;
            }
            SpriteRenderer first = _cells[0].SurfaceRenderer;
            Sprite sprite = first == null ? null : first.sprite;
            if (sprite == null || (sprite.packed && sprite.packingRotation != SpritePackingRotation.None)
                || sprite.associatedAlphaSplitTexture != null || _surfaceMaterial == null || _surfaceMaterial.GetColor("_Color").a < 1f)
            {
                return false;
            }

            texture = sprite.texture;
            if (texture == null || texture.mipmapCount != 1)
            {
                return false;
            }

            // 内芯坐标不含九宫格边框。Sprite 的 border 是源像素，除以 PPU 后才能与局部 bounds 相减。
            Vector4 border = sprite.border / sprite.pixelsPerUnit;
            Vector4 uv = DataUtility.GetInnerUV(sprite);
            float insetX = BackgroundDepthInset, insetY = BackgroundDepthInset;
            if (allowExpansion && sprite.border == Vector4.zero)
            {
                // 无切片边框的格面是线性拉伸的一张图。用运行时纹理的 UV 跨度换算 texel，适配图集缩放。
                float texelsX = (uv.z - uv.x) * texture.width;
                float texelsY = (uv.w - uv.y) * texture.height;
                if (texelsX * insetX > ExpandedBackgroundDepthTexelInset && texelsY * insetY > ExpandedBackgroundDepthTexelInset)
                {
                    insetX = ExpandedBackgroundDepthTexelInset / texelsX;
                    insetY = ExpandedBackgroundDepthTexelInset / texelsY;
                    expanded = true;
                }
            }

            var vertices = new Vector3[_cells.Count * 4];
            var texcoords = new Vector2[vertices.Length];
            var indices = new int[_cells.Count * 6];
            for (int cell = 0; cell < _cells.Count; cell++)
            {
                SpriteRenderer renderer = _cells[cell].SurfaceRenderer;
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy
                    || renderer.drawMode != SpriteDrawMode.Sliced || renderer.sprite != sprite
                    || renderer.flipX || renderer.flipY || renderer.color.a < 1f || renderer.sharedMaterial != _surfaceMaterial
                    || (_backgroundDepthCamera.cullingMask & (1 << renderer.gameObject.layer)) == 0)
                {
                    return false;
                }

                Bounds bounds = renderer.localBounds;
                float left = bounds.min.x + border.x;
                float bottom = bounds.min.y + border.y;
                float right = bounds.max.x - border.z;
                float top = bounds.max.y - border.w;
                if (left >= right || bottom >= top)
                {
                    return false;
                }

                // 几何与 UV 同比例内缩，深度 Pass 仍逐点确认完全不透明，格缝和软角保留背景。
                float lx = Mathf.Lerp(left, right, insetX), rx = Mathf.Lerp(right, left, insetX);
                float by = Mathf.Lerp(bottom, top, insetY), ty = Mathf.Lerp(top, bottom, insetY);
                float u0 = Mathf.Lerp(uv.x, uv.z, insetX), u1 = Mathf.Lerp(uv.z, uv.x, insetX);
                float v0 = Mathf.Lerp(uv.y, uv.w, insetY), v1 = Mathf.Lerp(uv.w, uv.y, insetY);
                Transform pose = renderer.transform;
                int slot = cell * 4;
                vertices[slot] = DepthVertex(pose, lx, by);
                vertices[slot + 1] = DepthVertex(pose, rx, by);
                vertices[slot + 2] = DepthVertex(pose, rx, ty);
                vertices[slot + 3] = DepthVertex(pose, lx, ty);
                texcoords[slot] = new Vector2(u0, v0);
                texcoords[slot + 1] = new Vector2(u1, v0);
                texcoords[slot + 2] = new Vector2(u1, v1);
                texcoords[slot + 3] = new Vector2(u0, v1);
                int triangle = cell * 6;
                indices[triangle] = slot;
                indices[triangle + 1] = slot + 1;
                indices[triangle + 2] = slot + 2;
                indices[triangle + 3] = slot;
                indices[triangle + 4] = slot + 2;
                indices[triangle + 5] = slot + 3;
            }

            mesh = new Mesh { name = "RevGame Board Depth Coverage", vertices = vertices, uv = texcoords, triangles = indices };
            mesh.UploadMeshData(true);
            return true;
        }

        /// <summary>保留格芯世界 XY，写到靠近背景的深度平面。只在正交前向相机下使用。</summary>
        private Vector3 DepthVertex(Transform pose, float x, float y)
        {
            Vector3 world = pose.TransformPoint(x, y, 0f);
            world.z = _backgroundDepthPlane;
            return world;
        }

        /// <summary>登记时检查剧情与格面位置。旧深度网格只覆盖静止棋盘，格面离地或剧情中都暂停。</summary>
        private void SetBackgroundDepthAttached(bool attached)
        {
            attached = attached && !_released && !StoryPresentationHidden && !HasLiftedSurfaces;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            attached = attached && !_backgroundDepthDiagnosticDisabled;
#endif
            if (attached == _backgroundDepthAttached || _backgroundDepthCamera == null || _backgroundDepthCommand == null)
            {
                return;
            }
            if (attached)
            {
                _backgroundDepthCamera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, _backgroundDepthCommand);
            }
            else
            {
                _backgroundDepthCamera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, _backgroundDepthCommand);
            }
            _backgroundDepthAttached = attached;
        }

        /// <summary>替换或释放时先摘命令，再销毁旧网格。此时相机和材质租约仍由棋盘持有。</summary>
        private void ClearBackgroundDepthDraw()
        {
            SetBackgroundDepthAttached(false);
            _backgroundDepthAttached = false;
            _backgroundDepthExpanded = false;
            _backgroundDepthCommand?.Release();
            _backgroundDepthCommand = null;
            if (_backgroundDepthMesh != null)
            {
                Destroy(_backgroundDepthMesh);
                _backgroundDepthMesh = null;
            }
        }

        /// <summary>棋盘失效时先清绘制，再归还相机绑定和材质租约，迟到续体只能结束。</summary>
        private void ReleaseBackgroundDepth()
        {
            ClearBackgroundDepthDraw();
            _backgroundDepthCamera = null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _backgroundDepthDiagnosticDisabled = false;
#endif
            _backgroundDepthLease?.Dispose();
            _backgroundDepthLease = null;
        }
    }
}
