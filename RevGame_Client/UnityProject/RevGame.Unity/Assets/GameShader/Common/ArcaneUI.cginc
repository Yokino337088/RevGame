// 共用UGUI顶点/透明/遮罩处理；所有效果保留原图alpha，不会把透明边缘点亮成矩形。
#include "UnityCG.cginc"
#include "UnityUI.cginc"
struct appdata
{
    float4 vertex : POSITION;
    float4 color : COLOR;
    float2 uv : TEXCOORD0;
    float4 effectUV : TEXCOORD1;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};
struct v2f
{
    float4 vertex : SV_POSITION;
    fixed4 color : COLOR;
    float2 uv : TEXCOORD0;
    float4 effectUV : TEXCOORD1;
    float4 localPosition : TEXCOORD2;
    UNITY_VERTEX_OUTPUT_STEREO
};
sampler2D _MainTex;
fixed4 _Color, _TextureSampleAdd, _GlowColor;
float4 _ClipRect;
float _Strength, _Speed, _ArtBlend;
float4 _ArtUvRect;
v2f vert(appdata input)
{
    v2f output;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    output.localPosition = input.vertex;
    output.vertex = UnityObjectToClipPos(input.vertex);
    output.color = input.color * _Color;
    output.uv = input.uv;
    output.effectUV = input.effectUV;
    return output;
}
fixed4 FinishUI(fixed4 color, v2f input)
{
    color *= input.color;
    #ifdef UNITY_UI_CLIP_RECT
    color.a *= UnityGet2DClipping(input.localPosition.xy, _ClipRect);
    #endif
    #ifdef UNITY_UI_ALPHACLIP
    clip(color.a - 0.001);
    #endif
    return color;
}
#if defined(ARCANE_CARD)
// 手牌的静置柔光和悬停亮光各自调节，取值均为 0～1。
half _WoodSatin, _WoodSheen;

// uv 是整张牌面的局部 0～1 坐标。只在悬停时读取指针沿光轴的投影。
half3 CardWood(half3 art, float2 uv, float pointerAxis, half hover)
{
    // 弯曲主纹并在一点周围挤密年轮，形成顺木纤维延伸的纹结。木纹只依赖牌面位置，倾斜时不会在原图上滑动。
    float2 knot = (uv - float2(0.29, 0.69)) * float2(5.2, 2.65);
    float knotFalloff = rcp(1.0 + 3.0 * dot(knot, knot));
    float longGrain = uv.x + sin(uv.y * 6.7 + uv.x * 11.0) * 0.022 + knot.x * knotFalloff * 0.15;
    float rings = longGrain * 17.0 + sin(longGrain * 29.0 + uv.y * 1.7) * 0.61;
    // 宽而软的纹带在缩小后的手牌上也能读到。细层的明暗沿同一条纹轴变化。
    half latewood = 1.0h - smoothstep(0.055h, 0.36h, abs(frac(rings) - 0.5h));
    half fibers = 1.0h - smoothstep(0.08h, 0.43h, abs(frac(rings * 2.13 + uv.y * 0.44) - 0.5h));

    // 偏暖的浅色区域承接加深的木纹。原图颜色和描边随后一起接受圆角的光照。
    half paper = smoothstep(0.20h, 0.55h, min(art.g, art.b + 0.11h))
        * smoothstep(0.025h, 0.19h, art.r - art.b);
    half knotCore = knotFalloff * knotFalloff * knotFalloff;
    half grainDepth = _Strength * (latewood * 0.45h + fibers * 0.16h + knotCore * 0.35h);
    half3 stained = art * (half3(1.02h, 0.92h, 0.78h) - grainDepth * half3(0.78h, 1.04h, 1.14h));

    // 以牌宽为单位近似换算长边。中心是缓弧，接近圆角时沿真实边缘方向加大坡度。
    // 平边只有一个方向抬高，转角两个方向都参与。法线连续转向，缩小后仍能看出一圈厚边。
    half2 face = (uv - 0.5h) * half2(1.0h, 1.32h);
    half2 shoulder = max(abs(face) - half2(0.35h, 0.50h), 0.0h);
    half roundover = length(shoulder);
    half rim = smoothstep(0.015h, 0.16h, roundover);
    half2 slope = face * 1.18h + sign(face) * shoulder * 8.5h;
    half3 normal = normalize(half3(slope, 1.0h));

    // 左上暖光越过木纹和原有深色边框，下右的宽阴影显出厚度。
    // 柔光按表面朝向衰减。取较宽的高光，在暗纹沟减弱亮度，保留木料纹理。
    half lambert = saturate(dot(normal, half3(-0.54h, 0.42h, 0.73h)));
    half satin = saturate(dot(normal, half3(-0.31h, 0.30h, 0.902h)));
    satin *= satin;
    satin *= satin;
    half edgeLight = saturate(dot(normal.xy, half2(-0.78h, 0.62h))) * rim * (1.0h - rim * 0.42h);
    half shade = 0.57h + lambert * 0.47h - rim * (1.0h - lambert) * 0.16h;
    half3 wood = lerp(art, stained, paper) * shade;
    half reflected = (satin * (1.0h - latewood * 0.47h) * lerp(0.17h, 1.0h, paper) + edgeLight * 0.61h) * _WoodSatin;
    wood += half3(0.22h, 0.145h, 0.067h) * reflected;

    UNITY_BRANCH
    if (hover > 0.0h)
    {
        // 鼠标悬停或手指按住时计算窄亮芯。交互结束后，亮带和透视一起淡回静置状态。
        float vertical = uv.y - 0.5;
        half distance = abs(uv.x + uv.y * 0.42 + vertical * vertical * 0.24 - pointerAxis);
        half sheen = 1.0h - smoothstep(0.035h, 0.26h, distance);
        half crest = 1.0h - smoothstep(0.012h, 0.062h, distance + latewood * 0.017h);
        half gloss = sheen * 0.30h * (1.0h - latewood * 0.64h) + crest * 0.55h * (1.0h - latewood * 0.53h);
        half3 highlight = lerp(_GlowColor.rgb, half3(1.0h, 0.99h, 0.90h), crest);
        wood = lerp(wood, highlight, gloss * (_WoodSheen * hover * paper));
    }

    return wood;
}

