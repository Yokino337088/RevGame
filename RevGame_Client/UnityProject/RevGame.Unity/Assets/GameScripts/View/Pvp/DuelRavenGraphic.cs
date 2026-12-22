using RevGame.Pvp.Duel;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>双席共用的鸦术画布。技能读表现快照，碎羽由 Unity 粒子系统推进，统一提交到擂台的 UI 层。</summary>
    [ExecuteAlways]
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class DuelRavenGraphic : MaskableGraphic
    {
        // 数值对应 YayaDuelFeather 的程序图元，0 和 1 留给普攻原有的扫光。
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
            Circle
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

        // 按出招席位保存两个可同时出现的冲击。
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
        // 亮绿色副羽与主羽共用材质，颜色写在顶点。
        private static readonly Color Lime = new Color(.66f, 1, .22f);
        // 镜头变换前的两个角色中心。
        private readonly Vector2[] _centers = new Vector2[2];
        // 上一帧是否有内容，结束后再清空一次网格。
        private bool _visible;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 上一次网格提交是否至少包含一个图元。
        internal bool HasGeometry { get; private set; }
        // 真实绘制的程序命中阶段位，供现有 HUD 验收读取。
        internal int ImpactStages { get; private set; }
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
                _bursts[1].Duration > 0 || _system.particleCount > 0;
            if (active || _visible)
            {
                SetVerticesDirty();
            }
            _visible = active;
        }

        // 逻辑槽 2、3、4 分别表示鸦袭、鸦宴和掠羽。
        internal static bool IsSpell(int action)
        {
            return action is 2 or 3 or 4;
        }

        // 沿施法方向喷出三至七枚碎羽，命中时再打出放射状的一圈。
        internal void Scatter(Vector2 point, int facing, int count, bool impact)
        {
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
                    startColor = i % 3 == 0 ? Lime : Color.white
                };
                _system.Emit(seed, 1);
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            Emitted += count;
#endif
        }

        // 命中后在受击者身上炸开，引爆有独立的翠绿色二次波纹。
        internal void Impact(int seat, int action, int facing, Vector2 target, bool detonated)
        {
            Vector2 point = target + Vector2.up * 26;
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
        }

        // 一次写完两席特效和所有存活粒子，坐标均为设计像素。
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
            DrawSeal(mesh, 0, _state.FirstMark);
            DrawSeal(mesh, 1, _state.SecondMark);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            HasGeometry = mesh.currentVertCount > 0;
