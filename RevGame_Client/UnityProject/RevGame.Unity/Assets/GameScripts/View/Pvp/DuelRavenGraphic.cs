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
            Star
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
        }

        // 按出招席位保存两个可同时出现的冲击。
        private readonly Burst[] _bursts = new Burst[2];
        // 原生粒子一次读取到固定缓冲，限制透明过绘量。
        private readonly ParticleSystem.Particle[] _shards = new ParticleSystem.Particle[96];
        // 只借用 Unity 的粒子模拟，关闭三维渲染以适配覆盖式画布。
        private ParticleSystem _system;
        // 本帧最终落屏的权威动作与印记。
        private DuelSnapshot _state;
        // 与两席角色换图共用的逻辑帧小数部分。
        private float _fraction;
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
        public void Initialize(Image reference)
        {
            useLegacyMeshGeneration = false;
            rectTransform.SetParent(reference.transform.parent, false);
            rectTransform.anchorMin = rectTransform.anchorMax = reference.rectTransform.anchorMin;
            rectTransform.anchoredPosition = Vector2.zero;
            rectTransform.sizeDelta = new Vector2(3000, 1800);
            material = reference.material;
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
        // 编辑器离屏预览使用与比赛相同的图元和粒子，采样时把爆点向前推移八十毫秒。
        public void Preview(DuelSnapshot state, float half, bool burst)
        {
            if (burst)
            {
                Impact(0, 4, 1, Vector2.right * half, true);
                _bursts[0].Start -= .08f;
                _system.Simulate(.08f, false, false);
            }
            Present(state, .25f, Vector2.left * half, Vector2.right * half);
        }
#endif

        // 按当前显示坐标绘制鸦印，预测只会改变图形位置，不改变标记归属。
        internal void Present(DuelSnapshot state, float fraction, Vector2 first, Vector2 second)
        {
            _state = state;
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
                    startColor = i % 3 == 0 ? new Color(1, .76f, .24f) : new Color(.21f, 1, .81f)
                };
                _system.Emit(seed, 1);
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            Emitted += count;
#endif
        }

        // 命中后在受击者身上炸开，引爆有独立的金色二次波纹。
        internal void Impact(int seat, int action, int facing, Vector2 target, bool detonated)
        {
            Vector2 point = target + Vector2.up * 26;
            bool heavy = detonated || action == 3;
            _bursts[seat] = new Burst
            {
                Center = point, Start = Time.unscaledTime, Duration = heavy ? .46f : .3f,
                Diameter = detonated ? 470 : action == 3 ? 530 : 290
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
            for (int i = 0; i < 2; i++)
            {
                DrawImpact(mesh, ref _bursts[i]);
            }
            int count = _system.GetParticles(_shards);
            for (int i = 0; i < count; i++)
            {
                ref ParticleSystem.Particle shard = ref _shards[i];
                float life = shard.remainingLifetime / shard.startLifetime;
                float width = shard.startSize * (.6f + .4f * life);
                Quad(mesh, Glyph.Feather, shard.position, width, width * .37f, shard.rotation, life, life, shard.startColor);
            }
            DrawSeal(mesh, 0, _state.FirstMark);
            DrawSeal(mesh, 1, _state.SecondMark);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            HasGeometry = mesh.currentVertCount > 0;
#endif
        }

        // 由权威动作年龄驱动，命中点为 1。提前取消时下一次绘制立即停止尚未释放的招式。
        private void DrawSpell(VertexHelper mesh, int seat, int action, int age, int facing)
        {
            if (!IsSpell(action))
            {
                return;
            }
            float phase = (age + _fraction) / DuelConfig.ActionHitFrame(action);
            float opacity = Mathf.Clamp01(phase * 5) * Mathf.Clamp01((1.55f - phase) / .55f);
            if (opacity <= 0)
            {
                return;
            }
            Vector2 origin = _centers[seat];
            // 起手先在掌心聚拢，横扫时追随手腕，响指的星芒停在指尖。
            float sweep = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.65f, 1, phase));
            Vector2 hand = action switch
            {
                4 => origin + new Vector2(facing * Mathf.Lerp(20, 148, sweep), 10 + 24 * sweep),
                3 => origin + new Vector2(facing * 36, 106),
                _ => origin + new Vector2(facing * Mathf.Lerp(10, 90, phase), 75)
            };
            float reach = DuelConfig.ActionRange(true, action) * PvpDuelView.ArenaScale;
            Vector2 delta = _centers[1 - seat] - origin;
            float range = Mathf.Clamp(delta.x * facing, 85, reach);
            Vector2 end = origin + new Vector2(range * facing, 26 + Mathf.Clamp(delta.y, -65, 65));
            float glint = action == 3 ? Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.78f, 1, phase)) : 1;
            Quad(mesh, Glyph.Star, hand, 135, 135, phase * 65, phase, opacity * glint, Color.white);
            if (action == 2)
            {
                // 指尖凝出黑鸦，拖尾逐层追随，飞抵时与命中环重合。
                for (int k = 3; k >= 0; k--)
                {
                    float t = Mathf.Clamp01((phase - .46f - k * .05f) / .54f);
                    Vector2 center = Vector2.Lerp(hand, end, t) + Vector2.up * (220 * t * (1 - t));
                    float span = (100 + 108 * t) * (1 - k * .14f);
                    Quad(mesh, Glyph.Bird, center, span * facing, span, 0, t, opacity * Mathf.Clamp01((1.18f - phase) * 6) * (k == 0 ? 1 : .12f), Color.white);
                }
            }
            else if (action == 4)
            {
                // 地面横扫从腰侧展开，刃尖到达配置距离；两道细金线与主刃错峰收束。
                for (int k = 0; k < 3; k++)
                {
                    float t = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.42f + k * .06f, 1, phase));
                    float width = reach * t;
                    Vector2 center = origin + new Vector2(facing * width * .5f, 28 - k * 13);
                    Quad(mesh, Glyph.Slash, center, facing * width * 1.08f, 225 - k * 52, facing * (8 - k * 7), t,
                        opacity * t * (1 - k * .24f), k == 0 ? Color.white : new Color(1, .68f, .26f));
                }
            }
            else
            {
                DrawFlock(mesh, origin, end, facing, phase, opacity);
            }
        }

        // 羽翼按扇骨逐片张开，响指前后黑鸦沿多条弧线俯冲汇于同一点。
        private static void DrawFlock(VertexHelper mesh, Vector2 origin, Vector2 end, int facing, float phase, float opacity)
        {
            float open = Mathf.SmoothStep(0, 1, phase * 1.65f);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int k = 0; k < 8; k++)
                {
                    float angle = 77 - k * 12 - 34 * (1 - open);
                    float span = open * (215 + 46 * Mathf.Sin(k * .66f) - k * 10);
                    Vector2 axis = new Vector2(side * Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
                    Vector2 root = origin + new Vector2(side * 46, 48);
                    Quad(mesh, Glyph.Feather, root + axis * span * .55f, side * span, 82, angle * side, open,
                        opacity * Mathf.Clamp01((1.15f - phase) * 3), k % 4 == 0 ? new Color(1, .74f, .26f) : new Color(.24f, 1, .84f));
                }
            }
            for (int k = 0; k < 11; k++)
            {
                float t = Mathf.InverseLerp(.48f + .038f * k, 1 + .026f * k, phase);
                // 交错远近与入场方向，避免一列图元盖住施法者。
                Vector2 start = origin + new Vector2(facing * (86 + (k * 173) % 614), 185 + 38 * (k % 4));
                Vector2 center = Vector2.Lerp(start, end, t * t) + Vector2.up * (k % 3 * 86 * t * (1 - t));
                float span = 80 + (k % 3) * 25;
                int direction = start.x > end.x ? -1 : 1;
                Quad(mesh, Glyph.Bird, center, direction * span, span, -direction * (15 + 45 * t), t,
                    opacity * Mathf.Clamp01(8 * t) * Mathf.Clamp01(7 * (1 - t)), Color.white);
            }
        }

        // 目标头顶悬浮鸦眼，外圈随倒计时缩短。最终帧由结算界面接管。
        private void DrawSeal(VertexHelper mesh, int seat, int remaining)
        {
            if (remaining > 0 && _state.Result == 0)
            {
                float t = remaining / (float)DuelConfig.RavenMarkFrames;
                Vector2 center = _centers[seat] + Vector2.up * (196 + 4 * Mathf.Sin(t * 15));
                Quad(mesh, Glyph.Seal, center, 90, 90, 0, t, 1, Color.white);
            }
        }

        // 爆点快速亮起后分为内外环，中心尽早让出受击轮廓。
        private void DrawImpact(VertexHelper mesh, ref Burst burst)
        {
            if (burst.Duration <= 0)
            {
                return;
            }
            float t = Mathf.Clamp01((Time.unscaledTime - burst.Start) / burst.Duration);
            if (t >= 1)
            {
                burst = default;
                return;
            }
            float span = burst.Diameter * (1 - .8f * (1 - t) * (1 - t));
            Quad(mesh, Glyph.Wave, burst.Center, span, span, t * 55, t, 1 - t, Color.white);
            Quad(mesh, Glyph.Star, burst.Center, burst.Diameter, burst.Diameter * .7f, -18, t, 1 - t * 2, Color.white);
            if (burst.Diameter > 400)
            {
                Quad(mesh, Glyph.Wave, burst.Center, span * .72f, span * .72f, -80 * t, t, 1 - t, new Color(1, .65f, .22f));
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
