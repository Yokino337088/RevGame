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
        /// <summary>整张纹理与审批稿坐标之间的映射。前四项为原图裁切框，后四项是 480 角色画布下相对锚点的分层范围。</summary>
        private readonly struct Slice
        {
            /// <summary>归一化纹理左上角到右下角，Unity 的 UV 原点在左下。</summary>
            internal readonly Vector4 Uv;
            /// <summary>以稿件左上为原点的局部像素范围，允许负偏移。</summary>
            internal readonly Rect Bounds;

            /// <summary>独立纹理尺寸为 4096×2048，透明边界已在拆层时计入，不受角色图集重排影响。</summary>
            internal Slice(int x, int y, int width, int height, int left, int top, int w, int h)
            {
                Uv = new Vector4(x / 4096f, 1 - y / 2048f, (x + width) / 4096f, 1 - (y + height) / 2048f);
                Bounds = new Rect(left, top, w, h);
            }
        }

        // 分层名与美术源稿 NightRaven.svg 的组名一一对应，原稿在剪裁前后共享同一局部坐标。
        /// <summary>鸦袭背后的两条青色光弧。</summary>
        private static readonly Slice RavenWind = new Slice(2468, 324, 676, 308, -450, -165, 466, 211);
        /// <summary>飞鸦下方指向爆点的前景尾迹。</summary>
        private static readonly Slice RavenTail = new Slice(3404, 796, 536, 172, -354, -88, 369, 117);
        /// <summary>鸦袭起势的羽屑。</summary>
        private static readonly Slice RavenMotes = new Slice(3288, 984, 152, 240, -335, -149, 165, 260);
        /// <summary>鸦袭的白芯和定向碎羽。</summary>
        private static readonly Slice RavenHit = new Slice(3404, 388, 416, 364, -126, -122, 285, 250);
        /// <summary>鸦印的竖瞳和外环。</summary>
        private static readonly Slice Eye = new Slice(3140, 1544, 304, 260, -66, -57, 132, 114);
        /// <summary>鸦袭和鸦宴共用的飞鸦。</summary>
        private static readonly Slice Bird = new Slice(3568, 1544, 428, 292, -91, -88, 186, 128);
        /// <summary>普通掠羽的青色背光。</summary>
        private static readonly Slice JadeMist = new Slice(3568, 1844, 232, 152, -317, -204, 634, 408);
        /// <summary>普通掠羽的后景双刃。</summary>
        private static readonly Slice JadeSweep = new Slice(4, 1616, 1092, 352, -470, -117, 753, 242);
        /// <summary>普通掠羽的细白锋面。</summary>
        private static readonly Slice JadeEdge = new Slice(1828, 1120, 860, 312, -326, -97, 592, 214);
        /// <summary>普通掠羽的接触星。</summary>
        private static readonly Slice JadeStar = new Slice(2656, 1440, 476, 392, -131, -129, 277, 229);
        /// <summary>普通掠羽的碎屑。</summary>
        private static readonly Slice JadeSparks = new Slice(3152, 388, 172, 228, 120, -165, 180, 237);
        /// <summary>掠羽消耗印记时的紫色背光。</summary>
        private static readonly Slice VioletMist = new Slice(3808, 1844, 232, 152, -317, -204, 634, 408);
        /// <summary>破印后的紫色后景双刃。</summary>
        private static readonly Slice VioletSweep = new Slice(1104, 1592, 1092, 352, -470, -117, 753, 242);
        /// <summary>破印的前景锋面。</summary>
        private static readonly Slice VioletEdge = new Slice(2452, 4, 860, 312, -326, -97, 592, 214);
        /// <summary>破印接触星。</summary>
        private static readonly Slice VioletStar = new Slice(1828, 604, 632, 508, -186, -161, 368, 297);
        /// <summary>破印的裂纹与亮片。</summary>
        private static readonly Slice VioletSparks = new Slice(2916, 640, 480, 336, -205, -150, 506, 351);
        /// <summary>沿原稿布局爆散的紫晶。</summary>
        private static readonly Slice Shards = new Slice(1812, 4, 632, 592, -223, -216, 464, 435);
        /// <summary>破印后右半眼，镜像后绘制左半。</summary>
        private static readonly Slice BrokenEye = new Slice(3828, 388, 264, 400, -9, -87, 115, 174);
        /// <summary>破印眼球后的光晕。</summary>
        private static readonly Slice EyeLight = new Slice(3288, 1232, 160, 136, -138, -119, 276, 238);
        /// <summary>带刻度的星盘与月蚀。</summary>
        private static readonly Slice Eclipse = new Slice(4, 4, 944, 868, -398, -366, 796, 732);
        /// <summary>展开的左翼，右侧以肩为轴镜像。</summary>
        private static readonly Slice Wing = new Slice(4, 880, 1072, 728, -491, -312, 648, 439);
        /// <summary>群鸦俯冲时交错的尾迹。</summary>
        private static readonly Slice Rain = new Slice(1084, 1056, 736, 528, -366, -455, 656, 472);
        /// <summary>主鸦俯冲时的光柱。</summary>
        private static readonly Slice Plunge = new Slice(1084, 4, 720, 1044, -241, -544, 497, 719);
        /// <summary>从高空随主鸦落下的羽片。</summary>
        private static readonly Slice FlockMotes = new Slice(3320, 4, 624, 376, -330, -435, 640, 388);
        /// <summary>主击接触后亮起的脚下金环。</summary>
        private static readonly Slice Wave = new Slice(2656, 1840, 904, 160, -312, 148, 623, 110);
        /// <summary>地面余波上方的轻羽。</summary>
        private static readonly Slice WaveMotes = new Slice(2468, 640, 440, 464, -249, -125, 451, 478);
        /// <summary>鸦宴的命中星芒与竖向光柱。</summary>
        private static readonly Slice FlockHit = new Slice(2204, 1440, 444, 528, -156, -177, 305, 362);
        /// <summary>飘散的墨羽。</summary>
        private static readonly Slice Plume = new Slice(1104, 1952, 196, 76, -22, -30, 127, 49);
        /// <summary>飘散的流金羽片。</summary>
        private static readonly Slice Ember = new Slice(1308, 1952, 196, 76, -22, -30, 127, 49);
        /// <summary>响指前脚下的蓄力盘。</summary>
        private static readonly Slice Dais = new Slice(3140, 1380, 936, 156, -410, 131, 820, 134);
        /// <summary>响指时间点才点亮的掌心光。</summary>
        private static readonly Slice Snap = new Slice(4004, 1544, 80, 104, 15, -141, 34, 44);
        /// <summary>复用掌心光的像素并重新居中，让沉踢接触的亮点贴在脚跟。</summary>
        private static readonly Slice HeelSpark = new Slice(4004, 1544, 80, 104, -17, -22, 34, 44);
        /// <summary>同图集的暖白不透明像素。以顶点颜色乘暖金后，画出沉踢的新弧线。</summary>
        private const float HeelArcU = 4044.5f / 4096f;
        /// <summary>暖白像素的纵向 UV，原稿从左上开始，Unity 从左下开始。</summary>
        private const float HeelArcV = 1 - 1596.5f / 2048f;
        /// <summary>最多八段固定四边形。低档不减掉表示方向所需的主轨迹。</summary>
        private const int HeelArcSegments = 8;
        /// <summary>响指时两翼之间的金色浮尘。</summary>
        private static readonly Slice WingDust = new Slice(2696, 1112, 584, 260, -384, -196, 784, 347);

        /// <summary>一次绘制共享一个坐标系。镜像与旋转围绕稿件锚点进行，前后景的透明裁边不会移动接触位置。</summary>
        private readonly struct CanvasPose
        {
            /// <summary>本次 UGUI 合批使用的网格，只在提交期间借用。</summary>
            private readonly VertexHelper _mesh;
            /// <summary>演员中心或命中图层的擂台锚点，单位设计像素。</summary>
            private readonly Vector2 _origin;
            /// <summary>出招方向为正一或负一，反向出招同时镜像位置和刀刃。</summary>
            private readonly int _facing;

            /// <summary>以当前确定的方向和锚点建立局部坐标。</summary>
            internal CanvasPose(VertexHelper mesh, Vector2 origin, int facing)
            {
                _mesh = mesh;
                _origin = origin;
                _facing = facing;
            }

            /// <summary>按 SVG 的向下正轴和顺时针角度排布一个图层，转到 Unity 时只在这里翻转纵轴。倒计时仅用于鸦眼。</summary>
            internal void Draw(in Slice slice, float alpha, float x = 0, float y = 0, float scale = 1, float angle = 0,
                float stretch = 1, float countdown = -1)
            {
                if (alpha <= 0 || scale <= 0 || stretch == 0)
                {
                    return;
                }
                float rad = angle * Mathf.Deg2Rad;
                float cos = Mathf.Cos(rad);
                float sin = Mathf.Sin(rad);
                Vector2 right = new Vector2(_facing * cos, -sin) * (scale * stretch);
                Vector2 down = new Vector2(-_facing * sin, -cos) * scale;
                Rect rect = slice.Bounds;
                Vector2 pivot = _origin + new Vector2(_facing * x, -y);
                Vector2 topLeft = pivot + right * rect.x + down * rect.y;
                Vector2 width = right * rect.width;
                Vector2 height = down * rect.height;
                int first = _mesh.currentVertCount;
                UIVertex vertex = UIVertex.simpleVert;
                vertex.color = new Color(1, 1, 1, Mathf.Clamp01(alpha));
                for (int i = 0; i < 4; i++)
                {
                    bool far = i == 1 || i == 2;
                    bool bottom = i >= 2;
                    vertex.position = topLeft + (far ? width : Vector2.zero) + (bottom ? height : Vector2.zero);
                    vertex.uv0 = new Vector2(far ? slice.Uv.z : slice.Uv.x, bottom ? slice.Uv.w : slice.Uv.y);
                    vertex.uv1 = new Vector4(far ? 1 : 0, bottom ? 0 : 1, countdown, countdown < 0 ? 2 : 3);
                    _mesh.AddVert(vertex);
                }
                _mesh.AddTriangle(first, first + 1, first + 2);
                _mesh.AddTriangle(first + 2, first + 3, first);
            }

            /// <summary>沿脚跟从水平推到画布下方。每段连续拼接，后侧薄、前沿亮，使用同一个材质批次。</summary>
            internal void DrawHeelArc(Vector2 center, float length, float depth, float thickness, float opacity, float reach)
            {
                if (opacity <= 0 || reach <= 0)
                {
                    return;
                }
                Vector2 origin = _origin + new Vector2(_facing * center.x, center.y);
                var vertex = UIVertex.simpleVert;
                vertex.uv0 = new Vector2(HeelArcU, HeelArcV);
                vertex.uv1 = new Vector4(0, 0, -1, 2);
                Vector2 lastPoint = new Vector2(origin.x - _facing * length * .64f, origin.y + depth);
                float lastWidth = 0;
                float lastAlpha = 0;
                for (int segment = 1; segment <= HeelArcSegments; segment++)
                {
                    float percent = segment / (float)HeelArcSegments;
                    float t = percent * reach;
                    float curve = 1 - t;
                    var next = origin + new Vector2(_facing * length * (t - .64f), depth * curve * curve);
                    // 用固定多项式收尖和淡出，避免热路径取三角函数或另建网格缓冲。
                    float width = thickness * 4 * percent * (1 - percent);
                    float alpha = opacity * Mathf.Clamp01(3 * percent) * (1 - .45f * percent);
                    int first = _mesh.currentVertCount;
                    vertex.position = lastPoint + Vector2.up * lastWidth;
                    vertex.color = new Color(1, .83f, .48f, lastAlpha);
                    _mesh.AddVert(vertex);
                    vertex.position = next + Vector2.up * width;
                    vertex.color = new Color(1, .83f, .48f, alpha);
                    _mesh.AddVert(vertex);
                    vertex.position = next - Vector2.up * width;
                    vertex.color = new Color(.91f, .44f, .13f, alpha * .64f);
                    _mesh.AddVert(vertex);
                    vertex.position = lastPoint - Vector2.up * lastWidth;
                    vertex.color = new Color(.91f, .44f, .13f, lastAlpha * .64f);
                    _mesh.AddVert(vertex);
                    _mesh.AddTriangle(first, first + 1, first + 2);
                    _mesh.AddTriangle(first + 2, first + 3, first);
                    lastPoint = next;
                    lastWidth = width;
                    lastAlpha = alpha;
                }
            }
        }

        /// <summary>按座位保存一段已确认的法术。取消接段可以截断起手，命中的二拍仍按原来的锚点和时钟收尾。</summary>
        private struct Burst
        {
            /// <summary>当帧接触位置，后续不跟随新动作漂移。</summary>
            internal Vector2 Center;
            /// <summary>原生动作编号，零代表当前没有余波。</summary>
            internal int Action;
            /// <summary>接触时朝向，后续换边不改变已生成的图形。</summary>
            internal int Facing;
            /// <summary>掠羽是否真正消耗了鸦印。</summary>
            internal bool Broken;
            /// <summary>主撞击触发时钟，用于静音和声源切换时继续收尾。</summary>
            internal float Started;
            /// <summary>两个画布共用的本帧播放进度，单位秒。</summary>
            internal float Age;
#if UNITY_EDITOR
            /// <summary>是否已经将主白芯真正写入网格。</summary>
            internal bool HitPainted;
            /// <summary>是否已经绘制本次回响，用于记录首帧。</summary>
            internal bool EchoPainted;
#endif
        }

        /// <summary>每席仅保留一次真实命中，互击时两份互不覆盖。</summary>
        private readonly Burst[] _bursts = new Burst[2];
        /// <summary>最新主声源样本换算的播放秒数，无主声源时为负值。</summary>
        private readonly float[] _impactAge = { -1, -1 };
        /// <summary>鸦宴起手音的播放位置，失效时回落到动作时钟。</summary>
        private readonly float[] _flockTime = { -1, -1 };
        /// <summary>本帧两席技能视觉年龄，由 Present 提前对齐一次。</summary>
        private readonly float[] _castTime = new float[2];
        /// <summary>每席当前鸦宴的起手帧。匹配同一次施法才允许沿用上帧进度，回放跳转和换招时清空。</summary>
        private readonly int[] _flockStart = { -1, -1 };
