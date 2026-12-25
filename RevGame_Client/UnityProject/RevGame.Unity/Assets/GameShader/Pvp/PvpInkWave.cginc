// 两块网格共用同一条转场时间轴。x 为扩散进度，y 为波后主题（1 水墨，0 神殿）。
float4 _InkWave;

// 固定纸纤维的随机种子，墨缘只随吸水距离改变，停帧不会闪烁。
float FiberSeed(float2 p)
{
    float3 h = frac(p.xyx * float3(.1031, .1030, .0973));
    h += dot(h, h.yzx + 33.33);
    return frac((h.x + h.y) * h.z);
}

// 在相邻纸纹之间连续插值，远看是墨团，近看有毛边。
float PaperNoise(float2 p)
{
    float2 cell = floor(p);
    float2 f = frac(p);
    f = f*f*(3-2*f);
    return lerp(lerp(FiberSeed(cell), FiberSeed(cell+float2(1,0)), f.x),
                lerp(FiberSeed(cell+float2(0,1)), FiberSeed(cell+1), f.x), f.y);
}

// 层号以一格时间为单位。漫湿的前沿先压暗旧纸，浓墨退去后才显出新景。
float3 InkReveal(float3 temple, float3 landscape, float2 paper, float distanceInSteps)
{
    float grain = PaperNoise(paper*3.2) + .45*PaperNoise(paper*13) + .18*PaperNoise(paper*49);
    float wet = _InkWave.x*11.6 - .95 - distanceInSteps + (grain-.815)*.64;
    float coverage = smoothstep(-.26,.28,wet);
    float3 base = lerp(temple, landscape, lerp(1-_InkWave.y,_InkWave.y,coverage));
    float edge = 1-smoothstep(.05,.64,abs(wet));
    float3 ink = lerp(float3(.035,.087,.092),float3(.15,.29,.26),grain*.55);
    return lerp(base,ink,edge*.84);
}
