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
// 将循环相位转换为虹彩。三角色带只用分数、绝对值和钳位，不必为换色读取渐变纹理。
half3 CardSpectrum(half phase)
{
    return saturate(abs(frac(phase + half3(0.0h, 0.667h, 0.333h)) * 6.0h - 3.0h) - 1.0h);
}

// 手牌的插画范围、箔片和双层亮边共用一次卡图采样。
// uv 是原始牌面坐标。后景箔片跟随视角，最上层的肖像和文字仍由 UGUI 自己绘制。
half3 CardIridescence(half3 art, half2 uv, float packedPointer, float time)
{
    // UV1 的 z 是偶数段索引加水平小数。保留 float 解包，避免弱精度设备丢掉横向细节。
    float row = floor(packedPointer * 0.5);
    half2 pointer = half2(saturate(packedPointer - row * 2.0), row * (1.0 / 127.0));

    // 上半部是插画区。文字区保留纸色，只让少量柔光沿着边缘通过。
    half2 edge = min(uv, 1.0h - uv);
    half edgeDistance = min(edge.x, edge.y);
    half upper = smoothstep(0.39h, 0.63h, uv.y);
    half interior = smoothstep(0.027h, 0.091h, edgeDistance);
    half window = upper * interior;
    half axisDistance = abs(dot(uv - pointer, half2(1.0h, 0.58h)));
    half sheen = 1.0h - smoothstep(0.025h, 0.27h, axisDistance);
    half ray = 1.0h - smoothstep(0.007h, 0.07h, axisDistance);
    half hue = dot(uv, half2(0.57h, 0.86h)) + dot(pointer, half2(0.49h, -0.31h)) + time * 0.52h;
    half3 alloy = lerp(half3(1.0h, 0.83h, 0.53h), CardSpectrum(hue), 0.78h);

    half3 paper = art;
    UNITY_BRANCH
    if (window > 0.0h)
    {
        // 菱形只出现在插画后景。留给说明文字的下半部和牌缘无需计算网格及逐格相位。
        half2 cellUv = (uv + (pointer - 0.5h) * 0.16h) * half2(10.0h, 11.0h);
        half2 cell = floor(cellUv);
        half2 shard = abs(frac(cellUv + half2(frac(cell.y * 0.5h), 0.0h)) - 0.5h);
        half facet = 1.0h - smoothstep(0.18h, 0.43h, shard.x + shard.y);
        half cellPhase = frac(dot(cell, half2(0.7549h, 0.5698h)));
        half flare = 1.0h - smoothstep(0.04h, 0.21h, abs(frac(cellPhase + time * 0.7h) - 0.5h));

        // 共用边框的虹彩，并让每块箔片偏向相邻色。窄光带扫过时亮片才更明显。
        half3 shardColor = lerp(alloy, alloy.gbr, cellPhase * 0.42h);
        half glint = facet * (0.10h + 0.20h * sheen + 0.24h * flare);
        paper = lerp(art, art * 0.70h + half3(0.035h, 0.070h, 0.09h), window * (0.70h - 0.29h * sheen));
        paper += (shardColor * glint + alloy * sheen * 0.12h + half3(1.0h, 0.96h, 0.81h) * ray * 0.12h) * window;
    }

    // 外圈彩色金属边和内圈窄反射分开。沿原图 Alpha 裁切，避免把透明角画成矩形。
    half rim = 1.0h - smoothstep(0.014h, 0.052h, edgeDistance);
    half inner = 1.0h - smoothstep(0.003h, 0.017h, abs(edgeDistance - 0.058h));
    half3 rimLight = alloy * (0.62h + 0.28h * sheen) + half3(0.24h, 0.22h, 0.17h) * ray;
    return lerp(paper, max(paper, rimLight), rim * 0.90h) + alloy * inner * (0.04h + 0.10h * sheen);
}
#endif

fixed4 frag(v2f input) : SV_Target
{
    fixed4 color = tex2D(_MainTex, input.uv) + _TextureSampleAdd;
    float2 uv = input.effectUV.xy;
    float time = _Time.y * _Speed;
    #if defined(ARCANE_CARD)
    // 专用虹彩只在带独立肖像的手牌悬停时启用。静止或整图按钮继续走既有光泽。
    UNITY_BRANCH
    if (input.effectUV.w < -1.5)
    {
        half weight = saturate(-input.effectUV.w - 2.0);
        color.rgb = lerp(color.rgb, CardIridescence(color.rgb, uv, input.effectUV.z, time), weight);
        return FinishUI(color, input);
    }
    // 一道斜向宽高光加细亮边；每次经过后留一段安静时间，保留羊皮纸原色和卡牌文字的可读性。
    float sweep = frac(time + input.effectUV.z) * 3.4 - 1.2;
    float distance = abs(uv.x + uv.y * 0.48 - sweep);
    float band = 1.0 - smoothstep(0.015, 0.17, distance);
    float fine = 1.0 - smoothstep(0.0, 0.024, distance);
    float3 foil = lerp(_GlowColor.rgb, float3(0.48, 0.83, 0.78), uv.y * 0.35);
    half3 resting = foil * (band * 0.65 + fine * 0.35) * _Strength;
    // 旧帧的 UV1.w 是宽高比，悬停网格才写入负的混合强度。静止的牌保留原扫光。
    half hover = saturate(-input.effectUV.w);
    UNITY_BRANCH
    if (hover > 0.0h)
    {
        // z 为指针在斜向光照轴上的位置。宽反光、白金亮芯和薄边使用同一份局部 UV。
        half axis = uv.x + uv.y * 0.48h;
        half delta = axis - input.effectUV.z;
        half sheen = 1.0h - smoothstep(0.018h, 0.31h, abs(delta));
        half core = 1.0h - smoothstep(0.006h, 0.068h, abs(delta));
        half rimDistance = min(min(uv.x, 1.0h - uv.x), min(uv.y, 1.0h - uv.y));
        half rim = 1.0h - smoothstep(0.006h, 0.035h, rimDistance);
        // 色偏用解析波而非额外贴图。斜细纹随光移动，低频率避免小尺寸卡牌闪烁。
        half angle = delta * 7.5h + uv.y * 2.8h + time * 4.0h;
        half3 spectrum = 0.5h + 0.5h * cos(angle + half3(0.0h, 2.1h, 4.2h));
        half stripe = 1.0h - smoothstep(0.05h, 0.23h, abs(frac(uv.x * 13.0h + uv.y * 9.0h - delta * 1.1h) - 0.5h));
        half3 metallic = lerp(half3(1.0h, 0.76h, 0.38h), spectrum, 0.55h);
        // 对原色留出纸张和图案的层次。亮芯收敛在窄带，文字由上方独立 Graphic 绘制。
        half3 reflected = metallic * (sheen * (0.24h + stripe * 0.11h) + rim * (0.07h + 0.15h * sheen))
            + half3(0.98h, 0.90h, 0.69h) * core * 0.22h;
        half3 paper = color.rgb * (0.94h + sheen * 0.10h);
        color.rgb = lerp(color.rgb + resting, paper + reflected, hover);
    }
    else
    {
        color.rgb += resting;
    }
    #elif defined(ARCANE_PANEL)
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
