// ============================================================
// RevTaRenderInput.cs —— 技术美术窗口与自动化共用的参数
//
// 【为什么】同一个 Pass、时间点与输出尺寸需要能在人手和 AI 之间复现。
// ============================================================
using System;

namespace Revolution.Editor
{
    /// <summary>按工程路径选择一份 Shader 或材质，供编辑器检查或离屏绘制。</summary>
    [Serializable]
    public class RevTaSourceInput
    {
        /// <summary>Assets 或 Packages 下的 Shader、Shader Graph 或材质资产路径。</summary>
        public string source;
    }

    /// <summary>在独立 UV 平面上绘制指定 Pass 的设置。窗口和自动化传入同样的值。</summary>
    [Serializable]
    public class RevTaRenderInput : RevTaSourceInput
    {
        /// <summary>单帧像素宽度，默认 256。</summary>
        [RevAutomationOptional] public int width = 256;

        /// <summary>单帧像素高度，默认 144。</summary>
        [RevAutomationOptional] public int height = 144;

        /// <summary>从零数起的材质 Pass，默认取第一个。</summary>
        [RevAutomationOptional] public int pass;

        /// <summary>要替换材质输入的贴图路径，留空沿用材质参数。</summary>
        [RevAutomationOptional] public string inputTexture;

        /// <summary>额外贴图写入的 Shader 属性名，默认常见的 _MainTex。</summary>
        [RevAutomationOptional] public string textureProperty = "_MainTex";

        /// <summary>使用线性数据通道，导入时关闭 sRGB；默认保存供显示的颜色。</summary>
        [RevAutomationOptional] public bool linear;

        /// <summary>用于手动驱动动效的 Float 或 Range 属性。留空保持材质值，Unity 内建 _Time 不可当作此属性。</summary>
        [RevAutomationOptional] public string timeProperty;

        /// <summary>传给动效属性的首帧时间，单位秒，默认为零。</summary>
        [RevAutomationOptional] public float time;
    }

    /// <summary>输出单张 PNG 或一段动画图集。使用确定的采样时间和格子布局。</summary>
    [Serializable]
    public sealed class RevTaBakeInput : RevTaRenderInput
    {
        /// <summary>要保存和导入的 Assets 下 PNG 路径。</summary>
        public string output;

        /// <summary>允许更新已有 PNG，导入保留原资产 GUID。默认遇到旧文件即拒绝。</summary>
        [RevAutomationOptional] public bool overwrite;

        /// <summary>1 表示静态纹理，2 到 64 表示一个循环中的等间距采样帧。</summary>
        [RevAutomationOptional] public int frames = 1;

        /// <summary>循环时长，单位秒。采样舍去与循环开头重合的最后一个时刻。</summary>
        [RevAutomationOptional] public float duration = 1f;

        /// <summary>图集列数，默认四列，帧数不足时少排几列。</summary>
        [RevAutomationOptional] public int columns = 4;

        /// <summary>各帧四边重复的边缘像素数，防止双线性采样碰到相邻帧。</summary>
        [RevAutomationOptional] public int padding = 2;
    }

    /// <summary>输出资产与运行时采样需要的格子和时间参数。</summary>
    [Serializable]
    public sealed class RevTaBakeResult
    {
        /// <summary>导入后的 PNG 资产路径。</summary>
        public string output;

        /// <summary>收入版本库的 PNG 文件字节数。</summary>
        public int fileBytes;

        /// <summary>图集像素宽度。</summary>
        public int width;

        /// <summary>图集像素高度。</summary>
        public int height;

        /// <summary>独立帧的内容宽度，不含四边重复像素。</summary>
        public int frameWidth;

        /// <summary>独立帧的内容高度，不含四边重复像素。</summary>
        public int frameHeight;

        /// <summary>图集中的有效帧数。</summary>
        public int frames;

        /// <summary>图集列数。从 Unity UV 左下角起按行放置。</summary>
        public int columns;

        /// <summary>图集行数。最后一行不足的格子全透明。</summary>
        public int rows;

        /// <summary>每格四边重复的像素数，单帧纹理为零。</summary>
        public int padding;

        /// <summary>首帧采样的时间点，单位秒。</summary>
        public float startTime;

        /// <summary>相邻采样点的间距，单位秒；单帧为零。</summary>
        public float frameStep;

        /// <summary>颜色纹理为真；线性数据纹理为假。</summary>
        public bool srgb;
    }
}
