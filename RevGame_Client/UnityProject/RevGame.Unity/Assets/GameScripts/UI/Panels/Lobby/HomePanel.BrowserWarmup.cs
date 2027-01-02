using RevGame.View;
using Revolution;

namespace RevGame.UI
{
    /// <summary>原浏览器预热也交给菜单队列，避免与其他平台的同键预取重复。</summary>
    public sealed partial class HomePanel
    {
        /// <summary>按本轮大厅生命周期预取入口和书页，切换宿主后释放。</summary>
        private FrontPanelWarmup _menuWarmup;

        /// <summary>玩家操作优先，切换模式、确认或打开书本时不再启动另一项后台工作。</summary>
        internal bool CanWarmEntries => !_openingBook && _loadingModeLabel == null &&
            _quitPrompt?.IsOpen != true && _modeError?.IsOpen != true && RevUI.TopOf(RevUILayer.Popup) == null;

        /// <summary>从当前尚未退出的大厅转交告别立绘，正常确认时序不变。</summary>
        internal GamePortraitScope TakeQuitPortrait()
        {
            return _menuWarmup?.TakeQuitPortrait();
        }

        /// <summary>普通浏览器保留入口引用，其他平台只短暂预取一次。</summary>
        internal static bool WarmBrowserEntry
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
                return true;
#else
                return false;
#endif
            }
        }
    }
}
