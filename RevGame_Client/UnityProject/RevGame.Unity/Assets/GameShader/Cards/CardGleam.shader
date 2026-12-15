// CardGleam —— 手牌和圣坛选阵牌共用圆边木面与柔光，悬停或触摸时才显示细亮芯。
// 参数在GameRes/Material中编辑；UV1由ArcaneImageCoordinates提供，UV0始终用于原图采样。
Shader "RevGame/UI/CardGleam"
{
    Properties
    {
        [PerRendererData] _MainTex ("原图（由UI或Sprite提供）", 2D) = "white" {}
        _Color ("整体颜色", Color) = (1,1,1,1)
        _GlowColor ("反光颜色", Color) = (1,0.8,0.38,1)
        _Strength ("木纹深浅", Range(0,1)) = 0.22
        // 兼容通用材质生成器的写入，卡面反光只跟随指针。
        [HideInInspector] _Speed ("旧版速度", Range(0,1)) = 0.15
        // 静置木漆的宽反光和指针交互亮芯独立调节，两者的强度均为 0～1。
        _WoodSatin ("手牌静置木漆柔光", Range(0,1)) = 0.84
        _WoodSheen ("手牌交互亮光", Range(0,1)) = 0.84
        // 共用生成器仍接受旧的背景混合参数，卡面保留原图采样比例。
        [HideInInspector] _ArtBlend ("原画混合比例", Range(0,1)) = 1
        // 以下与UGUI默认Shader一致，供Mask/RectMask2D及图集批处理使用。
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "CanUseSpriteAtlas"="True" "PreviewType"="Plane" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #define ARCANE_CARD
            #include "../Common/ArcaneUI.cginc"
            ENDCG
        }
    }
    Fallback "UI/Default"
}
