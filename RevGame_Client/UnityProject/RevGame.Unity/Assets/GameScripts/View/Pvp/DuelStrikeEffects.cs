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
        // 六条原始起手音依次随擂台走。派生使用来源槽和各自的时间、音高，旧包也可直接装配。
        public AudioClip[] YayaCastSounds;
        /// <summary>前五槽是低扫、鸦袭、鸦宴、掠羽与破印，追加二踢、旋踢和独立终结重音。</summary>
        public AudioClip[] YayaImpactSounds;
        // 场景预置的二维声源。只叠一层重音，两席起手与命中主声复用它的混音组。
        public AudioSource Speaker;
        /// <summary>擂台预制体持有的结界材质模板，构建时校验平台支持。</summary>
        public DuelArenaFxGraphic ParticlePrefab;
        // 角色层之上的程序化技能画布，两席共用一份材质和粒子池。
        private DuelRavenGraphic _magic;
        /// <summary>音频设备一次混音的半个块时长，用来在播放器可读的相邻采样块之间择近对齐。</summary>
        private float _halfBlock;
        // 两席起手及两席命中的四组网格参数，每组更新自己的出场进度。
        private DuelCastReveal[] _reveal;
        // 每个序列的首尾都留在同一透明画布；角色、技能和受击使用各自的美术节拍。
        public const int SequenceFrameCount = 5;
        // 沉踢使用低扫破风，压低音高后保留暖厚的脚跟尾音。
        private const int HeelCastSound = 0;
        // 挑羽使用掠羽破风，加快原声去掉回扫的拖尾。
        private const int FeatherCastSound = 3;
        // 沉踢用低扫主撞击，比二踢轻短并保留近地低频。
        private const int HeelImpactSound = 0;
        // 挑羽借普通青刃的单拍碰撞，沿专属音高落在白芯上。
        private const int FeatherImpactSound = 3;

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
        /// <summary>当前统一短效画布累计发出的装饰粒子数，腿法的手绘羽片不单独借对象。</summary>
        internal int SpawnedParticlesForCheck => _magic == null ? 0 : _magic.Emitted;
        // 在实际落屏时累计帧编号和成功提交给声源的命中级别。
        internal int ImpactFrameMaskForCheck => _kickStages | (_magic == null ? 0 : _magic.ImpactStages);
        // 实际播放过的普攻命中帧位。
        private int _kickStages;
        /// <summary>读取当前冲击音效遮罩适用检查，由所属对象在状态变化时更新。</summary>
        internal int ImpactSoundMaskForCheck { get; private set; }
        /// <summary>非终结的七种主声独立占位，用于分辨三段普攻和有印、无印的实际播放。</summary>
        internal int HitClipsForCheck { get; private set; }
        /// <summary>原六种接触保留低六位。沉踢与挑羽分别在实际网格提交后置位 6、7。</summary>
        internal int ContactMaskForCheck => _reveal == null ? 0 : _reveal[2].ContactMask | _reveal[3].ContactMask | _magic.ContactMask;
        /// <summary>本局确实交给额外声源的命中层次数，不含空挥、静音和互击抑制的重复声。</summary>
        internal int LayeredHitsForCheck { get; private set; }