// 在四条窄边内按牌面像素计算圆角。木牌原有的 UV0 仍只给木纹使用。
half4 SelectionGold(float4 frame)
{
    float2 p = frame.xy;
    float2 extent = float2(-frame.z, frame.w);
    float radius = 13.0;
    float2 straight = extent - radius;
    float2 delta = abs(p) - straight;
    float2 arc = max(delta, 0.0);
    // d 为点到圆角牌边的带符号距离，向外为正。直边与圆角的金线保持同样粗细。
    float d = length(arc) + min(max(delta.x, delta.y), 0.0) - radius;

    // 从上边中点起算，先走直线再绕过圆角。每一象限累加相同长度，四角不会重启扫光。
    float cornerLength = radius * 1.5707963;
    float quarter = straight.x + straight.y + cornerLength;
    float travel = min(abs(p.x), straight.x) + max(-delta.y, 0.0)
        + cornerLength * arc.x / max(arc.x + arc.y, 0.001);
    float path = travel / (4.0 * quarter);
    path = p.y < 0.0 ? 0.5 - path : path;
    path = p.x < 0.0 ? 1.0 - path : path;

    // 主光每 3.6 秒绕行一次，较弱的第二道光对置。亮点后方拖一截琥珀色尾光。
    float lag = frac(_Time.y / 3.6 - path + 0.5) - 0.5;
    float tail = lag < 0.0 ? 0.027 : 0.16;
    half pulse = 1.0 - smoothstep(0.0, tail, abs(lag));
    pulse += 0.58h * smoothstep(0.405, 0.5, abs(lag));
    half glint = 1.0 - smoothstep(0.0, 0.024, abs(lag));

    // 两条深色包边隔开亮背景和金属。内侧保留一根细金丝，四角镶小菱形。
    half band = 1.0 - smoothstep(2.65, 3.65, abs(d - 1.6));
    half rim = 1.0 - smoothstep(4.15, 5.15, abs(d - 1.6));
    half thread = 1.0 - smoothstep(0.38, 1.42, abs(d + 4.7));
    float2 jewel = abs(delta - 8.8);
    float cut = jewel.x + jewel.y;
    half socket = 1.0 - smoothstep(5.6, 6.8, cut);
    half gem = 1.0 - smoothstep(3.45, 4.7, cut);
    half polish = 1.0 - smoothstep(0.13, 2.53, abs(d - 2.5));
    half3 bronze = half3(0.255, 0.072, 0.008);
    half3 gold = lerp(half3(0.98, 0.36, 0.012), half3(1.0, 0.882, 0.275), polish);
    gold = lerp(gold, half3(1.0, 1.0, 0.806), saturate(pulse * 0.92 + glint));
    half3 metal = lerp(bronze, gold, band);
    metal = lerp(metal, bronze, socket);
    metal = lerp(metal, half3(1.0, 0.944, 0.54), gem);
    half glow = (1.0 - smoothstep(3.0, 13.5, abs(d))) * (0.39 + pulse * 0.49);
    half opacity = max(rim, socket);
    half3 color = lerp(half3(1.0, 0.52, 0.021), metal, opacity);
    color = lerp(color, gold, thread);
    return half4(color, max(max(opacity, thread), glow));
}

