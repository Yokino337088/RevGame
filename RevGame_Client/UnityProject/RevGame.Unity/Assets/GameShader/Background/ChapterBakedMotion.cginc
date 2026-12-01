// 章节原画保持原分辨率。图集只提供波面、环境数据或有符号颜色差，世界画面重新施加棋盘保护。
sampler2D _MotionBake;
float _MotionBakeEnabled, _MotionBakeSpeed;

// 图集横 6 纵 4。每帧 256 x 144，四边各复制 4 像素，和彩色压缩块对齐。
float2 ChapterMotionUv(float2 uv, float frame)
{
    float row = floor(frame / 6.0);
    float2 tile = float2(frame - row * 6.0, row);
    return (tile * float2(264.0, 152.0) + 4.0 + uv * float2(256.0, 144.0)) / float2(1584.0, 608.0);
}

// 6 秒循环含 24 个时间点。相邻姿势按时间线性混合，末帧与首帧来自同一段离线过渡。
float4 ChapterMotionSample(float2 uv)
{
    // 烘焙时已包含材质原速，除去该倍率使实时调速仍作用于播放时间。
    float seconds = ChapterClock() / max(_MotionBakeSpeed, 0.0001);
    float animation = frac((seconds - 8.0) / 6.0) * 24.0;
    float frame = floor(animation);
    float next = frame < 23.0 ? frame + 1.0 : 0.0;
    float4 first = tex2D(_MotionBake, ChapterMotionUv(uv, frame));
    float4 second = tex2D(_MotionBake, ChapterMotionUv(uv, next));
    return lerp(first, second, frac(animation));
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
