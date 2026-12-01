#include "ChapterMotionAtlas.cginc"

// 6 秒循环含 24 个时间点。相邻姿势按时间线性混合，末帧与首帧来自同一段离线过渡。
float4 ChapterMotionSample(float2 uv)
{
    return SampleChapterMotion(uv, ChapterMotionCursor(ChapterClock()));
}

// 沼泽、神殿可直接在无扭曲的原画上重建氛围。棋盘保护按实时投影处理。
fixed4 ChapterBakedMotion(ChapterFragment input, float4 artRect, float artInset)
{
    float2 uv = input.uv;
    float2 border = max(_ChapterTex_TexelSize.xy * artInset, float2(0.0001, 0.0001));
    float2 artUv = clamp(artRect.xy + uv * artRect.zw, artRect.xy + border, artRect.xy + artRect.zw - border);
    float3 artwork = tex2D(_ChapterTex, artUv).rgb * _Tint.rgb;
    float amount = ChapterAmount(input);
    // 128 字节是零，254 级覆盖一个线性颜色单位。
    float3 delta = (ChapterMotionSample(uv).rgb * 255.0 - 128.0) / 254.0;
    return ChapterOutput(artwork + delta * amount, input, amount);
}
