using System.Collections.Generic;
using RevGame.Services;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
using Ink = RevGame.UI.SettingsInk.Style;

namespace RevGame.UI
{
    /// <summary>复用声音页的字体和交互入口。两个分页都归同一 Part，切页不重新暂停或关闭游戏。</summary>
    public abstract partial class AudioSettingsPart
    {
        /// <summary>档位编号直接对应 RevVisualLevel，翻译只在界面内使用。</summary>
        private static readonly string[] QualityNames = { "自动", "流畅", "均衡", "高清" };
        /// <summary>特效独立选择，低档不限制显示帧率。</summary>
        private static readonly string[] EffectNames = { "自动", "低", "中", "高" };
        /// <summary>四个装饰开关和可选的 Windows 桌面同步。</summary>
        private static readonly string[] FeatureNames = { "动态背景", "伤害数字", "屏幕震动", "技能闪光", "垂直同步" };
        /// <summary>统一使用纸面墨色。</summary>
        private static readonly Color DarkInk = new Color32(35, 64, 57, 255);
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
        /// <summary>平台支持窗口模式或垂直同步时，通用页才需要显示卡。</summary>
        private bool _hasDisplay;

        /// <summary>只在创建面板时搭建分页；不替换现有绑定，关闭时随原预制体释放。</summary>
        private void BuildSettingsPages(RevVisualSettings visual, bool sync, bool windowModes)
        {
            _visual = visual;
            _hasDisplay = sync || windowModes;
            _bookFont = _volumeText.font;
            _card.sizeDelta = new Vector2(1160, 816);
            _card.anchoredPosition = Vector2.zero;
            foreach (RectTransform control in _card)
            {
                if (control.name != "btnClose" && control.name != "title" && control.name != "VectorBase")
                {
                    _generalControls.Add(control.gameObject);
                }
            }
            // 底板在通用页列表收集后加入，两页共用。原卡片继续负责关闭时的整体动画。
            _card.GetComponent<Image>().enabled = false;
            var panel = Draw(_card, Ink.Landscape, 0, 0, 1160, 816);
            panel.transform.SetAsFirstSibling();
            panel.raycastTarget = true;
            SkinButton(_card, "btnClose", Ink.Close, 493, 326, 74, 74);
            var title = _card.Find("title").GetComponent<Text>();
            title.rectTransform.sizeDelta = new Vector2(220, 72);
            title.rectTransform.anchoredPosition = new Vector2(-345, 326);
            title.text = "游戏设置";
            title.color = DarkInk;
            title.fontSize = 43;
            Draw(_card, Ink.Stones, -480, 326, 72, 70);
            // Full 与 Lite 都需要检查代码版本，局内设置和 WebGL 保留原有两页。
            bool lite = HostPanel is HomePanel && (Application.isEditor || RevBundleGroups.Enabled ||
                Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.Android);
            _choices[0] = Pick(_card, "tabGeneral", "声音与通用", lite ? -161 : -73, 326, lite ? 174 : 222, 68, () => SelectPage(false));
            _choices[1] = Pick(_card, "tabVisual", "画面与特效", lite ? 20 : 173, 326, lite ? 174 : 222, 68, () => SelectPage(true));
            if (lite)
            {
                title.fontSize = 40;
                _choices[0].GetComponentInChildren<Text>().fontSize = 25;
                _choices[1].GetComponentInChildren<Text>().fontSize = 25;
                BuildDownloads();
            }
            Draw(_card, Ink.Rule, 0, 267, 1042, 16);
            LayoutAudio(windowModes);
            Draw(_card, Ink.Rule, 0, -301, 1036, 18);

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
            _visualHint = Label(_visualPage, "", -164, -343, 692, 56, 23, DarkInk, TextAnchor.MiddleLeft);
            var reset = Pick(_visualPage, "btnResetVisual", "恢复自动推荐", 353, -341, 310, 61, ResetVisualChoices);
            reset.Configure(Ink.Gold);
            SelectPage(false);
        }