#endif

fixed4 frag(v2f input) : SV_Target
{
    #if defined(ARCANE_CARD)
    // 金边只出现在选阵的附加网格上，不采样图集边界外的纹理。沿用画布裁剪和渐变透明度。
    UNITY_BRANCH
    if (input.effectUV.z < -1.0)
    {
        return FinishUI(SelectionGold(input.effectUV), input);
    }
    #endif
    fixed4 color = tex2D(_MainTex, input.uv) + _TextureSampleAdd;
    float2 uv = input.effectUV.xy;
    #if defined(ARCANE_CARD)
    // 三类卡牌统一以 UV1.w 的负值表示交互强度，静置时沿用原有木漆柔光。
    color.rgb = CardWood(color.rgb, uv, input.effectUV.z, saturate(-input.effectUV.w));
    #elif defined(ARCANE_PANEL)
    float time = _Time.y * _Speed;
    // 黄铜封边 + 青金色流光，模拟中世纪附魔木牌。底图中部只受很弱的光照，上层字体完全独立。
    float edgeDistance = min(min(uv.x, 1.0 - uv.x), min(uv.y, 1.0 - uv.y));
    float edge = 1.0 - smoothstep(0.0, 0.11, edgeDistance);
    float wave = 0.5 + 0.5 * sin(uv.x * 8.0 + uv.y * 4.0 - time * 2.0 + input.effectUV.z * 6.28);
    float rim = 1.0 - smoothstep(0.004, 0.025, abs(edgeDistance - 0.045));
    float glint = pow(saturate(0.5 + 0.5 * sin(uv.x * 10.0 - uv.y * 5.0 - time * 3.0)), 8.0);
    float3 enchanted = lerp(_GlowColor.rgb, float3(0.25, 0.8, 0.76), wave * 0.45);
    color.rgb += enchanted * (edge * (0.25 + wave * 0.55) + rim * glint * 0.7) * _Strength;
    color.rgb += _GlowColor.rgb * glint * 0.035 * _Strength;
    #elif defined(ARCANE_BACKDROP)
    float time = _Time.y * _Speed;
    // 两层旋转波场形成低速“墨水/星雾”流动；不使用全屏模糊、GrabPass或额外RenderTexture。
    // UI无图时直接显示程序背景；Sprite背景则混合已有场景画，只让画面轻微流动。
    // 图集UV只占整张贴图的一小块。先恢复原图0~1坐标，再扭曲，最后映回图集，防止读到邻图。
    float2 rectSize = max(_ArtUvRect.zw, float2(0.0001, 0.0001));
    float2 localUV = (input.uv - _ArtUvRect.xy) / rectSize;
    float2 p = (localUV - 0.5) * float2(1.78, 1.0);
    float radius = length(p);
    float angle = atan2(p.y, p.x);
    float field = sin(radius * 10.0 - time + sin(angle * 3.0 + time * 0.4) * 1.6);
    float mist = 0.5 + 0.5 * sin(p.x * 5.0 + p.y * 4.0 + field * 1.8 + time * 0.32);
    float3 ink = lerp(float3(0.025, 0.075, 0.09), float3(0.09, 0.25, 0.23), mist);
    ink = lerp(ink, float3(0.25, 0.16, 0.115), (field * 0.5 + 0.5) * 0.3);
    // 双层扭曲让原画产生可见的液态流动；先内缩采样域，再扭曲，最后钳在半个像素内。
    // 原图即使有透明边，也不会随着扭曲把相机底色带进屏幕；这里只对全屏背景强制不透明。
    float2 warp = float2(sin(p.y * 6.0 + field + time), cos(p.x * 5.0 + field - time * 0.7)) * _Strength * 0.038;
    float2 artUV = clamp(lerp(float2(0.05, 0.05), float2(0.95, 0.95), localUV) + warp, 0.005, 0.995);
    artUV = _ArtUvRect.xy + artUV * rectSize;
    fixed4 art = tex2D(_MainTex, artUV) + _TextureSampleAdd;
    float ribbons = pow(1.0 - abs(field), 3.0);
    float3 magic = lerp(float3(0.18, 0.38, 0.46), float3(0.49, 0.22, 0.48), mist);
    float3 painted = art.rgb * (0.86 + mist * 0.10) + magic * (0.16 + ribbons * 0.26) * _Strength;
    color.rgb = lerp(ink + magic * ribbons * 0.06, painted, _ArtBlend);
    color.a = 1.0;
    #endif
    return FinishUI(color, input);
}
