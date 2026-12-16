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
        /// <summary>只在输出相机的最终图像回调中提交拷贝。</summary>
        private GameWorldPresenter _presenter;
        /// <summary>当前是否仍有一次世界输出尚未交给屏幕。</summary>
        private bool _pending;
        /// <summary>本档最近一次向相机目标提交拷贝的帧号，负值表示尚未提交。</summary>
        public int LastBlitFrame { get; private set; } = -1;
        /// <summary>输出链路失效后本档保持原生输出，避免每帧重复创建失败的目标。</summary>
        public bool NativeFallback { get; private set; }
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
        }

        /// <summary>只在输出链路可用时接管主相机。上帧未收到图像回调就交还屏幕，不让旧纹理继续覆盖战场。</summary>
        private void PrepareFrame()
        {
            if (NativeFallback)
            {
                return;
            }
            if (_pending)
            {
                FallBack();
                return;
            }
            Camera camera = _world != null && _world.isActiveAndEnabled ? _world : Camera.main;
            if (camera == null || !camera.orthographic || camera.gameObject.scene.name != _scene || camera.targetTexture != null)
            {
                if (_world != null || _target != null)
                {
                    ReleaseBuffers();
                }
                return;
            }
            var size = new Vector2Int(camera.pixelWidth, camera.pixelHeight);
            if (size.x <= 0 || size.y <= 0)
            {
                ReleaseBuffers();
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
            if (_target == null)
            {
                return;
            }
            if (_present == null || _presenter == null || !_presenter.isActiveAndEnabled ||
                (!_target.IsCreated() && !_target.Create()))
            {
                FallBack();
                return;
            }
            _pending = true;
            _world.targetTexture = _target;
            if (!_present.enabled)
            {
                _present.enabled = true;
            }
        }

        /// <summary>原相机仍绘制棋盘及其命令缓冲。输出相机清除旧帧，只放大本帧颜色，不绘制场景对象。</summary>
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
            _present.clearFlags = CameraClearFlags.SolidColor;
            _present.backgroundColor = _world.backgroundColor;
            _present.targetDisplay = _world.targetDisplay;
            _present.allowHDR = false;
            _present.allowMSAA = false;
            _present.useOcclusionCulling = false;
            _presenter = root.AddComponent<GameWorldPresenter>();
            _presenter.Owner = this;
        }

        /// <summary>先解除世界纹理绑定，再写入 Unity 本次提供的目标，不在绘制途中关闭输出相机。</summary>
        internal void Present(RenderTexture source, RenderTexture destination)
        {
            // 内置管线的空目标可能取 Camera.main.targetTexture。先交还主相机，避免读写同一张世界贴图。
            RestoreOutput();
            if (!_pending || _target == null || !_target.IsCreated() || destination == _target)
            {
                Graphics.Blit(source, destination);
                return;
            }
            Graphics.Blit(_target, destination);
            LastBlitFrame = Time.frameCount;
            _pending = false;
        }

        /// <summary>在渲染回调外释放失效的输出链路，等玩家换档或重新进场再试。</summary>
        private void FallBack()
        {
            ReleaseBuffers();
            NativeFallback = true;
            RevLog.Warn("战场缩放未能提交画面，已恢复主相机原生输出。", "RevGame");
        }

        /// <summary>只有当前对象设置的临时输出才可撤销。</summary>
        private void RestoreOutput()
        {
            if (_target != null && _world != null && _world.targetTexture == _target)
            {
                _world.targetTexture = null;
            }
        }

        /// <summary>先摘除引用和绘制命令，再销毁相机和目标，避免切场后占用显存。</summary>
        private void ReleaseBuffers()
        {
            _pending = false;
            LastBlitFrame = -1;
            RestoreOutput();
            _native.Reset();
            if (_presenter != null)
            {
                _presenter.Owner = null;
                _presenter = null;
            }
            if (_present != null)
            {
                _present.enabled = false;
                Object.Destroy(_present.gameObject);
            }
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
            NativeFallback = false;
            RevMono.RemoveAllOf(this);
            ReleaseBuffers();
            _scene = null;
            _level = RevVisualLevel.Auto;
        }
    }
}
