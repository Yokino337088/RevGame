using System.Collections.Generic;
using RevGame.Services;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
using Ink = RevGame.UI.SettingsInk.Style;

namespace RevGame.UI
{
    /// <summary>复用声音页的九宫格、字体和关闭入口。两个分页都归同一 Part，切页不重新暂停或关闭游戏。</summary>
    public abstract partial class AudioSettingsPart
    {
        /// <summary>档位编号直接对应 RevVisualLevel，翻译只在界面内使用。</summary>
        private static readonly string[] QualityNames = { "自动", "流畅", "均衡", "高清" };
        /// <summary>特效独立选择，低档不限制显示帧率。</summary>
        private static readonly string[] EffectNames = { "自动", "低", "中", "高" };
        /// <summary>四个装饰开关和可选的 Windows 桌面同步。</summary>
        private static readonly string[] FeatureNames = { "动态背景", "伤害数字", "屏幕震动", "技能闪光", "垂直同步" };
        /// <summary>统一使用纸面墨色。</summary>
        private static readonly Color DarkInk = new Color32(49, 58, 47, 255);
        /// <summary>青玉强调色。</summary>
        private static readonly Color JadeInk = new Color32(21, 89, 72, 255);
        /// <summary>当前宿主的画面设置。按打开期订阅。</summary>
        private RevVisualSettings _visual;
        /// <summary>原有音量和重放控件保留原路径，切页只改可见性。</summary>
        private readonly List<GameObject> _generalControls = new List<GameObject>();
        /// <summary>两个分页和两行档位按钮，绘制选择高亮。</summary>
        private readonly SettingsInk[] _choices = new SettingsInk[10];
        /// <summary>设置页滑动开关的封闭图形。</summary>
        private readonly SettingsInk[] _switches = new SettingsInk[5];
        /// <summary>画面页整体显隐，保留按钮监听与布局。</summary>
        private RectTransform _visualPage;
        /// <summary>设备推荐、当前效果、交帧策略和注释。</summary>
        private Text _recommend, _effective, _cadence, _visualHint;
        /// <summary>所有标签沿用设置预制体持有的字体引用。</summary>
        private Font _bookFont;
        /// <summary>旧版显示卡的实际可用性，由平台决定。</summary>
        private bool _hasDisplay;

        /// <summary>只在创建面板时搭建两页；不替换现有绑定，关闭时随原预制体释放。</summary>
        private void BuildSettingsPages(RevVisualSettings visual, bool sync, bool windowModes)
        {
            _visual = visual;
            _hasDisplay = _displayModes.activeSelf;
            _bookFont = _volumeText.font;
            _card.sizeDelta = new Vector2(1160, 816);
            _card.anchoredPosition = Vector2.zero;
            foreach (RectTransform control in _card)
            {
                if (control.name != "btnClose" && control.name != "title")
                {
                    _generalControls.Add(control.gameObject);
                }
            }
            Locate(_card, "btnClose", 469, 326);
            var title = _card.Find("title").GetComponent<Text>();
            title.rectTransform.sizeDelta = new Vector2(220, 72);
            title.rectTransform.anchoredPosition = new Vector2(-345, 326);
            title.text = "游戏设置";
            title.color = DarkInk;
            title.fontSize = 43;
            Draw(_card, Ink.Stones, -480, 326, 72, 70);
            _choices[0] = Pick(_card, "tabGeneral", "声音与通用", -73, 326, 222, 68, () => SelectPage(false));
            _choices[1] = Pick(_card, "tabVisual", "画面与特效", 173, 326, 222, 68, () => SelectPage(true));
            Draw(_card, Ink.Rule, 0, 267, 1042, 16);
            LayoutAudio(windowModes);

            _visualPage = Node(_card, "visualPage", 0, 0, 1100, 800);
            _recommend = Label(_visualPage, "", -325, 214, 370, 48, 26, JadeInk, TextAnchor.MiddleLeft);
            _effective = Label(_visualPage, "", 179, 214, 655, 48, 26, DarkInk, TextAnchor.MiddleRight);
            AddLevelRow(false, 130);
            AddLevelRow(true, 36);
            AddSwitch(0, -267, -72, Ink.Mountain);
            AddSwitch(1, 267, -72, Ink.Number);
            AddSwitch(2, -267, -164, Ink.Shake);
            AddSwitch(3, 267, -164, Ink.Star);
            if (sync)
            {
                AddSwitch(4, -267, -256, Ink.Sync);
            }
            _cadence = Label(_visualPage, "", sync ? 267 : 0, -256, sync ? 502 : 1036, 60, 27, JadeInk);
            Draw(_visualPage, Ink.Rule, 0, -301, 1036, 18);
            _visualHint = Label(_visualPage, "", -164, -343, 692, 56, 23, DarkInk, TextAnchor.MiddleLeft);
            var reset = Pick(_visualPage, "btnResetVisual", "恢复自动推荐", 353, -341, 310, 61, ResetVisualChoices);
            reset.Configure(Ink.Gold);
            SelectPage(false);
        }