#if UNITY_EDITOR
        /// <summary>六连录制只读黑方的主撞击声源，便于区分片段播放与编辑器总输出静音。</summary>
        internal AudioSource ImpactVoiceForCapture => _hitVoices[0];
        /// <summary>黑方起手声源，录制时用其实际游标核对象征性的响指。</summary>
        internal AudioSource CastVoiceForCapture => _castVoices[0];
        /// <summary>黑方最近一次提交起手声时的 DSP 秒数。</summary>
        internal double CastDspForCapture { get; private set; }
        /// <summary>黑方最近一次提交命中声时的 DSP 秒数。</summary>
        internal double ImpactDspForCapture { get; private set; }
        /// <summary>首帧追赶时实际跳过的起手采样数。</summary>
        internal int CastSeekForCapture { get; private set; }
        /// <summary>撞击从首样本开始，和起手偏移分开记录。</summary>
        internal int ImpactSeekForCapture { get; private set; }
        /// <summary>最近一次黑方起手动作编号。连招时可能已与刚命中的动作不同。</summary>
        internal int CastActionForCapture { get; private set; }
        /// <summary>最近一次黑方实际命中的动作编号，录制端用它配对主声道。</summary>
        internal int ImpactActionForCapture { get; private set; }
        /// <summary>黑方腿法首帧原画真正出网格的帧号。</summary>
        internal int KickImpactFrameForCapture => _reveal == null ? -1 : _reveal[2].ContactFrame;
        /// <summary>技能画布绘制响指特效的帧号。</summary>
        internal int SnapFrameForCapture => _magic == null ? -1 : _magic.SnapFrameForCapture;
        /// <summary>技能画布绘制破印第二拍的帧号。</summary>
        internal int MarkEchoFrameForCapture => _magic == null ? -1 : _magic.MarkEchoFrameForCapture;
        /// <summary>技能画布绘制鸦宴第二拍的帧号。</summary>
        internal int FlockEchoFrameForCapture => _magic == null ? -1 : _magic.FlockEchoFrameForCapture;
        /// <summary>技能画布首次绘制命中层的帧号。</summary>
        internal int SpellHitFrameForCapture => _magic == null ? -1 : _magic.SpellHitFrameForCapture;
