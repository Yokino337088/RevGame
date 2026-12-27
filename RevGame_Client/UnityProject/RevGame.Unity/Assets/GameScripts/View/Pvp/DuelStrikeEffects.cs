using RevGame.Pvp.Duel;
using RevGame.Services;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>决斗场景复用四层手绘特效、双席命中画布与限量声道。只从已确认事件起播，回滚不补放。</summary>
    public sealed class DuelStrikeEffects : MonoBehaviour
    {
        // 黑方的出招图层，诊断读取 enabled 确认它实际播放。
        public Image First;
        // 白方的出招图层。
        public Image Second;
        // 黑方打出的命中特效，定位到白方的位置。
        public Image FirstImpact;
        // 白方打出的命中特效，定位到黑方的位置。
        public Image SecondImpact;
        // 普攻起手序列按动作号减一索引，法术槽为空。
        public FrameSequence[] YayaCastSequences;
        // 普攻命中序列与起手表索引一致，法术命中走程序画布。
        public FrameSequence[] YayaImpactSequences;
        // 鸦鸦每段普攻和每种法术的起手短音效，按动作顺序排列。
        public AudioClip[] YayaCastSounds;
        // 两席共用五种命中声，前三槽沿用普攻、鸦袭和鸦宴，后两槽分别是横扫和引爆。
        public AudioClip[] YayaImpactSounds;
        // 场景预置的二维声源。只叠一层重音，两席起手与命中主声复用它的混音组。
        public AudioSource Speaker;
        // 已序列化的短效模板，随内置决斗场景加载，池中所有实例共享一份材质。
        public DuelArenaFxGraphic ParticlePrefab;
        // 角色层之上的程序化技能画布，两席共用一份材质和粒子池。
        private DuelRavenGraphic _magic;
        // 两席起手及两席命中的四组网格参数，每组更新自己的出场进度。
        private DuelCastReveal[] _reveal;
        // 每场上限由画面的透明过绘预算决定。过载只跳过装饰火花。
        private readonly Particle[] _particles = new Particle[24];
        // 活跃粒子数；归还时用末位填空，逐帧无需扩容。
        private int _particleCount;
        // 上一次预热使用的模板存在时，离场才销毁对应池。
        private bool _poolReady;
        // 两席技能粒子共用鸦鸦的夜羽色系。
        private static readonly Color YayaTint = new Color(.58f, .89f, .26f);
        // 每个序列的首尾都留在同一透明画布；角色、技能和受击使用各自的美术节拍。
        public const int SequenceFrameCount = 5;

        /// <summary>依次引用图集中已导入的透明 PNG，不在命中或出招时临时读取纹理。</summary>
        [System.Serializable]
        public struct FrameSequence
        {
            /// <summary>保存帧的一组值，由围棋棋盘表现按索引使用。</summary>
            public Sprite[] Frames;
        }

        // 按座位存上一次已播放的动作起始帧。每席每帧最多开始一次动作。
        private readonly int[] _lastStart = { -1, -1 };
        // 两个出招图层各自的播放时长和缩放。
        private readonly Effect[] _casts = new Effect[2];
        // 两个命中图层可与出招同时播放。
        private readonly Effect[] _impacts = new Effect[2];
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 画布提交的法术图元与旧的普攻图层分别可观测。
        internal bool HasMagicForCheck => _magic != null && _magic.HasGeometry;
        // 已触发的动作类型位，便于验收每种动作都真正使用了不同的序列。
        internal int CastMaskForCheck { get; private set; }
        // 实际提交播放的动作音效类型位。
        internal int SoundMaskForCheck { get; private set; }
        // 已展示的命中数量。
        internal int ImpactsForCheck { get; private set; }
        // 白方实际落屏的动作类型位，用于验证同角色对局的第二席。
        internal int SecondCastMaskForCheck { get; private set; }
        // 白方实际播放的动作音效类型位。
        internal int SecondSoundMaskForCheck { get; private set; }
        // 白方实际打出的命中特效次数。
        internal int SecondImpactsForCheck { get; private set; }
        // 已借出的拖尾、碎光及冲击环数量，读取此值可确认真实短效产生。
        internal int SpawnedParticlesForCheck => _pooledParticles + (_magic == null ? 0 : _magic.Emitted);
        // 普攻向对象池累计借出的图元。
        private int _pooledParticles;
        // 在实际落屏时累计帧编号和成功提交给声源的命中级别。
        internal int ImpactFrameMaskForCheck => _kickStages | (_magic == null ? 0 : _magic.ImpactStages);
        // 实际播放过的普攻命中帧位。
        private int _kickStages;
        /// <summary>读取当前冲击音效遮罩适用检查，由所属对象在状态变化时更新。</summary>
        internal int ImpactSoundMaskForCheck { get; private set; }
        // 实际提交的五个命中音槽位，区分掠羽普通命中和引爆。
        internal int HitClipsForCheck { get; private set; }
        /// <summary>网格实际提交的低扫、二段踢、旋踢、普通法术、鸦宴及引爆各占一位。</summary>
        internal int ContactMaskForCheck => _magic == null ? 0 : _magic.ContactMask;
        /// <summary>本局确实交给额外声源的命中层次数，不含空挥、静音和互击抑制的重复声。</summary>
        internal int LayeredHitsForCheck { get; private set; }
#endif

        // 单个表现事件的播放参数，值类型随图层复用。
        private struct Effect
        {
            // 当前事件开始时的本地非缩放秒数。
            public float Start;
            // 总播放时长，单位秒。
            public float Duration;
            // 放大前的宽高，单位为擂台画布局部像素。
            public Vector2 Size;
            // 技能图层起点，拖尾沿出招方向从这里展开。
            public Vector2 Origin;
            // 招式从起点到终点的画布偏移，单位像素。只改变渲染轨迹。
            public Vector2 Travel;
            // 乌鸦飞到终点所需秒数，以已确认的命中年龄对齐。
            public float TravelSeconds;
            // 播放开始后复用这份 Sprite 引用，序列进度与扫光均由同一时钟驱动。
            public Sprite[] Frames;
            /// <summary>跟踪围棋棋盘表现的冲击是否成立。</summary>
            public bool Impact;
            // 羽环径向展开，中心移动的招式同步生成短拖尾。
            public bool Radial, Trails;
            // 开始飞行前的蓄力时间和下一次拖尾释放时间，单位表现秒。
            public float LaunchDelay, NextTrail;
            // 当前招式特效的轴向，决定颗粒拉伸和飞行方向。
            public int Facing;
            // 拖尾沿角色的颜色渐暗。
            public Color Energy;
        }

        // 一个池租约的播放状态。位置与速度都是场地设计像素，每帧不调用业务服务。
        private struct Particle
        {
            // 归还时使用 RevPool，退出场景会统一收回活跃项。
            public DuelArenaFxGraphic Graphic;
            // 归一化进度的时钟及寿命。
            public float Started, Lifetime;
            // 独立插值的起点、速度与尺寸。
            public Vector2 Origin, Velocity;
            // 颜色和图形类型用于更新共用 Shader 的顶点。
            public Color Tint;
            /// <summary>保存形状，供围棋棋盘表现读取。</summary>
            public DuelArenaFxGraphic.Shape Shape;
        }

        /// <summary>进场准备四个网格修改器、双席声道和短效池，第一击不再临时创建声源或请求加载片段。</summary>
        internal void Prepare(Transform firstActor)
        {
            if (_reveal != null)
            {
                return;
            }
            _reveal = new[]
            {
                First.GetComponent<DuelCastReveal>(), Second.GetComponent<DuelCastReveal>(),
                FirstImpact.GetComponent<DuelCastReveal>(), SecondImpact.GetComponent<DuelCastReveal>()
            };
            var layer = new GameObject("RavenMagic", typeof(RectTransform), typeof(CanvasRenderer), typeof(DuelRavenGraphic));
            _magic = layer.GetComponent<DuelRavenGraphic>();
            _magic.Initialize(First, firstActor);
            // 部分腿法关闭了导入时预载。只预热本场景已持有的短音，不另开资源请求。
            WarmClips(YayaCastSounds);
            WarmClips(YayaImpactSounds);
            for (int i = 0; i < _castVoices.Length; i++)
            {
                _castVoices[i] = CreateVoice();
                _hitVoices[i] = CreateVoice();
            }
            _poolReady = true;
            for (int index = 0; index < _particles.Length; index++)
            {
                _particles[index].Graphic = RevPool.Get<DuelArenaFxGraphic>(ParticlePrefab.gameObject, First.transform.parent);
            }
            for (int index = 0; index < _particles.Length; index++)
            {
                RevPool.Return(_particles[index].Graphic, 0);
                _particles[index] = default;
            }
        }

        // 每席独占一个起手声源，追帧时可从对应采样点播放。
        private readonly AudioSource[] _castVoices = new AudioSource[2];
        /// <summary>每席保留一个主撞击声源，连段替换尾音，互击可分别调低两边的音量。</summary>
        private readonly AudioSource[] _hitVoices = new AudioSource[2];
        /// <summary>按席位记录上次撞击的非缩放时刻，互击去重不依赖音频线程是否已开始播放。</summary>
        private readonly float[] _lastHitAt = { float.NegativeInfinity, float.NegativeInfinity };
        /// <summary>互击时保留更重的一层，避免总是由先处理的黑方决定声音。</summary>
        private int _accentPriority;

        /// <summary>只载入场景已绑定而尚未读取的短音数据，片段寿命跟随现有擂台资源租约。</summary>
        private static void WarmClips(AudioClip[] clips)
        {
            foreach (AudioClip clip in clips)
            {
                if (clip != null && clip.loadState == AudioDataLoadState.Unloaded)
                {
                    clip.LoadAudioData();
                }
            }
        }

        /// <summary>进场时创建一次，继承场景混音组。声源附在擂台根上，离场随根销毁。</summary>
        private AudioSource CreateVoice()
        {
            AudioSource voice = Speaker.gameObject.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 0;
            voice.outputAudioMixerGroup = Speaker.outputAudioMixerGroup;
            return voice;
        }

        // 每席按起始帧消费一次权威起手。同角色共用素材，播放状态和去重各自独立。
        public void Observe(int seat, int action, int startFrame, int facing, Vector2 position, float reach, float age = 0)
        {
            if (action <= 0 || startFrame <= _lastStart[seat])
            {
                return;
            }
            _lastStart[seat] = startFrame;
            bool spell = DuelRavenGraphic.IsSpell(action);
            if (spell)
            {
                // 连招取消的前一段普攻及时收尾。法术本体逐帧跟随动作，起手粒子按事件只播一次。
                (seat == 0 ? First : Second).enabled = false;
                if (age < DuelConfig.ActionHitFrame(action))
                {
                    _magic.Scatter(position + new Vector2(54 * facing, 62), facing, action == 3 ? 7 : 4, false);
                }
            }
            else
            {
                CastKick(seat, action, facing, position, reach);
            }
            // 法术起手给命中瞬态留余量，空挥也能听到出招。
            AudioClip clip = YayaCastSounds[action - 1];
            bool audible = PlayCast(seat, clip, age * DuelActionTiming.Step, spell ? .44f : .48f);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            int bit = 1 << (action - 1);
            CastMaskForCheck |= bit;
            if (seat == 1)
            {
                SecondCastMaskForCheck |= bit;
            }
            if (audible)
            {
                SoundMaskForCheck |= bit;
                if (seat == 1)
                {
                    SecondSoundMaskForCheck |= bit;
                }
            }
#endif
        }

        // 从表现快照同步两席特效，回放和网络追帧都使用角色本身的播放头。
        internal void Present(DuelSnapshot state, Vector2 fraction, Vector2 first, Vector2 second)
        {
            // 施法中被打断时收掉尚未响起的破风或响指，命中声由另一个声源自然播完。
            if ((state.FirstStun > 0 || state.FirstHealth == 0) && _castVoices[0].isPlaying)
            {
                _castVoices[0].Stop();
            }
            if ((state.SecondStun > 0 || state.SecondHealth == 0) && _castVoices[1].isPlaying)
            {
                _castVoices[1].Stop();
            }
            _magic.Present(state, fraction, first, second);
        }

        // 三段腿法沿用手绘轨迹。普攻可与程序化技能命中层同时存在。
        private void CastKick(int seat, int action, int facing, Vector2 position, float reach)
        {
            float contact = ContactSeconds(action);
            float height = action switch { 1 => -90, 5 => 15, _ => 70 };
            Vector2 origin = position + new Vector2(facing * 65, height);
            Vector2 size = new Vector2(reach * .84f, action == 1 ? 135 : 200);
            ref Effect effect = ref _casts[seat];
            Begin(seat == 0 ? First : Second, _reveal[seat], ref effect, YayaCastSequences[action - 1].Frames, origin, size,
                contact + .17f, facing, false, YayaTint);
            effect.Travel = new Vector2(facing * Mathf.Max(0, reach * .57f - 65), action == 6 ? 30 : 0);
            effect.LaunchDelay = contact * .24f;
            effect.TravelSeconds = contact;
            effect.Trails = true;
        }

        // 以原生命中年龄为基准计算图形抵达时刻，单位为表现秒。
        private static float ContactSeconds(int action)
        {
            return DuelConfig.ActionHitFrame(action) * DuelConfig.FrameMs / 1000f;
        }

        /// <summary>只消费原生确认的命中，画布和主撞击声使用同一事件，普通腿法额外叠手绘序列。</summary>
        public void Hit(int seat, int action, int facing, Vector2 target, bool detonated)
        {
            int tier = Tier(action);
            Vector2 point = _magic.Impact(seat, action, facing, target, detonated);
            if (!DuelRavenGraphic.IsSpell(action))
            {
                KickImpact(seat, action, facing, point);
            }
            // 引爆音包含横扫，保留独立槽位，不能把横扫和引爆同时当成主声。
            int sound = action switch { 4 when detonated => 4, 4 => 3, _ => tier };
            bool audible = PlayImpact(seat, action, sound);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ImpactsForCheck++;
            if (audible)
            {
                ImpactSoundMaskForCheck |= 1 << tier;
                HitClipsForCheck |= 1 << sound;
            }
            if (seat == 1)
            {
                SecondImpactsForCheck++;
            }
#endif
        }

        /// <summary>三段腿法的冲击环逐步变大，沿攻击方向的尖刺交给同一画布绘制，避免每根火花各借一个对象。</summary>
        private void KickImpact(int seat, int action, int facing, Vector2 origin)
        {
            float size = action switch { 1 => 226, 5 => 272, _ => 336 };
            Begin(seat == 0 ? FirstImpact : SecondImpact, _reveal[seat + 2], ref _impacts[seat],
                YayaImpactSequences[action - 1].Frames, origin, Vector2.one * size, .25f, facing, true, YayaTint, impact: true);
            if (GameDisplaySettings.Budget.Enabled(RevVisualMute.Flash))
            {
                SpawnRing(origin, Vector2.one * (size * 1.13f), YayaTint, .25f);
            }
        }

        // 将六种动作映射为普攻、技能、大招三级强度。普攻段位共享冲击级别，起手仍各有音色。
        private static int Tier(int action)
        {
            return action == 3 ? 2 : action == 2 || action == 4 ? 1 : 0;
        }

        // 起手从小范围展开。确认命中先画出亮核，再由序列扩散；每次复用同一个场景图层。
        private static void Begin(Image layer, DuelCastReveal reveal, ref Effect effect, Sprite[] frames, Vector2 position, Vector2 size, float seconds, int facing, bool radial, Color energy, bool impact = false)
        {
            effect = new Effect
            {
                Start = Time.unscaledTime, Duration = seconds, Size = size, Origin = position,
                Frames = frames, Impact = impact, Radial = radial, Facing = facing, Energy = energy
            };
            layer.sprite = frames[0];
            layer.color = new Color(1, 1, 1, impact ? ImpactOpacity : 0);
            layer.rectTransform.anchoredPosition = position;
            layer.rectTransform.sizeDelta = size * (impact ? .66f : .40f);
            layer.rectTransform.localScale = new Vector3(facing < 0 ? -1 : 1, 1, 1);
            layer.enabled = true;
            reveal.Paint(impact ? .73f : 0, radial);
        }

        /// <summary>关闪光后保留低亮度的接触位置提示，首帧和随后更新使用同一透明度。</summary>
        private static float ImpactOpacity => GameDisplaySettings.Budget.Enabled(RevVisualMute.Flash) ? 1 : .36f;

        /// <summary>二维声源沿用项目开关、总音量和音效分组，零音量不提交无声的重音。</summary>
        private static float EffectsVolume => RevSound.Enabled && !RevSound.Mute
            ? RevSound.MasterVolume * RevSound.GetVolume(RevSoundKind.Sfx) : 0;

        /// <summary>按实际动作年龄播放起手音。追帧跨过整段起手就跳过，不能在命中后补播蓄力。</summary>
        private bool PlayCast(int seat, AudioClip clip, float elapsed, float gain)
        {
            var voice = _castVoices[seat];
            voice.Stop();
            float volume = EffectsVolume;
            if (volume <= 0 || clip == null || elapsed >= clip.length)
            {
                return false;
            }
            voice.clip = clip;
            voice.volume = gain * volume;
            voice.timeSamples = Mathf.Min(clip.samples - 1, Mathf.RoundToInt(elapsed * clip.frequency));
            voice.Play();
            return true;
        }

        /// <summary>用短促主声标记接触点，较重的命中再补一层。每席只留一个主声，两席共用一个附加声源。</summary>
        private bool PlayImpact(int seat, int action, int sound)
        {
            float volume = EffectsVolume;
            AudioClip clip = YayaImpactSounds[sound];
            if (volume <= 0 || clip == null)
            {
                return false;
            }
            // 把破风的尾音往后压。互击时两份相同波形可能同相叠加，两边一起减半，只留一个重音。
            _castVoices[seat].volume *= .28f;
            AudioSource other = _hitVoices[1 - seat];
            bool clash = Time.unscaledTime - _lastHitAt[1 - seat] < .08f;
            _lastHitAt[seat] = Time.unscaledTime;
            if (clash || other.isPlaying)
            {
                other.volume *= clash ? .5f : .25f;
            }
            // 三段腿法由快到沉。法术保留原速，确保引爆和鸦宴的第二个瞬态与第二圈特效对齐。
            float pitch = action switch { 1 => 1.12f, 5 => .99f, 6 => .86f, _ => 1f };
            float gain = action switch { 1 => .78f, 5 => .77f, 6 => .81f, 3 => .84f, _ => .79f };
            StrikeVoice(_hitVoices[seat], clip, pitch, volume * gain * (clash ? .5f : 1));
            int priority = action switch { 1 => 0, 5 => 1, 6 => 2, 2 => 3, 3 => 6, 4 when sound == 4 => 5, _ => 4 };
            if (clash && _accentPriority >= priority)
            {
                return true;
            }

            // 第一段只响干脆的一声。后两踢借羽片的高频起音，法术则用降调短踢填补低频。
            _accentPriority = priority;
            if (action == 1)
            {
                Speaker.Stop();
                return true;
            }
            bool kick = sound == 0;
            AudioClip accent = YayaImpactSounds[kick ? 1 : 0];
            if (accent != null)
            {
                float accentPitch = kick ? 1.34f : sound is 2 or 4 ? .76f : .92f;
                float accentGain = action switch { 5 => .13f, 6 => .21f, 3 => .18f, 4 when sound == 4 => .23f, _ => .15f };
                StrikeVoice(Speaker, accent, accentPitch, volume * accentGain);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                LayeredHitsForCheck++;
#endif
            }
            return true;
        }

        /// <summary>替换单个声道的旧尾音，从样本起点重播，音高仅影响这个声道。</summary>
        private static void StrikeVoice(AudioSource voice, AudioClip clip, float pitch, float volume)
        {
            voice.Stop();
            voice.clip = clip;
            voice.pitch = pitch;
            voice.volume = volume;
            voice.Play();
        }

        // 每帧推进独立的起手/命中层与粒子租约。逻辑事件只在确认帧进入 Observe 和 Hit。
        private void Update()
        {
            if (_reveal == null)
            {
                return;
            }
            float now = Time.unscaledTime;
            Paint(First, _reveal[0], ref _casts[0], now);
            Paint(Second, _reveal[1], ref _casts[1], now);
            Paint(FirstImpact, _reveal[2], ref _impacts[0], now);
            Paint(SecondImpact, _reveal[3], ref _impacts[1], now);
            for (int index = _particleCount - 1; index >= 0; index--)
            {
                ref Particle particle = ref _particles[index];
                float age = now - particle.Started;
                if (age >= particle.Lifetime)
                {
                    ReturnParticle(index);
                    continue;
                }
                float phase = Mathf.Clamp01(age / particle.Lifetime);
                Vector2 offset = particle.Velocity * age * (1 - .35f * phase);
                particle.Graphic.rectTransform.anchoredPosition = particle.Origin + offset;
                Color tint = particle.Tint;
                tint.a *= 1 - phase * phase;
                particle.Graphic.color = tint;
                particle.Graphic.Paint(particle.Shape, phase);
            }
        }

        // 蓄力、加速和收尾各有曲线，拖尾只随图形飞行，对权威命中没有副作用。
        private void Paint(Image layer, DuelCastReveal reveal, ref Effect effect, float now)
        {
            if (!layer.enabled)
            {
                return;
            }
            float age = now - effect.Start;
            float progress = Mathf.Clamp01(age / effect.Duration);
            if (progress >= 1)
            {
                layer.enabled = false;
                return;
            }

            float appear = effect.Impact ? 1 : Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0, Mathf.Min(.07f, effect.Duration * .28f), age));
            float dissipate = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.30f, 1, progress));
            float size = effect.Impact ? Mathf.Lerp(.66f, 1.17f, 1 - (1 - progress) * (1 - progress)) : Mathf.Lerp(.40f, 1.06f, appear);
            float flight = effect.TravelSeconds > 0 ? Mathf.InverseLerp(effect.LaunchDelay, effect.TravelSeconds, age) : 0;
            float distance = flight * (2 - flight);
            Vector2 position = effect.Origin + effect.Travel * distance;
            layer.rectTransform.anchoredPosition = position;
            layer.rectTransform.sizeDelta = effect.Size * size;
            int frame = Mathf.Min((int)(progress * effect.Frames.Length), effect.Frames.Length - 1);
            Sprite sprite = effect.Frames[frame];
            if (layer.sprite != sprite)
            {
                layer.sprite = sprite;
            }
            layer.color = new Color(1, 1, 1, appear * dissipate * (effect.Impact ? ImpactOpacity : 1));
            reveal.Paint(effect.Impact ? Mathf.Lerp(.73f, 1, progress) : appear, effect.Radial);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (effect.Impact)
            {
                _kickStages |= 1 << frame;
            }
