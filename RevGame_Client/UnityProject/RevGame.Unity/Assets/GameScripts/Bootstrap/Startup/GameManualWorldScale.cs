using Revolution;
using UnityEngine;
using UnityEngine.Rendering;

namespace RevGame.Bootstrap
{
    /// <summary>内置管线手选清晰度。先借用设备支持的动态缓冲，否则在战斗场景末尾放大世界画面；Overlay UI 仍按屏幕绘制。</summary>
    internal sealed class GameManualWorldScale
    {
        /// <summary>原有安卓动态分辨率实现负责所有权检查和释放，和自动试档不同时开启。</summary>
        private readonly GameAndroidBattlePixelTrial _native = new GameAndroidBattlePixelTrial();
        /// <summary>只处理当前指定玩法的主相机。</summary>
        private string _scene;
        /// <summary>当前手选的有效档。</summary>
        private RevVisualLevel _level;
        /// <summary>在 LateUpdate 结束后才改变输出，下一次输入前恢复主相机。</summary>
        private Camera _world;
        /// <summary>空相机只执行一次全屏拷贝，不重复剔除任何棋子或特效。</summary>
        private Camera _present;
        /// <summary>复用低分辨率颜色和深度目标，不在每帧创建。</summary>
        private RenderTexture _target;
        /// <summary>从低分辨率世界贴图还原到屏幕的命令。</summary>
        private CommandBuffer _copy;
        /// <summary>原生尺寸变化或切换目标时才重新分配。</summary>
        private Vector2Int _size;
        /// <summary>未缩放为 1，诊断记录实际选择的比例。</summary>
        public float Scale { get; private set; } = 1f;

        /// <summary>自动或高清直接交还世界相机，重复通知避免重建。</summary>
        public void Set(string scene, RevVisualLevel level)
        {
            if (_level == level && _scene == scene)
            {
                return;
            }
            Reset();
            if (string.IsNullOrEmpty(scene) || level == RevVisualLevel.Auto || level == RevVisualLevel.High ||
                GraphicsSettings.currentRenderPipeline != null || RevUISetting.CanvasMode != RevUICanvasMode.ScreenSpaceOverlay)
            {
                return;
            }
            _scene = scene;
            _level = level;
            RevMono.AddLateUpdate(PrepareFrame, owner: this);
            Camera.onPostRender += AfterCamera;
        }

        /// <summary>等待正式场景主相机就绪，避开他人持有的离屏目标。短边不足时优先保住文字和格线。</summary>
        private void PrepareFrame()
        {
            RestoreOutput();
            Camera camera = _world != null && _world.isActiveAndEnabled ? _world : Camera.main;
            if (camera == null || !camera.orthographic || camera.gameObject.scene.name != _scene || camera.targetTexture != null)
            {
                return;
            }
            var size = new Vector2Int(camera.pixelWidth, camera.pixelHeight);
            if (size.x <= 0 || size.y <= 0)
            {
                return;
            }
            if (_world != camera || _size != size)
            {
                ReleaseBuffers();
                _world = camera;
                _size = size;
                bool low = _level == RevVisualLevel.Low;
                Scale = GameAndroidBattlePixelTrial.CandidateScale(size.x, size.y, low ? .7f : .85f, low ? 640 : 720, true);
                if (Scale >= 1f || camera.allowDynamicResolution)
                {
                    Scale = 1f;
                    return;
                }
                if (Application.platform == RuntimePlatform.Android && _native.ApplyManual(_scene, Scale, low ? 640 : 720))
                {
                    return;
                }
                CreateOutput();
            }
            if (_present == null || _target == null)
            {
                return;
            }
            if (!_target.IsCreated() && !_target.Create())
            {
                ReleaseBuffers();
                return;
            }
            _world.targetTexture = _target;
            _present.enabled = true;
        }

        /// <summary>桌面和不支持原生缩放的设备沿用原相机绘制，保留现有指令缓冲、景深和遮挡。</summary>
        private void CreateOutput()
        {
            _target = new RenderTexture(Mathf.RoundToInt(_size.x * Scale), Mathf.RoundToInt(_size.y * Scale), 24,
                RenderTextureFormat.Default) { name = "BattleWorld", filterMode = FilterMode.Bilinear };
            var root = new GameObject("BattleWorldPresent", typeof(Camera));
            root.transform.SetParent(_world.transform, false);
            _present = root.GetComponent<Camera>();
            _present.enabled = false;
            _present.depth = _world.depth + .01f;
            _present.cullingMask = 0;
            _present.clearFlags = CameraClearFlags.Nothing;
            _present.allowHDR = false;
            _present.allowMSAA = false;
            _present.useOcclusionCulling = false;
            _copy = new CommandBuffer { name = "BattleWorldPresent" };
            _copy.Blit(_target, BuiltinRenderTextureType.CameraTarget);
            _present.AddCommandBuffer(CameraEvent.AfterEverything, _copy);
        }

        /// <summary>拷贝完成立即恢复输入使用的原生投影。</summary>
        private void AfterCamera(Camera camera)
        {
            if (camera == _present)
            {
                RestoreOutput();
            }
        }

        /// <summary>只有当前对象设置的临时输出才可撤销。</summary>
        private void RestoreOutput()
        {
            if (_target != null && _world != null && _world.targetTexture == _target)
            {
                _world.targetTexture = null;
            }
            if (_present != null && _present.enabled)
            {
                _present.enabled = false;
            }
        }

        /// <summary>先摘除引用和绘制命令，再销毁相机和目标，避免切场后占用显存。</summary>
        private void ReleaseBuffers()
        {
            RestoreOutput();
            _native.Reset();
            if (_present != null)
            {
                _present.RemoveCommandBuffer(CameraEvent.AfterEverything, _copy);
                Object.Destroy(_present.gameObject);
            }
            _copy?.Release();
            _copy = null;
            _present = null;
            if (_target != null)
            {
                _target.Release();
                Object.Destroy(_target);
                _target = null;
            }
            _world = null;
            Scale = 1f;
        }

        /// <summary>换档或离场时注销表现回调。</summary>
        public void Reset()
        {
            if (_scene == null)
            {
                return;
            }
            Camera.onPostRender -= AfterCamera;
            RevMono.RemoveAllOf(this);
            ReleaseBuffers();
            _scene = null;
            _level = RevVisualLevel.Auto;
        }
    }
}