#endif
#endif

        /// <summary>每席独占一个起手和一个接触图层。短效以值类型复用，挥动跟随角色，爆点留在触点。</summary>
        private struct Effect
        {
            /// <summary>受击画面开始绘制的非缩放秒数，起手层只取动作年龄。</summary>
            public float Start;
            /// <summary>挥动对齐的原生接触秒数，零表示命中层。</summary>
            public float Contact;
            /// <summary>起手为相对角色的偏移，命中为前景原画中心的擂台坐标。</summary>
            public Vector2 Offset;
            /// <summary>预先绑定的五张原画。</summary>
            public Sprite[] Frames;
        }

        /// <summary>进场准备两席图层与声道，第一击不再临时创建声源或请求加载片段。</summary>
        internal void Prepare(Transform firstActor)
        {
            if (_reveal != null)
            {
                return;
            }
            ValidateBranchEffects();
            _reveal = new[]
            {
                First.GetComponent<DuelCastReveal>(), Second.GetComponent<DuelCastReveal>(),
                FirstImpact.GetComponent<DuelCastReveal>(), SecondImpact.GetComponent<DuelCastReveal>()
            };
            var layer = new GameObject("RavenMagic", typeof(RectTransform), typeof(CanvasRenderer), typeof(DuelRavenGraphic));
            _magic = layer.GetComponent<DuelRavenGraphic>();
            _magic.Initialize(First, firstActor);
            AudioSettings.GetDSPBufferSize(out int samples, out _);
            _halfBlock = Mathf.Min(.012f, .5f * samples / Mathf.Max(1, AudioSettings.outputSampleRate));
            // 也兼容旧分包未预载的短音，只读本擂台已经持有的片段。
            WarmClips(YayaCastSounds);
            WarmClips(YayaImpactSounds);
            for (int i = 0; i < _castVoices.Length; i++)
            {
                _castVoices[i] = CreateVoice();
                _hitVoices[i] = CreateVoice();
            }
            // 金弧放在角色身后，接触时只让短亮芯与碎片在人物前方显现。
            First.transform.SetSiblingIndex(firstActor.GetSiblingIndex());
            Second.transform.SetSiblingIndex(firstActor.GetSiblingIndex());
        }

        /// <summary>新版使用现有擂台已经绑定的像素与录音。开局与编辑器打包前都检查两招所需引用。</summary>
        public void ValidateBranchEffects()
        {
            Texture atlas = First != null && First.material != null && First.material.HasProperty("_NightRaven")
                ? First.material.GetTexture("_NightRaven") : null;
            if (atlas == null || atlas.width != 4096 || atlas.height != 2048)
            {
                throw new System.InvalidOperationException("决斗动作 7、8 需要现有的 4096 × 2048 夜鸦术式图。");
            }
            ValidateBranchClip(7, YayaCastSounds, HeelCastSound, "起手");
            ValidateBranchClip(7, YayaImpactSounds, HeelImpactSound, "碰撞");
            ValidateBranchClip(8, YayaCastSounds, FeatherCastSound, "起手");
            ValidateBranchClip(8, YayaImpactSounds, FeatherImpactSound, "碰撞");
        }

        /// <summary>旧擂台仍使用同一录音表。缺少新招必需的录音时，在准备阶段报出动作和用途。</summary>
        private static void ValidateBranchClip(int action, AudioClip[] clips, int index, string purpose)
        {
            if (clips == null || index >= clips.Length || clips[index] == null)
            {
                throw new System.InvalidOperationException($"决斗动作 {action} 缺少{purpose}声源（现有表第 {index + 1} 项）。");
            }
        }

        // 每席独占一个起手声源，追帧时可从对应采样点播放。
        private readonly AudioSource[] _castVoices = new AudioSource[2];
        /// <summary>每席保留一个主撞击声源，连段替换尾音，互击可分别调低两边的音量。</summary>
        private readonly AudioSource[] _hitVoices = new AudioSource[2];
        /// <summary>本次命中是否实际启动主声源，静音时不把旧声道当成本次时钟。</summary>
        private readonly bool[] _audibleHits = new bool[2];
        /// <summary>主撞击声开始时锁定该片段的回响点，接段切换起手时继续使用原值。</summary>
        private readonly float[] _echoTime = new float[2];
        /// <summary>在 Present 后取回两层技能网格使用的鸦宴时刻，供角色和背景共用。</summary>
        internal float FlockTime(int seat)
        {
            return _magic.FlockPoseTime(seat);
        }

        /// <summary>在 Present 之后传递地环画布上的落点与本帧亮度，避免背景另起计时。</summary>
        internal float RingLight(int seat, out float center)
        {
            return _magic.RingLight(seat, out center);
        }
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

        /// <summary>每席按起始帧消费一次起手。缺失或已经追过的破风不会在撞击之后响起。</summary>
        public void Observe(int seat, int action, int startFrame, int facing, Vector2 position, float age)
        {
            if (action <= 0 || action > DuelConfig.ActionCount || startFrame <= _lastStart[seat])
            {
                return;
            }
            _lastStart[seat] = startFrame;
            if (DuelRavenGraphic.UsesProgrammedStrike(action))
            {
                // 连招取消的前一段普攻及时收尾。法术本体逐帧跟随动作，起手粒子按事件只播一次。
                (seat == 0 ? First : Second).enabled = false;
                // 沉踢和挑羽只走各自的确定路径，避免旧法术的碎片从手部飞出。
                if (action <= 4 && age < DuelConfig.ActionHitFrame(action))
                {
                    _magic.Scatter(position + new Vector2(54 * facing, 62), facing, action == 3 ? 7 : 4, false);
                }
            }
            else
            {
                CastKick(seat, action, facing, age);
            }
            // 新派生的动作编号只在这里转为擂台已有的声源索引。画面与诊断仍记录真正的动作号。
            int cast = action switch { 7 => HeelCastSound, 8 => FeatherCastSound, _ => action - 1 };
            float pitch = action switch { 7 => .90f, 8 => 1.24f, _ => 1 };
            AudioClip clip = YayaCastSounds[cast];
            bool audible = PlayCast(seat, clip, age * DuelActionTiming.Step, pitch);
#if UNITY_EDITOR
            if (seat == 0)
            {
                CastActionForCapture = action;
            }
#endif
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

        /// <summary>两席原画和特效共用本帧最终绘制点，先收打断，再更新挥击和命中。</summary>
        internal void Present(DuelSnapshot state, Vector2 fraction, Vector2 first, Vector2 second)
        {
            PresentSeat(0, state.FirstAction, state.FirstFacing, state.FirstStun, state.FirstHealth, first, state.FirstAge + fraction.x);
            PresentSeat(1, state.SecondAction, state.SecondFacing, state.SecondStun, state.SecondHealth, second, state.SecondAge + fraction.y);
            _magic.Present(state, fraction, first, second);
        }

        /// <summary>撤销受击时尚未播出的破风与响指，已确认命中即便取消接招也能继续扩散。</summary>
        private void PresentSeat(int seat, int action, int facing, int stun, int health, Vector2 position, float age)
        {
            Image cast = seat == 0 ? First : Second;
            AudioSource voice = _castVoices[seat];
            float seconds = age * DuelActionTiming.Step;
            float flockTime = -1;
            if (action == 0 || stun > 0 || health == 0)
            {
                cast.enabled = false;
                if (voice.isPlaying)
                {
                    voice.Stop();
                }
            }
            else if (action == 3 && age < DuelConfig.ActionHitFrame(3))
            {
                // 响指和姿态读取同一个样本。等包时最多到接触前一刻，不把命中图或伤害提前显示。
                float played = VoicePosition(voice, seconds, DuelActionTiming.SnapSeconds);
                flockTime = Mathf.Min(played, (DuelConfig.ActionHitFrame(3) - .001f) * DuelActionTiming.Step);
            }
            else if (cast.enabled)
            {
                // 只改变展示位置，转身与前冲跟随原画，五张轨迹图与角色共享权威动作年龄。
                ref Effect effect = ref _casts[seat];
                cast.rectTransform.anchoredPosition = position + new Vector2(facing * effect.Offset.x, effect.Offset.y);
                cast.rectTransform.localScale = new Vector3(facing, 1, 1);
                Paint(cast, effect, seconds);
            }
            // 最后一小段破风缓收，空挥也保留余音。响指已在原音内收束，不再二次削弱。
            if (action != 0 && action != 3 && voice.isPlaying)
            {
                float untilHit = (DuelConfig.ActionHitFrame(action) - age) * DuelActionTiming.Step;
                if (untilHit > 0 && untilHit < .038f)
                {
                    voice.volume = CastGain * EffectsVolume * Mathf.Lerp(.52f, 1, untilHit / .038f);
                }
            }
            _magic.SetFlockTime(seat, flockTime);
            float elapsed = DuelActionTiming.ImpactNow - _lastHitAt[seat];
            float playedHit = -1;
            if (_audibleHits[seat] && elapsed < .47f)
            {
                playedHit = VoicePosition(_hitVoices[seat], elapsed, _echoTime[seat]);
            }
            _magic.SetImpactAge(seat, playedHit);
            Image impact = seat == 0 ? FirstImpact : SecondImpact;
            if (impact.enabled)
            {
                ref Effect effect = ref _impacts[seat];
                float localAge = DuelActionTiming.ImpactNow - effect.Start;
                Paint(impact, effect, playedHit >= 0 && effect.Start == _lastHitAt[seat] ? playedHit : localAge);
            }
        }

        /// <summary>主击由确认帧直接发声。只有片段内的响指和回响按声音块校准，设备停播或漂移则回落到动作时间。</summary>
        private float VoicePosition(AudioSource source, float expected, float marker)
        {
            if (!source.isPlaying || source.clip == null)
            {
                return -1;
            }
            float played = source.timeSamples / (float)source.clip.frequency;
            if (Mathf.Abs(expected - played) > .065f)
            {
                return -1;
            }
            // 例如 48 kHz、1024 样本的设备会从 298.67 ms 一步跳到 320 ms。
            // 用已经起播的音源选最近的块。若再等上一帧锁存的游戏时钟，长帧期间会白白多等一个音频块。
            if (marker > played && marker - played <= _halfBlock)
            {
                return marker;
            }
            return played;
        }

        /// <summary>相对锚点来自三张接触原画的脚跟，位移由 PresentSeat 统一继承，避免叠加二次飞行。</summary>
        private void CastKick(int seat, int action, int facing, float age)
        {
            Vector2 offset = action switch
            {
                1 => new Vector2(55, -150),
                5 => new Vector2(43, 49),
                _ => new Vector2(32, -56)
            };
            float contact = DuelConfig.ActionHitFrame(action) * DuelActionTiming.Step;
            Image layer = seat == 0 ? First : Second;
            if (age * DuelActionTiming.Step >= contact + .13f)
            {
                layer.enabled = false;
                return;
            }
            Begin(layer, ref _casts[seat], YayaCastSequences[action - 1].Frames, offset, facing, contact);
        }

        /// <summary>只消费原生确认的命中。程序派生和腿法原画共用每席主撞击声，分别给出实际动作的证据。</summary>
        public void Hit(int seat, int action, int facing, Vector2 target, bool detonated, bool current)
        {
            int tier = Tier(action);
            Vector2 point = _magic.Impact(seat, action, facing, target, detonated);
            if (!DuelRavenGraphic.UsesProgrammedStrike(action))
            {
                KickImpact(seat, action, facing, point);
            }
            // 旧数组保持原顺序，早期分包二、三段回到低扫主声。两个新招映射到已验证的录音。
            int sound = action switch
            {
                4 => detonated ? 4 : 3,
                5 when YayaImpactSounds.Length > 5 => 5,
                6 when YayaImpactSounds.Length > 6 => 6,
                7 => HeelImpactSound,
                8 => FeatherImpactSound,
                _ => tier
            };
            bool audible = PlayImpact(seat, action, sound, current);
            _audibleHits[seat] = audible && current;
            _echoTime[seat] = detonated ? DuelActionTiming.MarkEcho : action == 3 ? DuelActionTiming.FlockEcho : 0;
#if UNITY_EDITOR
            if (seat == 0)
            {
                ImpactActionForCapture = action;
            }
#endif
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

        /// <summary>命中后才开启原画前景，脚踝、胸腹和肩线分别使用定稿亮芯到切片中心的偏移。</summary>
        private void KickImpact(int seat, int action, int facing, Vector2 origin)
        {
            Vector2 offset = action switch
            {
                1 => new Vector2(-47 * facing, 14),
                5 => new Vector2(-15 * facing, 4),
                _ => new Vector2(16 * facing, -35)
            };
            Image layer = seat == 0 ? FirstImpact : SecondImpact;
            Begin(layer, ref _impacts[seat], YayaImpactSequences[action - 1].Frames, origin + offset, facing, 0);
            layer.rectTransform.anchoredPosition = origin + offset;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _reveal[seat + 2].ObserveContact(action);
#endif
        }

        /// <summary>根据表现强度分为腿法、技能、大招三档。挑羽属于技能，沉踢留在腿法档。</summary>
        private static int Tier(int action)
        {
            return action == 3 ? 2 : action is 2 or 4 or 8 ? 1 : 0;
        }

        /// <summary>复用场景已有图层，下一次 Present 会在同一帧根据采样点设置图片和亮度。</summary>
        private static void Begin(Image layer, ref Effect effect, Sprite[] frames, Vector2 offset, int facing, float contact)
        {
            effect = new Effect
            {
                Start = DuelActionTiming.ImpactNow, Contact = contact, Offset = offset, Frames = frames
            };
            layer.rectTransform.sizeDelta = frames[0].rect.size;
            layer.rectTransform.localScale = new Vector3(facing, 1, 1);
            layer.enabled = true;
        }

        /// <summary>关闪光后保留低亮度的接触位置提示，首帧和随后更新使用同一透明度。</summary>
        private static float ImpactOpacity => GameDisplaySettings.Budget.Enabled(RevVisualMute.Flash) ? 1 : .36f;

        /// <summary>二维声源沿用项目开关、总音量和音效分组，零音量不提交无声的重音。</summary>
        private static float EffectsVolume => RevSound.Enabled && !RevSound.Mute
            ? RevSound.MasterVolume * RevSound.GetVolume(RevSoundKind.Sfx) : 0;

        /// <summary>起手音归一增益，保留双席同时出招时的峰值空间。</summary>
        private const float CastGain = .85f;

        /// <summary>按动作年龄与音高播放起手音。追帧跨过该声源实际时长则跳过，避免追帧时重新播蓄力。</summary>
        private bool PlayCast(int seat, AudioClip clip, float elapsed, float pitch)
        {
            var voice = _castVoices[seat];
            voice.Stop();
            float volume = EffectsVolume;
#if UNITY_EDITOR
            if (seat == 0)
            {
                CastDspForCapture = 0;
                CastSeekForCapture = -1;
            }
#endif
            float sourceTime = elapsed * pitch;
            if (volume <= 0 || clip == null || sourceTime >= clip.length)
            {
                return false;
            }
            voice.clip = clip;
            voice.pitch = pitch;
            voice.volume = CastGain * volume;
            voice.timeSamples = Mathf.Min(clip.samples - 1, Mathf.RoundToInt(sourceTime * clip.frequency));
#if UNITY_EDITOR
            if (seat == 0)
            {
                CastSeekForCapture = voice.timeSamples;
                CastDspForCapture = AudioSettings.dspTime;
            }
#endif
            voice.Play();
            return true;
        }

        /// <summary>一席一个主声。互击降低两席主声电平，共用的质感层只保留更强的一次。</summary>
        private bool PlayImpact(int seat, int action, int sound, bool current)
        {
            float volume = EffectsVolume;
            AudioClip clip = YayaImpactSounds[sound];
#if UNITY_EDITOR
            if (seat == 0)
            {
                ImpactDspForCapture = 0;
                ImpactSeekForCapture = -1;
            }
#endif
            if (volume <= 0 || clip == null)
            {
                return false;
            }
            // 只压低本次出手的余音，补播旧命中不应吞掉下一招的起手。
            if (current)
            {
                _castVoices[seat].volume *= .16f;
            }
            AudioSource other = _hitVoices[1 - seat];
            bool clash = DuelActionTiming.ImpactNow - _lastHitAt[1 - seat] < .08f;
            if (current)
            {
                _lastHitAt[seat] = DuelActionTiming.ImpactNow;
            }
            if (clash || other.isPlaying)
            {
                other.volume *= clash ? .5f : .25f;
            }

            // 旧招使用录音原速，保持破印和鸦宴回响。只有两招的单拍主声略调音高。
            float pitch = action switch { 7 => .84f, 8 => 1.23f, _ => 1 };
            float gain = current ? action == 7 ? .75f : .85f : .46f;
            StrikeVoice(_hitVoices[seat], clip, pitch, volume * gain * (clash ? .5f : 1));
            int priority = action switch { 1 => 0, 5 or 7 => 1, 6 or 8 => 3, 2 => 2, 3 => 6, 4 when sound == 4 => 5, _ => 4 };
            if (!current || (clash && _accentPriority >= priority))
            {
                return true;
            }

            // 受力音已含主体低频。第二层少量加入不同的短音色，只有这层微调音高。
            _accentPriority = priority;
            if (action == 1)
            {
                Speaker.Stop();
                return true;
            }
            bool kick = action is 5 or 6 or 7;
            AudioClip accent = YayaImpactSounds[kick ? 1 : 0];
            if (accent != null)
            {
                float accentPitch = kick ? 1.28f : priority >= 5 ? .80f : .94f;
                float accentGain = priority >= 3 ? .094f : .05f;
                StrikeVoice(Speaker, accent, accentPitch, volume * accentGain);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                LayeredHitsForCheck++;
#endif
            }
            return true;
        }

        /// <summary>已确认击倒才接管共享重音。此处只衰减当前擂台声源，不改玩家的分组音量。</summary>
        internal void PlayFinisher()
        {
            float volume = EffectsVolume;
            if (volume <= 0 || YayaImpactSounds.Length < 8 || YayaImpactSounds[7] == null)
            {
                return;
            }
            for (int seat = 0; seat < _hitVoices.Length; seat++)
            {
                _hitVoices[seat].volume *= .69f;
            }
            StrikeVoice(Speaker, YayaImpactSounds[7], 1, volume * .61f);
        }

        /// <summary>替换单个声道的旧尾音，从样本起点重播，音高仅影响这个声道。</summary>
        private void StrikeVoice(AudioSource voice, AudioClip clip, float pitch, float volume)
        {
            voice.Stop();
            voice.clip = clip;
            voice.pitch = pitch;
            voice.volume = volume;
            voice.timeSamples = 0;
#if UNITY_EDITOR
            if (voice == _hitVoices[0])
            {
                ImpactSeekForCapture = voice.timeSamples;
                ImpactDspForCapture = AudioSettings.dspTime;
            }
#endif
            voice.Play();
        }

        /// <summary>挥动后景在出脚末尾展开至定稿，前景仅在确认命中时起播。两层各自携带动画和透明度。</summary>
        private void Paint(Image layer, in Effect effect, float age)
        {
            bool impact = effect.Contact == 0;
            float duration = impact ? .18f : effect.Contact + .13f;
            if (age >= duration)
            {
                layer.enabled = false;
                return;
            }

            // 前景第零张和后景第三张合起来即审批图。保留首拍约 36 ms，碎羽沿已烘焙的独立轨迹离散。
            float approach = impact ? 1 : Mathf.Clamp01((age + .016f) / effect.Contact);
            float release = Mathf.Clamp01((age - effect.Contact) / (duration - effect.Contact));
            float alpha = Mathf.SmoothStep(0, 1, approach) * (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.2f, 1, release)));
            float index = impact ? release * 5 : approach * 2 + release * 3;
            int frame = Mathf.Min((int)index, effect.Frames.Length - 1);
            Sprite sprite = effect.Frames[frame];
            if (layer.sprite != sprite)
            {
                layer.sprite = sprite;
            }
            layer.color = new Color(1, 1, 1, alpha * (impact ? ImpactOpacity : 1));
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (impact)
            {
                _kickStages |= 1 << frame;
            }
#endif
        }

        /// <summary>切场和对象停用时关掉受本局控制的所有声音和画面。</summary>
        private void OnDisable()
        {
            ResetPlayback();
        }

        /// <summary>回放跳转和重连基线重置后允许从新起手帧开始，丢弃上一段的声画尾巴。</summary>
        internal void ResetPlayback()
        {
#if UNITY_EDITOR
            CastDspForCapture = ImpactDspForCapture = 0;
            CastActionForCapture = ImpactActionForCapture = 0;
            CastSeekForCapture = ImpactSeekForCapture = -1;
#endif
            if (Speaker != null)
            {
                Speaker.Stop();
            }
            for (int i = 0; i < _castVoices.Length; i++)
            {
                _lastStart[i] = -1;
                _lastHitAt[i] = float.NegativeInfinity;
                _audibleHits[i] = false;
                _echoTime[i] = 0;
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
                HideLayer(First);
                HideLayer(Second);
                HideLayer(FirstImpact);
                HideLayer(SecondImpact);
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
    }
}
