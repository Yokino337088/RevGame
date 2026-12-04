// 六章共用的局部坐标、时间包络和低频噪声。原画像素、受光数据与场景图分别在各自坐标中采样。
#ifndef REV_BOSS_DEATH_COMMON
#define REV_BOSS_DEATH_COMMON
#include "UnitySprites.cginc"
float4 _FrameUV;
float _Progress, _Overlay, _Intensity, _Detail, _RimWidth;
float4 _Primary, _Secondary;

// 原图在 Sprite Atlas 内的局部位置。
float2 DeathLocal(float2 uv) { return (uv-_FrameUV.xy)/max(_FrameUV.zw,.0001); }
float DeathHash(float2 p) { return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453); }
float DeathNoise(float2 p)
{
    float2 cell=floor(p), f=frac(p);
    f=f*f*(3-2*f);
    return lerp(lerp(DeathHash(cell),DeathHash(cell+float2(1,0)),f.x),
                lerp(DeathHash(cell+float2(0,1)),DeathHash(cell+1),f.x),f.y);
}
// 水体围绕漩心收缩时，颜色与透明边缘一起旋转。
float2 DeathRotate(float2 p,float angle)
{
    float sn=sin(angle), cs=cos(angle);
    return float2(cs*p.x-sn*p.y,sn*p.x+cs*p.y);
}
float Envelope(float t) { return smoothstep(0,.12,t)*(1-smoothstep(.78,1,t)); }
#endif