#if UNITY_EDITOR
        /// <summary>当前记录的响指所对应的新局内动作起始帧，防止一次响指多次写入。</summary>
        private int _snapActionStart = -1;
        /// <summary>黑方最新响指图层写入前景的渲染帧。</summary>
        internal int SnapFrameForCapture { get; private set; }
        /// <summary>黑方最新破印回响写入后景的渲染帧。</summary>
        internal int MarkEchoFrameForCapture { get; private set; }
        /// <summary>黑方最新落地金圈回响写入前景的渲染帧。</summary>
        internal int FlockEchoFrameForCapture { get; private set; }
        /// <summary>黑方最新法术主白芯写入网格的渲染帧。</summary>
        internal int SpellHitFrameForCapture { get; private set; }
#endif
        // 原生粒子一次读取到固定缓冲，限制透明过绘量。
        private readonly ParticleSystem.Particle[] _shards = new ParticleSystem.Particle[96];
        // 只借用 Unity 的粒子模拟，关闭三维渲染以适配覆盖式画布。
        private ParticleSystem _system;
        // 角色背后的羽翼和脚下法阵，单独排序，免去全屏复制。
        private DuelWingGraphic _wingLayer;
        // 本帧最终落屏的权威动作与印记。
        private DuelSnapshot _state;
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
        /// <summary>离屏预览使用传入的固定秒数驱动两层画布，切换动作后重置上次的命中与音频时钟。</summary>
        public void Preview(DuelSnapshot state, float half, float fraction, float seconds)
        {
            int action = state.FirstAction;
            if (seconds == 0)
            {
                _bursts[0] = default;
                _impactAge[0] = -1;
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
                _bursts[0].Started = DuelActionTiming.ImpactNow - sinceHit;
                SetImpactAge(0, Mathf.Max(0, sinceHit));
            }
            Present(state, new Vector2(fraction, 0), Vector2.left * half, Vector2.right * half);
        }
