namespace RevGame.Core
{
    /// <summary>局外界面向网页申请物理像素画布。大厅和每个覆盖层独立持有，其他宿主按原生窗口绘制。</summary>
    public static class GameWebBackgroundPixels
    {
        /// <summary>大厅固定占用零号；其余申请使用非零的 Unity 对象实例编号。</summary>
        public const int Lobby = 0;

        /// <summary>在进入或退出画面时提交同一持有者的状态。重复撤销安全，关闭旧面板不会清掉新面板的申请。</summary>
        public static void Set(int owner, bool enabled)
        {
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
            RevGame_SetNativeBackgroundPixels(owner, enabled ? 1 : 0);
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
        /// <summary>仅发给本 Player 的浏览器画布，网页负责应用请求并协调战斗像素档。</summary>
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void RevGame_SetNativeBackgroundPixels(int owner, int enabled);
#endif
    }
}