#endif
            if (effect.Trails && flight > 0 && flight < 1 && age >= effect.NextTrail)
            {
                effect.NextTrail = age + .034f;
                Vector2 direction = effect.Travel.sqrMagnitude > 1 ? effect.Travel.normalized : Vector2.right * effect.Facing;
                Vector2 tail = position - direction * effect.Size.x * .24f;
                SpawnParticle(tail, direction * 168, new Vector2(effect.Size.x * .66f, 52), effect.Energy, .18f, DuelArenaFxGraphic.Shape.Streak);
            }
        }

        // 环形粒子不受朝向影响，使用相同的池和顶点参数。
        private void SpawnRing(Vector2 origin, Vector2 size, Color tint, float lifetime)
        {
            SpawnParticle(origin, Vector2.zero, size, tint, lifetime, DuelArenaFxGraphic.Shape.Ring);
        }

        // 只借用限量实例，峰值时优先保证主图形，额外火花可以丢弃。
        private void SpawnParticle(Vector2 origin, Vector2 velocity, Vector2 size, Color tint, float lifetime, DuelArenaFxGraphic.Shape shape)
        {
            if (!_poolReady || _particleCount == _particles.Length)
            {
                return;
            }
            var graphic = RevPool.Get<DuelArenaFxGraphic>(ParticlePrefab.gameObject, First.transform.parent);
            if (graphic == null)
            {
                return;
            }
            RectTransform rect = graphic.rectTransform;
            rect.anchoredPosition = origin;
            rect.sizeDelta = size;
            rect.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(velocity.y, velocity.x) * Mathf.Rad2Deg);
            graphic.color = tint;
            graphic.Paint(shape, 0);
            _particles[_particleCount++] = new Particle
            {
                Graphic = graphic, Origin = origin, Velocity = velocity,
                Tint = tint, Started = Time.unscaledTime, Lifetime = lifetime, Shape = shape
            };
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _pooledParticles++;
#endif
        }

        // 交换末项后归还短效，组件退出时不会留下上一局的轨迹。
        private void ReturnParticle(int index)
        {
            RevPool.Return(_particles[index].Graphic, 0);
            _particles[index] = _particles[--_particleCount];
            _particles[_particleCount] = default;
        }

        /// <summary>场景卸载或组件停用时停止所有在播声道、清掉命中画布，最后归还粒子租约。</summary>
        private void OnDisable()
        {
            if (Speaker != null)
            {
                Speaker.Stop();
            }
            for (int i = 0; i < _castVoices.Length; i++)
            {
                _lastHitAt[i] = float.NegativeInfinity;
                if (_castVoices[i] != null)
                {
                    _castVoices[i].Stop();
                }
                if (_hitVoices[i] != null)
                {
                    _hitVoices[i].Stop();
                }
            }
            if (_magic != null)
            {
                _magic.ClearEffects();
            }
            if (_reveal != null)
            {
                // 停用当前组件时可能仍显示场景根，让四层手绘特效和程序画布一起消失。
                HideLayer(First);
                HideLayer(Second);
                HideLayer(FirstImpact);
                HideLayer(SecondImpact);
            }
            while (_particleCount > 0)
            {
                ReturnParticle(_particleCount - 1);
            }
        }

        /// <summary>卸载时特效子物体可能已先销毁，只关闭仍存活的图层。</summary>
        private static void HideLayer(Image layer)
        {
            if (layer != null)
            {
                layer.enabled = false;
            }
        }

        // 这个池按场景持有的模板建键，离场销毁该池，其它系统的对象池不受影响。
        private void OnDestroy()
        {
            if (_poolReady && ParticlePrefab != null)
            {
                RevPool.DestroyPool(ParticlePrefab.gameObject);
            }
        }
    }
}
