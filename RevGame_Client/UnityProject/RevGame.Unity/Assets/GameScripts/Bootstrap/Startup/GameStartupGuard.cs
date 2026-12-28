using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>
    /// 不依赖游戏的图集、字体、材质和 RevUI。正式遮罩就绪即停用，大厅交付成功即销毁。
    /// 这里仅显示本机恢复的进展。请求救援只改变下一次启动选择，不在存活的场景中强换资源。
    /// </summary>
    internal sealed class GameStartupGuard : MonoBehaviour
    {
        /// <summary>只记录玩家主动发出的恢复请求，不能指定文件或远端地址。</summary>
        private const string RescueKey = "RevGame.Boot.RestoreBuiltin.v2";
        /// <summary>本机离线缓存准备比例，PC 没有转码阶段。</summary>
        private float _progress;
        /// <summary>正式加载遮罩或大厅不能正常交付时才显示错误和操作按钮。</summary>
        private bool _failed;
        /// <summary>避免重入写入恢复标记。</summary>
        private bool _restart;
        /// <summary>本机系统字体，仅在启动期间使用。</summary>
        private Font _font;
        /// <summary>无系统中文字体时保留英文退路。</summary>
        private bool _chinese;
        /// <summary>在 OnGUI 内构造一次，避免持有正式菜单样式。</summary>
        private GUIStyle _label;
        /// <summary>玩家可在正式资源加载前按住 Shift 或双指触屏进入内置版本。</summary>
        internal bool Requested => PlayerPrefs.GetInt(RescueKey, 0) == 1 ||
            Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) || Input.touchCount >= 2;

        /// <summary>本次本机装配完成后再消费请求，启动被中断时仍可在下一次继续救援。</summary>
        internal void Accepted()
        {
            if (PlayerPrefs.HasKey(RescueKey))
            {
                PlayerPrefs.DeleteKey(RescueKey);
                PlayerPrefs.Save();
            }
        }

        /// <summary>更新本地缓存准备的进度，不启动网络任务。</summary>
        internal void Progress(float value)
        {
            _progress = Mathf.Clamp01(value);
        }

        /// <summary>正式遮罩接手。直到首屏确认以前仍可重新显示救援操作。</summary>
        internal void Dismiss()
        {
            enabled = false;
        }

        /// <summary>即使正式界面无法打开，也能让玩家恢复到随包的资源与代码。</summary>
        internal void Failed()
        {
            _failed = true;
            enabled = true;
        }

        /// <summary>画纯色条时仅使用引擎自带白纹理，不向游戏资源系统索取任何文件。</summary>
        private static void Fill(Rect bounds, Color tint)
        {
            GUI.color = tint;
            GUI.DrawTexture(bounds, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        /// <summary>独立安全界面只在本机恢复和启动失败阶段工作，无常驻 Update 或战斗绘制。</summary>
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
                GUI.Label(new Rect(0, y - 82 * unit, width, 46 * unit), _chinese ? "围棋大作战" : "RevGame", _label);
                _label.fontSize = Mathf.Max(11, Mathf.RoundToInt(15f * unit));
                if (_failed)
                {
                    string message = _chinese ? "无法完成本地加载，请恢复内置版本后重新打开游戏。" :
                        "Local load failed. Restore the built-in version and restart.";
                    if (_restart)
                    {
                        message = _chinese ? "已记录恢复请求，请退出并重新打开游戏。" : "Close and restart to use built-in content.";
                    }
                    GUI.Label(new Rect(0, y - 35 * unit, width, 50 * unit), message, _label);
                    var button = new Rect(x - 110 * unit, y + 30 * unit, 220 * unit, 46 * unit);
                    Fill(button, new Color(.06f, .43f, .37f));
                    string caption = _restart ? (_chinese ? "退出游戏" : "Quit") : (_chinese ? "恢复内置版本" : "Restore");
                    if (GUI.Button(button, caption, _label))
                    {
                        if (_restart)
                        {
                            Application.Quit();
                            return;
                        }
                        PlayerPrefs.SetInt(RescueKey, 1);
                        PlayerPrefs.Save();
                        _restart = true;
                    }
                    return;
                }
                Fill(new Rect(x - 126 * unit, y, 252 * unit, 4 * unit), new Color(.16f, .33f, .32f));
                Fill(new Rect(x - 126 * unit, y, 252 * unit * _progress, 4 * unit), new Color(.58f, .92f, .8f));
                GUI.Label(new Rect(0, y + 16 * unit, width, 34 * unit), _chinese ? "正在准备本地资源" : "Preparing local content", _label);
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
