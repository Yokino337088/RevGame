// 六章Boss专属死亡：十字神罚。仅当前Boss在演出时借共享材质，原图Alpha定义身体轮廓。
Shader "RevGame/BossDeath/Chapter06_Cross"
{
 Properties {
 _Color ("精灵颜色",Color)=(1,1,1,1)
 [PerRendererData] _MainTex ("当前Boss帧",2D)="white"{}
 [PerRendererData] _FrameUV ("帧图集矩形",Vector)=(0,0,1,1)
 [PerRendererData] _Progress ("死亡演出进度",Range(0,1))=0
 [PerRendererData] _Arrival ("独立入场时间轴",Float)=0
 _ShowcaseMap ("八帧原画浮雕与武器遮罩",2D)="gray"{}
 [PerRendererData] _SurfaceTile ("帧在表面数据页中的范围",Vector)=(.125,.1666667,0,0)
 _StageFields ("六章元素光场",2D)="black"{}
 [PerRendererData] _BattleSurge ("战斗首击全屏环境",Float)=0
 [PerRendererData] _BattleOrigin ("真实武器在视口的位置",Vector)=(.5,.5,0,0)
 [PerRendererData] _Montage ("实镜、遮镜强度、擦镜进度、切点",Vector)=(1,0,0,0)
 [PerRendererData] _StageScenery ("本章场景原画",2D)="black"{}
 [PerRendererData] _SceneryRect ("场景图集矩形",Vector)=(0,0,0,0)
 [PerRendererData] _ShellScale ("舞台与原画的比例",Float)=1
 _Overlay ("外部魔法光晕",Float)=0
 _Intensity ("特效强度",Range(0,3))=1.4
 _BeamWidth ("十字光核半宽（局部UV）",Range(.008,.12))=.045
 _BeamGlowWidth ("十字辉光宽度（局部UV）",Range(.025,.25))=.14
 _BeamBrightness ("十字亮度",Range(.2,5))=2.8
 _BeamLength ("十字半长（局部UV）",Range(.2,.5))=.47
 _AuraScale ("圣光范围（身体倍率）",Range(1,2.5))=1.8
 _Detail ("噪声/纹理密度",Range(2,32))=12
 _RimWidth ("边缘宽度",Range(.005,.1))=.03
 _Primary ("主色",Color)=(.3,.65,1,1)
 _Secondary ("高光",Color)=(1,1,1,1)
 [HideInInspector] _RendererColor ("RendererColor",Color)=(1,1,1,1)
 [HideInInspector] _Flip ("Flip",Vector)=(1,1,1,1)
 [PerRendererData] _AlphaTex ("ExternalAlpha",2D)="white"{}
 [PerRendererData] _EnableExternalAlpha ("ExternalAlphaEnabled",Float)=0
 }
 SubShader {
 Tags {"Queue"="Transparent" "RenderType"="Transparent" "CanUseSpriteAtlas"="True"}
 Cull Off ZWrite Off Lighting Off Blend One OneMinusSrcAlpha
 Pass {
 CGPROGRAM
 #pragma target 3.0
 #pragma vertex SpriteVert
 #pragma fragment ShowcaseFrag
 #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
 #include "BossDeathCommon.cginc"
 #define SHOWCASE_CHAPTER 6
 #include "BossShowcaseStage.cginc"
 ENDCG
 }
 }
}
