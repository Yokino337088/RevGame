// R 底形、G 雕线、B 金属切面、A 外沿柔光。入场、退场和施法共用同一份原创线性图。
#ifndef REVGAME_BOSS_SHOWCASE_INK
#define REVGAME_BOSS_SHOWCASE_INK
sampler2D _ShowcaseMap;

half4 ShowcaseInk(float2 uv, float chapter)
{
    float index = chapter - 1.0;
    float2 tile = float2(fmod(index, 3.0), 1.0 - floor(index / 3.0));
    // 过滤只读本章，扩大纹章时边角保持透明。
    return tex2D(_ShowcaseMap, (tile + clamp(uv, .004, .996)) / float2(3, 2));
}

// 金属底面、窄高光、柔光来自不同通道。暗部留墨色，浅棋盘上仍看得见切面。
half4 ShowcaseMetal(half4 ink, half3 pigment, half3 highlight, half glint)
{
    half face = saturate(ink.b * .76 + ink.g * .70);
    half3 metal = lerp(pigment * .33 + .017, pigment * 1.06, face);
    metal = lerp(metal, highlight, saturate(ink.g * (.48 + glint * .42) + ink.b * glint * .60));
    half lightLeak = saturate(ink.a - ink.r * .71);
    return half4(metal + highlight * (lightLeak * .65 + ink.b * .15), saturate(ink.r * .88 + ink.g * .24 + ink.a * .52));
}
#endif
