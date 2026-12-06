using System;
using UnityEngine;

namespace RevGame.Data
{
    /// <summary>收藏书按章节顺序配置标题和对白，完成通关记录后显示对应对白。</summary>
    public sealed class YayaMemoryBook : ScriptableObject
    {
        /// <summary>集中处理章节，供配置装配调用。</summary>
        [Serializable]
        public sealed class Chapter
        {
            /// <summary>保存标题，供配置装配读取。</summary>
            public string Title;
            /// <summary>保存说明文字，供配置装配读取。</summary>
            [TextArea(2, 4)] public string Caption;
        }

        /// <summary>保存章节的一组值，由配置装配按索引使用。</summary>
        public Chapter[] Chapters;
    }
}
