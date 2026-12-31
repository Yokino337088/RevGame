using Revolution;
using RevGame.Pvp.Duel;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>每席独立的表现状态机。它只消费快照，不通过动画事件触发伤害或跳跃。</summary>
    [RequireComponent(typeof(Animation), typeof(Image))]
    public sealed class DuelActorAnimator : MonoBehaviour, RevIHeavyFSMOwner
    {
        // 原有姿态序号对应场景里的 Legacy Clip。新派生排在末尾，由已绑定的原画合成独立序列。
        private enum Pose
        {
            // 站立循环，没有移动和招式时使用。
            Idle,
            // 跑动循环，由当前绘制区间的位移方向驱动。
            Run,
            // 离地姿态，本机可以由沙盒预览。
            Jump,
            // 权威普攻片段。
            Attack1,
            // 权威技能片段。
            Attack2,
            // 权威大招片段。
            Attack3,
            // 已确认倒地，优先于所有动作。
            Down,
            // 权威技能二片段。
            Attack4,
            // 取消窗口内接续的普攻二段。
            Attack5,
            // 取消窗口内接续的普攻三段。
            Attack6,
            // 原生受击硬直期间的反应片段。
            Hit,
            // 沉踢，先从二踢的收膝接续，再压低脚跟伸腿和快速归位。
            Attack7,
            // 挑羽，从低肩蓄势走到抬掌，按本招年龄回到抱臂。
            Attack8
        }
        // Unity 不能直接序列化交错数组，用一层对象保存每个姿态的帧序列。
        [System.Serializable]
        internal sealed class SpriteSequence
        {
            // 编辑器按播放顺序写入，每个元素对应一张实际绘制的图片。
            public Sprite[] frames;
            // 与原生判伤年龄对应的接触关键帧下标。非攻击姿态忽略。
            public int contactIndex;
        }

        // 原有姿态与 Pose.Idle 至 Pose.Hit 对应，由决斗场景配方预先绑定。
        [SerializeField] private SpriteSequence[] spriteSequences;
        // 沉踢只持有已有图集的帧引用，开战前装配一次。
        private SpriteSequence _heelFinish;
        // 挑羽共用正式原画的肩线和回腕，不另读贴图。
        private SpriteSequence _risingFeather;

        // 一号脚的压低姿态衔接二踢收膝。下标 2 为贴地接触，收腿后归回站姿。
        private static readonly (Pose pose, int frame)[] HeelFinishSources =
        {
            (Pose.Attack5, 3), (Pose.Attack1, 1), (Pose.Attack1, 2),
            (Pose.Attack1, 3), (Pose.Attack5, 0), (Pose.Attack1, 0)
        };
        // 取掠羽原画中蓄肩、探手和回腕的关键张，另排挑羽的上扬时点。
        private static readonly (Pose pose, int frame)[] RisingFeatherSources =
        {
            (Pose.Attack4, 2), (Pose.Attack4, 5), (Pose.Attack4, 8),
            (Pose.Attack4, 11), (Pose.Attack4, 12), (Pose.Attack4, 14),
            (Pose.Attack4, 16), (Pose.Attack4, 20), (Pose.Attack4, 22)
        };
        // 有完整待机循环的角色才换图，其余角色保留第一张站姿。
        [SerializeField] private bool animateIdle;
        // 可选的待机帧结束时间，单位为从循环起点累计的秒数。为空时用动画片段的均匀采样率。
        [SerializeField] private float[] idleFrameEndSeconds;
        // 屏幕上的角色图片。由本组件按片段时钟显式换帧。
        private Image _image;
        // 旧姿态的最后一张图只在过渡期间保留。两个图层复用整局，不逐帧创建对象。
        private Image _outgoingImage;
        // 当前淡入淡出时长。移动/待机缓慢衔接，攻击和受击必须在接触关键帧前切清。
        private float _fadeSeconds;
        // 中断时从仍然可见的旧图透明度继续，避免短暂重亮。
        private float _outgoingStartAlpha;
        // 本次过渡开始时的非缩放时间。
        private float _fadeStarted;
        // 当前图层的朝向，用于下一次过渡建立基线。
        private int _paintedFacing = 1;
        // 旧图层保留的朝向，换向时不能让旧图一起镜像。
        private int _outgoingFacing = 1;
        // 首次落屏后才允许采集旧图。
        private bool _hasPainted;
        // Legacy 组件只提供片段采样信息，角色图像由本组件独占写入。
        private Animation _animation;
        // 本角色的重量级表现状态机，离场时释放。
        private RevHeavyFSM<Pose, DuelActorAnimator> _machine;
        // 当前片段和帧序列。只在切换姿态时查找，普通渲染帧直接复用。
        private Sprite[] _playingFrames;
        // 当前攻击片段的接触关键帧，由场景预先绑定。
        private int _contactIndex;
        // Legacy 资源中每秒的采样张数。
        private float _sampleRate;
        // 当前普通姿态已播放的非缩放秒数，切换时归零。
        private float _poseSeconds;
        // 记录正在绘制的姿态及其待机播放头，短暂跑动再站定也能接续呼吸。
        private Pose _playingPose;
        /// <summary>空闲续接，单位为秒。</summary>
        private float _idleResumeSeconds;
        // 同一招式可连续出现。用逻辑起始帧识别每一次，而不是只看招式编号。
        private int _attackStart = -1;
        // 上一次绘制的生命。连续受击仍在 Hit 状态时，确认的新扣血会重播反应。
        private int _paintedHealth;
        // 跑步和专门配置的待机循环，其余片段播到最后一张时保持该姿势。
        private bool _loop;
        // 只读播放检查，供验收判断片段确实在运行。
        public bool IsPlaying => isActiveAndEnabled && _playingFrames != null && _playingFrames.Length > 0;
        // 当前实际贴图在片段中的零基序号。HUD 复用它切换表情，避免另外计时。
        internal int SpriteFrameIndex { get; private set; }
        // 从开始蓄力到实际接触都使用专注表情。接触下标由当前序列提供。
        internal bool IsAttackFocusFrame => SpriteFrameIndex > 0 && SpriteFrameIndex <= _contactIndex;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 上一帧实际可见的 Sprite，完全透明时清空。
        private Sprite _observedSprite;
        // 上一帧的姿态，切姿态时只建立新基线。
        private Pose _observedPose;
        // 攻击以逻辑起始帧区分实例。上一次攻击的结果保留到下一次攻击开始，方便测试异步读取。
        private int _lastObservedAttackStart = -1;
        // 当前招式同一姿态内真正换了几次图。
        private int _attackSpriteChanges;
        // 当前招式有多少帧同时看得见新旧两层。
        private int _attackFadeSamples;
        // 每个姿态占一位。同一个姿态至少绘制过两张不同的图片才设置对应位。
        private int _animatedPoses;
        // 至少有一种姿态真正落屏换过图。
        public bool HasSpriteMotion => _animatedPoses != 0;
        // 待机片段是否实际换图。
        public bool IdleSpriteMotion => (_animatedPoses & (1 << (int)Pose.Idle)) != 0;
        // 跳跃片段是否实际换图。
        public bool JumpSpriteMotion => (_animatedPoses & (1 << (int)Pose.Jump)) != 0;
        // 跑动片段是否实际换图。
        public bool RunSpriteMotion => (_animatedPoses & (1 << (int)Pose.Run)) != 0;
        // 任一权威招式片段是否实际换图。
        public bool AttackSpriteMotion =>
            (_animatedPoses & ((7 << (int)Pose.Attack1) | (7 << (int)Pose.Attack4) | (3 << (int)Pose.Attack7))) != 0;
        // 两张不同的受击图曾实际可见，供决斗状态快照检查。
        internal bool HitSpriteMotion => (_animatedPoses & (1 << (int)Pose.Hit)) != 0;
        // 最近观察到的招式起始逻辑帧。
        internal int LastObservedAttackStart => _lastObservedAttackStart;
        // 验收读取该招式的实际换帧次数。
        internal int AttackSpriteChanges => _attackSpriteChanges;
        // 验收读取该招式的新旧图叠加帧数。
        internal int AttackFadeSamples => _attackFadeSamples;
        // 旧图层启用意味着本次过渡还未结束。
        internal bool IsPoseFadingForCheck => _outgoingImage != null && _outgoingImage.enabled;

        // 比较实际落屏图片，排除切换姿态时仅替换第一帧导致的误报。
        internal void ObserveSprite(Sprite sprite)
        {
            Pose pose = _machine.CurrentStateType;
            bool newAttack = _attackStart >= 0 && _attackStart != _lastObservedAttackStart;
            if (newAttack)
            {
                _lastObservedAttackStart = _attackStart;
                _attackSpriteChanges = 0;
                _attackFadeSamples = 0;
            }
            float alpha = _image.canvasRenderer.GetAlpha();
            if (_attackStart >= 0 && IsPoseFadingForCheck && alpha > 0 && alpha < 1 &&
                _outgoingImage.canvasRenderer.GetAlpha() > 0)
            {
                _attackFadeSamples++;
            }
            if (alpha <= 0)
            {
                // 透明的新图还没进入画面，不能作为真实换帧的观察基线。
                _observedSprite = null;
                _observedPose = pose;
                return;
            }
            if (!newAttack && sprite != null && _observedSprite != null && pose == _observedPose && sprite != _observedSprite)
            {
                _animatedPoses |= 1 << (int)pose;
                if (_attackStart >= 0)
                {
                    _attackSpriteChanges++;
                }
            }
            _observedSprite = sprite;
            _observedPose = pose;
        }
#endif

        // 某个姿态的播放状态，入场时选择一个固定片段。
        private sealed class ClipState : RevHeavyFSMState<Pose, DuelActorAnimator>
        {
            // Unity Animation 上登记的片段名。
            private readonly string _clip;
            // 框架注册与切换该状态所用的唯一枚举键。
            public override Pose StateType { get; }

            // 绑定状态机和姿态，将枚举转换为片段名。
            public ClipState(RevHeavyFSM<Pose, DuelActorAnimator> machine, Pose pose) : base(machine)
            {
                StateType = pose;
                _clip = pose.ToString();
            }

            // 只在进入姿态时播放，避免每次刷新重置动画进度。
            public override void OnEnter()
            {
                // 同一状态的每个快照只更新位置。真正切换状态才从头播片段。
                Owner.PlayPose(StateType, _clip);
            }
        }

        /// <summary>注册原有和派生姿态，从待机开始。正式开战前再预热派生序列。</summary>
        private void Awake()
        {
            _animation = GetComponent<Animation>();
            _animation.enabled = false;
            _image = GetComponent<Image>();
            CreateTransitionImage();
            _machine = new RevHeavyFSM<Pose, DuelActorAnimator>(this);
            foreach (Pose pose in System.Enum.GetValues(typeof(Pose)))
            {
                _machine.AddState(pose, new ClipState(_machine, pose));
            }
            _machine.ChangeState(Pose.Idle, "场景就绪");
        }

        // 同一招从本机预演切换到权威起手时沿用现有姿态，不能每个网络帧重启一次。
        private bool _previewing;

        /// <summary>按当前快照选姿态。hitTime 给出受力采样，flockTime 对齐鸦宴的响指、落令和震羽。</summary>
        public void Paint(int health, int altitude, int action, int stun, bool moving, int frame, int age, float frameFraction,
            int jumpSpriteIndex = -1, bool previewing = false, bool holdContact = false, float hitTime = -1, float flockTime = -1)
        {
            Pose next = health == 0 && hitTime < 0 ? Pose.Down : stun > 0 || hitTime >= 0 ? Pose.Hit : action switch
            {
                1 => Pose.Attack1,
                2 => Pose.Attack2,
                3 => Pose.Attack3,
                4 => Pose.Attack4,
                5 => Pose.Attack5,
                6 => Pose.Attack6,
                7 => Pose.Attack7,
                8 => Pose.Attack8,
                _ => altitude > 0 ? Pose.Jump : moving ? Pose.Run : Pose.Idle
            };
            if (next == Pose.Idle && _playingPose == Pose.Hit && _sampleRate > 0 &&
                _playingFrames != null && _poseSeconds * _sampleRate < _playingFrames.Length)
            {
                // 补完美术帧不占用逻辑硬直。攻击、移动、跳跃和倒地依然按快照立即切换。
                next = Pose.Hit;
            }
            int attackStart = action != 0 && health > 0 && stun == 0 ? frame - age : -1;
            if (_machine.CurrentStateType != next)
            {
                _machine.ChangeState(next, "收到决斗快照");
            }
            else if (attackStart >= 0 && attackStart != _attackStart && !previewing && !_previewing)
            {
                // 连续普攻可能在同一逻辑帧结束旧招并开始新招，状态没有机会经过 Idle。
                PlayPose(next, next.ToString());
            }
            else if (next == Pose.Hit && stun > 0 && _hasPainted && health < _paintedHealth)
            {
                // 新命中可能发生在上一段硬直内，直接显示新反应的首帧。
                PlayPose(Pose.Hit, nameof(Pose.Hit));
            }
            _previewing = previewing && attackStart >= 0;
            _attackStart = attackStart;
            _paintedHealth = health;
            _machine.UpdateState(Time.unscaledDeltaTime);
            // 两席复用同一确认时刻。受方松开定姿后按绝对年龄采样，攻方在取消时可以立刻换招。
            if (hitTime >= 0)
            {
                _poseSeconds = hitTime;
            }
            if (holdContact && attackStart >= 0)
            {
                age = DuelConfig.ActionHitFrame(action);
                frameFraction = 0;
            }
            PaintSpriteFrame(attackStart >= 0 ? action : 0, age, frameFraction, jumpSpriteIndex, flockTime);
            PaintPoseFade();
            if (!holdContact)
            {
                _poseSeconds += Mathf.Min(Time.unscaledDeltaTime, .05f);
            }
        }

        /// <summary>以确认的动作起始帧切换角色曲线。派生以独立时间表取样已经装配的帧引用。</summary>
        private void PlayPose(Pose pose, string clip)
        {
            BeginPoseFade(pose);
            // 两席共享预绑定的片段引用，采样时钟和当前姿态仍由各自的动画器持有。
            AnimationClip asset = pose is Pose.Attack7 or Pose.Attack8 ? null : _animation.GetClip(clip);
            _sampleRate = asset == null ? 0 : asset.frameRate;
            if (_playingPose == Pose.Idle)
            {
                _idleResumeSeconds = _poseSeconds;
            }
            _playingPose = pose;
            _poseSeconds = pose == Pose.Idle ? _idleResumeSeconds : 0;
            int index = (int)pose;
            SpriteSequence sequence = pose switch
            {
                Pose.Attack7 => _heelFinish,
                Pose.Attack8 => _risingFeather,
                _ => spriteSequences != null && index < spriteSequences.Length ? spriteSequences[index] : null
            };
            _playingFrames = sequence?.frames;
            _contactIndex = sequence?.contactIndex ?? 0;
            _loop = pose == Pose.Run || (pose == Pose.Idle && animateIdle);
        }

        /// <summary>开局与回放挂载 HUD 时准备两个固定帧序列。保留擂台现有切片和图集引用。</summary>
        internal void PrepareBranchPoses()
        {
            if (_heelFinish != null && _risingFeather != null)
            {
                return;
            }
            ValidateBranchPoseBindings();
            _heelFinish = BuildBranchPose(HeelFinishSources, DuelActionTiming.HeelContactIndex);
            _risingFeather = BuildBranchPose(RisingFeatherSources, DuelActionTiming.FeatherContactIndex);
        }

        /// <summary>复核两个新动作引用的原画。供开战和编辑器打包前调用，缺帧时报告具体动作与原画位置。</summary>
        public void ValidateBranchPoseBindings()
        {
            ValidateBranchPose(7, HeelFinishSources, DuelActionTiming.HeelContactIndex);
            ValidateBranchPose(8, RisingFeatherSources, DuelActionTiming.FeatherContactIndex);
        }

        /// <summary>逐张读现有场景引用，校准接触前最后一刻和权威接触帧的图序。</summary>
        private void ValidateBranchPose(int action, (Pose pose, int frame)[] sources, int contact)
        {
            foreach (var source in sources)
            {
                if (BranchSourceFrame(source.pose, source.frame) == null)
                {
                    throw new System.InvalidOperationException($"决斗动作 {action} 缺少 {name} 的原画 {source.pose}/{source.frame}。");
                }
            }
            int hit = DuelConfig.ActionHitFrame(action);
            int duration = DuelConfig.ActionDuration(action);
            if (hit <= 0 || duration <= hit ||
                DuelActionTiming.SpriteIndex(action, hit - .001f, contact, sources.Length) != contact - 1 ||
                DuelActionTiming.SpriteIndex(action, hit, contact, sources.Length) != contact)
            {
                throw new System.InvalidOperationException($"决斗动作 {action} 的接触原画与确认命中帧不一致。");
            }
            for (int frame = 0; frame < sources.Length; frame++)
            {
                float seconds = DuelActionTiming.KeySeconds(action, frame, contact, sources.Length);
                if (DuelActionTiming.SpriteIndex(action, seconds / DuelActionTiming.Step, contact, sources.Length) != frame)
                {
                    throw new System.InvalidOperationException($"决斗动作 {action} 的第 {frame + 1} 张姿态时间重叠或倒退。");
                }
            }
        }

        /// <summary>按动作专用顺序复制已有 Sprite 引用，每席在装配时仅执行一次。</summary>
        private SpriteSequence BuildBranchPose((Pose pose, int frame)[] sources, int contact)
        {
            var frames = new Sprite[sources.Length];
            for (int i = 0; i < frames.Length; i++)
            {
                frames[i] = BranchSourceFrame(sources[i].pose, sources[i].frame);
            }
            return new SpriteSequence { frames = frames, contactIndex = contact };
        }

        /// <summary>只访问原擂台绑定的序列。空槽、短序列和未绑定的 Sprite 都让预检失败。</summary>
        private Sprite BranchSourceFrame(Pose pose, int frame)
        {
            int index = (int)pose;
            Sprite[] frames = spriteSequences != null && index < spriteSequences.Length ? spriteSequences[index]?.frames : null;
            return frames != null && frame < frames.Length ? frames[frame] : null;
        }

        // 旧图层是当前角色的表现子节点，随场景一起退出；关闭射线检测，避免覆盖 HUD 的触屏输入。
        private void CreateTransitionImage()
        {
            var layer = new GameObject("PreviousPose", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rect = (RectTransform)layer.transform;
            rect.SetParent(_image.rectTransform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            _outgoingImage = layer.GetComponent<Image>();
            _outgoingImage.preserveAspect = _image.preserveAspect;
            _outgoingImage.useSpriteMesh = _image.useSpriteMesh;
            _outgoingImage.raycastTarget = false;
            _outgoingImage.enabled = false;
        }

        /// <summary>只在姿态或动作实例切换时采样旧画面，连续切换沿用当时更清楚的图层。</summary>
        private void BeginPoseFade(Pose destination)
        {
            if (destination == Pose.Hit || destination == Pose.Down)
            {
                // 受击和倒地首帧必须立即可见，收掉可能还在播放的旧姿态淡出层。
                FinishPoseFade();
                return;
            }
            if (!_hasPainted || _image.sprite == null)
            {
                return;
            }
            float incoming = _image.canvasRenderer.GetAlpha();
            float outgoing = _outgoingImage.enabled ? _outgoingImage.canvasRenderer.GetAlpha() : 0;
            if (!_outgoingImage.enabled || outgoing <= incoming)
            {
                _outgoingImage.sprite = _image.sprite;
                _outgoingImage.color = _image.color;
                _outgoingFacing = _paintedFacing;
            }
            _outgoingStartAlpha = Mathf.Max(incoming, outgoing);
            // 受击离场时缩短叠影，避免抱臂收势或中途打断拖到下一动作。
            _fadeSeconds = _playingPose == Pose.Hit ? .05f : destination switch
            {
                Pose.Idle => .085f,
                Pose.Run or Pose.Jump => .07f,
                Pose.Attack2 or Pose.Attack3 or Pose.Attack4 or Pose.Attack8 => .032f,
                Pose.Attack7 => .036f,
                _ => .065f
            };
            _outgoingImage.enabled = true;
            // 起手首帧即有可见底色，与起手声同帧出现。后续仍按确认年龄选帧。
            bool attack = destination is Pose.Attack1 or Pose.Attack2 or Pose.Attack3 or Pose.Attack4 or Pose.Attack5 or Pose.Attack6
                or Pose.Attack7 or Pose.Attack8;
            _fadeStarted = Time.unscaledTime - (attack ? _fadeSeconds * .25f : 0);
        }

        // 用渲染时钟交叠两个图层。逻辑帧照常驱动动作年龄，受击颜色仍由 View 控制。
        private void PaintPoseFade()
        {
            _paintedFacing = _image.rectTransform.localScale.x < 0 ? -1 : 1;
            _hasPainted = true;
            if (!_outgoingImage.enabled)
            {
                return;
            }
            float progress = Mathf.Clamp01((Time.unscaledTime - _fadeStarted) / _fadeSeconds);
            if (progress >= 1)
            {
                FinishPoseFade();
                return;
            }
            float blend = progress * progress * (3 - 2 * progress);
            _outgoingImage.rectTransform.localScale = new Vector3(_outgoingFacing * _paintedFacing, 1, 1);
            // 旧图在子层覆盖新图。新图快速补足底色，旧图平滑收走，减少发暗和双重轮廓。
            _image.canvasRenderer.SetAlpha(Mathf.Min(1, 2.5f * blend));
            _outgoingImage.canvasRenderer.SetAlpha(_outgoingStartAlpha * (1 - blend));
        }

        // 离场、对象停用或过渡结束时清掉临时图层，重新启用不出现上一局的残影。
        private void FinishPoseFade()
        {
            _image.canvasRenderer.SetAlpha(1);
            _outgoingImage.enabled = false;
            _outgoingImage.sprite = null;
        }

        /// <summary>组件停用时撤销本次启用留下的状态。</summary>
        private void OnDisable()
        {
            if (_outgoingImage != null)
            {
                FinishPoseFade();
            }
            _hasPainted = false;
        }

        /// <summary>鸦宴跟随技能画布的本帧时刻，响指和震羽各与一次声峰对齐。其余攻击按逻辑年龄插值。</summary>
        private void PaintSpriteFrame(int action, int age, float frameFraction, int jumpSpriteIndex, float flockTime)
        {
            if (_playingFrames == null || _playingFrames.Length == 0)
            {
                return;
            }

            float sample = SampleOrdinaryPose();
            if (action > 0)
            {
                float elapsed = DuelRavenGraphic.UsesProgrammedStrike(action) ? DuelActionTiming.Age(age, frameFraction) : age + frameFraction;
                if (action == 3 && flockTime >= 0)
                {
                    elapsed = flockTime / DuelActionTiming.Step;
                }
                sample = DuelActionTiming.SpriteIndex(action, elapsed, _contactIndex, _playingFrames.Length);
            }
            else if (_machine.CurrentStateType == Pose.Jump && jumpSpriteIndex >= 0)
            {
                // 白方跳跃按实际高度选阶段。截图、掉帧或等包不会让姿态提前落地。
                sample = jumpSpriteIndex;
            }
            int index = Mathf.Clamp(Mathf.FloorToInt(sample), 0, _playingFrames.Length - 1);
            SpriteFrameIndex = index;
            Sprite frame = _playingFrames[index];
            if (_image.sprite != frame)
            {
                _image.sprite = frame;
            }
        }

        // 普通姿态使用表现时钟。待机可按每张图的停留时间循环，攻击和跳跃仍由上层按权威状态选帧。
        private float SampleOrdinaryPose()
        {
            if (_machine.CurrentStateType == Pose.Idle)
            {
                if (!animateIdle)
                {
                    return 0;
                }
                int last = _playingFrames.Length - 1;
                if (idleFrameEndSeconds != null && idleFrameEndSeconds.Length == _playingFrames.Length &&
                    idleFrameEndSeconds[last] > 0)
                {
                    // 先折回这一圈的开始，再找第一张尚未到结束时间的图。
                    // 每圈收回已播放的整周期，长时间站立或中断再恢复时仍保留亚帧精度。
                    _poseSeconds = Mathf.Repeat(_poseSeconds, idleFrameEndSeconds[last]);
                    float elapsed = _poseSeconds;
                    int index = 0;
                    while (index < last && elapsed >= idleFrameEndSeconds[index])
                    {
                        index++;
                    }
                    return index;
                }
            }
            // 未配置单帧时长时按实际图片数循环，末尾不会因 Legacy 曲线的补帧多停一拍。
            float sample = _poseSeconds * _sampleRate;
            return _loop ? Mathf.Repeat(sample, _playingFrames.Length) : sample;
        }

        // 销毁角色时清理状态机及其状态引用。
        private void OnDestroy()
        {
            _machine?.Dispose();
        }
    }
}
