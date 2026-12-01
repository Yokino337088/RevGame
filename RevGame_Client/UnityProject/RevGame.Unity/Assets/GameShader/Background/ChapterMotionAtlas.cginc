// 同一份动效图集寻址供普通章节与第一章的世界 Sprite / uGUI Shader 使用。
#ifndef REVGAME_CHAPTER_MOTION_ATLAS
#define REVGAME_CHAPTER_MOTION_ATLAS

sampler2D _MotionBake;
// 0 实时、1 播放预烘数据、2 编辑态输出待烘波形或光照。世界渲染器只写前两值。
float _MotionBakeEnabled;
// 原材质烘焙时使用的速度，由生成器写入。
float _MotionBakeSpeed;

// 图集横 6 纵 4。每帧 256 x 144，四边各复制 4 像素，和纹理压缩块对齐。
float2 ChapterMotionUv(float2 uv, float frame)
{
    float row = floor(frame / 6.0);
    float2 tile = float2(frame - row * 6.0, row);
    return (tile * float2(264.0, 152.0) + 4.0 + uv * float2(256.0, 144.0)) / float2(1584.0, 608.0);
}

// 烘焙已包含材质原速。除回原倍率后，实时调速仍作用于同一 6 秒循环。
float ChapterMotionCursor(float scaledSeconds)
{
    float seconds = scaledSeconds / max(_MotionBakeSpeed, 0.0001);
    return frac((seconds - 8.0) / 6.0) * 24.0;
}

// 邻近两帧按时间线性混合，末帧和首帧由编辑态生成的循环过渡相接。
float4 SampleChapterMotion(float2 localUv, float cursor)
{
    float frame = floor(cursor);
    float next = frame < 23.0 ? frame + 1.0 : 0.0;
    float4 first = tex2D(_MotionBake, ChapterMotionUv(localUv, frame));
    float4 second = tex2D(_MotionBake, ChapterMotionUv(localUv, next));
    return lerp(first, second, frac(cursor));
}

#endif
