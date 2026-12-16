using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>内置管线的最终图像入口，只挂在手动画质临时创建的输出相机上。</summary>
    internal sealed class GameWorldPresenter : MonoBehaviour
    {
        /// <summary>创建相机的画质控制器。释放时断开引用，避免旧相机接管新档位。</summary>
        internal GameManualWorldScale Owner { get; set; }

        /// <summary>使用引擎本次指定的目的缓冲。没有控制器时仍按图像效果契约完成输出。</summary>
        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (Owner == null)
            {
                Graphics.Blit(source, destination);
                return;
            }
            Owner.Present(source, destination);
        }
    }
}
