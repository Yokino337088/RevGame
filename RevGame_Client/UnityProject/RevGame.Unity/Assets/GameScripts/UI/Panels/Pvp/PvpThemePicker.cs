using System;
using RevGame.UI;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>菜单与局内共享的画境选择器。每个面板仅在绑定时创建一次，子控件跟随面板销毁。</summary>
    internal sealed class PvpThemePicker
    {
        /// <summary>只记录本机玩家的选择，缺省使用绢本水墨。</summary>
        private const string Preference = "RevGame.Pvp.InkLandscape";
        /// <summary>控件来自同一份矢量合图，UV 按源稿左上角像素换算。</summary>
        private readonly Texture2D _sheet;
        /// <summary>仅对局持有即时换景回调，菜单选择留到下一局生效。</summary>
        private readonly Action<bool> _onSelect;
        /// <summary>全屏遮罩和两张卡片共用的根，关闭时一并解除射线拦截。</summary>
        private readonly RectTransform _overlay;
        /// <summary>局内齿轮先打开的小窗。</summary>
        private readonly RectTransform _settings;
        /// <summary>两张主题预览所在的卡片。</summary>
        private readonly RectTransform _choices;
        /// <summary>选择时把使用中标记对齐当前预览。</summary>
        private readonly RectTransform _badge;
        /// <summary>入口随原菜单或棋局状态控制可见性。</summary>
        internal readonly GameObject Launcher;
        /// <summary>本地配置在进局和开窗时读取，不逐帧查询。</summary>
        internal static bool InkSelected => PlayerPrefs.GetInt(Preference, 1) != 0;
        /// <summary>遮罩可见时阻断底层棋盘的手动输入。</summary>
        internal bool Visible => _overlay.gameObject.activeSelf;
        /// <summary>点选当帧仍拦截触摸抬起事件，防止同一次点击落子。</summary>
        private int _closedFrame = -1;
        /// <summary>选择已提交时拦截重复点按，遮罩仍在，直至卡片完全退出。</summary>
        private bool _retiring;
        /// <summary>棋盘输入在窗口关闭的下一帧恢复。</summary>
        internal bool BlocksBoard => Visible || _closedFrame == Time.frameCount;

        /// <summary>在安全框内装配矢量按钮和弹窗，入口直达选择，局内先到设置。</summary>
        internal PvpThemePicker(Transform parent, Texture2D sheet, Action<bool> onSelect = null)
        {
            _sheet = sheet;
            _onSelect = onSelect;
            bool battle = onSelect != null;
            RectTransform launcher = battle
                ? Picture("themeSettings", parent, 1020, 558, 104, 104, 856, 462)
                : Picture("switchTheme", parent, 638, 558, 364, 104, 643, 421);
            Launcher = launcher.gameObject;
            Click(launcher, Open);
            _overlay = PvpTutorialControls.Rect("themeOverlay", parent, 0, 0, 1, 1);
            var veil = PvpTutorialControls.Rect(GameMobileLayout.ViewportVeil, _overlay, 0, 0, 1, 1);
            veil.gameObject.AddComponent<Image>().color = new Color32(10, 34, 34, 158);
            Click(veil, Dismiss);
            if (battle)
            {
                _settings = Picture("settings", _overlay, 0, 560, 624, 300, 0, 0);
                Click(Picture("switchTheme", _settings, 638, 558, 364, 104, 0, -42), ShowChoices);
                Hotspot(_settings, "close", 250, 90, 84, 84, Dismiss);
            }
            _choices = Picture("choices", _overlay, 0, 0, 1152, 540, 0, 0);
            Hotspot(_choices, "close", 509, 207, 84, 84, Dismiss);
            Hotspot(_choices, "ink", -268, -32, 492, 346, () => Select(true));
            Hotspot(_choices, "temple", 268, -32, 492, 346, () => Select(false));
            _badge = Picture("current", _choices, 644, 686, 168, 66, 0, 101);
            _badge.GetComponent<RawImage>().raycastTarget = false;
            _overlay.gameObject.SetActive(false);
        }

        /// <summary>固定像素切片按设计坐标定位，交由父级安全框缩放。</summary>
        private RectTransform Picture(string name, Transform parent, int x, int y, int width, int height, int cx, int cy)
        {
            RectTransform rect = Center(name, parent, cx, cy, width, height);
            RawImage image = rect.gameObject.AddComponent<RawImage>();
            image.texture = _sheet;
            image.uvRect = new Rect(x / 1152f, 1 - (y + height) / 1024f, width / 1152f, height / 1024f);
            return rect;
        }

        /// <summary>以父节点中心为原点定位，与对局顶栏使用相同的基准。</summary>
        private static RectTransform Center(string name, Transform parent, int x, int y, int width, int height)
        {
            RectTransform rect = PvpTutorialControls.Rect(name, parent, .5f, .5f, .5f, .5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
            return rect;
        }

        /// <summary>卡片中的点击区复用已绘制的文字和图案，避免遮挡预览。</summary>
        private static void Hotspot(Transform parent, string name, int x, int y, int width, int height, UnityAction action)
        {
            RectTransform rect = Center(name, parent, x, y, width, height);
            rect.gameObject.AddComponent<Image>().color = Color.clear;
            Click(rect, action);
        }

        /// <summary>为当次装配的节点注册唯一点击回调，复用面板时不重复订阅。</summary>
        private static void Click(RectTransform rect, UnityAction action)
        {
            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = rect.GetComponent<Graphic>();
            button.onClick.AddListener(action);
        }

        /// <summary>打开前将弹窗置于其他运行期 HUD 之上。</summary>
        private void Open()
        {
            _retiring = false;
            _overlay.SetAsLastSibling();
            _overlay.gameObject.SetActive(true);
            if (_settings == null)
            {
                ShowChoices();
                return;
            }
            _settings.gameObject.SetActive(true);
            _choices.gameObject.SetActive(false);
            FrontMotion.Enter(_settings, "pop");
        }

        /// <summary>两处入口每次都按当前偏好定位角标。</summary>
        private void ShowChoices()
        {
            if (_retiring)
            {
                return;
            }
            if (_settings != null)
            {
                _settings.gameObject.SetActive(false);
            }
            _badge.anchoredPosition = new Vector2(InkSelected ? -415 : 121, 101);
            _choices.gameObject.SetActive(true);
            FrontMotion.Enter(_choices, "pop");
        }

        /// <summary>主动收起时只移动卡片，全幅遮罩和原菜单始终留在原位。</summary>
        private void Dismiss()
        {
            if (!Visible || _retiring)
            {
                return;
            }
            _retiring = true;
            FrontMotion.Exit(_choices.gameObject.activeSelf ? _choices : _settings, "pop", Close);
        }

        /// <summary>关闭时取消遮罩，避免面板再次显示时沿用上次弹窗。</summary>
        internal void Close()
        {
            _retiring = false;
            if (Visible)
            {
                _overlay.gameObject.SetActive(false);
                _closedFrame = Time.frameCount;
            }
        }

        /// <summary>按钮和 GM 共用提交入口，重复选择只收起面板。</summary>
        private void Select(bool ink)
        {
            if (_retiring)
            {
                return;
            }
            Dismiss();
            if (ink == InkSelected)
            {
                return;
            }
            PlayerPrefs.SetInt(Preference, ink ? 1 : 0);
            PlayerPrefs.Save();
            _onSelect?.Invoke(ink);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>查询、打开、选择和收起均使用真实面板状态，可由 GM 恢复先前选择。</summary>
        internal string Inspect(int command)
        {
            if (command == 0 || command == 1)
            {
                Select(command == 1);
            }
            else if (command == 2)
            {
                Open();
            }
            else if (command == 3)
            {
                Close();
            }
            else if (command == 4)
            {
                Open();
                ShowChoices();
            }
            else if (command != -1)
            {
                throw new ArgumentOutOfRangeException(nameof(command));
            }
            return (InkSelected ? "水墨山水" : "希腊神殿") + (Visible ? (_choices.gameObject.activeSelf ? " 选择中" : " 设置中") : " 已收起");
        }
#endif
    }
}