        /// <summary>声音页保留拖动、试听、静音和重放，桌面显示组仍在原来的层级。</summary>
        private void LayoutAudio(bool windowModes)
        {
            float offset = _hasDisplay ? 0f : -55f;
            Locate(_card, "bgmLabel", -373, 189 + offset);
            Locate(_card, "volumeText", 407, 189 + offset);
            Locate(_card, "sldBgm", 0, 135 + offset, 873);
            Locate(_card, "sfxLabel", -373, 65 + offset);
            Locate(_card, "sfxVolumeText", 407, 65 + offset);
            Locate(_card, "sldSfx", 0, 11 + offset, 873);
            foreach (var name in new[] { "sldBgm", "sldSfx" })
            {
                if (_card.Find(name) is RectTransform slider)
                {
                    // 同步扩展滑块行程和固定在原点的裁剪填充，避免音量值与图形脱节。
                    Locate(slider, "fillArea", 0, 0, 837);
                    Locate(slider, "handleArea", 0, 0, 837);
                    if (slider.Find("fillArea/clip/fill") is RectTransform fill)
                    {
                        fill.sizeDelta = new Vector2(873, 0);
                    }
                }
            }
            Locate(_card, "tglMute", -340, -80 + offset);
            Locate(_card, "tglCampaignStoryReplay", -340, -158 + offset);
            Locate(_card, "btnPreviewSfx", 372, -80 + offset, 204);
            Locate(_card, "btnDefault", 372, -158 + offset, 204);
            Locate(_card, "help", 0, -353);
            var modes = (RectTransform)_displayModes.transform;
            modes.GetComponent<Image>().enabled = false;
            var backing = Draw(modes, Ink.Paper, 0, 0, 1010, windowModes ? 148 : 86);
            backing.transform.SetAsFirstSibling();
            modes.anchoredPosition = new Vector2(0, -268);
            modes.sizeDelta = new Vector2(1010, windowModes ? 148 : 86);
            if (windowModes)
            {
                Locate(modes, "btnWindowed", 35, 33);
                Locate(modes, "btnFullscreen", 292, 33);
                Locate(modes, "displayModeLabel", -326, 33);
                Locate(modes, "tglVerticalSync", -291, -37);
                Locate(modes, "verticalSyncStatus", 237, -37);
            }
        }

        /// <summary>在原有中点锚位上放置控件，允许缺少音效滑杆的早期设置资源。</summary>
        private static void Locate(RectTransform parent, string name, float x, float y, float width = 0)
        {
            if (parent.Find(name) is RectTransform rect)
            {
                rect.anchoredPosition = new Vector2(x, y);
                if (width > 0)
                {
                    rect.sizeDelta = new Vector2(width, rect.sizeDelta.y);
                }
            }
        }

        /// <summary>每一行使用独立的取值和持久化回调。</summary>
        private void AddLevelRow(bool effects, float y)
        {
            Draw(_visualPage, Ink.Paper, 0, y, 1036, 83);
            Draw(_visualPage, effects ? Ink.Star : Ink.Mountain, -465, y, 44, 44);
            Label(_visualPage, effects ? "特效质量" : "画面清晰度", -306, y, 221, 56, 30, DarkInk, TextAnchor.MiddleLeft);
            for (int i = 0; i < 4; i++)
            {
                int index = i;
                _choices[(effects ? 6 : 2) + i] = Pick(_visualPage, (effects ? "effects" : "quality") + i,
                    (effects ? EffectNames : QualityNames)[i], -98 + 171 * i, y + 1, 156, 59, () =>
                    {
                        var choice = _visual.Choice;
                        var level = (RevVisualLevel)index;
                        _visual.Set(new RevVisualOptions(effects ? choice.Quality : level, effects ? level : choice.Effects, choice.Muted));
                    });
            }
        }

        /// <summary>整行都是触控区域，开关同时用方向、对勾和颜色反馈状态。</summary>
        private void AddSwitch(int index, float x, float y, Ink symbol)
        {
            var plate = Draw(_visualPage, Ink.Paper, x, y, 502, 78);
            plate.name = "switch" + index;
            plate.raycastTarget = true;
            var button = plate.gameObject.AddComponent<Button>();
            button.targetGraphic = plate;
            Draw(plate.rectTransform, symbol, -198, 0, 42, 42);
            Label(plate.rectTransform, FeatureNames[index], -37, 0, 230, 60, 29, DarkInk, TextAnchor.MiddleLeft);
            _switches[index] = Draw(plate.rectTransform, Ink.Switch, 167, 0, 90, 46);
            button.onClick.AddListener(() =>
            {
                if (index == 4)
                {
                    var display = RevServices.GetRequired<GameDisplaySettings>();
                    display.SetVerticalSync(!display.VerticalSyncEnabled);
                    return;
                }
                var feature = (RevVisualMute)(1 << index);
                _visual.Set(_visual.Choice.WithEnabled(feature, !_visual.Choice.Enabled(feature)));
            });
        }

