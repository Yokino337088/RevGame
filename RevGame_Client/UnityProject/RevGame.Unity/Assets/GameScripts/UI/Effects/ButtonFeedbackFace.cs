using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>只修饰按钮的子图网格。指针和键盘事件仍交给父按钮，避免子图截获点击。</summary>
    [DisallowMultipleComponent]
    internal sealed class ButtonFeedbackFace : BaseMeshEffect
    {
        /// <summary>拥有这块图面的按钮。复制按钮或换肤时由当前实例重新绑定。</summary>
        internal ButtonFeedback Owner { get; set; }

        /// <summary>把本次绘制的顶点交给仍在使用这块图面的按钮，隐藏和回池时输出原图。</summary>
        public override void ModifyMesh(VertexHelper vertices)
        {
            if (IsActive() && Owner != null)
            {
                Owner.Paint(graphic, vertices);
            }
        }
    }
}
