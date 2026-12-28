using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>
    /// 只有原版 Loading 无法接手故障，或需要放弃外部版本时才创建。正常启动不创建遮罩、字体或 OnGUI。
    /// </summary>
    internal sealed class GameStartupGuard : MonoBehaviour
    {
        /// <summary>只记录玩家主动发出的恢复请求，不能指定文件或远端地址。</summary>
        private const string RescueKey = "RevGame.Boot.RestoreBuiltin.v2";
        /// <summary>只有实际挂载了外部版本才可以恢复内置。首次安装失败时不能诱导玩家反复恢复自己。</summary>
        private bool _canRestore;
        /// <summary>排错文本只显示当前失败阶段、异常类型和消息。较长的原因可以直接复制。</summary>
        private string _detail;
        /// <summary>避免重入写入恢复标记。</summary>
        private bool _restart;
        /// <summary>本机系统字体，仅在启动期间使用。</summary>
        private Font _font;
        /// <summary>无系统中文字体时保留英文退路。</summary>
        private bool _chinese;
        /// <summary>在 OnGUI 内构造一次，避免持有正式菜单样式。</summary>
        private GUIStyle _label;
        /// <summary>玩家可在正式资源加载前按住 Shift 或双指触屏进入内置版本。</summary>
        internal static bool Requested => PlayerPrefs.GetInt(RescueKey, 0) == 1 ||
            Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) || Input.touchCount >= 2;

        /// <summary>本次本机装配完成后再消费请求，启动被中断时仍可在下一次继续救援。</summary>
        internal static void Accepted()
        {
            if (PlayerPrefs.HasKey(RescueKey))
            {
                PlayerPrefs.DeleteKey(RescueKey);
                PlayerPrefs.Save();
            }
        }

        /// <summary>设置首次绘制需要的失败信息。禁止在已有句柄的进程中强行换包。</summary>
        internal void Show(string detail, bool canRestore)
        {
            _detail = detail;
            _canRestore = canRestore;
        }

        /// <summary>画纯色条时仅使用引擎自带白纹理，不向游戏资源系统索取任何文件。</summary>
        private static void Fill(Rect bounds, Color tint)
        {
            GUI.color = tint;
            GUI.DrawTexture(bounds, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        /// <summary>独立安全界面只在启动失败阶段工作，无常驻 Update 或战斗绘制。</summary>
        private void OnGUI()
        {
            if (_label == null)
            {
                _font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Noto Sans CJK SC", "Droid Sans Fallback" }, 32);
                _chinese = _font != null && _font.HasCharacter('棋');
                _label = new GUIStyle(GUI.skin.label)
                {
                    font = _chinese ? _font : GUI.skin.font,
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = true
                };
                _label.normal.textColor = new Color(1f, .97f, .87f);
            }
            var previous = GUI.color;
            int depth = GUI.depth;
            try
            {
                GUI.depth = -10000;
                float width = Screen.width;
                float height = Screen.height;
                float unit = Mathf.Min(width / 640f, height / 360f);
                float x = width * .5f;
                float y = height * .5f;
                Fill(new Rect(0f, 0f, width, height), new Color(.045f, .186f, .185f));
                _label.fontSize = Mathf.Max(12, Mathf.RoundToInt(24f * unit));
                GUI.Label(new Rect(0, y - 144 * unit, width, 46 * unit), _chinese ? "围棋大作战" : "RevGame", _label);
                _label.fontSize = Mathf.Max(11, Mathf.RoundToInt(15f * unit));
                string message = _chinese ? "本地加载失败，请复制错误信息后重启。" : "Local startup failed. Copy the error and restart.";
                if (_canRestore)
                {
                    message = _chinese ? "更新版本未能启动，可恢复内置版本后重启。" : "Restore the built-in version and restart.";
                }
                if (_restart)
                {
                    message = _chinese ? "已记录恢复请求，请退出并重新打开游戏。" : "Close and restart to use built-in content.";
                }
                GUI.Label(new Rect(0, y - 98 * unit, width, 36 * unit), message, _label);
                _label.fontSize = Mathf.Max(11, Mathf.RoundToInt(13f * unit));
                GUI.Label(new Rect(x - 286 * unit, y - 62 * unit, 572 * unit, 120 * unit), _detail, _label);
                var copy = new Rect(x - 228 * unit, y + 80 * unit, 210 * unit, 46 * unit);
                Fill(copy, new Color(.08f, .32f, .31f));
                if (GUI.Button(copy, _chinese ? "复制错误信息" : "Copy error", _label))
                {
                    GUIUtility.systemCopyBuffer = _detail;
                }
                var button = new Rect(x + 18 * unit, y + 80 * unit, 210 * unit, 46 * unit);
                Fill(button, new Color(.06f, .43f, .37f));
                bool quit = !_canRestore || _restart;
                string caption = quit ? (_chinese ? "退出游戏" : "Quit") : (_chinese ? "恢复内置版本" : "Restore");
                if (GUI.Button(button, caption, _label))
                {
                    if (quit)
                    {
                        Application.Quit();
                        return;
                    }
                    PlayerPrefs.SetInt(RescueKey, 1);
                    PlayerPrefs.Save();
                    _restart = true;
                }
            }
            finally
            {
                GUI.color = previous;
                GUI.depth = depth;
            }
        }

        /// <summary>退出本次启动后释放自己创建的系统字体，不销毁 Unity 皮肤自带资产。</summary>
        private void OnDestroy()
        {
            if (_font != null)
            {
                Destroy(_font);
            }
        }
    }
}
