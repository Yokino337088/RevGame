// 每章在引入本文件之前指定 SHOWCASE_CHAPTER。方向场在编译时选定，不逐像素遍历六套效果。
#include "BossShowcaseInk.cginc"
float _Arrival;

float ShowcaseFront(float2 p)
{
#if SHOWCASE_CHAPTER == 1
    return .5 + dot(p, float2(.58, .64));                      // 斜剑沿断轨划开
#elif SHOWCASE_CHAPTER == 2
    return .12 + abs(p.x) * 1.35 + (p.y + .5) * .18;           // 从胸口向两侧展翼
#elif SHOWCASE_CHAPTER == 3
    return .78 - length(p) * 1.18 + .07 * sin(p.y * 12 + p.x * 8); // 浪沿弧形向心收卷
#elif SHOWCASE_CHAPTER == 4
    return .44 - p.y * .68 + abs(p.x + p.y * .26) * .39;       // 双牙错位、自上咬合
#elif SHOWCASE_CHAPTER == 5
    return .46 + p.y * .77 + abs(frac(p.x * 4.2 + .5) - .5) * .23; // 五棱自下结晶
#else
    return .08 + abs(p.x) * 1.08 + (.5 - p.y) * .28;          // 尖拱从中轴向两侧开门
#endif
}

// 掠过金属的边光单独配色。沼泽身体沿用泥褐色，毒牙的反光则偏青绿。
half3 ShowcaseRim()
{
#if SHOWCASE_CHAPTER == 1
    return half3(.74, .85, 1);
#elif SHOWCASE_CHAPTER == 2
    return half3(1, .84, .43);
#elif SHOWCASE_CHAPTER == 3
    return half3(.44, 1, .91);
#elif SHOWCASE_CHAPTER == 4
    return half3(.66, 1, .30);
#elif SHOWCASE_CHAPTER == 5
    return half3(.75, .95, 1);
#else
    return half3(1, .93, .70);
#endif
}

// 退场沿各自的材质运动：剑刃错轨、落羽、回潮、毒牙下沉、冰柱错层、圣门两分。
float2 ShowcaseBreak(float2 p, float release, float front)
{
#if SHOWCASE_CHAPTER == 1
    return p + sign(p.x - p.y) * float2(.12, -.10) * release;
#elif SHOWCASE_CHAPTER == 2
    return p + float2(sign(p.x) * .06, .16 * abs(p.x) + .08 * front) * release;
#elif SHOWCASE_CHAPTER == 3
    return DeathRotate(p, release * (1.4 - length(p) * 2));
#elif SHOWCASE_CHAPTER == 4
    return p + float2(-sign(p.x) * .08, .17 + .08 * p.x) * release;
#elif SHOWCASE_CHAPTER == 5
    return p + float2(sign(p.x) * .07, frac(floor((p.x + .5) * 7) * .618) * .24) * release;
#else
    return p - float2(sign(p.x) * .19, .04 * front) * release;
#endif
}

fixed4 ShowcaseFrag(v2f i) : SV_Target
{
    float t = saturate(_Progress);
    float2 uv = DeathLocal(i.texcoord);
    float2 p = uv - .5;
    half front = saturate(ShowcaseFront(p));
    if (_Arrival > .5)
    {
        // 先让纹章亮边，再写出角色剪影，最后移开侧光，让本来的立绘完整定格。
        if (_Overlay > .5)
        {
            half opening = smoothstep(0, .38, t);
            half4 ink = ShowcaseInk(p * lerp(1.23, .91, opening) + .5, SHOWCASE_CHAPTER);
            half sweep = smoothstep(front - .10, front + .10, t * 2.3);
            half3 pigment = lerp(_Primary.rgb, ShowcaseRim(), .22);
            half4 metal = ShowcaseMetal(ink, pigment, ShowcaseRim(), 1 - saturate(abs(front - t * 1.6) * 3));
            half alpha = metal.a * sweep * smoothstep(0, .14, t) * (1 - smoothstep(.58, .92, t));
            // 局部逆光在主将身后压低棋盘的亮度，镜头归中时自行消退。
            half backlight = (1 - smoothstep(.10, .46, length(p * float2(.88, 1.08)))) * Envelope(t) * .35;
            return half4(metal.rgb * alpha + pigment * .045 * backlight * (1 - alpha), alpha + backlight * (1 - alpha));
        }
        half4 source = DeathSource(i);
        half travel = lerp(-.18, 1.18, smoothstep(.12, .83, t));
        half coverage = smoothstep(front - .045, front + .045, travel);
        half bevel = 1 - smoothstep(.015, .12, abs(front - travel));
        half restored = smoothstep(.07, .40, travel - front);
        half3 silhouette = lerp(source.rgb * .23 + _Primary.rgb * .10, source.rgb, restored);
        half3 color = silhouette + lerp(_Primary.rgb, ShowcaseRim(), bevel) * (bevel * .63);
        // 还未受光的半边保留可读的原画剪影，再用边光写出衣冠，不把身体硬切成一条矩形。
        half outline = smoothstep(.13, .32, t) * (1 - smoothstep(.67, .86, t)) * .75;
        half alpha = source.a * lerp(outline, 1, coverage);
        return half4(color * alpha, alpha);
    }
    // 退场保留六章原本不同的物质消散：原画先裂、纹章后碎。末帧必须全透明才能交还旧视图。
    fixed4 result = Frag(i);
    if (t <= 0 || t >= 1)
    {
        return result;
    }
    if (_Overlay > .5)
    {
        half release = smoothstep(.20, .92, t);
        float2 fragmentUV = ShowcaseBreak(p * lerp(1.22, .81, release), release * release, front);
        half4 ink = ShowcaseInk(fragmentUV + .5, SHOWCASE_CHAPTER);
        half4 metal = ShowcaseMetal(ink, lerp(_Primary.rgb, ShowcaseRim(), .17), ShowcaseRim(), 1 - saturate(abs(front - t) * 4));
        half broken = smoothstep(t - .27, t - .02, front);
        half alpha = metal.a * smoothstep(.10, .35, t) * (1 - smoothstep(.68, .98, t)) * broken * .88;
        result.rgb += metal.rgb * alpha * (1 - result.a);
        result.a += alpha * (1 - result.a);
    }
    else
    {
        half incision = (1 - smoothstep(.015, .055, abs(front - t * 1.55))) * Envelope(t);
        result.rgb += _Secondary.rgb * (incision * .56 * result.a);
    }
    return result;
}
