using RevGame.Pvp.Duel;
using RevGame.Services;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>双席共用的鸦术和命中画布。技能跟随快照，已确认的冲击独立收尾，共用擂台材质和网格。</summary>
    [ExecuteAlways]
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class DuelRavenGraphic : MaskableGraphic
    {
        // 编号 2 至 17 从左至右、从上至下对应夜鸦流金 4×4 术式图；0 和 1 留给普攻扫光。
        private enum Glyph
        {
            // 细长的带羽轴碎羽。
            Feather = 2,
            // 振翅飞鸦。
            Bird,
            // 横扫的双层弧刃。
            Slash,
            // 带倒计时的鸦眼印记。
            Seal,
            // 外扩冲击环。
            Wave,
            // 四向星芒。
            Star,
            // 锥形流光，兼作飞行尾迹和命中放射线。
            Ribbon,
            // 带羽形刻度的翡翠法阵。
            Circle,
            /// <summary>星轨和月蚀的底图，绘制在角色背后。</summary>
            Moon,
            /// <summary>左翼原画，另一侧沿水平轴镜像。</summary>
            Wing,
            /// <summary>破印后半枚鸦眼，两半分开后独立旋转。</summary>
            HalfSeal,
            /// <summary>紫晶碎片，在引爆第二拍飞散。</summary>
            Crystal,
            /// <summary>仅击碎印记时出现的紫色刀光。</summary>
            Break,
            /// <summary>鸦宴俯冲的青蓝色长尾。</summary>
            Fall,
            /// <summary>法术命中时展开的星形闪芯。</summary>
            Flare,
            /// <summary>旋踢后随脚跟带出的短金羽。</summary>
            Ember
        }

        // 每个受击点在命中后独立衰减，出招被取消也能播完命中。
        private struct Burst
        {
            // 擂台坐标中的命中位置。
            public Vector2 Center;
            // 真实时间起点，单位秒。
            public float Start;
            // 归零代表这次冲击已结束。
            public float Duration;
            // 引爆和大招扩大环形冲击。
            public float Diameter;
            // 第二重冲击的延迟秒数，普通命中为零。
            public float Echo;
            // 用于区分鸦宴的纵向光柱和掠羽的切线。
            public bool Vertical;
            // 本次命中方向，后续换边不再改变切线。
            public int Facing;
        }

        /// <summary>命中首拍的短促火花。与持续更久的鸦术余波分开，接腿法时不会切掉上一拍的引爆。</summary>
        private struct Contact
        {
            /// <summary>命中当帧的接触点，单位为镜头缩放前的擂台像素。</summary>
            public Vector2 Center;
            /// <summary>命中时出招者朝向，左右分别为 -1、1，换边后仍沿原来方向迸射。</summary>
            public int Facing;
            /// <summary>确认命中时的本地非缩放时刻，单位秒。</summary>
            public float Start;
            /// <summary>火花最长散开距离，单位为擂台像素。零表示本席没有活跃火花。</summary>
            public float Reach;
            /// <summary>按低扫、二段踢、旋踢、普通法术、鸦宴和引爆区分形状与配色。</summary>
            public ContactKind Kind;
        }

        /// <summary>枚举下标同时对应已提交的命中特效掩码位，便于在同一局分辨六种反馈。</summary>
        private enum ContactKind
        {
            /// <summary>轻快的第一段低扫。</summary>
            Low,
            /// <summary>第二段正踢。</summary>
            Kick,
            /// <summary>第三段旋踢收招。</summary>
            Spin,
            /// <summary>鸦袭及没有引爆的掠羽。</summary>
            Spell,
            /// <summary>鸦宴的纵向重击。</summary>
            Flock,
            /// <summary>掠羽击碎鸦印。</summary>
            Detonation
        }

        /// <summary>先放向前的三根主刺，再按预算补斜刺。向量长度也决定行程，固定扇形不消耗随机数。</summary>
        private static readonly Vector2[] Fan =
        {
            new Vector2(1f, .12f), new Vector2(.59f, .69f), new Vector2(.66f, -.43f),
            new Vector2(.12f, -.59f), new Vector2(-.26f, .51f), new Vector2(.77f, .39f),
            new Vector2(.23f, .86f), new Vector2(-.36f, -.27f)
        };

        /// <summary>每席只显示最近一次确认的命中，两席互击时各有自己的起点和朝向。</summary>
        private readonly Contact[] _contacts = new Contact[2];
        // 按出招席位保存两个可同时出现的法术余波。
        private readonly Burst[] _bursts = new Burst[2];
        // 原生粒子一次读取到固定缓冲，限制透明过绘量。
        private readonly ParticleSystem.Particle[] _shards = new ParticleSystem.Particle[96];
        // 只借用 Unity 的粒子模拟，关闭三维渲染以适配覆盖式画布。
        private ParticleSystem _system;
        // 角色背后的羽翼和脚下法阵，单独排序，免去全屏复制。
        private DuelWingGraphic _wingLayer;
        // 本帧最终落屏的权威动作与印记。
        private DuelSnapshot _state;
        // 与两席角色换图共用的逻辑帧小数部分。
        private Vector2 _fraction;
        // 镜头变换前的两个角色中心。
        private readonly Vector2[] _centers = new Vector2[2];
        // 上一帧是否有内容，结束后再清空一次网格。
        private bool _visible;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 上一次网格提交是否至少包含一个法术图元，独立于腿法火花。
        internal bool HasGeometry { get; private set; }
        // 真实绘制的程序命中阶段位，供现有 HUD 验收读取。
        internal int ImpactStages { get; private set; }
        /// <summary>写入网格后才记录该类命中，空挥和仅收到尚未呈现的事件不会置位。</summary>
        internal int ContactMask { get; private set; }
        // 本局粒子系统累计发射数量。
        internal int Emitted { get; private set; }
#endif

        /// <summary>跟随擂台原点和摄像机缩放。仅在场景准备时创建一次。</summary>
        public void Initialize(Image reference, Transform firstActor)
        {
            useLegacyMeshGeneration = false;
            rectTransform.SetParent(reference.transform.parent, false);
            rectTransform.anchorMin = rectTransform.anchorMax = reference.rectTransform.anchorMin;
            rectTransform.anchoredPosition = Vector2.zero;
            rectTransform.sizeDelta = new Vector2(3000, 1800);
            material = reference.material;
            var wings = new GameObject("RavenWings", typeof(RectTransform), typeof(CanvasRenderer), typeof(DuelWingGraphic));
            _wingLayer = wings.GetComponent<DuelWingGraphic>();
            _wingLayer.Initialize(this, firstActor);
            raycastTarget = false;
            // 独立节点隔离 ParticleSystemRenderer 的可见性，画布只由 CanvasRenderer 提交。
            var emitter = new GameObject("RavenShards", typeof(ParticleSystem));
            emitter.transform.SetParent(transform, false);
            _system = emitter.GetComponent<ParticleSystem>();
            _system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            emitter.GetComponent<ParticleSystemRenderer>().enabled = false;
            var main = _system.main;
            main.playOnAwake = false;
            main.useUnscaledTime = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.maxParticles = _shards.Length;
            var emission = _system.emission;
            emission.enabled = false;
            var shape = _system.shape;
            shape.enabled = false;
            _system.Play();
        }

#if UNITY_EDITOR
        // 离屏逐帧重放实际粒子与爆点，切换动作时清空上一招。每次采样按真实时间增量推进。
        public void Preview(DuelSnapshot state, float half, float fraction, float seconds)
        {
            int action = state.FirstAction;
            if (seconds == 0)
            {
                _bursts[0] = default;
                _contacts[0] = default;
                _system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                _system.Play();
                Scatter(Vector2.left * half + new Vector2(54, 62), 1, action == 3 ? 7 : 4, false);
            }
            else
            {
                _system.Simulate(1f / 60, false, false, false);
            }
            float sinceHit = seconds - DuelConfig.ActionHitFrame(action) * DuelActionTiming.Step;
            if (sinceHit >= -.00001f)
            {
                if (sinceHit < .001f)
                {
                    Impact(0, action, 1, Vector2.right * half, action == 4);
                }
                _bursts[0].Start = Time.unscaledTime - sinceHit;
                _contacts[0].Start = Time.unscaledTime - sinceHit;
            }
            Present(state, new Vector2(fraction, 0), Vector2.left * half, Vector2.right * half);
        }
#endif

        // 按当前显示坐标绘制鸦印，预测只会改变图形位置，不改变标记归属。
        internal void Present(DuelSnapshot state, Vector2 fraction, Vector2 first, Vector2 second)
        {
            _state = state;
            _wingLayer.Present(state.FirstAction == 3 || state.SecondAction == 3);
            _fraction = fraction;
            _centers[0] = first;
            _centers[1] = second;
            bool active = IsSpell(state.FirstAction) || IsSpell(state.SecondAction) ||
                state.FirstMark > 0 || state.SecondMark > 0 || _bursts[0].Duration > 0 ||
                _bursts[1].Duration > 0 || _contacts[0].Reach > 0 || _contacts[1].Reach > 0 || _system.particleCount > 0;
            if (active || _visible)
            {
                SetVerticesDirty();
            }
            _visible = active;
        }

        /// <summary>擂台停用时清掉双席火花、法术和碎羽，避免短暂隐藏后仍有上一局的冲击残留。</summary>
        internal void ClearEffects()
        {
            _contacts[0] = _contacts[1] = default;
            _bursts[0] = _bursts[1] = default;
            _visible = false;
            if (_system != null)
            {
                _system.Clear();
            }
            if (_wingLayer != null)
            {
                _wingLayer.Present(false);
            }
            SetVerticesDirty();
        }

        // 逻辑槽 2、3、4 分别表示鸦袭、鸦宴和掠羽。
        internal static bool IsSpell(int action)
        {
            return action is 2 or 3 or 4;
        }

        /// <summary>沿施法方向喷出碎羽，普通档和低档减少装饰数量，保留出手方向和命中点。</summary>
        internal void Scatter(Vector2 point, int facing, int count, bool impact)
        {
            count = GameDisplaySettings.Budget.EffectBudget(Mathf.Max(2, count / 3), count * 2 / 3, count);
            for (int i = 0; i < count; i++)
            {
                float angle = impact ? i * 2.4f : Mathf.Lerp(-.65f, .65f, i / (count - 1f));
                Vector2 axis = new Vector2(Mathf.Cos(angle) * facing, Mathf.Sin(angle));
                var seed = new ParticleSystem.EmitParams
                {
                    position = point,
                    velocity = axis * ((impact ? 400 : 180) + 73 * (i % 6)),
                    startLifetime = .22f + .035f * (i % 7),
                    startSize = 20 + 9 * (i % 5),
                    angularVelocity = (i % 2 == 0 ? 1 : -1) * (90 + 40 * (i % 4)),
                    rotation = Mathf.Atan2(axis.y, axis.x) * Mathf.Rad2Deg,
                    startColor = Color.white
                };
                _system.Emit(seed, 1);
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            Emitted += count;
#endif
        }

        /// <summary>仅接收确认过的命中。返回接触位置让手绘腿法与火花对齐，法术另外保留第二拍波纹。</summary>
        internal Vector2 Impact(int seat, int action, int facing, Vector2 target, bool detonated)
        {
            bool spell = IsSpell(action);
            Vector2 point = TouchPoint(action, facing, target);
            // 接触瞬间沿攻击方向打开扇形，按收招力度拉开行程，不改变受击者的实际坐标。
            (ContactKind kind, float reach) = action switch
            {
                1 => (ContactKind.Low, 124f),
                5 => (ContactKind.Kick, 152f),
                6 => (ContactKind.Spin, 196f),
                3 => (ContactKind.Flock, 286f),
                4 when detonated => (ContactKind.Detonation, 254f),
                _ => (ContactKind.Spell, 202f)
            };
            _contacts[seat] = new Contact
            {
                Center = point, Start = Time.unscaledTime, Facing = facing, Reach = reach, Kind = kind
            };
            if (!spell)
            {
                return point;
            }
            bool heavy = detonated || action == 3;
            _bursts[seat] = new Burst
            {
                Center = point, Start = Time.unscaledTime, Duration = heavy ? .46f : .3f,
                Diameter = detonated ? 486 : action == 3 ? 560 : 305,
                // 鸦印碎裂和鸦宴次重击分别对应音轨第 2500 和 4057 个采样点。
                Echo = detonated ? 2500f / 44100 : action == 3 ? 4057f / 44100 : 0,
                Vertical = action == 3, Facing = facing
            };
            Scatter(point, facing, heavy ? 27 : 13, true);
            return point;
        }

        /// <summary>一次写完两席特效和所有存活粒子，坐标均为设计像素。印记最后提交以免被冲击覆盖。</summary>
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            HasGeometry = false;
#endif
            if (!_visible || _system == null)
            {
                return;
            }
            DrawSpell(mesh, 0, _state.FirstAction, _state.FirstAge, _state.FirstFacing);
            DrawSpell(mesh, 1, _state.SecondAction, _state.SecondAge, _state.SecondFacing);
            int count = _system.GetParticles(_shards);
            for (int i = 0; i < count; i++)
            {
                ref ParticleSystem.Particle shard = ref _shards[i];
                float life = shard.remainingLifetime / shard.startLifetime;
                float width = shard.startSize * (.6f + .4f * life);
                Quad(mesh, Glyph.Feather, shard.position, width, width * .37f, shard.rotation, life, life, shard.startColor);
            }
            // 在羽片之上画白色亮芯，避免碎羽刚发射时糊成一个黑点。
            for (int i = 0; i < 2; i++)
            {
                DrawImpact(mesh, ref _bursts[i]);
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            // 下方的物理打击火花不计入旧的法术可见标志。
            HasGeometry = mesh.currentVertCount > 0 || ((_state.FirstMark > 0 || _state.SecondMark > 0) && _state.Result == 0);
#endif
            DrawContact(mesh, ref _contacts[0], _centers[0]);
            DrawContact(mesh, ref _contacts[1], _centers[1]);
            // 鸦印持续时间影响接招判断，始终压在短促装饰之上。
            DrawSeal(mesh, 0, _state.FirstMark);
            DrawSeal(mesh, 1, _state.SecondMark);
        }

        /// <summary>以确认的招式年龄计算展开、发射和收尾。贴脸时手腕可越过对手，飞鸦仍从发力侧向外掠过。</summary>
        private void DrawSpell(VertexHelper mesh, int seat, int action, int age, int facing)
        {
            if (!IsSpell(action))
            {
                return;
            }
            float seconds = DuelActionTiming.Age(age, _fraction[seat]) * DuelActionTiming.Step;
            float contact = DuelConfig.ActionHitFrame(action) * DuelActionTiming.Step;
            float release = DuelActionTiming.ReleaseSeconds(action);
            float phase = seconds / contact;
            float fly = Mathf.InverseLerp(release, contact, seconds);
            float fade = Mathf.Clamp01(1 - (seconds - contact) / (action == 3 ? .32f : .15f));
            if (fade <= 0)
            {
                return;
            }

            Vector2 origin = _centers[seat];
            Vector2 delta = _centers[1 - seat] - origin;
            Vector2 end = SpellEnd(action, seat, facing);
            if (action == 3)
            {
                DrawFlock(mesh, origin, end, facing, phase, fly, fade);
                return;
            }
            float charge = Mathf.SmoothStep(0, 1, seconds / release);
            Vector2 hand = action == 2 ? new Vector2(19 + 74 * fly, 74 + 20 * charge) :
                new Vector2(Mathf.Lerp(8, 148, fly * fly), 10 + 20 * fly);
            hand.x *= facing;
            hand += origin;
            Quad(mesh, Glyph.Star, hand, 96, 96, 65 * phase, phase, charge * (1 - .6f * fly) * fade, Color.white);
            if (action == 2)
            {
                Vector2 start = origin + new Vector2(19 * facing, 94);
                // 近身时适当抬高飞行弧，俯冲到肩下再隐去。远距离则拉长漂亮的双弧尾迹。
                float span = charge * Mathf.Lerp(88, 187, Mathf.Clamp01(delta.magnitude / 300));
                Vector2 bird = Vector2.Lerp(start, end, fly) + Vector2.up * (216 * fly * (1 - fly));
                float alpha = fade * Mathf.Clamp01((1.23f - phase) * 4.35f);
                Ribbon(mesh, start, bird, 160, phase, alpha);
                Quad(mesh, Glyph.Bird, bird, span * facing, span * .74f, (14 - 46 * fly) * facing, fly, alpha, Color.white);
                Quad(mesh, Glyph.Star, bird + new Vector2(facing * span * .17f, span * .05f), 53, 44, 10, fly, alpha, Color.white);
                return;
            }

            // 掠羽先出青色主刃。只有确实击碎鸦印的那一刻才换成紫色冲击，空挥无法提前暴露结果。
            float sweep = Mathf.SmoothStep(0, 1, fly);
            float extent = Mathf.Max(198, (end.x - origin.x) * facing + 99);
            Vector2 center = Vector2.Lerp(origin, end, .63f * sweep);
            float width = (extent + 177) * sweep;
            float angle = facing * Mathf.Lerp(-23, 4, sweep);
            Quad(mesh, Glyph.Slash, center, facing * width, 205, angle, phase, fly * fade, Color.white);
            int chips = GameDisplaySettings.Budget.EffectBudget(2, 4, 8);
            for (int k = 0; k < chips; k++)
            {
                float t = Mathf.Repeat(phase * 1.45f + k * .37f, 1);
                Vector2 chip = origin + new Vector2(facing * t * extent, -34 + t * 65 + 22 * (k % 5 - 2));
                Quad(mesh, Glyph.Feather, chip, facing * (26 + k * 4), 18, facing * (60 - k * 11 + phase * 45), phase,
                    fly * fade * 4 * t * (1 - t), Color.white);
            }
        }

        /// <summary>将双股尾迹起点固定在手腕，末端接到飞鸦。飞行距离不足时只留鸟形。</summary>
        private static void Ribbon(VertexHelper mesh, Vector2 start, Vector2 end, float depth, float phase, float opacity)
        {
            Vector2 delta = end - start;
            float length = delta.magnitude;
            if (length > 10)
            {
                Quad(mesh, Glyph.Ribbon, (start + end) * .5f, length, depth, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg,
                    phase, opacity * Mathf.Clamp01(length / 90), Color.white);
            }
        }

        /// <summary>把鸦宴法阵、羽翼与俯冲流光排在角色背后。两席同时施法时只保留一轮月蚀。</summary>
        internal void DrawWings(VertexHelper mesh)
        {
            if (_state.FirstAction == 3)
            {
                DrawWingPair(mesh, 0, _state.FirstFacing, DuelActionTiming.Age(_state.FirstAge, _fraction.x), true);
            }
            if (_state.SecondAction == 3)
            {
                DrawWingPair(mesh, 1, _state.SecondFacing, DuelActionTiming.Age(_state.SecondAge, _fraction.y), _state.FirstAction != 3);
            }
        }

        /// <summary>双翼以肩胛为转轴，先展开后翻折。星盘在背后逆向旋转，响指时沿竖向放下两条能量束。</summary>
        private void DrawWingPair(VertexHelper mesh, int seat, int facing, float age, bool showMoon)
        {
            float phase = age / DuelConfig.ActionHitFrame(3);
            if (phase >= 1.94f)
            {
                return;
            }
            Vector2 origin = _centers[seat];
            float open = Mathf.SmoothStep(0, 1, phase * 1.68f);
            float fade = Mathf.SmoothStep(1, 0, Mathf.InverseLerp(1.02f, 1.94f, phase));
            float opacity = open * fade;
            float lift = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.62f, 1, phase));
            Vector2 moon = Vector2.Lerp(origin, _centers[1 - seat], .48f) + Vector2.up * (114 + lift * 49);
            if (showMoon)
            {
                float size = Mathf.Lerp(290, 603, open);
                Quad(mesh, Glyph.Moon, moon, size, size, 11 - phase * 13, phase, opacity, Color.white);
                Quad(mesh, Glyph.Circle, moon, size * .86f, size * .86f, phase * 42, phase, opacity * .8f, Color.white);
            }

            Vector2 shoulder = origin + Vector2.up * 55;
            Quad(mesh, Glyph.Circle, origin - Vector2.up * 202, 716 * open, 118 * open, 0, phase, opacity, Color.white);
            for (int side = -1; side <= 1; side += 2)
            {
                float span = open * (1 - .28f * lift);
                float degrees = side * (-48 * (1 - open) + 8 * Mathf.Sin(phase * 5) + lift * 13);
                float rad = degrees * Mathf.Deg2Rad;
                Vector2 axis = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
                Vector2 normal = new Vector2(-axis.y, axis.x);
                Vector2 center = shoulder + axis * (side * 214 * span) + normal * (77 * open);
                Quad(mesh, Glyph.Wing, center, -side * span * 522, 500 * open, degrees, phase, opacity, Color.white);
                Vector2 tip = shoulder + axis * (side * 323 * span) + normal * (177 * open);
                Quad(mesh, Glyph.Star, tip, 74, 74, degrees, phase, opacity * (1 - lift), Color.white);
            }
            float dive = Mathf.InverseLerp(.84f, 1.04f, phase);
            if (dive > 0 && phase < 1.63f)
            {
                // 保持和前景同样的高度判定，未命中时落在招式自然终点。
                Vector2 end = SpellEnd(3, seat, facing);
                float height = Mathf.Lerp(334, 654, dive);
                Vector2 column = end + Vector2.up * (636 - height * .5f);
                Quad(mesh, Glyph.Fall, column, facing * 430, height, 0, phase,
                    dive * Mathf.Clamp01((1.63f - phase) * 2), Color.white);
            }
        }

        /// <summary>响指后依次俯冲。后排鸦比首只迟约 92 毫秒到达，配合音轨回响，飞行结束立即让出受击轮廓。</summary>
        private static void DrawFlock(VertexHelper mesh, Vector2 origin, Vector2 end, int facing, float phase, float snap, float fade)
        {
            Vector2 palm = origin + new Vector2(37 * facing, 104);
            float snapPhase = DuelActionTiming.SnapSeconds / (DuelConfig.ActionHitFrame(3) * DuelActionTiming.Step);
            float flash = Mathf.Clamp01(1 - Mathf.Abs(phase - snapPhase) * 9);
            Quad(mesh, Glyph.Star, palm, 112, 112, 36, phase, flash, Color.white);
            int birds = GameDisplaySettings.Budget.EffectBudget(3, 5, 8);
            for (int k = 0; k < birds; k++)
            {
                float offset = k / (birds - 1f);
                float approach = Mathf.InverseLerp(.29f + .3f * offset, snapPhase, phase);
                float dive = Mathf.InverseLerp(snapPhase, 1 + .263f * offset, phase);
                float orbit = k * 2.4f + Mathf.Min(phase, snapPhase) * 1.35f;
                float spread = Mathf.Cos(orbit) * (237 + 24 * (k % 3));
                Vector2 start = end + new Vector2(spread * facing, 274 + 87 * Mathf.Sin(orbit) + 27 * (k % 2));
                Vector2 center = Vector2.Lerp(start, end, dive) + Vector2.up * (113 * dive * (1 - dive));
                float span = (k == 1 ? 191 : 77 + k % 4 * 14) * (.6f + .4f * approach);
                int direction = Mathf.Cos(k * 2.4f + 1.35f * snapPhase) * facing > 0 ? -1 : 1;
                float alpha = fade * Mathf.Clamp01(approach * 4) * Mathf.Clamp01((1 - dive) * 6);
                if (k % 3 == 0)
                {
                    Ribbon(mesh, start, center, 41, phase + k, alpha * snap);
                }
                Quad(mesh, Glyph.Bird, center, direction * span, span * .74f, -direction * (30 + 54 * dive), dive + k * .21f,
                    alpha, Color.white);
            }
        }

        /// <summary>保留鸦眼的真实剩余进度。席位徽记在有印时额外上移，不和半径 46 像素的印记重叠。</summary>
        private void DrawSeal(VertexHelper mesh, int seat, int remaining)
        {
            if (remaining > 0 && _state.Result == 0)
            {
                float t = remaining / (float)DuelConfig.RavenMarkFrames;
                Vector2 center = _centers[seat] + Vector2.up * 200;
                float size = 80 + 12 * Mathf.Clamp01(1 - (1 - t) * 15);
                Quad(mesh, Glyph.Seal, center, size, size, 0, t, 1, Color.white);
            }
        }

        /// <summary>只有已确认的腿法会延伸金刃。靴尖已经碰到身体时只显示原画，离得远时用短弧接到真实爆点。</summary>
        private static void DrawKickEdge(VertexHelper mesh, in Contact hit, Vector2 attacker, float age, bool flash)
        {
            float progress = age / .082f;
            if (progress >= 1 || hit.Kind > ContactKind.Spin)
            {
                return;
            }
            // 480 像素角色框内三张接触原画的靴尖位置，左右翻转和角色本体共用同一锚点。
            Vector2 foot = hit.Kind switch
            {
                ContactKind.Low => new Vector2(202, -171),
                ContactKind.Kick => new Vector2(160, 36),
                _ => new Vector2(107, 115)
            };
            foot.x *= hit.Facing;
            foot += attacker;
            Vector2 delta = hit.Center - foot;
            if (delta.x * hit.Facing <= 10 || delta.sqrMagnitude > 270 * 270)
            {
                return;
            }
            // 刃身先贯通，随后从脚边向命中点收束。复用本层的渐隐网格，避免额外纹理和短命对象。
            float length = delta.magnitude;
            Vector2 axis = delta / length;
            Vector2 normal = new Vector2(-axis.y, axis.x) * hit.Facing;
            float opacity = (1 - progress) * (flash ? 1 : .54f);
            Vector2 end = hit.Center + axis * 11;
            float span = length * (1 - progress * progress) + 32;
            float width = Mathf.Min(24, length * .18f);
            var orange = new Color(1, .45f, .08f, opacity);
            var light = new Color(1, .93f, .53f, opacity);
            Spear(mesh, end, -axis, span, width, orange, orange);
            Spear(mesh, end, -axis, span, 5, light, light);
            Spear(mesh, end + normal * 6, -axis + normal * .09f, span * .84f, 2.7f, orange, light);
        }

        /// <summary>先连接腿法落点，再沿发力方向甩开火花。攻击者位置来自本次画布采样，受击位置锁在确认帧。</summary>
        private void DrawContact(VertexHelper mesh, ref Contact hit, Vector2 attacker)
        {
            if (hit.Reach <= 0)
            {
                return;
            }
            // 低扫的火花约 135 毫秒收干净，重击约 210 毫秒，避免下一次连段被长尾盖住。
            float age = Mathf.Max(0, Time.unscaledTime - hit.Start);
            float t = age / (.08f + hit.Reach * .00045f);
            if (t >= 1)
            {
                hit = default;
                return;
            }
            RevVisualOptions budget = GameDisplaySettings.Budget;
            bool flash = budget.Enabled(RevVisualMute.Flash);
            bool vertical = hit.Kind == ContactKind.Flock;
            DrawKickEdge(mesh, hit, attacker, age, flash);
            // 腿法用暖金，普通鸦术用青绿，鸦印炸裂时穿插紫色。收窄侧向光束，避免挡住受击方的脸。
            Color tint = hit.Kind switch
            {
                ContactKind.Detonation => new Color(.86f, .32f, 1),
                ContactKind.Spell or ContactKind.Flock => new Color(.12f, .95f, .91f),
                _ => new Color(1, .34f, .06f)
            };
            float travel = t * (2 - t);
            float alpha = (1 - t) * (flash ? 1 : .5f);
            tint.a = alpha;
            Color halo = tint;
            halo.a *= .48f;
            Color tip = flash ? new Color(1, .99f, .88f, alpha) : tint;
            int count = flash ? budget.EffectBudget(3, 5, Fan.Length) : 3;
            for (int i = 0; i < count; i++)
            {
                Vector2 axis = Fan[i];
                axis.x *= hit.Facing;
                if (vertical)
                {
                    // 鸦宴从上向下砸，仍保留少量向前的分量。
                    axis = new Vector2((Fan[i].y + Fan[i].x * .32f) * hit.Facing, -Fan[i].x);
                }
                // 主光束长而尖，侧边碎光长短交错。后半段离开中心后只保留渐暗的光丝。
                if (hit.Kind == ContactKind.Spin)
                {
                    // 上挑火花沿靴尖方向扬起，两侧墨羽跟随金色主刃散开。
                    axis = new Vector2((axis.x - axis.y * hit.Facing) * .7f, (axis.y + axis.x * hit.Facing) * .7f);
                    if (i < 3)
                    {
                        float widthPx = hit.Reach * (.19f + .07f * i) * (1 - t);
                        Quad(mesh, i == 1 ? Glyph.Ember : Glyph.Feather, hit.Center + axis * (36 + travel * hit.Reach),
                            hit.Facing * widthPx, widthPx * .42f, (33 + i * 58 + t * 97) * hit.Facing, t, alpha, Color.white);
                    }
                }
                float start = .036f + travel * .87f;
                float length = (.57f - travel * .48f) * hit.Reach * (i == 0 ? 1 : (i % 2 == 0 ? .68f : .83f));
                Vector2 origin = hit.Center + axis * (start * hit.Reach);
                float width = (i == 0 ? .052f : .031f) * hit.Reach * (1 - t);
                Spear(mesh, origin, axis, length, width * 2.2f, halo, halo);
                Spear(mesh, origin, axis, length, width, tint, tip);
            }
            // 白芯只占第一拍的前半段。关闪光时只保留低亮度的方向提示。
            if (flash && t < .5f)
            {
                float core = hit.Reach * .43f * (1 - t * 2);
                Vector2 axis = new Vector2(hit.Facing, .16f);
                Vector2 cross = new Vector2(-.16f * hit.Facing, 1);
                Spear(mesh, hit.Center - axis * (.35f * core), axis, core, core * .13f, tip, tip);
                Spear(mesh, hit.Center - cross * (.23f * core), cross, core * .78f, core * .095f, tip, tip);
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ContactMask |= 1 << (int)hit.Kind;
#endif
        }

        /// <summary>用五个顶点绘制亮脊和渐隐边缘。色彩从脊线向两侧衰减，复用原画布材质。</summary>
        private static void Spear(VertexHelper mesh, Vector2 origin, Vector2 axis, float length, float width, Color baseColor, Color tip)
        {
            int start = mesh.currentVertCount;
            Vector2 shoulder = origin + axis * (length * .28f);
            Vector2 normal = new Vector2(-axis.y, axis.x) * width;
            UIVertex vertex = UIVertex.simpleVert;
            vertex.uv1 = new Vector4(.5f, .5f, 1, 0);
            Color edge = baseColor;
            edge.a = 0;
            vertex.color = edge;
            vertex.position = origin;
            mesh.AddVert(vertex);
            vertex.position = shoulder + normal;
            mesh.AddVert(vertex);
            vertex.position = shoulder - normal;
            mesh.AddVert(vertex);
            vertex.position = origin + axis * length;
            mesh.AddVert(vertex);
            // 亮心偏向爆点，四角透明，叠在技能原画上仍能看清动作轮廓。
            vertex.position = shoulder;
            vertex.color = Color.Lerp(baseColor, tip, .6f);
            mesh.AddVert(vertex);
            mesh.AddTriangle(start, start + 1, start + 4);
            mesh.AddTriangle(start + 1, start + 3, start + 4);
            mesh.AddTriangle(start + 3, start + 2, start + 4);
            mesh.AddTriangle(start + 2, start, start + 4);
        }

        /// <summary>飞羽与掠羽的落点绕开脸，普通腿法按脚踝、胸腹、肩颈各自的受力位置选点。</summary>
        private static Vector2 TouchPoint(int action, int facing, Vector2 target)
        {
            Vector2 offset = action switch
            {
                1 => new Vector2(-37 * facing, -157),
                5 => new Vector2(-32 * facing, 35),
                6 => new Vector2(7 * facing, 89),
                3 => new Vector2(-18 * facing, 2),
                _ => new Vector2(-26 * facing, 26)
            };
            return target + offset;
        }

        /// <summary>当对手越过高度或横向边界时，视觉轨迹落在招式的最大距离；只用于展示，实际命中仍由原生返回。</summary>
        private Vector2 SpellEnd(int action, int seat, int facing)
        {
            Vector2 origin = _centers[seat];
            Vector2 delta = _centers[1 - seat] - origin;
            float reach = DuelConfig.ActionRange(true, action) * PvpDuelView.ArenaScale;
            bool aligned = delta.x * facing >= 0 && delta.x * facing <= reach && Mathf.Abs(delta.y) <= 67;
            return aligned ? TouchPoint(action, facing, _centers[1 - seat]) : origin + new Vector2(reach * facing, 26);
        }

        /// <summary>命中只生成一份余波。普通法术扩散，带印横扫在第二拍裂成两半，鸦宴在第二拍落下脚底金轮。</summary>
        private static void PaintEcho(VertexHelper mesh, ref Burst burst, float elapsed, float t)
        {
            float phase = Mathf.Clamp01((elapsed - burst.Echo) / (burst.Duration - burst.Echo));
            float move = phase * (2 - phase);
            float opacity = (1 - phase) * (1 - phase);
            float size = burst.Diameter * (.24f + .76f * move);
            int facing = burst.Facing;
            if (burst.Vertical)
            {
                Vector2 foot = burst.Center + new Vector2(18 * facing, -204);
                Quad(mesh, Glyph.Circle, foot, size, size * .2f, 0, phase, opacity, Color.white);
                Quad(mesh, Glyph.Wave, foot, size * 1.06f, size * .26f, 0, phase, opacity, Color.white);
                Quad(mesh, Glyph.Fall, burst.Center + Vector2.up * (52 - move * 65), 174, 548, 0, phase,
                    opacity * .55f, Color.white);
                return;
            }
            // 第二拍才分离印记。紫色碎片独立外抛，短刀光在碎片之前消退。
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 split = burst.Center + new Vector2(side * (52 + 103 * move), side * 52 * move * facing);
                Quad(mesh, Glyph.HalfSeal, split, side * 122, 178, side * (12 + move * 49), phase, opacity, Color.white);
            }
            Quad(mesh, Glyph.Break, burst.Center, facing * (440 + 227 * t), 222, facing * 3, t,
                Mathf.Clamp01(1 - t * 2.3f), Color.white);
            if (elapsed >= burst.Echo)
            {
                int shards = GameDisplaySettings.Budget.EffectBudget(4, 9, 17);
                for (int i = 0; i < shards; i++)
                {
                    float angle = i * 2.4f;
                    Vector2 axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    Vector2 point = burst.Center + axis * (42 + (124 + 26 * (i % 5)) * move);
                    point.y -= 69 * phase * phase;
                    float span = (17 + 9 * (i % 4)) * (1 - phase * .54f);
                    Quad(mesh, Glyph.Crystal, point, span, span * .78f, i * 41 + 183 * phase, phase, opacity, Color.white);
                }
            }
        }

        /// <summary>将初次亮芯、碎光、二次扩散依次投影到同一网格。低档和关闪光时收掉扫白，留下施印结果与碎裂轮廓。</summary>
        private void DrawImpact(VertexHelper mesh, ref Burst burst)
        {
            if (burst.Duration <= 0)
            {
                return;
            }
            float elapsed = Mathf.Max(0, Time.unscaledTime - burst.Start);
            float t = Mathf.Clamp01(elapsed / burst.Duration);
            if (t >= 1)
            {
                burst.Duration = 0;
                return;
            }
            float size = burst.Diameter;
            float span = size * (1 - .76f * (1 - t) * (1 - t));
            float alpha = (1 - t) * (1 - t);
            RevVisualOptions budget = GameDisplaySettings.Budget;
            bool flash = budget.Enabled(RevVisualMute.Flash);
            bool broken = !burst.Vertical && burst.Echo > 0;
            if (!broken)
            {
                Quad(mesh, Glyph.Wave, burst.Center, span, span, t * 52, t, alpha * (flash ? .78f : .35f), Color.white);
                if (flash)
                {
                    Quad(mesh, Glyph.Flare, burst.Center, size * .71f * burst.Facing, size * .57f,
                        burst.Vertical ? -90 : 10, t, alpha * alpha, Color.white);
                }
            }
            if (burst.Echo > 0 && (broken || elapsed >= burst.Echo))
            {
                PaintEcho(mesh, ref burst, elapsed, t);
            }

            int rays = flash ? budget.EffectBudget(2, 4, burst.Echo > 0 ? 8 : 5) : 0;
            for (int i = 0; i < rays; i++)
            {
                float angle = i * 137.51f;
                Vector2 axis = new Vector2(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
                float length = (.14f + .035f * (i % 5)) * size * (1 - t);
                Quad(mesh, broken ? Glyph.Crystal : Glyph.Feather, burst.Center + axis * (span * .43f),
                    length, 12 + i % 4 * 5, angle, t, alpha, Color.white);
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ImpactStages |= 1 << Mathf.Min(4, (int)(t * 5));
#endif
        }

        /// <summary>用有符号宽度镜像局部 UV。术式格号与进度通过 UV1 传给共享材质，关闪光跳过发光星。</summary>
        private static void Quad(VertexHelper mesh, Glyph glyph, Vector2 center, float width, float height, float degrees,
            float phase, float alpha, Color tint)
        {
            if (alpha <= 0 || width == 0 || (glyph == Glyph.Star && !GameDisplaySettings.Budget.Enabled(RevVisualMute.Flash)))
            {
                return;
            }
            int start = mesh.currentVertCount;
            float radians = degrees * Mathf.Deg2Rad;
            Vector2 axis = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
            Vector2 right = axis * (width * .5f);
            Vector2 up = new Vector2(-axis.y, axis.x) * (height * .5f);
            UIVertex v = UIVertex.simpleVert;
            tint.a = Mathf.Clamp01(alpha);
            v.color = tint;
            for (int i = 0; i < 4; i++)
            {
                float u = i >= 2 ? 1 : 0;
                float y = i == 1 || i == 2 ? 1 : 0;
                v.position = center + right * (2 * u - 1) + up * (2 * y - 1);
                v.uv1 = new Vector4(u, y, phase, (int)glyph);
                mesh.AddVert(v);
            }
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start + 2, start + 3, start);
        }
    }
}
