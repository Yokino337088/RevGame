using UnityEngine;

namespace RevGame.Data
{
    /// <summary>原画各图层使用同一画布坐标，按远景、人物与前景叠放。</summary>
    public sealed class YayaMemoryPageArt : ScriptableObject
    {
        /// <summary>配置装配为背景使用的贴图。</summary>
        public Texture2D Backdrop;
        /// <summary>配置装配为氛围使用的贴图。</summary>
        public Texture2D Atmosphere;
        /// <summary>配置装配为接触阴影使用的贴图。</summary>
        public Texture2D ContactShadow;
        /// <summary>配置装配为施法使用的贴图。</summary>
        public Texture2D Cast;
        /// <summary>配置装配为前景使用的贴图。</summary>
        public Texture2D Foreground;
    }
}