        /// <summary>还原画质、特效及四种独立开关，不改音量、重放、窗口与玩家主动设置的垂直同步。</summary>
        private void ResetVisualChoices()
        {
            _visual.Set(default);
        }

        /// <summary>页签只更换内容，原面板遮罩和关闭动画持续有效。</summary>
        private void SelectPage(bool visual)
        {
            foreach (var control in _generalControls)
            {
                control.SetActive(!visual);
            }
            _displayModes.SetActive(!visual && _hasDisplay);
            _visualPage.gameObject.SetActive(visual);
            TintChoice(_choices[0], !visual);
            TintChoice(_choices[1], visual);
            if (visual)
            {
                DrawVisualState(false);
            }
        }

        /// <summary>设备保护只更新当前值，不移动玩家选择的高亮。</summary>
        private void DrawVisualState(bool manual)
        {
            if (_visualPage == null || !_visualPage.gameObject.activeSelf)
            {
                return;
            }
            var choice = _visual.Choice;
            var actual = _visual.Effective;
            _recommend.text = "设备推荐    " + QualityNames[(int)_visual.Recommended];
            _effective.text = $"当前画面  {QualityNames[(int)actual.Quality]}     特效  {EffectNames[(int)actual.Effects]}";
            for (int i = 0; i < 4; i++)
            {
                TintChoice(_choices[2 + i], (int)choice.Quality == i);
                TintChoice(_choices[6 + i], (int)choice.Effects == i);
                _switches[i].Configure(Ink.Switch, choice.Enabled((RevVisualMute)(1 << i)));
            }
            bool sync = _tglVerticalSync != null && _tglVerticalSync.isOn;
            if (_switches[4] != null)
            {
                _switches[4].Configure(Ink.Switch, sync);
            }
            _cadence.text = sync ? "帧率策略    跟随显示器" : "帧率策略    最高可用";
            bool limited = choice.Quality > actual.Quality || choice.Effects > actual.Effects;
            _visualHint.text = limited ? "设备保护中，已保留你的设置" : "画面档位不限制帧率，技能预警始终保留";
        }

        /// <summary>深玉底与米色文字标记当前项，色弱玩家也能识别左侧星形。</summary>
        private static void TintChoice(SettingsInk chip, bool selected)
        {
            chip.Configure(Ink.Choice, selected);
            var label = chip.GetComponentInChildren<Text>(true);
            label.color = selected ? new Color32(255, 248, 219, 255) : DarkInk;
            label.rectTransform.anchoredPosition = new Vector2(selected ? 6 : 0, 0);
        }

        /// <summary>按钮使用 Unity 自带的按下反馈和键盘导航。</summary>
        private SettingsInk Pick(Transform parent, string name, string text, float x, float y, float w, float h, UnityEngine.Events.UnityAction action)
        {
            var chip = Draw(parent, Ink.Choice, x, y, w, h);
            chip.name = name;
            Label(chip.rectTransform, text, 0, 0, w - 12, h, 28, DarkInk);
            var button = chip.gameObject.AddComponent<Button>();
            button.targetGraphic = chip;
            button.onClick.AddListener(action);
            return chip;
        }

        /// <summary>用同一字库按画布字号创建单行说明。</summary>
        private Text Label(Transform parent, string text, float x, float y, float w, float h, int size, Color color,
            TextAnchor align = TextAnchor.MiddleCenter)
        {
            var label = Node(parent, "label", x, y, w, h).gameObject.AddComponent<Text>();
            label.font = _bookFont;
            label.fontSize = size;
            label.color = color;
            label.alignment = align;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        /// <summary>添加装饰或控件底色，所有形状随面板释放。</summary>
        private static SettingsInk Draw(Transform parent, Ink style, float x, float y, float width, float height)
        {
            var shape = Node(parent, style.ToString(), x, y, width, height).gameObject.AddComponent<SettingsInk>();
            shape.Configure(style);
            return shape;
        }

        /// <summary>以中心为原点建立定长控件，外部安全区组件负责整体缩放。</summary>
        private static RectTransform Node(Transform parent, string name, float x, float y, float width, float height)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
            return rect;
        }

#if UNITY_EDITOR
        /// <summary>编辑器离屏复用正式组装和绘制，测试模型不访问玩家持久化存储。</summary>
        public void PreviewVisualSettings(RevVisualSettings visual, bool showVisual)
        {
            if (_visualPage == null)
            {
                _card = (RectTransform)transform.Find("card");
                _displayModes = transform.Find("displayModes").gameObject;
                _displayModes.SetActive(false);
                _volumeText = _card.Find("volumeText").GetComponent<Text>();
                _tglMute = _card.Find("tglMute").GetComponent<Toggle>();
                BindVerticalSync(true);
                _verticalSyncStatus.text = "不限帧";
                _volumeText.text = "60%";
                BindSfxPreview();
                BuildSettingsPages(visual, true, true);
            }
            SelectPage(showVisual);
        }
#endif
    }
}