        /// <summary>平台缺少窗口或同步选项时，把多出的空间分给两路音量和开关。</summary>
        private void LayoutAudio(bool windowModes)
        {
            int rows = (windowModes ? 1 : 0) + (_tglVerticalSync != null ? 1 : 0);
            float extra = (2 - rows) * 47;
            SkinVolume("sldBgm", "bgmLabel", "volumeText", Ink.Music, 183 - extra * .36f, extra);
            SkinVolume("sldSfx", "sfxLabel", "sfxVolumeText", Ink.Speaker, 54 - extra * 1.17f, extra);
            SkinToggle(_tglMute, Ink.Mute, -267, -61 - 2 * extra, 502);
            SkinToggle(_card.Find("tglCampaignStoryReplay").GetComponent<Toggle>(), Ink.Replay, 267, -61 - 2 * extra, 502);

            var preview = SkinButton(_card, "btnPreviewSfx", Ink.Choice, 154, -341, 204, 60);
            if (preview != null)
            {
                var label = preview.transform.parent.GetComponentInChildren<Text>(true);
                StyleLabel(label, 16, 0, 120, 27, DarkInk);
                Draw(preview.rectTransform, Ink.Play, -41, 0, 32, 32);
            }
            SkinButton(_card, "btnDefault", Ink.Gold, 397, -341, 239, 60);
            StyleLabel(_card.Find("help").GetComponent<Text>(), -257, -342, 505, 23, DarkInk, TextAnchor.MiddleLeft);

            var modes = (RectTransform)_displayModes.transform;
            modes.GetComponent<Image>().enabled = false;
            Place(modes, 0, -202 - extra, 1036, 180);
            if (windowModes)
            {
                float y = rows == 2 ? 47 : 0;
                var plate = Draw(modes, Ink.Paper, 0, y, 1036, 82);
                plate.transform.SetAsFirstSibling();
                Draw(modes, Ink.Monitor, -465, y, 44, 44);
                StyleLabel(modes.Find("displayModeLabel").GetComponent<Text>(), -293, y, 250, 29, DarkInk, TextAnchor.MiddleLeft);
                _windowChip = SkinButton(modes, "btnWindowed", Ink.Choice, 95, y, 244, 58);
                _fullChip = SkinButton(modes, "btnFullscreen", Ink.Choice, 365, y, 254, 58);
                RenderModes(false);
            }
            if (_tglVerticalSync != null)
            {
                float y = windowModes ? -47 : 0;
                SkinToggle(_tglVerticalSync, Ink.Sync, 0, y, 1036);
                StyleLabel(_verticalSyncStatus, 170, y, 355, 26, JadeInk, TextAnchor.MiddleRight);
            }
        }

        /// <summary>窗口与无边框全屏按钮沿用相同的选择高亮。</summary>
        private SettingsInk _windowChip, _fullChip;

        /// <summary>读取窗口回执刷新选中态，禁用当前模式时仍显示清晰的白字。</summary>
        private void RenderModes(bool fullscreen)
        {
            if (_windowChip != null && _fullChip != null)
            {
                TintChoice(_windowChip, !fullscreen);
                TintChoice(_fullChip, fullscreen);
            }
        }

        /// <summary>按设计框中心定位，清掉旧预制体为木纹素材留下的偏移。</summary>
        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
        }

        /// <summary>原文字仍由音量模型更新，统一字体尺寸、色彩和对齐。</summary>
        private static void StyleLabel(Text label, float x, float y, float width, int size, Color tint,
            TextAnchor align = TextAnchor.MiddleCenter)
        {
            Place(label.rectTransform, x, y, width, 52);
            label.alignment = align;
            label.color = tint;
            label.fontSize = size;
            label.raycastTarget = false;
        }

        /// <summary>原按钮保留事件和路径。用子图形接收按下颜色，图片本身不再参与渲染。</summary>
        private static SettingsInk SkinButton(RectTransform root, string name, Ink style, float x, float y, float width, float height)
        {
            if (!(root.Find(name) is RectTransform rect))
            {
                return null;
            }
            Place(rect, x, y, width, height);
            var button = rect.GetComponent<Button>();
            rect.GetComponent<Image>().enabled = false;
            var chip = Draw(rect, style, 0, 0, width, height);
            chip.transform.SetAsFirstSibling();
            button.targetGraphic = chip;
            button.transition = Selectable.Transition.ColorTint;
            var tint = ColorBlock.defaultColorBlock;
            tint.disabledColor = Color.white;
            tint.pressedColor = new Color(.81f, .9f, .86f);
            button.colors = tint;
            var label = rect.GetComponentInChildren<Text>(true);
            if (style == Ink.Close)
            {
                label.enabled = false;
            }
            else
            {
                StyleLabel(label, 0, 0, width - 8, 27, DarkInk);
            }
            return chip;
        }

        /// <summary>开关仍由 Toggle 驱动。开启层覆盖关闭层，静默回读存档也能更新图形。</summary>
        private static void SkinToggle(Toggle toggle, Ink icon, float x, float y, float width)
        {
            var rect = (RectTransform)toggle.transform;
            Place(rect, x, y, width, 80);
            var label = toggle.GetComponentInChildren<Text>(true);
            rect.Find("box").gameObject.SetActive(false);
            var plate = Draw(rect, Ink.Paper, 0, 0, width, 80);
            plate.raycastTarget = true;
            plate.transform.SetAsFirstSibling();
            Draw(rect, icon, 53 - width / 2, 0, 44, 44);
            StyleLabel(label, 238 - width / 2, 0, 280, 28, DarkInk, TextAnchor.MiddleLeft);
            float switchX = width / 2 - 84;
            Draw(rect, Ink.Switch, switchX, 0, 90, 46);
            var on = Node(rect, "SwitchOn", switchX, 0, 90, 46).gameObject.AddComponent<SettingsInk>();
            on.Configure(Ink.Switch, true);
            toggle.targetGraphic = plate;
            toggle.toggleTransition = Toggle.ToggleTransition.None;
            toggle.graphic = on;
            on.canvasRenderer.SetAlpha(toggle.isOn ? 1 : 0);
        }

