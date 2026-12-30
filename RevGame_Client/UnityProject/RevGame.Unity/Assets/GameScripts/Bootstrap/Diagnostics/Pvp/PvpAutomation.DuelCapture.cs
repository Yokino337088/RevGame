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
            /// <summary>最多四份在途像素，慢盘来不及写时及时报错。每份是一个完整的 RGB24 画面。</summary>
            private const int MaxPending = 4;

            /// <summary>每张 1920 × 1080 帧的 RGB 字节数，用序号定位独立区间。</summary>
            private const int FrameBytes = 1920 * 1080 * 3;

            /// <summary>仅录制期间存在的原始像素缓冲文件，关闭最后一个句柄时自动删除，取消或失败也不留副本。</summary>
            private FileStream _staging;

            /// <summary>原始帧暂存后立即归还数组，把大块分配移到操作开始前。</summary>
            private readonly ConcurrentQueue<byte[]> _buffers = new ConcurrentQueue<byte[]>();

            /// <summary>时间和原帧号来自同一个帧末，与输出序号一一对应。</summary>
            private readonly Timeline _timeline = new Timeline();

            /// <summary>以动画器实际出招的起始逻辑帧去重，隔离房间只录制黑方六连。</summary>
            private int _observedStart = -1;

            /// <summary>复用主监听器最近一小段输出，核对播放器实际有声。只保留各帧峰值。</summary>
            private readonly float[] _samples = new float[2048];

            /// <summary>这一轮听到的最大绝对采样值，静音时为零。</summary>
            private float _peak;

            /// <summary>本轮主撞击声道的峰值。与总线分开采样，避免把背景声当作真实命中音。</summary>
            private float _impactPeak;

            /// <summary>六连完成后、返回大厅前的活跃监听器数，区分换场时的提示与战斗中的重复监听。</summary>
            private int _activeListeners;

            /// <summary>绑定原工程忽略目录，调用方不能指定路径或覆盖旧录制。</summary>
            private readonly string _directory = Path.GetFullPath(Path.Combine(
                "../../../.codex/work/duel-six", Guid.NewGuid().ToString("N")));

            /// <summary>尚未完成的暂存或编码任务数。只有归零后才能交付这轮帧表和关闭临时文件。</summary>
            private int _pending;

            /// <summary>首个错误由发生故障的线程写入，主线程据此终止采集。</summary>
            private string _error;

            /// <summary>录制成功、失败或撤销后置为假。</summary>
            internal bool Running { get; private set; } = true;

            /// <summary>供证据编码器读取的实际采样时间，同时记录每张图所见的连击进度。</summary>
            [Serializable]
            private sealed class Timeline
            {
                /// <summary>录制时设备混音采样率。与素材采样率独立，供核对 DSP 块长。</summary>
                public int outputSampleRate;
                /// <summary>音频一次混合的输出样本数，游标和 DSP 可能按块更新。</summary>
                public int dspBufferSamples;
                /// <summary>输出缓冲块数，记录设备配置，不拿它直接抵扣声画差。</summary>
                public int dspBufferCount;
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
                /// <summary>与 PNG 一一对应的角色、画面比例和坐标。</summary>
                public List<Framing> framing = new List<Framing>(120);
                /// <summary>包含未保存为截图的真实渲染帧，避免 30 Hz 截图上限掩盖关键时刻。</summary>
                public List<RenderSync> renderSync = new List<RenderSync>(512);
                /// <summary>按首次观察时间记录动作和特效，预留六次起手、六次命中、三次特殊瞬态。</summary>
                public List<Cue> cues = new List<Cue>(16);
            }

            /// <summary>与 PNG 序号配对的两席真实绘制状态。只记值和原画名，不持有场景对象。</summary>
            [Serializable]
            private struct Framing
            {
                /// <summary>黑方角色在擂台内的绘制锚点，单位为舞台设计像素。</summary>
                public Vector2 firstLocal;
                /// <summary>白方角色在擂台内的绘制锚点。</summary>
                public Vector2 secondLocal;
                /// <summary>黑方角色中心在截图中的像素坐标，原点在左下。</summary>
                public Vector2 firstScreen;
                /// <summary>白方角色中心在截图中的像素坐标，原点在左下。</summary>
                public Vector2 secondScreen;
                /// <summary>本帧镜头实际使用的舞台比例。</summary>
                public float presentationScale;
                /// <summary>黑方此时显示的原画资源名。</summary>
                public string firstSprite;
                /// <summary>白方此时显示的原画资源名。</summary>
                public string secondSprite;
            }

            /// <summary>每个帧末采样一次。截图按原有上限取舍时仍保留短暂声画触点。</summary>
            [Serializable]
            private struct RenderSync
            {
                /// <summary>Unity 游戏画面帧号，与 sourceFrames 使用同一坐标。</summary>
                public int frame;
                /// <summary>距录制起点的实际毫秒，读取在回读像素和编码前。</summary>
                public double ms;
                /// <summary>同一帧末音频引擎时钟，单位为秒。</summary>
                public double dsp;
                /// <summary>黑方起手声源最近一次开始播放或计划起播的 DSP 秒。</summary>
                public double castStartDsp;
                /// <summary>黑方命中声源最近一次开始播放或计划起播的 DSP 秒。</summary>
                public double impactStartDsp;
                /// <summary>起手片段当前位置。未播放返回负数，不把停止当作第零个采样。</summary>
                public int castSample;
                /// <summary>命中片段当前位置。未播放返回负数。</summary>
                public int impactSample;
                /// <summary>当前角色和法术共同使用的鸦宴秒数。其它动作返回负值。</summary>
                public float flockSeconds;
                /// <summary>帧末从本局背景材质读回的月蚀深度。</summary>
                public float night;
                /// <summary>帧末黑方确认命中后地环投在石面上的光量。</summary>
                public float groundEcho;
            }

            /// <summary>以实际画面首帧为锚点，分别给出发声请求及播放器游标的证据。正差值表示画面晚于声音。</summary>
            [Serializable]
            private struct Cue
            {
                /// <summary>起手、命中、响指、破印回响或落地回响。</summary>
                public string kind;
                /// <summary>真实动作编号，按黑方实际出手和命中分别取值。</summary>
                public int action;
                /// <summary>首次可见原画或实际提交效果网格的渲染帧。</summary>
                public int frame;
                /// <summary>相对第一张录制画面的毫秒。</summary>
                public double ms;
                /// <summary>本次画面帧末的 DSP 时刻。</summary>
                public double dsp;
                /// <summary>本段播放对应的请求或计划起播时刻。</summary>
                public double startDsp;
                /// <summary>实际提交至播放器的音频名。</summary>
                public string clip;
                /// <summary>片段导入后的每秒采样数。</summary>
                public int frequency;
                /// <summary>主声道播放速率，用于还原样点与 DSP 时间的映射。</summary>
                public float pitch;
                /// <summary>起播时实际跳过的采样数。</summary>
                public int seek;
                /// <summary>目标瞬态在实际片段采样率下的位置。</summary>
                public int targetSample;
                /// <summary>画面帧末的实测播放位置，负值表示声源没有播放。</summary>
                public int sample;
                /// <summary>已确认本次请求与有效片段对应时为真。</summary>
                public bool dspValid;
                /// <summary>画面相对请求预计瞬态的毫秒差，须先检查 dspValid。</summary>
                public double dspDeltaMs;
                /// <summary>声道游标已经实际推进，可估计播放器时间差。</summary>
                public bool cursorValid;
                /// <summary>可用采样所在渲染帧，便于核对首帧尚未推进时借用的同段后继观测。</summary>
                public int cursorFrame;
                /// <summary>游标换算的画面偏差，不含扬声器、屏幕及系统输出链路延迟。</summary>
                public double cursorDeltaMs;
            }

            /// <summary>只读回执将业务阶段和写盘结果分开，避免刚打完六击就读到尚未生成的文件。</summary>
            internal Dictionary<string, object> State()
            {
                return new Dictionary<string, object>
                {
                    ["stage"] = Running ? "recording" : _error == null ? "passed" : "failed",
                    ["error"] = _error ?? "", ["directory"] = _directory,
                    ["frames"] = _timeline.sourceFrames.Count, ["pending"] = Volatile.Read(ref _pending),
                    ["renderFrames"] = _timeline.renderSync.Count, ["cueCount"] = _timeline.cues.Count,
                    ["audioPeak"] = _peak, ["impactPeak"] = _impactPeak, ["listenerVolume"] = AudioListener.volume,
                    ["activeListeners"] = _activeListeners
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
                    CloseStaging();
                }
            }

            /// <summary>从首个渲染帧录到末击余波消散。整个过程只采样，不修改游戏时钟、帧率和输入。</summary>
            internal IEnumerator Capture(PvpDuelView view)
            {
                _timeline.outputSampleRate = AudioSettings.outputSampleRate;
                AudioSettings.GetDSPBufferSize(out _timeline.dspBufferSamples, out _timeline.dspBufferCount);
                var end = new WaitForEndOfFrame();
                double start = -1;
                double stop = double.PositiveInfinity;
                double next = 0;
                var screen = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
                try
                {
                    // 六连尚未提交输入。先分配有界队列，避免落击首帧临时扩容。
                    for (int i = 0; i < MaxPending; i++)
                    {
                        _buffers.Enqueue(new byte[FrameBytes]);
                    }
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
                        try
                        {
                            SampleTiming(view, (now - start) * 1000);
                            // 短暂响指、落令和地环首帧也要入片，避免录制节流遗漏实际已显示的瞬态。
                            bool key = view.Effects.SnapFrameForCapture == Time.frameCount ||
                                view.Effects.SpellHitFrameForCapture == Time.frameCount ||
                                view.Effects.FlockEchoFrameForCapture == Time.frameCount;
                            if (now < next && !key)
                            {
                                continue;
                            }
                            // 以实际时间表为准。落后一帧时不重复采当前画面追赶目标采样点。
                            next = Math.Max(now + .020, start + (Math.Floor((now - start) * 30) + 1) / 30d);
                            CaptureFrame(screen, view, (int)Math.Round((now - start) * 1000));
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
                    if (!Running || _error != null)
                    {
                        CloseStaging();
                    }
                }

                while (Running && Volatile.Read(ref _pending) > 0)
                {
                    yield return null;
                }
                // 所有读屏结束后才压缩 PNG。录制窗口内不会有编码器连续分配数百 MB 的托管数组。
                if (Running && _error == null)
                {
                    int count = _timeline.sourceFrames.Count;
                    Interlocked.Increment(ref _pending);
                    if (!ThreadPool.QueueUserWorkItem(_ => EncodeFrames(count)))
                    {
                        _error = "无法派发六连帧编码。";
                        Interlocked.Decrement(ref _pending);
                    }
                    while (Running && Volatile.Read(ref _pending) > 0)
                    {
                        yield return null;
                    }
                }
                try
                {
                    if (Running && _error == null)
                    {
                        // 只在录制结束后查询一次，采帧窗口内不做场景遍历。
                        foreach (AudioListener listener in UnityEngine.Object.FindObjectsOfType<AudioListener>())
                        {
                            if (listener.isActiveAndEnabled)
                            {
                                _activeListeners++;
                            }
                        }
                        ResolveCursors();
                        File.WriteAllText(Path.Combine(_directory, "frames.json"), JsonUtility.ToJson(_timeline));
                    }
                }
                catch (Exception error)
                {
                    _error = error.Message;
                }
                finally
                {
                    CloseStaging();
                    _buffers.Clear();
                    Running = false;
                }
            }

            /// <summary>在截图节流前观察实际绘制结果，频繁路径仅追加值类型；不触发额外相机绘制。</summary>
            private void SampleTiming(PvpDuelView view, double elapsedMs)
            {
                DuelStrikeEffects effects = view.Effects;
                AudioSource cast = effects.CastVoiceForCapture;
                AudioSource impact = effects.ImpactVoiceForCapture;
                Vector4 phase = view.CameraRig.TerraceForCheck;
                var tick = new RenderSync
                {
                    frame = Time.frameCount, ms = elapsedMs, dsp = AudioSettings.dspTime,
                    flockSeconds = effects.FlockTime(0), night = phase.y, groundEcho = phase.z,
                    castStartDsp = effects.CastDspForCapture,
                    impactStartDsp = effects.ImpactDspForCapture,
                    castSample = cast != null && cast.isPlaying ? cast.timeSamples : -1,
                    impactSample = impact != null && impact.isPlaying ? impact.timeSamples : -1
                };
                _timeline.renderSync.Add(tick);

                // 过渡首图可能完全透明。只有真实起手被确认且原画已可见时才记一次。
                int start = view.FirstAnimator.LastObservedAttackStart;
                var presented = view.HudPanel?.Data?.Frame ?? default;
                if (start >= 0 && start != _observedStart && presented.FirstAction > 0 &&
                    presented.FirstAction == effects.CastActionForCapture && presented.Frame - presented.FirstAge == start &&
                    view.First.isActiveAndEnabled && view.First.sprite != null && view.First.canvasRenderer.GetAlpha() > 0)
                {
                    _observedStart = start;
                    AddCue("cast", effects.CastActionForCapture, tick, cast, effects.CastSeekForCapture, 0, true);
                }
                if (effects.KickImpactFrameForCapture == tick.frame || effects.SpellHitFrameForCapture == tick.frame)
                {
                    AddCue("impact", effects.ImpactActionForCapture, tick, impact, effects.ImpactSeekForCapture, 0, false);
                }
                // 这里只认网格写入者给出的首帧；录制器不使用理论动作年龄生成事件。
                if (effects.SnapFrameForCapture == tick.frame)
                {
                    AddCue("snap", 3, tick, cast, effects.CastSeekForCapture, DuelActionTiming.SnapSeconds, true);
                }
                if (effects.MarkEchoFrameForCapture == tick.frame)
                {
                    AddCue("markEcho", 4, tick, impact, effects.ImpactSeekForCapture, DuelActionTiming.MarkEcho, false);
                }
                if (effects.FlockEchoFrameForCapture == tick.frame)
                {
                    AddCue("flockEcho", 3, tick, impact, effects.ImpactSeekForCapture, DuelActionTiming.FlockEcho, false);
                }
            }

            /// <summary>保留音频请求原值。原始音轨以 44.1 kHz 制作，目标样本按导入后的频率折算。</summary>
            private void AddCue(string kind, int action, RenderSync tick, AudioSource voice, int seek, double sourceSeconds, bool isCast)
            {
                AudioClip clip = voice != null && seek >= 0 ? voice.clip : null;
                var cue = new Cue
                {
                    kind = kind, action = action, frame = tick.frame, ms = tick.ms, dsp = tick.dsp,
                    startDsp = isCast ? tick.castStartDsp : tick.impactStartDsp,
                    sample = isCast ? tick.castSample : tick.impactSample,
                    seek = seek, clip = clip != null ? clip.name : "",
                    frequency = clip != null ? clip.frequency : 0,
                    pitch = voice != null ? voice.pitch : 0
                };
                cue.targetSample = (int)Math.Round(sourceSeconds * cue.frequency);
                cue.dspValid = cue.startDsp > 0 && cue.frequency > 0 && cue.pitch > 0;
                if (cue.dspValid)
                {
                    cue.dspDeltaMs = 1000 * (cue.dsp - cue.startDsp - (cue.targetSample - cue.seek) / (cue.frequency * (double)cue.pitch));
                }
                _timeline.cues.Add(cue);
            }

            /// <summary>录制结束后再配对播放器。起播帧未推进时只查同一次起播的后继样本，换声或未播直接保留无效标志。</summary>
            private void ResolveCursors()
            {
                for (int i = 0; i < _timeline.cues.Count; i++)
                {
                    Cue cue = _timeline.cues[i];
                    if (!cue.dspValid)
                    {
                        continue;
                    }
                    bool cast = cue.kind == "cast" || cue.kind == "snap";
                    foreach (RenderSync tick in _timeline.renderSync)
                    {
                        if (tick.frame < cue.frame)
                        {
                            continue;
                        }
                        if ((cast ? tick.castStartDsp : tick.impactStartDsp) != cue.startDsp)
                        {
                            break;
                        }
                        int sample = cast ? tick.castSample : tick.impactSample;
                        if (sample <= cue.seek)
                        {
                            continue;
                        }
                        cue.cursorValid = true;
                        cue.cursorFrame = tick.frame;
                        cue.cursorDeltaMs = 1000 * (cue.dsp - tick.dsp + (sample - cue.targetSample) / (cue.frequency * (double)cue.pitch));
                        _timeline.cues[i] = cue;
                        break;
                    }
                }
            }

            /// <summary>帧末读取屏幕并锁定时间和序号。后台暂存不同的文件区间，即使线程顺序变化也不会打乱时间轴。</summary>
            private void CaptureFrame(Texture2D screen, PvpDuelView view, int milliseconds)
            {
                if (Volatile.Read(ref _pending) >= MaxPending)
                {
                    throw new IOException("六连截图编码积压，停止采集。");
                }
                int index = _timeline.sourceFrames.Count;
                if (index == 0)
                {
                    Directory.CreateDirectory(_directory);
                    _staging = new FileStream(Path.Combine(_directory, "capture.tmp"), FileMode.CreateNew,
                        FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
                }
                screen.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0, false);
                var raw = screen.GetRawTextureData<byte>();
                if (!_buffers.TryDequeue(out byte[] pixels))
                {
                    throw new IOException("六连截图缓冲尚未归还。");
                }
                raw.CopyTo(pixels);
                DuelStrikeEffects effects = view.Effects;
                RectTransform first = view.First.rectTransform;
                RectTransform second = view.Second.rectTransform;
                _timeline.framing.Add(new Framing
                {
                    firstLocal = first.anchoredPosition, secondLocal = second.anchoredPosition,
                    firstScreen = RectTransformUtility.WorldToScreenPoint(null, first.position),
                    secondScreen = RectTransformUtility.WorldToScreenPoint(null, second.position),
                    presentationScale = view.CameraRig.PresentationScale,
                    firstSprite = view.First.sprite != null ? view.First.sprite.name : "",
                    secondSprite = view.Second.sprite != null ? view.Second.sprite.name : ""
                });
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
                if (!ThreadPool.QueueUserWorkItem(_ => StageFrame(index, pixels)))
                {
                    Interlocked.Decrement(ref _pending);
                    throw new IOException("无法暂存截图。");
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

            /// <summary>后台仅写入本帧的固定区间并归还数组。独立录制实例之间不共享文件或锁。</summary>
            private void StageFrame(int index, byte[] pixels)
            {
                try
                {
                    FileStream file = Volatile.Read(ref _staging);
                    if (file != null)
                    {
                        lock (file)
                        {
                            file.Position = (long)index * FrameBytes;
                            file.Write(pixels, 0, FrameBytes);
                        }
                    }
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
                    FinishWork();
                }
            }

            /// <summary>录完后串行取回原始帧，沿用线程安全的无损编码。录制被取消或磁盘数据不完整时停止交付。</summary>
            private void EncodeFrames(int count)
            {
                try
                {
                    FileStream file = Volatile.Read(ref _staging);
                    if (file == null || !_buffers.TryDequeue(out byte[] pixels))
                    {
                        throw new IOException("没有可用的六连录制数据。");
                    }
                    file.Position = 0;
                    for (int i = 0; i < count && Volatile.Read(ref _error) == null; i++)
                    {
                        int offset = 0;
                        while (offset < FrameBytes)
                        {
                            int read = file.Read(pixels, offset, FrameBytes - offset);
                            if (read == 0)
                            {
                                throw new EndOfStreamException("六连录制帧不完整。");
                            }
                            offset += read;
                        }
                        byte[] png = ImageConversion.EncodeArrayToPNG(pixels, GraphicsFormat.R8G8B8_UNorm, 1920, 1080);
                        File.WriteAllBytes(Path.Combine(_directory, $"frame_{i:D3}.png"), png);
                    }
                }
                catch (Exception error)
                {
                    Interlocked.CompareExchange(ref _error, error.Message, null);
                }
                finally
                {
                    FinishWork();
                }
            }

            /// <summary>取消可能发生在磁盘写入途中，最后的后台任务负责完成清理。</summary>
            private void FinishWork()
            {
                if (Interlocked.Decrement(ref _pending) == 0 && Volatile.Read(ref _error) != null)
                {
                    CloseStaging();
                }
            }

            /// <summary>录制结束、取消或失败共用同一个幂等关闭入口，避免原始帧留在机器上。</summary>
            private void CloseStaging()
            {
                if (Volatile.Read(ref _pending) == 0)
                {
                    Interlocked.Exchange(ref _staging, null)?.Dispose();
                }
            }
        }
    }
}
#endif
