#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace RevGame.Pvp
{
    /// <summary>仅在编辑器内，为隔离决斗的六连测试采集已经呈现的游戏画面。</summary>
    public static partial class PvpAutomation
    {
        /// <summary>保留最近一轮录制的回执。开始下一轮时替换，采集和写盘期间禁止重入。</summary>
        private static DuelRecording _recording;

        /// <summary>尚未请求录制时返回空闲，轮询不会主动截图或操作战斗。</summary>
        private static object DuelRecordingState()
        {
            return _recording?.State() ?? new Dictionary<string, object> { ["stage"] = "idle" };
        }

        /// <summary>每次请求独享目录与帧表。主线程在帧末读像素，压缩与写盘不阻塞封帧和输入。</summary>
        private sealed class DuelRecording
        {
            /// <summary>限制最坏情况下待编码的 RGB 副本总量，磁盘太慢时停止采集。</summary>
            private const int MaxPending = 20;

            /// <summary>编码完成后复用的定长帧，离场时只保留回执。</summary>
            private readonly ConcurrentQueue<byte[]> _buffers = new ConcurrentQueue<byte[]>();

            /// <summary>时间和原帧号来自同一个帧末，与输出序号一一对应。</summary>
            private readonly Timeline _timeline = new Timeline();

            /// <summary>复用主监听器最近一小段输出，核对播放器实际有声。只保留各帧峰值。</summary>
            private readonly float[] _samples = new float[2048];

            /// <summary>这一轮听到的最大绝对采样值，静音时为零。</summary>
            private float _peak;

            /// <summary>本轮主撞击声道的峰值。与总线分开采样，避免把背景声当作真实命中音。</summary>
            private float _impactPeak;

            /// <summary>绑定原工程忽略目录，调用方不能指定路径或覆盖旧录制。</summary>
            private readonly string _directory = Path.GetFullPath(Path.Combine(
                "../../../.codex/work/duel-six", Guid.NewGuid().ToString("N")));

            /// <summary>未完成的编码数量。只有归零后才能交付这轮帧表。</summary>
            private int _pending;

            /// <summary>首个错误由发生故障的线程写入，主线程据此终止采集。</summary>
            private string _error;

            /// <summary>录制成功、失败或撤销后置为假。</summary>
            internal bool Running { get; private set; } = true;

            /// <summary>供证据编码器读取的实际采样时间，同时记录每张图所见的连击进度。</summary>
            [Serializable]
            private sealed class Timeline
            {
                /// <summary>相对首张截图的墙钟毫秒，不根据预期帧率补值。</summary>
                public List<int> timestampsMs = new List<int>(120);
                /// <summary>实际渲染帧号，用于排查漏帧。</summary>
                public List<int> sourceFrames = new List<int>(120);
                /// <summary>擂台已绘制的确认命中次数，便于定位各段接触首图。</summary>
                public List<int> contacts = new List<int>(120);
                /// <summary>实际最终混音的左声道绝对峰值，配合单招声道掩码定位静音时段。</summary>
                public List<float> peaks = new List<float>(120);
                /// <summary>同一帧黑方撞击声道的输出峰值，尚未出招时为零。</summary>
                public List<float> impactPeaks = new List<float>(120);
            }

            /// <summary>只读回执将业务阶段和写盘结果分开，避免刚打完六击就读到尚未生成的文件。</summary>
            internal Dictionary<string, object> State()
            {
                return new Dictionary<string, object>
                {
                    ["stage"] = Running ? "recording" : _error == null ? "passed" : "failed",
                    ["error"] = _error ?? "", ["directory"] = _directory,
                    ["frames"] = _timeline.sourceFrames.Count, ["pending"] = Volatile.Read(ref _pending),
                    ["audioPeak"] = _peak, ["impactPeak"] = _impactPeak, ["listenerVolume"] = AudioListener.volume
                };
            }

            /// <summary>清理夹具时终止后续采集，已发给后台的独立像素副本由对应任务归还。</summary>
            internal void Cancel()
            {
                if (Running)
                {
                    Interlocked.CompareExchange(ref _error, "六连录制已取消。", null);
                    Running = false;
                    _buffers.Clear();
                }
            }

            /// <summary>从首个渲染帧录到末击余波消散。整个过程只采样，不修改游戏时钟、帧率和输入。</summary>
            internal IEnumerator Capture(PvpDuelView view)
            {
                var end = new WaitForEndOfFrame();
                double start = -1;
                double stop = double.PositiveInfinity;
                double next = 0;
                var screen = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
                try
                {
                    while (Running && Volatile.Read(ref _error) == null)
                    {
                        yield return end;
                        if (!Running)
                        {
                            yield break;
                        }
                        double now = Time.realtimeSinceStartupAsDouble;
                        if (view == null || _arcadeStage == "failed" || Screen.width != 1920 || Screen.height != 1080)
                        {
                            _error = "录制过程中退出擂台、连招失败或画布尺寸发生变化。";
                            break;
                        }
                        if (start < 0)
                        {
                            start = now;
                        }
                        if (now - start > 4 || _timeline.sourceFrames.Count >= 120)
                        {
                            _error = "四秒内未完成六连。";
                            break;
                        }
                        if (_arcadeStage == "passed" && double.IsPositiveInfinity(stop))
                        {
                            stop = now + .55;
                        }
                        if (now >= stop)
                        {
                            break;
                        }
                        if (now < next)
                        {
                            continue;
                        }
                        // 以实际时间表为准。落后一帧时不重复采当前画面追赶目标采样点。
                        next = Math.Max(now + .020, start + (_timeline.sourceFrames.Count + 1) / 30d);
                        try
                        {
                            CaptureFrame(screen, view.Effects, (int)Math.Round((now - start) * 1000));
                        }
                        catch (Exception error)
                        {
                            _error = error.Message;
                        }
                    }
                }
                finally
                {
                    UnityEngine.Object.Destroy(screen);
                }

                while (Running && Volatile.Read(ref _pending) > 0)
                {
                    yield return null;
                }
                try
                {
                    if (Running && _error == null)
                    {
                        File.WriteAllText(Path.Combine(_directory, "frames.json"), JsonUtility.ToJson(_timeline));
                    }
                }
                catch (Exception error)
                {
                    _error = error.Message;
                }
                finally
                {
                    _buffers.Clear();
                    Running = false;
                }
            }

            /// <summary>帧末读取屏幕，排除无显示意义的透明通道。为这张图保留唯一编号，独立压缩不会重排时间轴。</summary>
            private void CaptureFrame(Texture2D screen, DuelStrikeEffects effects, int milliseconds)
            {
                if (Volatile.Read(ref _pending) >= MaxPending)
                {
                    throw new IOException("六连截图编码积压，停止采集。");
                }
                int index = _timeline.sourceFrames.Count;
                if (index == 0)
                {
                    Directory.CreateDirectory(_directory);
                }
                screen.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0, false);
                var raw = screen.GetRawTextureData<byte>();
                if (!_buffers.TryDequeue(out byte[] pixels))
                {
                    pixels = new byte[raw.Length];
                }
                raw.CopyTo(pixels);
                _timeline.sourceFrames.Add(Time.frameCount);
                _timeline.timestampsMs.Add(milliseconds);
                _timeline.contacts.Add(effects.ImpactsForCheck);
                AudioListener.GetOutputData(_samples, 0);
                float peak = ReadPeak();
                _peak = Mathf.Max(_peak, peak);
                _timeline.peaks.Add(peak);
                AudioSource voice = effects.ImpactVoiceForCapture;
                float impact = 0;
                if (voice != null && voice.isPlaying)
                {
                    voice.GetOutputData(_samples, 0);
                    impact = ReadPeak();
                }
                _impactPeak = Mathf.Max(_impactPeak, impact);
                _timeline.impactPeaks.Add(impact);
                Interlocked.Increment(ref _pending);
                if (!ThreadPool.QueueUserWorkItem(_ => WriteFrame(index, pixels)))
                {
                    Interlocked.Decrement(ref _pending);
                    throw new IOException("无法派发截图编码。");
                }
            }

            /// <summary>主混音和单个声道复用同一缓冲，取完峰值才切换来源。</summary>
            private float ReadPeak()
            {
                float peak = 0;
                foreach (float sample in _samples)
                {
                    peak = Mathf.Max(peak, Mathf.Abs(sample));
                }
                return peak;
            }

            /// <summary>后台仅使用线程安全的数组编码 API，写完 PNG 才解除这一帧的占用。</summary>
            private void WriteFrame(int index, byte[] pixels)
            {
                try
                {
                    byte[] png = ImageConversion.EncodeArrayToPNG(pixels, GraphicsFormat.R8G8B8_UNorm, 1920, 1080);
                    File.WriteAllBytes(Path.Combine(_directory, $"frame_{index:D3}.png"), png);
                }
                catch (Exception error)
                {
                    Interlocked.CompareExchange(ref _error, error.Message, null);
                }
                finally
                {
                    if (Running)
                    {
                        _buffers.Enqueue(pixels);
                    }
                    Interlocked.Decrement(ref _pending);
                }
            }
        }
    }
}
#endif
