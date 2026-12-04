// 48 张原画浅浮雕共用一个线性数据页。RG 为法线的 XY，B 为武器/宝石导光程度，A 为有符号轮廓距离。
#ifndef REVGAME_BOSS_SURFACE
#define REVGAME_BOSS_SURFACE
sampler2D _ShowcaseMap;
float4 _SurfaceTile;   // XY 为当前原帧在数据页中的有效宽高，ZW 为左下角。Atlas 裁边由 C# 折入。

half4 BossSurfaceData(float2 uv)
{
    return tex2D(_ShowcaseMap, _SurfaceTile.zw + clamp(uv, .004, .996) * _SurfaceTile.xy);
}

half3 BossSurfaceNormal(half4 data)
{
    half2 xy = data.rg * 2 - 1;
    return half3(xy, sqrt(saturate(1 - dot(xy, xy))));
}

// 面部使用宽而柔的漫反射，刀锋/金属/水晶另有狭窄的高光，暗线保留固有色。
half3 RelightBoss(half3 albedo, half4 data, half3 lamp, half3 front, half strength)
{
    half3 n = BossSurfaceNormal(data);
    half facing = dot(n, lamp);
    half3 halfVector = normalize(lamp + half3(0,0,1));
    half spec = saturate(dot(n, halfVector));
    half wet = spec * spec;
    wet *= wet; wet *= wet;
    half energy = lerp(wet * .10, wet * wet * .94, data.b);
    half ridge = saturate(1 - abs(data.a - .54) * 9);
    half light = .72 + saturate(facing) * .38;
    half luma = dot(albedo, half3(.29,.56,.15));
    half3 lit = albedo * light + front * (energy * (.17 + .83*luma) + ridge * saturate(facing) * .26);
    return lerp(albedo, lit, strength);
}
#endif