#endif

        /// <summary>传入当前席主撞击已播放的秒数。静音、停播或换声道时用负值撤回。</summary>
        internal void SetImpactAge(int seat, float age)
        {
            _impactAge[seat] = age;
        }

        /// <summary>同步鸦宴起手的音频播放头，让掌心亮芯在响指样本出现的渲染帧展开。</summary>
        internal void SetFlockTime(int seat, float seconds)
        {
            _flockTime[seat] = seconds;
        }

        /// <summary>只在当前动作是鸦宴时返回表现秒数。落令后与地环共用本次撞击的播放进度，空挥沿用动作时钟。</summary>
        internal float FlockPoseTime(int seat)
        {
            if ((seat == 0 ? _state.FirstAction : _state.SecondAction) != 3)
            {
                return -1;
            }
            return _castTime[seat];
        }

        /// <summary>读取本席实际落击点和地环余光。只读命中网格使用的年龄，空挥或未到第二个瞬态时没有地面反光。</summary>
        internal float RingLight(int seat, out float center)
        {
            ref Burst hit = ref _bursts[seat];
            center = hit.Center.x;
            if (hit.Action != 3 || hit.Age < DuelActionTiming.FlockEcho)
            {
                return 0;
            }
            return 1 - Mathf.SmoothStep(0, 1, (hit.Age - DuelActionTiming.FlockEcho) / .210f);
        }

        /// <summary>只在主声源与本击匹配时跟随音频。换声、静音和掉帧后回落到原始时钟，不能让上一段重新播一遍。</summary>
        private void SampleClock(int seat, int action, int age, float fraction)
        {
            float elapsed = DuelActionTiming.Age(age, fraction) * DuelActionTiming.Step;
            float clock = action == 3 && _flockTime[seat] >= 0 ? _flockTime[seat] : elapsed;
            int start = action == 3 ? _state.Frame - age : -1;
            float previous = action == 3 && _flockStart[seat] == start ? _castTime[seat] : 0;
            _flockStart[seat] = start;
            // 声卡按块推进时可能从 294 直接跳到 319 毫秒，首次越过响指仍完整显示一次对称的蓄力稿。
            bool snap = action == 3 && previous < DuelActionTiming.SnapSeconds &&
                clock >= DuelActionTiming.SnapSeconds && age < DuelConfig.ActionHitFrame(3);
            _castTime[seat] = snap ? DuelActionTiming.SnapSeconds : Mathf.Max(previous, clock);
            ref Burst hit = ref _bursts[seat];
            if (hit.Action == 0)
            {
                return;
            }
            float sinceHit = Mathf.Max(0, DuelActionTiming.ImpactNow - hit.Started);
            float sample = _impactAge[seat];
            float next = sample >= 0 && Mathf.Abs(sinceHit - sample) <= .065f ? sample : sinceHit;
            hit.Age = Mathf.Max(hit.Age, next);
            // 地环终帧也先提交时刻再释放。切回网络插值时即使快照慢了一步，也不能把刚复明的城镇再压暗。
            if (action == 3 && hit.Action == 3 && age >= DuelConfig.ActionHitFrame(3))
            {
                _castTime[seat] = Mathf.Max(previous, DuelActionTiming.FlockHitSeconds + hit.Age);
            }
            // 沉踢回到站姿前清掉贴地金弧。挑羽的亮芯也只给一拍，保留原有大招和破印的回响长度。
            float lifetime = hit.Action switch
            {
                3 => DuelActionTiming.FlockEcho + DuelActionTiming.FlockRingSeconds,
                7 => .17f,
                8 => .205f,
                _ => hit.Broken ? .34f : .28f
            };
            if (hit.Age >= lifetime)
            {
                hit = default;
            }
        }

        /// <summary>两席的出招和回响使用同一批快照与时间样本，前后画布在下一次重建时读取它们。</summary>
        internal void Present(DuelSnapshot state, Vector2 fraction, Vector2 first, Vector2 second)
        {
            _state = state;
            _centers[0] = first;
            _centers[1] = second;
            SampleClock(0, state.FirstAction, state.FirstAge, fraction.x);
            SampleClock(1, state.SecondAction, state.SecondAge, fraction.y);
            bool hasStrike = UsesProgrammedStrike(state.FirstAction) || UsesProgrammedStrike(state.SecondAction) ||
                _bursts[0].Action != 0 || _bursts[1].Action != 0;
            _wingLayer.Present(hasStrike || _system.particleCount > 0);
            bool active = hasStrike || state.FirstMark > 0 || state.SecondMark > 0;
            if (active || _visible)
            {
                SetVerticesDirty();
            }
            _visible = active;
        }

        /// <summary>擂台停用时清掉双席火花、法术和碎羽，避免短暂隐藏后仍有上一局的冲击残留。</summary>
        internal void ClearEffects()
        {
            _impactAge[0] = _impactAge[1] = -1;
            _flockTime[0] = _flockTime[1] = -1;
            _castTime[0] = _castTime[1] = 0;
            _flockStart[0] = _flockStart[1] = -1;
#if UNITY_EDITOR
            SnapFrameForCapture = MarkEchoFrameForCapture = FlockEchoFrameForCapture = SpellHitFrameForCapture = 0;
            _snapActionStart = -1;
#endif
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

        /// <summary>以原生动作编号选择程序画布。旧三段腿法仍按已烘焙原画出网格。</summary>
        internal static bool UsesProgrammedStrike(int action)
        {
            return action is 2 or 3 or 4 or 7 or 8;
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

        /// <summary>将 480 像素原稿的攻击锚点换算为相对于目标中心的位置，正反两席按同一规则镜像。</summary>
        internal static Vector2 TouchPoint(int action, int facing, Vector2 target)
        {
            Vector2 offset = action switch
            {
                1 => new Vector2(-41, -170),
                5 => new Vector2(-51, 35),
                6 => new Vector2(10, 89),
                2 => new Vector2(-27, 27),
                4 => new Vector2(-22, 20),
                7 => new Vector2(-47, -179),
                8 => new Vector2(-38, 38),
                _ => new Vector2(-22, 2)
            };
            return target + new Vector2(offset.x * facing, offset.y);
        }

        /// <summary>只登记权威确认的程序命中。空挥和提前取消不会生成沉踢亮点、挑羽白芯或原有法术回响。</summary>
        internal Vector2 Impact(int seat, int action, int facing, Vector2 target, bool detonated)
        {
            Vector2 point = TouchPoint(action, facing, target);
            if (UsesProgrammedStrike(action))
            {
                _bursts[seat] = new Burst
                {
                    Center = point, Action = action, Facing = facing, Broken = detonated, Started = DuelActionTiming.ImpactNow
                };
                _impactAge[seat] = -1;
                // 新派生都有短小的定向轨迹，使用图集上的少量碎屑，避免额外的随机散片遮住动作。
                if (action != 7 && action != 8)
                {
                    Scatter(point, facing, detonated || action == 3 ? 17 : 9, true);
                }
            }
            return point;
        }

        /// <summary>前景在角色、起手弧光与后景之后提交。印记放在最上层，避免直达掠羽时被余波盖住。</summary>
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
            DrawSeat(mesh, 0, _state.FirstAction, _state.FirstFacing, true);
            DrawSeat(mesh, 1, _state.SecondAction, _state.SecondFacing, true);
            DrawSeal(mesh, 0, _state.FirstMark);
            DrawSeal(mesh, 1, _state.SecondMark);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            HasGeometry = mesh.currentVertCount > 0;
#endif
        }

        /// <summary>背后的翼扇、月轮、尾迹、印记和碎屑随同一时钟采样，所有装饰都放在角色后面。</summary>
        internal void DrawWings(VertexHelper mesh)
        {
            DrawSeat(mesh, 0, _state.FirstAction, _state.FirstFacing, false);
            DrawSeat(mesh, 1, _state.SecondAction, _state.SecondFacing, false);
            // 主击停留时只保留原稿的羽屑，额外的模拟羽片从余波开始参与绘制。
            if ((_bursts[0].Action != 0 && _bursts[0].Age < .097f) ||
                (_bursts[1].Action != 0 && _bursts[1].Age < .097f))
            {
                return;
            }
            int count = _system.GetParticles(_shards);
            for (int i = 0; i < count; i++)
            {
                ref ParticleSystem.Particle shard = ref _shards[i];
                float life = shard.remainingLifetime / shard.startLifetime;
                // 原稿首帧由矢量层还原，稍后才从同一位置散出额外浮羽，以免挡住白芯或破印。
                float opacity = .72f * life * Mathf.Clamp01((1 - life) * 5 - .8f);
                var fleck = new CanvasPose(mesh, shard.position, 1);
                fleck.Draw(i % 5 == 0 ? Ember : Plume, opacity, scale: shard.startSize / 127, angle: -shard.rotation);
            }
        }

        /// <summary>根据当前可见角色位置选取法术落点。空挥使用最大行程，命中后由保存下来的真实爆点接管。</summary>
        private Vector2 SpellEnd(int action, int seat, int facing)
        {
            Vector2 origin = _centers[seat];
            Vector2 delta = _centers[1 - seat] - origin;
            float reach = DuelConfig.ActionRange(true, action) * PvpDuelView.ArenaScale;
            bool aligned = delta.x * facing >= 0 && delta.x * facing <= reach && Mathf.Abs(delta.y) <= 67;
            return aligned ? TouchPoint(action, facing, _centers[1 - seat]) : origin + new Vector2(reach * facing, 26);
        }

        /// <summary>当前动作尚未交接给本招命中图层时绘制起手，上一招的已确认余光可继续收尾。</summary>
        private void DrawSeat(VertexHelper mesh, int seat, int action, int facing, bool foreground)
        {
            ref Burst hit = ref _bursts[seat];
            if (hit.Action != 0)
            {
                var atHit = new CanvasPose(mesh, hit.Center, hit.Facing);
                DrawHit(atHit, seat, ref hit, foreground);
            }
            if (!UsesProgrammedStrike(action) || hit.Action == action)
            {
                return;
            }

            float seconds = _castTime[seat];
            float contact = DuelConfig.ActionHitFrame(action) * DuelActionTiming.Step;
            float tail = action is 7 or 8 ? .075f : .11f;
            float fade = Mathf.Clamp01(1 - (seconds - contact) / tail);
            if (fade <= 0)
            {
                return;
            }
            Vector2 origin = _centers[seat];
            float travel = Mathf.InverseLerp(DuelActionTiming.ReleaseSeconds(action), contact, seconds);
            float charge = Mathf.SmoothStep(0, 1, seconds / DuelActionTiming.ReleaseSeconds(action));
            if (action is 7 or 8)
            {
                // 起手轨迹锚定出招者。接触图等权威事件，空挥时沿自己的动作范围收掉。
                var caster = new CanvasPose(mesh, origin, facing);
                DrawBranchCast(caster, action, foreground, charge * fade, travel);
                return;
            }
            Vector2 end = SpellEnd(action, seat, facing);
            var pose = new CanvasPose(mesh, end, facing);
            if (action == 3)
            {
                DrawSummon(mesh, seat, facing, pose, seconds, travel, fade, foreground);
            }
            else
            {
                // 在手与目标之间推进笔锋。预判期间只有轨迹，命中后的星芒与切口另由 DrawHit 提交。
                float distance = Mathf.Max(115, (end.x - origin.x) * facing);
                float width = distance / (action == 2 ? 445f : 298f);
                float dx = -distance * (1 - travel);
                float y = (end.y - origin.y) * (1 - travel);
                if (action == 2)
                {
                    DrawRaven(pose, foreground, charge * fade, dx, y - 64 * (1 - travel), width, travel);
                }
                else
                {
                    DrawTalon(pose, foreground, false, charge * fade, dx, y, width * (.22f * charge + .78f * travel), 15 * (1 - travel));
                }
            }
        }

        /// <summary>眼印在最上层按真实剩余逻辑帧显示，竖瞳按原图呈现，外圈独立倒计时。</summary>
        private void DrawSeal(VertexHelper mesh, int seat, int remaining)
        {
            if (remaining <= 0 || _state.Result != 0)
            {
                return;
            }
            var pose = new CanvasPose(mesh, _centers[seat], 1);
            pose.Draw(Eye, 1, 8, -199, countdown: remaining / (float)DuelConfig.RavenMarkFrames);
        }

        /// <summary>飞鸦在破风前沿扇翼。靠近接触时停在设计稿相对坐标 (-161,-33)，细尾和亮芯沿着手指到目标的轴线铺开。</summary>
        private static void DrawRaven(in CanvasPose pose, bool foreground, float alpha, float x, float y, float width, float flight)
        {
            if (!foreground)
            {
                pose.Draw(RavenWind, alpha, x, y, stretch: width * flight);
                pose.Draw(RavenMotes, alpha * flight, x, y, stretch: width);
                return;
            }
            float lift = Mathf.Sin(flight * Mathf.PI);
            pose.Draw(Bird, alpha, x - 161 * width * flight, y - 33 - 58 * lift, .49f + .55f * flight,
                18 - 38 * lift, 1 + .12f * lift);
            pose.Draw(RavenTail, alpha * flight, x, y, stretch: width * flight);
        }

        /// <summary>青刃和紫刃使用各自的原稿笔触。主轨迹在身后，白色锋面独立从掌心前方扫过。</summary>
        private static void DrawTalon(in CanvasPose pose, bool foreground, bool broken, float alpha, float x, float y, float width, float angle)
        {
            if (foreground)
            {
                pose.Draw(broken ? VioletEdge : JadeEdge, alpha, x, y, angle: angle, stretch: width);
            }
            else
            {
                pose.Draw(broken ? VioletMist : JadeMist, alpha, x, y, stretch: width);
                pose.Draw(broken ? VioletSweep : JadeSweep, alpha, x, y, angle: angle, stretch: width);
            }
        }

        /// <summary>绘制两招各自的出手路径。背层为主轨迹，前层只留短轮廓，确认接触图另行绘制。</summary>
        private static void DrawBranchCast(in CanvasPose pose, int action, bool foreground, float alpha, float travel)
        {
            float progress = Mathf.SmoothStep(0, 1, travel);
            if (action == 7)
            {
                if (!foreground)
                {
                    var toe = new Vector2(126 + 49 * progress, -174 - 8 * progress);
                    pose.DrawHeelArc(toe, 146, 41, 7.5f, alpha * .95f, .16f + .84f * progress);
                }
                return;
            }

            // 青羽从肩线斜向上挑。笔锋较掠羽短，抬升和旋转来自本招的逻辑年龄。
            float x = 150 + 85 * progress;
            float y = 25 - 103 * progress;
            float angle = -12 - 35 * progress;
            if (foreground)
            {
                pose.Draw(JadeEdge, alpha * .8f, x, y - 7, .51f, angle, .48f + .27f * progress);
            }
            else
            {
                pose.Draw(JadeSweep, alpha, x, y, .58f, angle, .55f + .28f * progress);
                if (GameDisplaySettings.Budget.EffectBudget(0, 0, 1) > 0)
                {
                    pose.Draw(RavenMotes, alpha * .44f * progress, x + 9, y - 17, .46f, angle + 32);
                }
            }
        }

        /// <summary>确认接触后，沉踢只亮脚踝，挑羽白芯向上收束。低亮度档仍保留接触位置。</summary>
        private static float DrawBranchHit(in CanvasPose pose, int action, bool foreground, float age, float light)
        {
            float progress = Mathf.Clamp01(age / (action == 7 ? .17f : .205f));
            float alpha = 1 - Mathf.SmoothStep(0, 1, progress);
            float core = light * (1 - Mathf.InverseLerp(.034f, .115f, age));
            if (action == 7)
            {
                if (foreground)
                {
                    pose.Draw(HeelSpark, core, 16 * progress, 5 * progress, .80f + .26f * progress, 22);
                    pose.Draw(Ember, alpha * .70f, 29 + 36 * progress, 16 + 19 * progress, .45f, 20 + 26 * progress);
                }
                else
                {
                    pose.DrawHeelArc(new Vector2(19 * progress, -5 - 13 * progress), 142, 32, 6.5f, alpha * .92f, 1);
                }
            }
            else if (foreground)
            {
                pose.Draw(JadeEdge, alpha * .86f, 50 + 65 * progress, -10 - 72 * progress, .49f, -43, .60f);
                pose.Draw(JadeStar, core, 15 * progress, -38 * progress, .56f + .19f * progress, -27, .85f);
            }
            else
            {
                pose.Draw(JadeSweep, alpha, 58 + 58 * progress, -60 * progress, .54f, -36, .6f);
                if (GameDisplaySettings.Budget.EffectBudget(0, 1, 1) > 0)
                {
                    pose.Draw(JadeSparks, alpha * .78f, 14 * progress, -96 * progress, .58f, -42);
                }
            }
            return core;
        }

        /// <summary>以肩为轴扇开双翼。300 毫秒保留对称轮廓，响指后 50 毫秒内将月轮和羽翼转到落击位置。</summary>
        private void DrawSummon(VertexHelper mesh, int seat, int facing, in CanvasPose pose, float seconds, float travel, float fade, bool foreground)
        {
            Vector2 origin = _centers[seat];
            var caster = new CanvasPose(mesh, origin, facing);
            float swoop = Mathf.SmoothStep(0, 1, travel);
            if (foreground)
            {
                if (seconds >= DuelActionTiming.SnapSeconds && travel < 1 && GameDisplaySettings.Budget.Enabled(RevVisualMute.Flash))
                {
                    // 指尖锚点来自落指第十三张原画。出指时亮芯随手弹开，落令时让位给目标处的白芯。
                    caster.Draw(Snap, 1 - swoop, -23, 20, 1 + .23f * swoop);
#if UNITY_EDITOR
                    if (seat == 0 && _snapActionStart != _state.Frame - _state.FirstAge)
                    {
                        SnapFrameForCapture = Time.frameCount;
                        _snapActionStart = _state.Frame - _state.FirstAge;
                    }
#endif
                }
                return;
            }

            float open = Mathf.SmoothStep(0, 1, seconds / .220f);
            float alpha = open * fade;
            float distance = (SpellEnd(3, seat, facing).x - origin.x) * facing;
            float moon = Mathf.Lerp(.71f, .86f, swoop);
            caster.Draw(Eclipse, alpha, (distance - 151) * swoop, -95 - 62 * swoop, moon * open, 34 * (1 - open));
            caster.Draw(Dais, alpha * (1 - swoop), stretch: open);
            caster.Draw(WingDust, alpha * (1 - swoop), stretch: open);
            for (int side = -1; side <= 1; side += 2)
            {
                bool left = side < 0;
                float height = Mathf.Lerp(.89f, left ? .78f : .68f, swoop);
                float span = Mathf.Lerp(1, height, swoop) * open;
                float tilt = (left ? -7 : -12) * swoop + side * 58 * (1 - open);
                caster.Draw(Wing, alpha, (distance - (left ? 389 : 392)) * swoop, -47, height, tilt, -side * span / height);
            }
            if (swoop > 0)
            {
                DrawDive(pose, alpha * swoop, swoop, 0);
            }
        }

        /// <summary>以原稿七只鸦的间距、扇角和三档大小构图。领鸦独立俯冲，侧翼按预算向两侧对称裁减。</summary>
        private static void DrawDive(in CanvasPose pose, float alpha, float approach, float fall)
        {
            float rise = -211 * (1 - approach);
            pose.Draw(Rain, alpha, 0, rise + 92 * fall, 1 - .2f * fall);
            int radius = GameDisplaySettings.Budget.EffectBudget(1, 2, 3);
            for (int k = 3 - radius; k <= 3 + radius; k++)
            {
                float dx = -226 + k * 67;
                float dy = -312 + Mathf.Abs(3 - k) * 57;
                float position = 1 - fall * (.62f + .045f * k);
                float angle = 65 + 12 * k + rise * .09f + fall * (3 - k) * 4;
                pose.Draw(Bird, alpha, dx * position, dy * position + rise, .46f + .21f * (k % 3), angle);
            }
            pose.Draw(Plunge, alpha, 0, rise * .9f + fall * 67, 1 - fall * .12f);
            pose.Draw(Bird, alpha, -35 + fall * 29, -187 + rise + 145 * fall, 1.39f, 98 + 9 * fall);
            pose.Draw(FlockMotes, alpha, 0, rise + 92 * fall, 1 + .16f * fall);
        }

        /// <summary>月蚀和双翼保持在命中构图，经过落地回响后分层收翼、转盘、散鸦。</summary>
        private static void DrawEclipse(in CanvasPose pose, float age)
        {
            float sinceEcho = age - DuelActionTiming.FlockEcho;
            float phase = Mathf.Clamp01(sinceEcho / .245f);
            float alpha = 1 - Mathf.SmoothStep(0, 1, phase);
            float shrink = 1 - phase * .38f;
            pose.Draw(Eclipse, alpha, -151, -157 - 18 * phase, .86f * shrink, -32 * phase);
            pose.Draw(Wing, alpha, -389, -47, .78f * shrink, -7 - phase * 42);
            pose.Draw(Wing, alpha, -392, -47, .68f * shrink, -12 + phase * 42, -1);
            // 鸦群先于月轮离场，回腕时角色轮廓已经清楚。
            if (sinceEcho < .174f)
            {
                float fall = Mathf.SmoothStep(0, 1, sinceEcho / .174f);
                DrawDive(pose, 1 - fall, 1, fall);
            }
        }

        /// <summary>两半印在原稿位置先显形，第二声瞬态沿刀口弹开。紫晶按同样的锚点外抛，随后受重力下坠。</summary>
        private static void DrawFracture(in CanvasPose pose, float age, float alpha)
        {
            float phase = Mathf.InverseLerp(DuelActionTiming.MarkEcho, .32f, age);
            float split = age < DuelActionTiming.MarkEcho ? 0 : .08f + .92f * phase * (2 - phase);
            pose.Draw(Shards, alpha, 0, 114 * phase * phase, 1 + split * .54f, 13 * phase);
            pose.Draw(EyeLight, alpha, 36, -28, 1.32f);
            for (int side = -1; side <= 1; side += 2)
            {
                // 原稿半印的局部位移 (28, -12) 经 1.32 倍缩放、顺时针 -18 度旋转后的投影。
                float x = 36 + side * (30.256f + 96 * split);
                float y = -28 - side * (26.486f + 51 * split);
                pose.Draw(BrokenEye, alpha, x, y, 1.32f, -18 + side * (15 + split * 36), side);
            }
        }

        /// <summary>绘制已确认接触的亮芯，并记录实际进入前景网格的动作。破印与鸦宴仍有各自的回响。</summary>
        private void DrawHit(in CanvasPose pose, int seat, ref Burst hit, bool foreground)
        {
            float age = hit.Age;
            bool flash = GameDisplaySettings.Budget.Enabled(RevVisualMute.Flash);
            float light = flash ? 1 : .34f;
            float core;
            float alpha = 0;
            if (hit.Action is 7 or 8)
            {
                core = DrawBranchHit(pose, hit.Action, foreground, age, light);
            }
            else
            {
                core = DrawSpellHit(pose, hit, foreground, age, light, out alpha);
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (foreground && core > 0)
            {
                // 原六种接触的位不移动。新派生占第六、第七位，供旧六连与新招各自验收。
                int bit = hit.Action is 7 or 8 ? hit.Action - 1 : hit.Broken ? 5 : hit.Action == 3 ? 4 : 3;
                ContactMask |= 1 << bit;
            }
            ImpactStages |= 1 << Mathf.Min(4, (int)(age / .05f));
#endif
#if UNITY_EDITOR
            if (seat == 0 && foreground && !hit.HitPainted && core > 0)
            {
                hit.HitPainted = true;
                SpellHitFrameForCapture = Time.frameCount;
            }
            if (seat == 0 && !hit.EchoPainted)
            {
                if (!foreground && hit.Broken && age >= DuelActionTiming.MarkEcho && alpha > 0)
                {
                    hit.EchoPainted = true;
                    MarkEchoFrameForCapture = Time.frameCount;
                }
                else if (foreground && hit.Action == 3 && age >= DuelActionTiming.FlockEcho)
                {
                    hit.EchoPainted = true;
                    FlockEchoFrameForCapture = Time.frameCount;
                }
            }
#endif
        }

        /// <summary>原有三种术式保留首拍亮芯和回响顺序，返回实际埋入前景的亮芯强度供诊断使用。</summary>
        private static float DrawSpellHit(in CanvasPose pose, in Burst hit, bool foreground, float age, float light, out float alpha)
        {
            float t = Mathf.InverseLerp(.052f, hit.Broken ? .31f : .235f, age);
            alpha = 1 - Mathf.SmoothStep(0, 1, t);
            float flight = 1 - (1 - t) * (1 - t);
            float core = light * (1 - Mathf.InverseLerp(.052f, .171f, age));
            if (hit.Action == 2)
            {
                DrawRaven(pose, foreground, alpha, 52 * flight, 27 * flight, 1 - .15f * flight, 1);
                if (foreground)
                {
                    pose.Draw(RavenHit, core, scale: 1 + flight * .3f);
                }
            }
            else if (hit.Action == 4)
            {
                DrawTalon(pose, foreground, hit.Broken, alpha, 88 * flight, -31 * flight, 1 + flight * .16f, -4 * flight);
                if (foreground)
                {
                    pose.Draw(hit.Broken ? VioletSparks : JadeSparks, alpha, scale: 1 + .5f * flight);
                    pose.Draw(hit.Broken ? VioletStar : JadeStar, core, scale: 1 + .28f * flight);
                }
                else if (hit.Broken)
                {
                    DrawFracture(pose, age, alpha);
                }
            }
            else if (foreground)
            {
                float echo = Mathf.Clamp01((age - DuelActionTiming.FlockEcho) / DuelActionTiming.FlockRingSeconds);
                float swell = age < DuelActionTiming.FlockEcho ? 0 : .13f + .87f * echo * (2 - echo);
                float ring = 1 - Mathf.SmoothStep(0, 1, echo);
                // 主击的金轮保持原图尺寸，到达声轨第二拍时再向两边扩张并推出羽片。
                pose.Draw(Wave, ring, stretch: 1 + .53f * swell);
                pose.Draw(WaveMotes, ring, 0, -73 * swell, 1 + .19f * swell);
                float shine = light * (1 - Mathf.SmoothStep(0, 1, (age - DuelActionTiming.FlockEcho) / .125f));
                pose.Draw(FlockHit, shine, scale: 1 + .52f * swell);
            }
            else
            {
                DrawEclipse(pose, age);
            }
            return core;
        }
    }
}
