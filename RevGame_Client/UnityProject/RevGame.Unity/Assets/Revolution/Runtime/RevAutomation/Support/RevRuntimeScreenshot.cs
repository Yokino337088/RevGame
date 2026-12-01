// 在游戏帧绘制完成后读回实际画面，输出短期 PNG，交付后由客户端或 Player HTTP 即时回收。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using UnityEngine;

namespace Revolution
{
    /// <summary>游戏截图的帧间隔与最大等待时间，由 Editor Play 与开发版 Player 共用。</summary>
    [Serializable]
    public sealed class RevScreenshotInput
    {
        /// <summary>等待的实际 Unity 帧数，默认截取下一次帧末。</summary>
        [RevAutomationOptional] public int afterFrames;
        /// <summary>帧末未到时的真实秒数限制，省略为 8 秒。</summary>
        [RevAutomationOptional] public float timeoutSeconds = 8f;
    }

    /// <summary>一张游戏截图的短生命周期协程宿主，由工单创建并在收尾时销毁。</summary>
    public sealed class RevRuntimeScreenshot : MonoBehaviour
    {
        /// <summary>单个 PNG 的传输上限，避免超高分辨率占满临时空间或传输通道。</summary>
        public const int MaxPngBytes = 8 * 1024 * 1024;

        /// <summary>在主线程取得临时截图目录。Editor 使用本工程 Library，Player 使用临时缓存空间。</summary>
        public static string ScreenshotFolder()
        {
            if (Application.isEditor)
            {
                return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "RevolutionAutomation", "screenshots"));
            }
            return Path.Combine(Application.temporaryCachePath, "RevolutionAutomation", "screenshots");
        }

        /// <summary>用通过校验的截图 ID 构成固定文件名，供主线程写入和传输线程领取。</summary>
        internal static string ScreenshotPath(string directory, Guid id)
        {
            return Path.Combine(directory, "rev-shot-" + id.ToString("N") + ".png");
        }
        /// <summary>由运行时能力入口在主线程启动一张截图。未渲染时直接返回明确失败。</summary>
        internal static RevRuntimeOperation StartCapture(RevScreenshotInput options)
        {
            if (!Application.isPlaying || Application.isBatchMode)
            {
                throw new InvalidOperationException("游戏截图需要正在渲染的 Play 或开发版 Player");
            }
            if (options.afterFrames < 0 || options.afterFrames > 300 || float.IsNaN(options.timeoutSeconds) || float.IsInfinity(options.timeoutSeconds)
                || options.timeoutSeconds < 0.1f || options.timeoutSeconds > 60f)
            {
                throw new ArgumentException("afterFrames 必须为 0..300，timeoutSeconds 必须为 0.1..60");
            }
            var owner = new GameObject("[RevRuntimeScreenshot]") { hideFlags = HideFlags.HideAndDontSave };
            var host = owner.AddComponent<RevRuntimeScreenshot>();
            return new CaptureOperation(host, options);
        }

        /// <summary>跨帧等待真实画面，完成和取消均由工单统一释放宿主。</summary>
        private sealed class CaptureOperation : RevRuntimeOperation
        {
            /// <summary>只在当前截图期间有效，结束后销毁以停止尚未完成的协程。</summary>
            private readonly RevRuntimeScreenshot _host;
            /// <summary>帧末已得到终态时置位，下一次轮询发布结果。</summary>
            private bool _finished;
            /// <summary>已接受工单时的帧号和请求的最早截取帧，不能用墙钟延时替代。</summary>
            private readonly int _requestedFrame, _targetFrame;
            /// <summary>Game View 暂停渲染时也使用真实时间及时结束等待。</summary>
            private readonly Stopwatch _watch = Stopwatch.StartNew();
            private readonly float _timeout;

            /// <summary>把当前截图安排在本帧的渲染结束阶段，给相机和界面留出绘制机会。</summary>
            internal CaptureOperation(RevRuntimeScreenshot host, RevScreenshotInput options)
            {
                _host = host;
                _timeout = options.timeoutSeconds;
                _requestedFrame = Time.frameCount;
                _targetFrame = _requestedFrame + options.afterFrames;
                host.StartCoroutine(Capture());
            }

            /// <summary>帧末读回画面与编码 PNG，任何结果都释放本次 Unity 纹理。</summary>
            private IEnumerator Capture()
            {
                var frameEnd = new WaitForEndOfFrame();
                do
                {
                    yield return frameEnd;
                }
                while (Time.frameCount < _targetFrame);
                Texture2D texture = null;
                try
                {
                    texture = ScreenCapture.CaptureScreenshotAsTexture();
                    if (texture == null)
                    {
                        throw new InvalidOperationException("当前帧没有可读取的游戏画面");
                    }
                    // 在同一帧读取真实相机与时钟，颜色数据和上下文不跨帧拼装。
                    var context = RevRenderInspection.FrameContext();
                    var cameras = RevRenderInspection.ActiveCameras();
                    byte[] png = texture.EncodeToPNG();
                    if (png.Length > MaxPngBytes)
                    {
                        throw new InvalidOperationException("截图超过 8 MiB，请降低分辨率");
                    }
                    string folder = ScreenshotFolder();
                    Directory.CreateDirectory(folder);
                    if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                    {
                        throw new IOException("截图暂存目录不能是链接");
                    }

                    // 先写完整文件再发布路径。出错时删除本次新文件，成功时移交给调用者消费。
                    Guid id = Guid.NewGuid();
                    string path = ScreenshotPath(folder, id);
                    try
                    {
                        File.WriteAllBytes(path, png);
                        Result = new Dictionary<string, object>
                        {
                            ["captureId"] = id.ToString("N"), ["path"] = path, ["mimeType"] = "image/png",
                            ["bytes"] = png.Length, ["width"] = texture.width, ["height"] = texture.height,
                            ["captureKind"] = "game", ["requestedFrame"] = _requestedFrame, ["intentFrame"] = _targetFrame,
                            ["frame"] = Time.frameCount, ["context"] = context, ["cameras"] = cameras
                        };
                    }
                    catch
                    {
                        File.Delete(path);
                        throw;
                    }
                }
                catch (Exception error)
                {
                    Success = false;
                    Message = error.Message;
                }
                finally
                {
                    if (texture != null)
                    {
                        UnityEngine.Object.Destroy(texture);
                    }
                    _finished = true;
                }
            }

            /// <summary>工单轮询仅观察结束标记；场景提前卸载时结束等待并报告失败。</summary>
            public override bool Tick()
            {
                if (!_finished && _host == null)
                {
                    Success = false;
                    Message = "画面在截图完成前关闭";
                    return true;
                }
                if (!_finished && _watch.Elapsed.TotalSeconds >= _timeout)
                {
                    _finished = true;
                    Success = false;
                    Message = "等待游戏渲染帧超时，请检查 Game View 是否有帧输出";
                    Result = new Dictionary<string, object>
                    {
                        ["requestedFrame"] = _requestedFrame, ["intentFrame"] = _targetFrame,
                        ["context"] = RevRenderInspection.FrameContext()
                    };
                }
                return _finished;
            }

            /// <summary>成功、超时和取消都回收宿主，已经发布的 PNG 由领取者读完后删除。</summary>
            public override void Dispose()
            {
                if (_host != null)
                {
                    _host.StopAllCoroutines();
                    UnityEngine.Object.Destroy(_host.gameObject);
                }
            }
        }
    }
}
#endif
