// ============================================================
// BossSkill —— Boss 技能特效的共享 Shader（25种表现模式，单 Pass，兼容 SpriteRenderer 与图集）。
//
// 【为什么这些效果共用一个 Shader】
// Boss 每个技能的特效由若干“片”（SpriteRenderer）拼成：预警圈、冲击波、激光、火球……
// 用一个 Shader + 每片自己的 _Mode 参数，所有片共享同一个材质与同一份图集贴图，
// 不需要为每种技能克隆材质，也不会因为切换 Shader 造成大量 SetPass。
// _Mode 是“整片统一”的参数，GPU每片只走一个分支；真实成本仍需测量，不能把单Pass当作无额外GPU开销。
//
// 【模式一览】（C# 侧见 BossSkillFxView.FxMode，数值必须一致）
//   0 预警区域  ：半透明填充 + 流动警示斜纹 + 发亮描边；_Progress 0→1 表示“快要命中了”，越接近 1 闪得越急
//   1 冲击波    ：从中心向外扩散的圆环，扩散越远越细越淡
//   2 激光      ：横向光束，白色内芯 + 彩色外辉 + 沿光束流动的能量噪声
//   3 爆炸火球  ：噪声扰动的火球，白芯→主色→暗红边，随进度膨胀并燃尽
//   4 贴图发光  ：直接显示贴图（子弹、刀光、炸弹、准星、焦痕），带轻微闪烁
//   5 传送门    ：多臂旋涡，_Progress 控制开合（0 闭合 → 0.5 全开 → 1 闭合）
//   6 汲取漩涡  ：向内收缩的螺旋条纹，表现“生命被吸走”
//   7 彩色激光  ：保留主色光芯，避免红/黄激光在浅色棋盘上被白芯冲淡
//   8 暗红魔法球：实心球壳、能量裂纹与流动符文光环，圆图只提供网格
//
// 【坐标】Sprite 用 _FxUV 换算图集矩形。批量格面直接送局部 UV，顶点色 RG 存格距和相位。
// 【混合】预乘透明度（与项目其他 Sprite Shader 一致）；_Additive=1 时 alpha 输出 0，表现为纯叠加发光。
// ============================================================
Shader "RevGame/Combat/BossSkill"
{
    Properties
    {
        [PerRendererData] _MainTex ("特效贴图（图集页）", 2D) = "white" {}
        _Color ("整体颜色", Color) = (1,1,1,1)
        [PerRendererData] _Mode ("效果模式 0~25", Float) = 4
        _Intensity ("能量亮度（不依赖Bloom）", Range(0.5,3)) = 1.65
        _Contrast ("暗色轮廓强度（浅色棋盘可读性）", Range(0,1)) = 0.8
        _OutlineWidth ("法纹与冲击环粗度", Range(0.05,0.24)) = 0.13
        [PerRendererData] _Progress ("效果进度 0~1", Range(0,1)) = 0
        [PerRendererData] _Tint ("主色", Color) = (1,0.35,0.25,1)
        [PerRendererData] _Shape ("预警形状 0圆 1方", Float) = 0
        [PerRendererData] _Additive ("叠加程度 0正常 1纯发光", Range(0,1)) = 0.6
        [PerRendererData] _FxUV ("当前Sprite在图集中的UV矩形", Vector) = (0,0,1,1)
        [PerRendererData] _SkillPattern ("招式轮廓、密度、推进、带阶段的宽度", Vector) = (0,0,0,0)
        [PerRendererData] _BoardTiles ("棋盘格面网格", Float) = 0
        _BoardImpactStrength ("棋盘与章元素的冲击强度", Range(0,1.25)) = 1
        [MaterialToggle] PixelSnap ("Pixel snap", Float) = 0
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _Flip ("Flip", Vector) = (1,1,1,1)
        [PerRendererData] _AlphaTex ("External Alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha ("Enable External Alpha", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Cull Off
        Lighting Off
        ZWrite Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex SpriteVert
            #pragma fragment FragBossSkill
            #pragma multi_compile_instancing
            #pragma multi_compile _ PIXELSNAP_ON
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"

            // Android交叉编译先经DX字节码；half/fixed的条件结果被优化进整数比较时，
            // Unity 2022.3可能生成非法min-precision指令（X8000，GLES3/Vulkan）。
            // 本Shader分支、噪声与颜色计算统一float，显式避免混合精度；不能只凭PC编译判定移动端可用。
            float _Mode;
            float _Progress;
            float4 _Tint;
            float _Shape;
            float _Additive;
            float _Intensity, _Contrast, _OutlineWidth;
            float4 _FxUV;
            // 由一次技能租约写入：轮廓、密度、推进速度、宽度。
            float4 _SkillPattern;
            // 仅批量格面进入无采样分支。强度由正式材质为格面和章元素共用。
            float _BoardTiles, _BoardImpactStrength;

            // ---------------- 噪声工具（不依赖额外贴图，不增加采样） ----------------
            float Hash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash(i);
                float b = Hash(i + float2(1, 0));
                float c = Hash(i + float2(0, 1));
                float d = Hash(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            // 两层叠加的分形噪声：低频决定大形状，高频补细节。只叠两层，手机上足够便宜。
            float Fbm(float2 p)
            {
                return Noise(p) * 0.65 + Noise(p * 2.7 + 13.1) * 0.35;
            }

            // 软轮廓与周期折线是所有轮廓共用的便宜构件。
            half SoftBand(float distance, float width)
            {
                return saturate(1.0 - abs(distance) / width);
            }

            half TriangleRamp(float value)
            {
                return 1.0 - abs(frac(value) * 2.0 - 1.0);
            }

            // 一格中的轮廓始终在规则边界内。顶点红通道是距落点的归一化格距，绿通道给同一格固定相位。
            // 危险预警全程有稳定暗底和亮角；命中仅让亮边逐格传播，低亮余韵让出棋子轮廓。
            float4 BoardTile(float2 p, float2 phase, float t)
            {
                float2 q = abs(p);
                float extent = max(q.x, q.y);
                float edge = SoftBand(extent - .84, .106);
                float corners = smoothstep(.46, .75, min(q.x, q.y));
                float mask = 1 - smoothstep(.9, .99, extent);
                float3 ink = _Tint.rgb * float3(.10, .085, .14);
                float3 bright = lerp(_Tint.rgb, float3(.88, .96, 1.0), .48);
                [branch] if (_Mode < .5)
                {
                    float scan = SoftBand(p.y - lerp(-.88, .88, saturate(t * 1.24 - phase.x * .24)), .19) * mask;
                    float stripes = TriangleRamp((p.x + p.y) * 1.65 + phase.y);
                    float outline = edge * (.27 + corners * .73);
                    float3 color = lerp(ink, bright, saturate(outline * .84 + scan * .37 + stripes * .052));
                    float opacity = mask * (.24 + .13 * scan) + outline * (.53 + t * .24);
                    return float4(color, saturate(opacity));
                }

                float local = saturate(t - phase.x * .18);
                float flash = smoothstep(0, .06, local) * (1 - smoothstep(.17, .48, local));
                float tail = smoothstep(0, .14, local) * (1 - smoothstep(.6, 1, t));
                float front = SoftBand(q.x + q.y * .56 - lerp(.1, 1.22, saturate(local * 2.65)), .16);
                float embers = SoftBand(q.x + q.y * .44 - (.37 + phase.y * .21), .091);
                float heat = saturate((front * .72 + edge * (.23 + .58 * corners)) * flash * _BoardImpactStrength);
                float3 color = lerp(ink + _Tint.rgb * tail * .19, bright * 1.43, heat);
                return float4(color, saturate(heat * .86 + (edge * .23 + embers * .19 + mask * .055) * tail));
            }

            // 中心爆发只占原主形态的一片。每章使用自己的几何纹样，内部叠色，避免再画一张重叠的大冲击波。
            // p 为主形态的 -1～1 局部坐标，r 为长度，travel 把命中前半段的进度归一化。
            float ChapterCrest(float2 p, float r, float travel)
            {
                float2 q = abs(p);
                [branch] if (_Mode < 10.5)
                {
                    // 星辉从剑锋裂成十字光刺，斜向星屑跟着扩散。
                    float shards = SoftBand(min(q.x + q.y * .12, q.y + q.x * .12), .1);
                    float diagonal = SoftBand(abs(p.x + p.y) - .16 - travel * .46, .071);
                    return max(shards * SoftBand(r - (.2 + travel * .62), .31), diagonal * .64 * (1 - r));
                }
                [branch] if (_Mode < 11.5)
                {
                    // 日冕是一道暖色弧边，方位与间隔给火羽留出明暗交替。
                    float rays = TriangleRamp(p.x * 4.5 + q.y * .92);
                    return SoftBand(r - (.26 + travel * .58), .24) * (.38 + rays * .62);
                }
                [branch] if (_Mode < 12.5)
                {
                    // 水锋从近端卷过，折线给单一波面两道不同速度的浪脊。
                    float crest = p.y + q.x * q.x * .37 + TriangleRamp(p.x * 4.5) * .10;
                    float head = lerp(-.56, .76, travel);
                    return max(SoftBand(crest - head, .15), SoftBand(crest - head + .22, .075) * .58);
                }
                [branch] if (_Mode < 13.5)
                {
                    // 两侧的毒牙向中心闭合，每排尖齿带一圈被挤开的荧光泥。
                    float fang = q.y + TriangleRamp((p.x + .63) * 4.2) * .3;
                    float edge = SoftBand(fang - lerp(.81, .27, travel), .15);
                    return edge * (1 - smoothstep(.65, 1, q.x));
                }
                [branch] if (_Mode < 14.5)
                {
                    // 冰层沿折裂的中轴打开，斜面锋一强一弱，读起来像破冰而不是水纹。
                    float fracture = min(abs(p.x + p.y * .55), abs(p.x - p.y * .55));
                    float shard = SoftBand(fracture - TriangleRamp(p.y * 3.2) * .14, .093);
                    return shard * SoftBand(r - (.17 + travel * .62), .33);
                }

                // 圣堂裁决先亮水平和垂直轴，菱形刻度随后显露。
                float cross = SoftBand(min(q.x, q.y), .115) * (1 - smoothstep(.38 + travel * .25, .98, r));
                float seal = SoftBand(q.x + q.y - (.38 + travel * .62), .083);
                return max(cross, seal * (.32 + TriangleRamp((p.x - p.y) * 4.0) * .68));
            }

            // 每像素只计算当前招式的轮廓。不读贴图、没有多层噪声和极角。
            half SkillContour(float2 p, float t)
            {
                float2 q = abs(p);
                float extent = max(q.x, q.y);
                [branch] if (extent >= 1.0)
                {
                    return 0;
                }
                float motif = _SkillPattern.x;
                float detail = max(1.0, _SkillPattern.y);
                float travel = (t - .45) * _SkillPattern.z;
                float character = abs(_SkillPattern.w);
                float width = .032 + character * .139;
                float edgeFade = saturate((1.0 - extent) * 7.0);
                float radius = length(p);
                half contour;
                [branch] if (motif < 1.5)
                {
                    // 单边刀弧，外张的斩弧和向里卷的水弧使用同一条径向距离。
                    contour = SoftBand(radius - .58 - travel * .76, width) * saturate((p.x + .28) * 2.5);
                    contour += SoftBand(radius - .38 - travel * .62, width * .5) * saturate((p.y + .2) * detail);
                }
                else if (motif < 2.5)
                {
                    // 窄轨或多道枪，沿横向扫过。尾端只延伸到本片范围。
                    float axis = p.x - travel * .48;
                    half stripe = detail < 1.5 ? SoftBand(p.y, width)
                        : SoftBand(TriangleRamp((p.y + .5) * detail * .53), width * 1.22);
                    contour = stripe * saturate((.94 - abs(axis)) * 2.4) * (.3 + .7 * saturate(axis * 1.8 + .65));
                }
                else if (motif < 3.5)
                {
                    // 错位坠落的棱片，上尖下宽。不同密度有不同的碎星、冰雹、疫种读法。
                    float position = (p.x + .55) * detail * .66;
                    float shard = abs(frac(position) - .5);
                    float fall = p.y + travel + frac(floor(position) * .37) * .62 - .28;
                    contour = saturate((.42 - abs(fall)) * 3.8) * saturate((width * 1.8 - shard * (.65 + abs(fall) * 1.7)) * 8.0);
                }
                else if (motif < 4.5)
                {
                    // 单环、泡沫和碎裂熔岩环按密度分段推进。
                    contour = SoftBand(TriangleRamp(radius * detail * .72 - travel), width * 2.3)
                        * saturate((.99 - radius) * 6.0) * (.55 + .45 * TriangleRamp((p.x - p.y) * detail * 1.2));
                }
                else if (motif < 5.5)
                {
                    // 捕获型的暗核沿外圈向里收束，弱化中央以露出棋子。
                    float horizon = .44 + travel * .48;
                    float bend = .11 * p.x * p.y * detail;
                    contour = SoftBand(radius - horizon + bend, width) * (.5 + .5 * saturate(p.x * 4.0 + .45));
                    contour += .52 * SoftBand(radius - horizon - .21, width * .58);
                }
                else if (motif < 6.5)
                {
                    // 烙印先亮周边，再亮内部正交刻度；不同宽度保留外形大小区别。
                    float octagon = extent + min(q.x, q.y) * .43;
                    contour = SoftBand(octagon - .66 - travel * .2, width);
                    contour += SoftBand(octagon - .43, width * .6) * (.4 + .6 * TriangleRamp((p.x + p.y) * detail));
                }
                else if (motif < 7.5)
                {
                    // 十字技能的实体光核和沿四臂依次点亮的刻度。
                    float arm = min(q.x, q.y);
                    contour = SoftBand(arm, width * 1.16) * saturate((.92 - extent) * 7.0);
                    contour *= .48 + .52 * TriangleRamp(extent * detail * 1.2 - travel);
                }
                else if (motif < 8.5)
                {
                    // 以折线画雷或断层，再用细侧线表明断裂方向。
                    float twist = (TriangleRamp(p.x * detail + travel) - .5) * (.24 + character * .3);
                    contour = SoftBand(p.y - twist, width) * saturate((.93 - q.x) * 3.5);
                    contour += .44 * SoftBand(p.y + twist + .18, width * .55);
                }
                else if (motif < 9.5)
                {
                    // 真实方向由世界几何给出，图形里的数道水浪或雪崩波峰沿纵轴推进。
                    float crest = p.y + q.x * q.x * (.14 + character * .36) - travel;
                    contour = SoftBand(TriangleRamp(crest * detail * .55), width * 2.0) * saturate((.94 - q.x) * 3.7);
                }
                else if (motif < 10.5)
                {
                    // 潮牢和冰笼有从两侧靠拢的栅栏，中间仍可见危险格。
                    float frame = .68 + travel * .33;
                    contour = SoftBand(extent - frame, width);
                    contour += SoftBand(TriangleRamp(p.x * detail), width * 1.6)
                        * saturate((frame - q.y) * 6.0) * .7;
                }
                else if (motif < 11.5)
                {
                    // 火羽或裁决扇面从一端张开。密度与张角分别可控。
                    float open = saturate((p.y - travel * .55) * .63 + .55);
                    half fan = SoftBand(TriangleRamp(p.x * detail / (.48 + open)), width * 1.56);
                    contour = fan * saturate((open - q.x) * 3.1) * saturate((.91 - p.y) * 4.5) * open;
                }
                else if (motif < 12.5)
                {
                    // 分瓣轮廓从火蕊或疫种往外开，瓣的转折直接从两个局部轴得到。
                    float petals = saturate(abs(p.x * p.y) * detail * 2.6);
                    contour = SoftBand(radius - .42 - travel * .64 - petals * .20, width);
                    contour += .62 * SoftBand(radius - .30 - travel * .4, width * .64);
                }
                else if (motif < 13.5)
                {
                    // 直枝、斜枝交替，星芒和冰晶用不同宽度与脉冲。
                    float diagonal = min(abs(p.x + p.y * .58), abs(p.x - p.y * .58));
                    float stem = detail < 2.5 ? min(q.x, q.y) : min(q.x, diagonal * .8);
                    contour = SoftBand(stem, width) * saturate((.86 - radius) * 2.5);
                    contour *= .32 + .68 * TriangleRamp(radius * detail - travel);
                }
                else if (motif < 14.5)
                {
                    // 推进的格线与外框，格子只在棋阵主形态里出现。
                    float2 bars = abs(frac(p * detail * .56 + travel) - .5);
                    contour = SoftBand(min(bars.x, bars.y), width) * saturate((.74 - extent) * 7.0);
                    contour += SoftBand(extent - .76, width * .75);
                }
                else
                {
                    // 成对尖齿从上下向中央压近。布在另一侧的锯齿保有可区分的方向。
                    float tooth = TriangleRamp((p.x + .5) * detail * .62);
                    contour = SoftBand(q.y - (.31 + travel * .37 + tooth * .29), width * 1.4)
                        * saturate((.89 - q.x) * 5.0);
                }
                return saturate(contour) * edgeFade;
            }

            // 格片只在当前格内给一个压缩的边缘冲击。全招的细节交给单独的主形态片。
            float4 SkillSignature(float2 p, float t)
            {
                // 命中用短促的白热内芯和较慢的冷却尾段。蓄力保留有色暗沿，不在出招之前闪白。
                float envelope = smoothstep(0, .045, t) * (1 - smoothstep(.61, 1, t));
                half impact = step(.001, _SkillPattern.w) * saturate(1.0 - abs(t - .095) * 8.6);
                [branch] if (_Shape > .5 && _Shape < 1.5)
                {
                    float2 q = abs(p);
                    float extent = max(q.x, q.y) + min(q.x, q.y) * .18;
                    half border = SoftBand(extent - lerp(.36, .91, t), .22);
                    half crest = border * border;
                    float3 rgb = _Tint.rgb * (.17 + crest * 1.24) + crest * impact * .49;
                    return float4(rgb, saturate(border * 1.24) * envelope * .74);
                }

                half contour = SkillContour(p, t);
                // 外圈偏暗，轮廓内沿由主题色逐级过渡到高亮能量芯；使用同一个距离结果完成合成。
                half crest = saturate((contour - .28) * 1.56);
                half energy = crest * crest;
                float3 theme = _Tint.rgb * (.12 + crest * 1.64);
                float3 inner = lerp(_Tint.rgb, float3(1.0, .96, .9), .55 + impact * .38);
                float4 effect = float4(theme + inner * energy * (.28 + impact * .81),
                    saturate(contour * (1.18 + impact * .31)) * envelope);
                // 明暗分界沿本招的运动方向穿过材质；只在主冲击轮廓内着色，格片保持原预算。
                float plane = dot(p, float2(.62 * sign(_SkillPattern.z), .78));
                half blade = saturate(1 - abs(plane - lerp(-.82, .86, t)) * (6 + _SkillPattern.y * .32));
                effect.rgb *= lerp(.68, 1.13, smoothstep(-.24, .32, plane));
                effect.rgb += inner * blade * crest * (.35 + impact * .57);
                // 蓄力延续招式原轮廓，只有实际命中的章元素才打出一道亮峰。
                [branch] if (_Mode >= 9.5 && _Mode < 15.5 && _SkillPattern.w > 0 && t < .48)
                {
                    float r = length(p);
                    float spark = ChapterCrest(p, r, saturate(t * 2.9));
                    float burst = smoothstep(0, .042, t) * (1 - smoothstep(.15, .48, t));
                    spark = saturate(spark * burst * (1 - smoothstep(.79, .99, r)) * _BoardImpactStrength);
                    effect.rgb = lerp(effect.rgb, lerp(_Tint.rgb * 1.32, float3(1.0, .97, .89) * 1.56, spark), spark);
                    effect.a = max(effect.a, spark * .92);
                }
                // 黑洞保留可遮住棋盘的小暗视界，危险格仍独立指示实际命中范围。
                [branch] if (_Shape > 1.5)
                {
                    float core = 1 - smoothstep(.21, .38, length(p));
                    effect.rgb = lerp(effect.rgb, float3(.008, .004, .025), core);
                    effect.a = max(effect.a, core * envelope);
                }
                return effect;
            }

            // ---------------- 0 预警区域 ----------------
            // 内部：低透明度填充 + 斜向流动警示纹；边缘：亮描边；进度越高，脉冲越快越亮。
            float4 Telegraph(float2 p, float t)
            {
                float dist = _Shape > 0.5 ? max(abs(p.x), abs(p.y)) : length(p);
                float inside = step(dist, 1.0);
                float edge = smoothstep(1.0 - _OutlineWidth * 1.5, 0.96, dist) * inside;
                // 从中心向外“充能”的填充：t=1 时铺满整个区域，玩家一眼看出还剩多久。
                float charge = step(dist, t) * inside;
                float stripes = step(0.5, frac((p.x + p.y) * 3.0 - _Time.y * 1.6));
                // 只在预警的内部画招式的简短印记，边沿和真实覆盖仍按原判定显示。
                [branch] if (_SkillPattern.x > 0.0 && max(abs(p.x), abs(p.y)) < .48)
                {
                    stripes = SkillContour(p * 2.12, t);
                }
                float pulse = 0.55 + 0.45 * TriangleRamp(t * lerp(2.0, 3.2, abs(_SkillPattern.z)));
                float alpha = inside * 0.3 + charge * 0.14 + stripes * inside * 0.1 + edge * (0.65 + 0.3 * pulse);
                // 深色铺底保持棋子仍可见，粗亮边负责远读；冰雪/金色/星空棋盘都有清晰轮廓。
                float3 rgb = lerp(_Tint.rgb * 0.16, _Tint.rgb * (1.2 + pulse * 0.45), saturate(edge + stripes * 0.26));
                rgb += charge * _Tint.rgb * 0.12;
                return float4(rgb, saturate(alpha));
            }

            // ---------------- 1 冲击波 ----------------
            float4 Shockwave(float2 p, float t)
            {
                float radius = lerp(0.1, 0.95, t);
                float width = lerp(_OutlineWidth * 2.3, _OutlineWidth * .8, t);
                float baseDist = length(p);
                // 两圈以外原输出严格透明。Noise属于[0,1]，扰动最多0.03，留足这个边界后才能跳过噪声/角度。
                // 全屏炸弹冲击波仍有原来的尺寸和两层圆环，只省掉大片透明区域的昂贵片元数学。
                [branch] if (abs(baseDist - radius) > width + .03001 && abs(baseDist - radius * .72) > width * .55 + .03001)
                {
                    return 0;
                }
                float dist = baseDist + (Noise(p * 6.0 + _Time.y * 3.0) - 0.5) * 0.06;
                float ring = saturate(1.0 - abs(dist - radius) / width);
                ring *= ring;
                float fade = 1.0 - t;
                float second = saturate(1.0 - abs(dist - radius * .72) / (width * .55)) * .65;
                float rays = pow(saturate(.5 + .5 * sin(atan2(p.y,p.x) * 16.0)), 10.0) * ring;
                float3 rgb = lerp(_Tint.rgb * .1, _Tint.rgb + float3(.7,.7,.7) * ring, saturate(ring + second));
                return float4(rgb * (1.0 + rays * .6), saturate((ring + second) * fade * 1.45));
            }

            // ---------------- 2 激光 ----------------
            // 局部坐标 x 沿光束方向（0 起点 → 1 终点），y 横穿光束。
            float4 Laser(float2 uv, float t, float sourceAlpha, float coreWhiten)
            {
                float across = abs(uv.y - 0.5) * 2.0;
                // 彩色光束用更饱满的光芯；外侧仍然柔和衰减，浅色格子上不会只剩一根淡线。
                float colored = step(coreWhiten, 0.5);
                float core = saturate(1.0 - across / lerp(0.25, 0.38, colored));
                float glow = saturate(1.0 - across);
                glow = glow * glow;
                float flow = Fbm(float2(uv.x * 8.0 - _Time.y * 9.0, uv.y * 3.0));
                // 开光与收光：进度两端变细变暗，中段最粗最亮。
                float envelope = sin(saturate(t) * 3.14159);
                float flicker = 0.85 + 0.15 * sin(_Time.y * 60.0);
                float energy = (core * 1.3 + glow * (0.45 + flow * 0.55)) * envelope * flicker;
                // 两端用原贴图的柔边收尾，光束不会切成生硬的长方形。
                float ends = smoothstep(0.0, 0.08, uv.x) * smoothstep(1.0, 0.92, uv.x);
                // 彩色模式只让光芯略微提亮；仍复用原来的柔边、流动与开收光，不增加贴图采样。
                float3 rgb = lerp(_Tint.rgb, float3(1, 1, 1), core * coreWhiten);
                // 彩色模式提高线身覆盖率并限制过曝；旧白芯模式保持原有亮度与透明度。
                float contour = smoothstep(.46,.72,across) * (1.0-smoothstep(.8,1.0,across));
                float3 light = lerp(rgb * energy, rgb * (1.0 + core * 0.35 + flow * .22), colored);
                light = lerp(light, _Tint.rgb*.065, contour * _Contrast);
                float coverage = max(sourceAlpha, lerp(0.35, 0.85, colored));
                return float4(light, saturate(max(energy,contour*.8*envelope) * ends * coverage));
            }

            // ---------------- 3 爆炸火球 ----------------
            float4 Explosion(float2 p, float t, float sourceAlpha)
            {
                float dist = length(p);
                // 两层噪声权重之和为1，最大半径不超过此上界；原公式在界外heat/alpha均为0。
                [branch] if (dist > lerp(0.25, 1.0, sqrt(t)) * 1.15001 || t >= 1.0)
                {
                    return 0;
                }
                // 噪声扰动边缘，火球不是完美的圆；随时间翻滚。
                float turbulence = Fbm(p * 3.5 + float2(0, -_Time.y * 2.5));
                float radius = lerp(0.25, 1.0, sqrt(t)) * (0.8 + turbulence * 0.35);
                float body = saturate(1.0 - dist / max(radius, 0.001));
                // 燃尽：后半段从内部开始出现“烧穿”的空洞。
                float burnout = smoothstep(t * 1.1 - 0.15, t * 1.1, turbulence * body);
                float heat = body * lerp(1.0, burnout, saturate(t * 1.6 - 0.4));
                float3 hot = float3(1.0, 0.96, 0.8);
                float3 rim = float3(0.35, 0.05, 0.02);
                float3 rgb = lerp(rim, lerp(_Tint.rgb, hot, smoothstep(0.55, 0.95, heat)), smoothstep(0.0, 0.45, heat));
                float alpha = smoothstep(0.02, 0.25, heat) * (1.0 - smoothstep(0.75, 1.0, t)) * max(sourceAlpha, 0.5);
                return float4(rgb * (0.8 + heat), alpha);
            }

            // ---------------- 5 传送门 / 6 汲取漩涡 ----------------
            // direction = +1 向外旋（传送门），-1 向内收（汲取）。
            float4 Vortex(float2 p, float t, float direction)
            {
                float dist = length(p);
                float angle = atan2(p.y, p.x);
                float open = direction > 0 ? sin(saturate(t) * 3.14159) : 1.0 - t * 0.6;
                float twist = angle * 5.0 + dist * 9.0 * direction - _Time.y * 6.0 * direction;
                float arms = saturate(sin(twist) * 0.5 + 0.5);
                arms = arms * arms;
                float disk = saturate(1.0 - dist / max(open, 0.001));
                float rim = saturate(1.0 - abs(dist - open * 0.85) / 0.12);
                float center = saturate(1.0 - dist / 0.25);
                float alpha = disk * (arms * 0.7 + 0.15) + rim * 0.6 + center * open * 0.5;
                float3 rgb = lerp(_Tint.rgb, float3(1, 1, 1), center * 0.7 + rim * 0.3);
                return float4(rgb * (1.0 + rim), saturate(alpha));
            }

            // ---------------- 8 暗红魔法球 ----------------
            // 圆图只承载 FullRect 网格：不乘源图的 RGB/Alpha，避免细图和透明区域把球体消掉。
            // 实心酒红球壳遮住浅色棋盘，亮红裂纹与双层流动光环提供冲击力；不依赖 Bloom。
            float4 MagicOrb(float2 p, float t)
            {
                float dist = length(p);
                float turbulence = Fbm(p * 5.0 + float2(_Time.y * 1.2, -_Time.y * 1.7));
                float body = 1.0 - smoothstep(0.53, 0.62, dist);
                float core = 1.0 - smoothstep(0.05, 0.44, length(p + float2(0.12, -0.1)));
                float veins = pow(saturate(1.0 - abs(turbulence - 0.52) * 11.0), 3.0) * body;
                float angle = atan2(p.y, p.x);
                float flow = 0.55 + 0.45 * sin(angle * 5.0 - _Time.y * 5.0 + turbulence * 5.0);
                float rim = pow(saturate(1.0 - abs(dist - 0.60) / 0.09), 2.0);
                float rune = pow(saturate(1.0 - abs(dist - 0.79) / 0.045), 2.0) * flow;
                float halo = pow(saturate(1.0 - dist), 3.0);
                float pulse = 0.88 + 0.12 * sin(_Time.y * 8.0);
                float3 shell = lerp(float3(0.035, 0.002, 0.009), _Tint.rgb * 0.52, turbulence);
                float3 rgb = shell + float3(1.0, 0.09, 0.035) * (veins * 0.85 + core * 0.55);
                rgb += float3(0.95, 0.035, 0.075) * (rim * 1.15 + rune * 0.8 + halo * 0.22) * pulse;
                float alpha = saturate(body * 0.98 + rim * 0.9 + rune * 0.75 + halo * 0.32);
                return float4(rgb, alpha * (1.0 - smoothstep(0.85, 1.0, t)));
            }

            // 16~24：九种通用技能独立形态。每个受影响格仍只使用一片，不靠无上限堆粒子制造冲击。
            // 深色能量壳+高亮内纹在亮冰盘和暗星盘都可读；所有遮罩保持透明外边缘。
            float4 CommonPattern(float2 p, float t)
            {
                float r = length(p);
                // 16~23 的外壳和能量由单位圆遮罩归零，陨星另有的一项也在圆外归零。
                // 在浮点边界外保留余量。最终颜色按 Alpha 预乘，这些像素原本不会遮住或照亮背景。
                // 24 的末日法印还有跨过单位圆的刻度尾光，完整保留原计算。
                [branch] if (_Mode < 23.5 && r > 1.0001)
                {
                    return 0;
                }
                float a = atan2(p.y,p.x);
                float edge = 1.0-smoothstep(.82,1.0,r);
                float energy = 0, body = 0;
                float envelope = smoothstep(0,.065,t)*(1.0-smoothstep(.63,1.0,t));
                [branch] if (_Mode < 16.5) // 陨星：翻涌火核与裂纹冲击壳。
                {
                    float cloud = Fbm(p*4.0 + float2(_Time.y*1.2,-_Time.y*3.0));
                    body = (1.0-smoothstep(.5,.87,r+cloud*.18))*edge;
                    energy = pow(saturate(1.0-r),2.0)*2.0 + pow(saturate(1.0-abs(cloud-.5)*8.0),3.0)*body;
                }
                else if (_Mode < 17.5) // 十字激光：四臂光核和外侧电弧。
                {
                    float cross = 1.0-smoothstep(.1,.29,min(abs(p.x),abs(p.y)));
                    energy = cross*edge + pow(saturate(.5+.5*sin(r*31.0-_Time.y*19.0)),8.0)*edge*.45;
                    body = (1.0-smoothstep(.24,.39,min(abs(p.x),abs(p.y))))*edge;
                }
                else if (_Mode < 18.5) // 冰霜新星：六角晶枝从内向外爆开。
                {
                    float crystal = pow(saturate(.5+.5*cos(a*6.0)),12.0);
                    float shell = 1.0-smoothstep(_OutlineWidth*.4,_OutlineWidth,abs(r-(.28+t*.63)));
                    energy = (crystal*.8+shell)*edge;
                    body = (crystal*.35+shell*.8)*edge;
                }
                else if (_Mode < 19.5) // 连锁雷电：分叉闪电，随时间迅速摆动。
                {
                    float zig = sin(p.y*15.0+_Time.y*36.0)*.14 + sin(p.y*29.0)*.055;
                    float bolt = 1.0-smoothstep(.045,.14,abs(p.x-zig));
                    float branch = 1.0-smoothstep(.025,.075,abs(p.x+p.y*.6-zig));
                    energy = (bolt+branch*.65)*edge;
                    body = (1.0-smoothstep(.15,.27,abs(p.x-zig)))*edge;
                }
                else if (_Mode < 20.5) // 毒沼：深绿色浆体、发亮泡沫与不规则外沿。
                {
                    float n = Fbm(p*5.0+float2(_Time.y*.5,_Time.y*.2));
                    body = (1.0-smoothstep(.65,.95,r+(n-.5)*.18))*edge;
                    float bubbles = pow(saturate(1.0-abs(n-.56)*12.0),3.0);
                    energy = (bubbles*.95 + pow(saturate(1.0-r),3.0)*.35)*body;
                }
                else if (_Mode < 21.5) // 烈焰墙：火舌向上奔涌，不是普通静态火苗图。
                {
                    float n = Fbm(float2(p.x*4.0,p.y*3.0-_Time.y*5.0));
                    float flame = saturate(1.0-abs(p.x)*(1.4+p.y*.45)+n*.45-p.y*.35);
                    body = smoothstep(.26,.48,flame)*edge;
                    energy = pow(saturate(flame-.2),2.0)*2.0*edge;
                }
                else if (_Mode < 22.5) // 冰枪：粗长棱晶与侧向冰屑。
                {
                    float diamond = abs(p.x)*.72+abs(p.y)*2.7;
                    body = (1.0-smoothstep(.69,.88,diamond))*edge;
                    float facets = pow(saturate(1.0-abs(p.y+p.x*.12)*14.0),2.0);
                    energy = (facets + pow(saturate(1.0-diamond),2.0))*body;
                }
                else if (_Mode < 23.5) // 重力井：深色核心、向内螺旋及发亮视界。
                {
                    float spiral = pow(saturate(.5+.5*sin(a*4.0+r*23.0+_Time.y*10.0)),5.0);
                    body = edge*.8;
                    energy = (spiral*.7+exp(-abs(r-.45)*24.0))*smoothstep(.17,.27,r)*edge;
                }
                else // 末日法印：菱形禁制、旋转刻度与中央裂纹。
                {
                    float diamond = abs(p.x)+abs(p.y);
                    float seal = 1.0-smoothstep(.04,_OutlineWidth,abs(diamond-.71));
                    float rune = pow(saturate(cos(a*12.0-_Time.y*4.0)),12.0)*exp(-abs(r-.61)*20.0);
                    body = (1.0-smoothstep(.75,.98,diamond))*.7;
                    energy = seal+rune+pow(saturate(1.0-min(abs(p.x),abs(p.y))*18.0),4.0)*edge*.65;
                }
                float3 rgb = lerp(_Tint.rgb*.055, _Tint.rgb*1.45+float3(.38,.38,.38)*saturate(energy),saturate(energy));
                return float4(rgb,saturate(max(body*.82,energy))*envelope);
            }

            float4 FragBossSkill(v2f input) : SV_Target
            {
                // 先走批量格面的轻分支。没有 Sprite 纹理、噪声和屏幕采样，取样坐标只来自当前格。
                [branch] if (_BoardTiles > .5)
                {
                    float4 tile = BoardTile(input.texcoord * 2.0 - 1.0, input.color.rg, saturate(_Progress));
                    tile.a *= _Tint.a;
                    tile.rgb *= tile.a;
                    tile.a *= 1 - _Additive;
                    return tile;
                }

                // 程序化圆环/场不使用原图像素；仅需要素材alpha/颜色的模式才采图。
                float4 source = 0;
                [branch] if ((_Mode > 1.5 && _Mode < 4.5) || (_Mode > 6.5 && _Mode < 7.5) || (_Mode > 8.5 && _Mode < 9.5))
                {
                    source = (float4)SampleSpriteTexture(input.texcoord) * (float4)input.color;
                }
                float2 uv = (input.texcoord - _FxUV.xy) / max(_FxUV.zw, float2(0.0001, 0.0001));
                float2 p = uv * 2.0 - 1.0;
                float t = saturate(_Progress);
                float4 fx;
                [branch] if (_Mode < 0.5)
                {
                    fx = Telegraph(p, t);
                }
                else if (_Mode < 1.5)
                {
                    // 狂暴和其它 Boss 冲击波沿本招轮廓扩散，能量炸弹保留圆环。
                    [branch] if (_SkillPattern.x > 0.0)
                    {
                        fx = SkillSignature(p, t);
                    }
                    else
                    {
                        fx = Shockwave(p, t);
                    }
                }
                else if (_Mode < 2.5)
                {
                    fx = Laser(uv, t, source.a, 1.0);
                }
                else if (_Mode < 3.5)
                {
                    fx = Explosion(p, t, source.a);
                }
                else if (_Mode < 4.5)
                {
                    // 贴图本身是白色发光图：用主色染色并加一点闪烁；焦痕这类暗色片用 _Additive=0 正常混合。
                    float flicker = 0.9 + 0.1 * sin(_Time.y * 40.0 + uv.x * 6.0);
                    fx = float4(_Tint.rgb * source.rgb * flicker, source.a * (1.0 - t));
                }
                else if (_Mode < 5.5)
                {
                    fx = Vortex(p, t, 1.0);
                }
                else if (_Mode < 6.5)
                {
                    fx = Vortex(p, t, -1.0);
                }
                else if (_Mode < 7.5)
                {
                    fx = Laser(uv, t, source.a, 0.06);
                }
                else if (_Mode < 8.5)
                {
                    fx = MagicOrb(p, t);
                }
                else if (_Mode < 9.5)
                {
                    // 9 能量炸弹：保留素材alpha，流动扫描与能量裂纹用本地UV生成，不会采到相邻图集。
                    float scan = pow(saturate(1.0 - abs(frac(uv.y - _Time.y * 1.5) - 0.5) * 7.0), 2.0);
                    float crack = pow(saturate(1.0 - abs(Fbm(p * 5.0 + _Time.y) - 0.5) * 12.0), 3.0);
                    float3 shell = lerp(float3(0.055, 0.08, 0.13), _Tint.rgb, scan * 0.65 + crack * 0.45);
                    fx = float4(shell + _Tint.rgb * crack * 0.5, source.a);
                }
                else if (_Mode > 24.5)
                {
                    // 横向坐标从武器实际位置向外增长。形状只在这段短轨迹中变化。
                    float head = lerp(.08, 1.05, sqrt(t));
                    float width = (1-smoothstep(.15,1,uv.x))*.44+.07;
                    float bend = 0;
                    if (_Shape < 1.5) bend = sin(uv.x*2.9)*.22;
                    else if (_Shape < 2.5) width *= .48;
                    else if (_Shape < 3.5) bend = sin(uv.x*8-t*5)*.32;
                    else if (_Shape < 4.5) bend = sign(p.y)*sin(uv.x*3.14)*.39;
                    else if (_Shape < 5.5) bend = (frac(uv.x*3.2)-.5)*.30;
                    else bend = sin(uv.x*6.3+t*4)*.24;
                    half spine = 1-smoothstep(0,width,abs(p.y-bend));
                    half span = smoothstep(-.04,.12,uv.x)*(1-smoothstep(head-.10,head,uv.x));
                    half heat = spine*spine;
                    fx = float4(lerp(_Tint.rgb*.45,lerp(_Tint.rgb,float3(1,.96,.88),.70),heat),
                        spine*span*(1-smoothstep(.35,1,t)));
                }
                else if (_Mode < 15.5 || _SkillPattern.x > 0.0)
                {
                    fx = SkillSignature(p, t);
                }
                else
                {
                    fx = CommonPattern(p, t);
                }
                fx.a *= _Tint.a * input.color.a;
                // 高亮芯与深轮廓在同一个Pass内合成；降低浅色棋盘透过量，避免“亮色相加后完全看不见”。
                // 不采屏幕、不做GrabPass/Bloom，也不新建材质；暗色焦痕只保留自身色彩。
                float luminance = max(fx.r,max(fx.g,fx.b));
                fx.rgb *= lerp(1.0,_Intensity,smoothstep(.15,.65,luminance));
                // 预乘：rgb 按 alpha 衰减；再按 _Additive 降低输出 alpha，让发光部分“加”在底图上而不是盖住它。
                fx.rgb *= fx.a;
                fx.a *= 1.0 - min(_Additive,1.0-_Contrast*.7);
                return fx;
            }
            ENDCG
        }
    }
    Fallback "Sprites/Default"
}