#endif
        }

        // 飞羽、羽刃和鸦群按同一套动作秒数推进；受击后只让已经确认的命中余波继续。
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
            float fade = Mathf.Clamp01(1 - (seconds - contact) / (action == 3 ? .26f : .135f));
            if (fade <= 0)
            {
                return;
            }
            Vector2 origin = _centers[seat];
            Vector2 delta = _centers[1 - seat] - origin;
            float reach = DuelConfig.ActionRange(true, action) * PvpDuelView.ArenaScale;
            float range = Mathf.Clamp(delta.x * facing, 0, reach);
            // 只对有效高度内的目标吸附，越过头顶时让攻击照常从下方穿过。
            bool aligned = delta.x * facing >= 0 && Mathf.Abs(delta.y) <= 67;
            Vector2 end = origin + new Vector2((aligned ? range : reach) * facing, 26 + (aligned ? delta.y : 0));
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
            float flare = charge * (1 - .6f * fly) * fade;
            Quad(mesh, Glyph.Star, hand, 148, 116, 65 * phase, phase, flare, Color.white);
            if (action == 2)
            {
                // 凝聚、振翅和高速破风。收束点与命中环共用目标中心。
                Vector2 start = origin + new Vector2(19 * facing, 94);
                Vector2 bird = Vector2.Lerp(start, end, fly) + Vector2.up * (194 * fly * (1 - fly));
                float span = charge * (85 + 170 * Mathf.Sqrt(fly));
                float alpha = fade * Mathf.Clamp01((1.23f - phase) * 4.35f);
                Ribbon(mesh, start, bird, 114, phase, alpha);
                Ribbon(mesh, start - Vector2.up * 22, bird, 56, phase + .43f, alpha * .7f);
                Quad(mesh, Glyph.Bird, bird, span * facing, span * .94f, (19 - 46 * fly) * facing, fly, alpha, Color.white);
                Quad(mesh, Glyph.Star, bird + new Vector2(facing * span * .17f, span * .05f), 62, 44, 10, fly, alpha, Color.white);
            }
            else
            {
                // 贴地收腰后一刀扫过。主刃和两条细弧分别贴着手腕、腰线和地面推进。
                float extent = Mathf.Max(132, aligned ? range : reach) * Mathf.SmoothStep(0, 1, fly);
                float angle = facing * (22 - 25 * fly);
                Vector2 center = origin + new Vector2(facing * extent * .5f, 9);
                Quad(mesh, Glyph.Slash, center, facing * extent * 1.08f, 195, angle, phase, fly * fade, Color.white);
                Quad(mesh, Glyph.Slash, center - Vector2.up * 12, facing * extent * 1.11f, 106, angle + 9 * facing, phase, fly * fade * .8f, Lime);
                Quad(mesh, Glyph.Slash, center - Vector2.up * 194, facing * extent, 45, 0, phase, fly * fade * .66f, Lime);
                for (int k = 0; k < 9; k++)
                {
                    float t = Mathf.Repeat(phase * 1.45f + k * .37f, 1);
                    Vector2 chip = origin + new Vector2(facing * t * extent, 53 - t * 65 + 19 * (k - 4));
                    Quad(mesh, Glyph.Feather, chip, facing * (23 + k * 3), 14, facing * (60 - k * 11 + phase * 45), phase,
                        fly * fade * 4 * t * (1 - t), k % 2 == 0 ? Lime : Color.white);
                }
            }
        }

        // 将窄条沿飞行方向放置，尾端固定在发射点。镜像时围绕中心转动，避免穿过施法者。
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

        // 将脚下法阵和羽翼放在角色背后，防止近身时遮挡伸手和受击动作。
        internal void DrawWings(VertexHelper mesh)
        {
            if (_state.FirstAction == 3)
            {
                DrawWingPair(mesh, _centers[0], DuelActionTiming.Age(_state.FirstAge, _fraction.x));
            }
            if (_state.SecondAction == 3)
            {
                DrawWingPair(mesh, _centers[1], DuelActionTiming.Age(_state.SecondAge, _fraction.y));
            }
        }

        // 从肩胛沿弯曲的翼骨层层展翅，翼尖的星光随展开进度由内向外点亮。
        private static void DrawWingPair(VertexHelper mesh, Vector2 origin, float age)
        {
            float phase = age / DuelConfig.ActionHitFrame(3);
            if (phase >= 1.46f)
            {
                return;
            }
            float open = Mathf.SmoothStep(0, 1, phase * 1.75f);
            float wings = open * Mathf.Clamp01((1.46f - phase) * 2.1f);
            Quad(mesh, Glyph.Circle, origin - Vector2.up * 177, 568 * open, 94 * open, 0, phase, wings, Color.white);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 root = origin + new Vector2(side * 15, 53);
                for (int k = 0; k < 11; k++)
                {
                    float angle = 64 - k * 10 - 38 * (1 - open) + 7 * Mathf.Sin(phase * 6 + k * .27f);
                    float span = open * (269 + 56 * Mathf.Sin(k * .52f) - k * 13);
                    Vector2 axis = new Vector2(side * Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
                    Vector2 joint = root + Vector2.up * (29 * open * Mathf.Sin(k * .45f));
                    Quad(mesh, Glyph.Feather, joint + axis * span * .48f, side * span, 76 - k * 2, angle * side,
                        phase + k * .06f, wings, k % 5 == 0 ? Lime : Color.white);
                    float spark = Mathf.Clamp01(1 - Mathf.Abs(phase - .34f - k * .054f) * 8);
                    Quad(mesh, Glyph.Star, joint + axis * span * .84f,
                        74, 74, angle, phase, spark * wings, Color.white);
                }
            }
        }

        // 第一拍羽翼从肩后舒展，第二拍召唤阵汇聚，响指后沿交错的弧线俯冲。
        private static void DrawFlock(VertexHelper mesh, Vector2 origin, Vector2 end, int facing, float phase, float snap, float fade)
        {
            Vector2 palm = origin + new Vector2(37 * facing, 104);
            float snapPhase = DuelActionTiming.SnapSeconds / (DuelConfig.ActionHitFrame(3) * DuelActionTiming.Step);
            float flash = Mathf.Clamp01(1 - Mathf.Abs(phase - snapPhase) * 9);
            Quad(mesh, Glyph.Star, palm, 230, 168, 36, phase, flash, Color.white);
            // 羽阵包住目标，中心为真实落点。第一只在命中时到达，后排接续完成第二声重击。
            float gather = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.35f, snapPhase, phase));
            Quad(mesh, Glyph.Circle, end, 326 * gather, 326 * gather, 0, phase, gather * .58f * fade * (1 - .82f * snap), Color.white);
            for (int k = 0; k < 12; k++)
            {
                float approach = Mathf.InverseLerp(.32f + .029f * k, snapPhase, phase);
                float dive = Mathf.InverseLerp(snapPhase, 1 + .025f * k, phase);
                float t = .34f * approach + .66f * dive;
                float orbit = k * 2.4f + Mathf.Min(phase, snapPhase) * 1.35f;
                float spread = Mathf.Cos(orbit) * (238 + 27 * (k % 3));
                Vector2 start = end + new Vector2(spread * facing, 181 + 86 * Mathf.Sin(orbit) + 12 * (k % 2));
                Vector2 center = Vector2.Lerp(start, end, t) + Vector2.up * (154 * t * (1 - t));
                float span = 69 + k % 4 * 15;
                // 起飞后固定朝向，越过圆心时不反复翻转。
                int direction = Mathf.Cos(k * 2.4f + 1.35f * snapPhase) * facing > 0 ? -1 : 1;
                float alpha = fade * Mathf.Clamp01(approach * 4) * Mathf.Clamp01((1 - t) * 6);
                if (k % 2 == 0)
                {
                    Ribbon(mesh, start, center, 44, phase + k, alpha * snap);
                }
                Quad(mesh, Glyph.Bird, center, direction * span, span, -direction * (20 + 50 * t), t + k * .21f,
                    alpha, Color.white);
            }
        }

        // 目标头顶的鸦眼不随招式翻转，进度外环以剩余逻辑帧为准。
        private void DrawSeal(VertexHelper mesh, int seat, int remaining)
        {
            if (remaining > 0 && _state.Result == 0)
            {
                float t = remaining / (float)DuelConfig.RavenMarkFrames;
                Vector2 center = _centers[seat] + Vector2.up * (202 + 4 * Mathf.Sin(t * 15));
                float size = 106 + 28 * Mathf.Clamp01(1 - (1 - t) * 15);
                Quad(mesh, Glyph.Seal, center, size, size, 0, t, 1, Color.white);
            }
        }

        // 以声音第二重瞬态为基准再释放一圈碎光。大招沿纵向贯穿，掠羽引爆沿切线迸发。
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
                burst = default;
                return;
            }
            float size = burst.Diameter;
            float span = size * (1 - .76f * (1 - t) * (1 - t));
            float alpha = (1 - t) * (1 - t);
            Quad(mesh, Glyph.Wave, burst.Center, span, span, t * 52, t, 1 - t, Color.white);
            Quad(mesh, Glyph.Star, burst.Center, size, size * .64f, -18, t, alpha * alpha, Color.white);
            if (burst.Echo > 0 && elapsed >= burst.Echo)
            {
                float echo = (elapsed - burst.Echo) / (burst.Duration - burst.Echo);
                float diameter = size * Mathf.Sqrt(echo);
                Quad(mesh, Glyph.Circle, burst.Center, diameter, diameter, -110 * echo, echo, 1 - echo, Lime);
                Quad(mesh, Glyph.Star, burst.Center, size * 1.4f, 185, burst.Vertical ? 90 : 13 * burst.Facing, echo, 1 - echo * 2, Lime);
            }
            int rays = burst.Echo > 0 ? 16 : 9;
            for (int i = 0; i < rays; i++)
            {
                float angle = i * 137.51f;
                Vector2 axis = new Vector2(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
                float length = (.2f + .052f * (i % 5)) * size * (1 - t);
                Quad(mesh, Glyph.Ribbon, burst.Center + axis * (span * .4f), length, 12 + i % 4 * 6, angle, t, alpha, Lime);
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ImpactStages |= 1 << Mathf.Min(4, (int)(t * 5));
#endif
        }

        // 有符号宽度镜像局部 UV，旋转以度为单位。图元类型和进度通过画布的 UV1 传给同一材质。
        private static void Quad(VertexHelper mesh, Glyph glyph, Vector2 center, float width, float height, float degrees,
            float phase, float alpha, Color tint)
        {
            if (alpha <= 0 || width == 0)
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
