// 第三章只画宽缓的天光明暗，不在格子上叠加环形波纹。湖面背景独立渲染。
Shader "RevGame/Board/Chapter03_Lake" { Properties {
 [PerRendererData] _BossPulse ("Boss技能格面脉冲", Float) = 0
 [PerRendererData] _BossTint ("Boss技能主色", Color) = (1,1,1,1)
 [NoScaleOffset] _BoardFrames("棋盘光照双帧",2D)="black"{}
 [PerRendererData] _MainTex ("Sprite",2D)="white"{}
_Color("Color",Color)=(1,1,1,1)
_Tint("底色",Color)=(.65,.6,.8,1)
_Glow("魔法光色",Color)=(.6,.5,1,1)
_Strength("整体光效强度",Range(0,1))=.36
_Speed("整体流动速度",Range(0,2))=.5
_SoftLight("湖面柔光",Range(0,1))=.16
_SoftShade("天光明暗",Range(0,1))=.24
_PatternScale("光斑尺度",Range(.25,3))=1
_RimStrength("格子边缘微光",Range(0,1))=.18
_CellSize("格宽",Float)=1.15
_Origin("棋盘原点",Float)=-5.175
[HideInInspector] _PreviewTime("验收固定时间",Float)=-1 } SubShader { Tags { "Queue"="Transparent" "RenderType"="Transparent" "CanUseSpriteAtlas"="True" } Cull Off Lighting Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha Pass { CGPROGRAM
#pragma multi_compile_local _ REVGAME_BOARD_LITE
#pragma shader_feature_local _ REVGAME_BOARD_BAKE
#pragma vertex vert
#pragma fragment frag
#include "BoardMagicCommon.cginc"
float _SoftLight, _SoftShade, _PatternScale, _RimStrength;
#if defined(REVGAME_BOARD_LITE)
fixed4 frag(v2f i):SV_Target { return bakedTile(i); }
#else
fixed4 frag(v2f i):SV_Target {
 float2 p=tileLocal(i.world);
 float2 w=i.world*(_PatternScale*.42);
 float t=clockTime();
 // 两片宽光带缓慢交叠，棋子周围不出现移动的硬亮边。
 float sky=.5+.28*sin(w.x+w.y*.45+t*.55)+.22*cos(w.y-w.x*.32-t*.38);
 float light=innerMask(p)*sky*_SoftLight+rim(p)*_RimStrength;
 return finishTileShaded(i,light,(sky-.5)*_SoftShade);
}
#endif
ENDCG } } }