        /// <summary>两路声音沿用原 Slider 的拖动和裁剪，珠子中心与填充边缘共用行程。</summary>
        private void SkinVolume(string sliderName, string labelName, string amountName, Ink icon, float y, float extra)
        {
            if (!(_card.Find(sliderName) is RectTransform rect))
            {
                return;
            }
            float offset = 24 + extra * .08f;
            const float Width = 936;
            var slider = rect.GetComponent<Slider>();
            Place(rect, 0, y - offset, Width, 54);
            var paper = Draw(_card, Ink.Paper, 0, y, 1036, 115 + extra * .65f);
            paper.transform.SetSiblingIndex(1);
            _generalControls.Add(paper.gameObject);
            _generalControls.Add(Draw(_card, icon, -465, y + offset, 44, 44).gameObject);
            var label = _card.Find(labelName).GetComponent<Text>();
            StyleLabel(label, -291, y + offset, 254, 29, DarkInk, TextAnchor.MiddleLeft);
            var amount = _card.Find(amountName).GetComponent<Text>();
            StyleLabel(amount, 424, y + offset, 125, 27, JadeInk);
            var badge = Draw(_card, Ink.Badge, 424, y + offset, 122, 42);
            badge.transform.SetSiblingIndex(amount.transform.GetSiblingIndex());
            _generalControls.Add(badge.gameObject);

            rect.GetComponent<Image>().enabled = false;
            var rail = Draw(rect, Ink.Track, 0, 0, Width, 54);
            rail.raycastTarget = true;
            rail.transform.SetAsFirstSibling();
            Place((RectTransform)slider.handleRect.parent, 0, 0, Width - 36, 46);
            Place((RectTransform)slider.fillRect.parent, 0, 0, Width - 36, 46);
            var fill = (RectTransform)slider.fillRect.Find("fill");
            fill.sizeDelta = new Vector2(Width, 0);
            fill.GetComponent<Image>().enabled = false;
            var color = Draw(fill, Ink.Track, 0, 0, Width, 46);
            color.Configure(Ink.Track, true);
            slider.handleRect.GetComponent<Image>().enabled = false;
            slider.handleRect.sizeDelta = new Vector2(44, 6);
            var handle = Draw(slider.handleRect, Ink.Knob, 0, 0, 46, 46);
            slider.targetGraphic = handle;
            handle.raycastTarget = true;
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
        private void SelectPage(bool visual, bool downloads = false)
        {
            if (_downloadPage != null)
            {
                _downloadPage.gameObject.SetActive(downloads);
                TintChoice(_downloadTab, downloads);
                if (downloads)
                {
#if UNITY_EDITOR
                    if (!RevBundleGroups.Enabled && !_updatePage.gameObject.activeSelf)
                    {
                        GameDownloads.StartEditor(GameDownloads.DefaultPlatform, false);
                    }
#endif
                    RefreshDownloads();
                }
            }
            foreach (var control in _generalControls)
            {
                control.SetActive(!visual && !downloads);
            }
            _displayModes.SetActive(!visual && !downloads && _hasDisplay);
            _visualPage.gameObject.SetActive(visual);
            TintChoice(_choices[0], !visual && !downloads);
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
            // 新档位按钮把文字放在自身下面，旧窗口按钮的文字和底色是同级节点。
            var owner = chip.TryGetComponent<Button>(out _) ? chip.transform : chip.transform.parent;
            var label = owner.GetComponentInChildren<Text>(true);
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
            // 只复用已写入预制体的固定槽；分页中的动态控件各自持有新图层。
            string slot = style switch
            {
                Ink.Landscape => "VectorBase",
                Ink.Close or Ink.Choice or Ink.Gold => "VectorFace",
                Ink.Track => "VectorTrack",
                Ink.Knob => "VectorKnob",
                Ink.Switch => "VectorSwitch",
                _ => null
            };
            var shape = slot != null ? parent.Find(slot)?.GetComponent<SettingsInk>() : null;
            if (shape == null)
            {
                shape = Node(parent, style.ToString(), x, y, width, height).gameObject.AddComponent<SettingsInk>();
            }
            else
            {
                Place(shape.rectTransform, x, y, width, height);
            }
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
        public void PreviewVisualSettings(RevVisualSettings visual, bool showVisual, bool windowModes = true, bool sync = true)
        {
            if (_visualPage == null)
            {
                _card = (RectTransform)transform.Find("card");
                _displayModes = transform.Find("displayModes").gameObject;
                _displayModes.SetActive(windowModes);
                _volumeText = _card.Find("volumeText").GetComponent<Text>();
                _tglMute = _card.Find("tglMute").GetComponent<Toggle>();
                CreateCampaignStoryReplayRow(_card, (RectTransform)_displayModes.transform, _tglMute).SetIsOnWithoutNotify(false);
                if (sync)
                {
                    BindVerticalSync(windowModes);
                    _verticalSyncStatus.text = "不限帧";
                }
                _volumeText.text = "60%";
                BindSfxPreview();
                BuildSettingsPages(visual, sync, windowModes);
            }
            SelectPage(showVisual);
        }
#endif
    }
}
