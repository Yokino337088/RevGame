// 幕布和棋格共享的推进方向。坐标取自屏幕左下角，范围 0 到 1。
#ifndef REVGAME_ENDLESS_PASSAGE
#define REVGAME_ENDLESS_PASSAGE

// xy 为来源和目标，z 为卷入比例，w 为揭幕比例。平时是 (当前, 当前, 0, 1)。
float4 _Passage;

// 风从左掠向右上，热流由棋心向两边蒸腾，潮水沿斜向折回。
float LandDistance(float2 uv, float theme)
{
    if (theme < .5)
    {
        return .60 * uv.x + .40 * uv.y + .037 * sin(uv.y * 10.0 + uv.x * 3.0);
    }
    if (theme < 1.5)
    {
        float2 p = (uv - float2(.50, .36)) * float2(1.3, 1);
        return 1.07 * length(p) + .036 * sin(uv.x * 17.0 + uv.y * 7.0);
    }
    return uv.y * .82 + (1 - uv.x) * .18 + .052 * sin(uv.x * 10.0 - uv.y * 2.5);
}

// 正值表示浪头已经离开该像素。两端各留余量，边角和最后一格也能完全交接。
float LandWake(float2 uv)
{
    return _Passage.w * 1.51 - .20 - LandDistance(uv, _Passage.y);
}
#endif
