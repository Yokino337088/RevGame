using System.Collections.Generic;
using DG.Tweening;
using RevGame.Services;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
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
        /// <summary>质量和特效分别追踪实际选中的底色，不共用运动起点。</summary>
        private readonly SettingsControlSpring[] _selectedLevel = new SettingsControlSpring[2];
        /// <summary>设置页滑动开关的封闭图形。</summary>
        private readonly SettingsInk[] _switches = new SettingsInk[5];
        /// <summary>画面页首个快照不播放开关。后续只响应真正改变的选项。</summary>
        private readonly bool?[] _drawnSwitches = new bool?[5];
        /// <summary>画面页整体显隐，保留按钮监听与布局。</summary>
        private RectTransform _visualPage;
        /// <summary>设备推荐、当前效果、交帧策略和注释。</summary>
        private Text _recommend, _effective, _cadence, _visualHint;
        /// <summary>所有标签沿用设置预制体持有的字体引用。</summary>
        private Font _bookFont;
        /// <summary>平台支持窗口模式或垂直同步时，通用页才需要显示卡。</summary>
        private bool _hasDisplay;

        /// <summary>只在创建面板时搭建分页；不替换现有绑定，关闭时随原预制体释放。</summary>
        private void BuildSettingsHeader(RevVisualSettings visual, bool sync, bool windowModes)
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
                _choices[0].GetComponentInChildren<Text>(true).fontSize = 25;
                _choices[1].GetComponentInChildren<Text>(true).fontSize = 25;
                BuildDownloads();
            }
            Draw(_card, Ink.Rule, 0, 267, 1042, 16);
            _showSync = sync;
        }

        /// <summary>标题和页签装配后单独安放音量控件与空白画面页，布局顺序保持不变。</summary>
        private void FinishSettingsPages(bool windowModes)
        {
            LayoutAudio(windowModes);
            Draw(_card, Ink.Rule, 0, -301, 1036, 18);

            _visualPage = Node(_card, "visualPage", 0, 0, 1100, 800);
            _visualPage.gameObject.SetActive(false);
            SelectPage(false);
        }

        /// <summary>沿用创建时的平台许可。正式窗口与编辑器原画预览共用同一份布局。</summary>
        private bool _showSync;

        /// <summary>隐藏的画面页按行组装，切页时从已完成的行继续，不重建现有按钮。</summary>
        private enum VisualStep { Quality, Effects, Upper, Lower, Footer, Ready }
        /// <summary>本实例下一组待装配的画面选项。</summary>
        private VisualStep _visualStep;

        /// <summary>只创建固定控件。保持原顺序，推荐档位、选中态及设备保护在展示时刷新。</summary>
        private void AssembleVisualStep()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var budget = Revolution.RevFrameBudget.Measure(Revolution.RevFramePhase.RenderPreparation, "RevGame.UI.Settings.VisualRow");
#endif
            switch (_visualStep)
            {
                case VisualStep.Quality:
                    _recommend = Label(_visualPage, "", -325, 214, 370, 48, 26, JadeInk, TextAnchor.MiddleLeft);
                    _effective = Label(_visualPage, "", 179, 214, 655, 48, 26, DarkInk, TextAnchor.MiddleRight);
                    AddLevelRow(false, 130);
                    _visualStep = VisualStep.Effects;
                    break;
                case VisualStep.Effects:
                    AddLevelRow(true, 36);
                    _visualStep = VisualStep.Upper;
                    break;
                case VisualStep.Upper:
                    AddSwitch(0, -267, -72, Ink.Mountain);
                    AddSwitch(1, 267, -72, Ink.Number);
                    _visualStep = VisualStep.Lower;
                    break;
                case VisualStep.Lower:
                    AddSwitch(2, -267, -164, Ink.Shake);
                    AddSwitch(3, 267, -164, Ink.Star);
                    _visualStep = VisualStep.Footer;
                    break;
                case VisualStep.Footer:
                    FinishVisualPage(_showSync);
                    _visualStep = VisualStep.Ready;
                    break;
            }
        }

        /// <summary>平台相关的同步行、帧率说明和重置入口保持原来的位置。</summary>
        private void FinishVisualPage(bool sync)
        {
            if (sync)
            {
                AddSwitch(4, -267, -256, Ink.Sync);
            }
            _cadence = Label(_visualPage, "", sync ? 267 : 0, -256, sync ? 502 : 1036, 60, 27, JadeInk);
            _visualHint = Label(_visualPage, "", -164, -343, 692, 56, 23, DarkInk, TextAnchor.MiddleLeft);
            var reset = Pick(_visualPage, "btnResetVisual", "恢复自动推荐", 353, -341, 310, 61, ResetVisualChoices);
            reset.Configure(Ink.Gold);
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
            var off = Draw(rect, Ink.Switch, switchX, 0, 90, 46);
            var on = Node(rect, "SwitchOn", switchX, 0, 90, 46).gameObject.AddComponent<SettingsInk>();
            on.Configure(Ink.Switch, true);
            toggle.targetGraphic = plate;
            toggle.toggleTransition = Toggle.ToggleTransition.None;
            toggle.graphic = on;
            on.canvasRenderer.SetAlpha(toggle.isOn ? 1 : 0);
            if (Application.isPlaying)
            {
                // 两个图面随同一 Toggle 创建和销毁。快速反向时从原来仍在移动的珠心接手。
                var offSpring = off.gameObject.AddComponent<SettingsControlSpring>();
                var onSpring = on.gameObject.AddComponent<SettingsControlSpring>();
                toggle.onValueChanged.AddListener(selected =>
                {
                    var current = selected ? onSpring : offSpring;
                    current.Roll(selected, selected ? offSpring : onSpring);
                });
            }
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
            if (Application.isPlaying)
            {
                slider.gameObject.AddComponent<SettingsGrip>().Bind(slider, handle, slider == _sldBgm ? (System.Action)StopVolumeTween : null);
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
                int slot = (effects ? 6 : 2) + i;
                _choices[slot] = Pick(_visualPage, (effects ? "effects" : "quality") + i,
                    (effects ? EffectNames : QualityNames)[i], -98 + 171 * i, y + 1, 156, 59, () =>
                    {
                        var choice = _visual.Choice;
                        var level = (RevVisualLevel)index;
                        _visual.Set(new RevVisualOptions(effects ? choice.Quality : level, effects ? level : choice.Effects, choice.Muted));
                    });
                if (Application.isPlaying)
                {
                    _choices[slot].gameObject.AddComponent<SettingsControlSpring>();
                }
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
            if (Application.isPlaying)
            {
                _switches[index].gameObject.AddComponent<SettingsControlSpring>();
            }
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

        /// <summary>设置回执只在可见状态下触发图内圆珠，不改动原图的位置、布局和点击区域。</summary>
        private void DrawSwitch(int index, bool selected)
        {
            var face = _switches[index];
            face.Configure(Ink.Switch, selected);
            if (_drawnSwitches[index].HasValue && _drawnSwitches[index].Value != selected &&
                face.TryGetComponent<SettingsControlSpring>(out var spring))
            {
                spring.Roll(selected, spring);
            }
            _drawnSwitches[index] = selected;
        }

        /// <summary>分页提交后只显露新内容。初次装配、离线预览和关窗中的通知不能再启动局部动效。</summary>
        private void RevealSettings(Transform section, string kind)
        {
            if (section != null && section.gameObject.activeInHierarchy && IsOpened && !_closing && _rendered.HasValue)
            {
                FrontMotion.Enter(section, kind);
            }
        }

        /// <summary>页签只更换内容，原面板遮罩和关闭动画持续有效。</summary>
        private void SelectPage(bool visual, bool downloads = false)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var budget = Revolution.RevFrameBudget.Measure(Revolution.RevFramePhase.RenderPreparation, "RevGame.UI.Settings.Page");
#endif
            FrontFrameTrace.Mark("page");
            while (visual && _visualStep != VisualStep.Ready)
            {
                AssembleVisualStep();
            }
            _showAfterBuild = downloads && _downloadPage != null && _updatePage == null;
            if (_showAfterBuild)
            {
                return;
            }
            if (downloads && _downloadPage != null && _updates == null)
            {
                BindUpdates();
                GameDownloads.Changed += RefreshDownloads;
            }
            bool changed = visual != _visualPage.gameObject.activeSelf ||
                downloads != (_downloadPage != null && _downloadPage.gameObject.activeSelf);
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
            if (changed)
            {
                // 声音页保留散布在卡片下的原节点。用同一局部时钟覆盖全部行，避免为每个图标分配补间。
                RevealSettings(downloads ? _downloadPage : visual ? _visualPage : _card, "tabs");
                if (!visual && !downloads && _hasDisplay)
                {
                    RevealSettings(_displayModes.transform, "tabs");
                }
            }
            FrontFrameTrace.Mark("selected");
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
                DrawSwitch(i, choice.Enabled((RevVisualMute)(1 << i)));
            }
            FollowLevel(0, _choices[2 + (int)choice.Quality]);
            FollowLevel(1, _choices[6 + (int)choice.Effects]);
            bool sync = _tglVerticalSync != null && _tglVerticalSync.isOn;
            if (_switches[4] != null)
            {
                DrawSwitch(4, sync);
            }
            _cadence.text = sync ? "帧率策略    跟随显示器" : "帧率策略    最高可用";
            bool limited = choice.Quality > actual.Quality || choice.Effects > actual.Effects;
            _visualHint.text = limited ? "设备保护中，已保留你的设置" : "画面档位不限制帧率，技能预警始终保留";
        }

        /// <summary>只响应玩家所选档位改变。重画推荐值和设备临时保护时不重播。</summary>
        private void FollowLevel(int row, SettingsInk selected)
        {
            if (!selected.TryGetComponent<SettingsControlSpring>(out var next))
            {
                return;
            }
            SettingsControlSpring previous = _selectedLevel[row];
            if (previous != null && previous != next)
            {
                next.SlideFrom(previous);
            }
            _selectedLevel[row] = next;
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
                BuildSettingsHeader(visual, sync, windowModes);
                FinishSettingsPages(windowModes);
            }
            SelectPage(showVisual);
        }
#endif
    }

    /// <summary>只改变设置控件的图面，原 Slider 与 Toggle 继续持有输入、数值和命中区域。</summary>
    [DisallowMultipleComponent]
    internal sealed class SettingsControlSpring : BaseMeshEffect
    {
        /// <summary>同一图面只持有一段追赶。松手和再次点击都从当前绘制值接续。</summary>
        private Tween _motion;
        /// <summary>当前图面相对原图的变化量。滑杆表示比例增量，开关表示相对最终珠心的像素差。</summary>
        private float _delta;
        /// <summary>开关选中时使用右半张图中的圆珠，反之取左半张。</summary>
        private bool _right;
        /// <summary>开关移动的是图内圆珠，滑杆缩放整个握柄。</summary>
        private bool _switch;
        /// <summary>档位底板只沿横向接近新的选中位置，不移动文字和热区。</summary>
        private bool _choice;
        /// <summary>三端指针释放后的回稳时间，单位秒。</summary>
        private static float ReleaseSeconds => FrontMotion.Web ? .188f : FrontMotion.Phone ? .319f : .258f;

        /// <summary>按下只放大珠子。使用用户滑杆当前值，动画不参与数值插值。</summary>
        internal void Grip(bool pressed)
        {
            Animate(_delta, pressed ? .14f : 0f, pressed);
        }

        /// <summary>连续选档时从上一枚底图当前位置接棒，限制行程以免覆盖相邻按钮文字。</summary>
        internal void SlideFrom(SettingsControlSpring previous)
        {
            _choice = true;
            float offset = previous.graphic.rectTransform.anchoredPosition.x + previous._delta - graphic.rectTransform.anchoredPosition.x;
            previous.Restore();
            float limit = FrontMotion.Web ? 11f : FrontMotion.Phone ? 26f : 19f;
            Animate(Mathf.Clamp(offset, -limit, limit), 0f, false);
        }

        /// <summary>把开关切换前还在运动的圆珠位置换算到新图内。每一帧最多改动一个有效图面。</summary>
        internal void Roll(bool right, SettingsControlSpring previous)
        {
            _switch = true;
            _right = right;
            float start = previous._delta + (right ? -44f : 44f);
            if (previous != this)
            {
                previous.Restore();
            }
            Animate(start, 0f, false);
        }

        /// <summary>控制图面独占的非缩放时钟。禁用全局动效后直接恢复静止图。</summary>
        private void Animate(float start, float end, bool pressing)
        {
            _motion?.Kill(false);
            _motion = null;
            if (!FrontMotion.Enabled || !isActiveAndEnabled)
            {
                Apply(0f);
                return;
            }
            Apply(start);
            _motion = DOVirtual.Float(0f, 1f, pressing ? .08f : ReleaseSeconds, progress =>
            {
                // 按下单调收紧，释放时才允许轻微过冲。最终显示使用美术原图。
                float t = pressing ? Mathf.SmoothStep(0f, 1f, progress) : FrontMotion.Spring(progress);
                Apply(Mathf.LerpUnclamped(start, end, t));
            }).SetEase(Ease.Linear).SetUpdate(true).SetRecyclable(false);
        }

        /// <summary>图面关闭或指针丢失时，恢复静止尺寸而不改变选中状态。</summary>
        internal void Restore()
        {
            _motion?.Kill(false);
            _motion = null;
            Apply(0f);
        }

        /// <summary>仅让正在运动的图面重新生成顶点。</summary>
        private void Apply(float value)
        {
            _delta = value;
            if (graphic != null)
            {
                graphic.SetVerticesDirty();
            }
        }

        /// <summary>切到其他页、收起设置和销毁宿主共用此清理路径。</summary>
        protected override void OnDisable()
        {
            Restore();
            base.OnDisable();
        }

        /// <summary>只在短暂回弹期重绘。缺少原图时沿用旧包自带的网格，绝不改写控件矩形。</summary>
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || Mathf.Approximately(_delta, 0f))
            {
                return;
            }
            if (!_switch)
            {
                UIVertex point = default;
                for (int i = 0; i < mesh.currentVertCount; i++)
                {
                    mesh.PopulateUIVertex(ref point, i);
                    point.position = _choice ? point.position + Vector3.right * _delta : point.position * (1f + _delta);
                    mesh.SetUIVertex(point, i);
                }
                return;
            }
            // 开关图为 110×66，左右珠心分别在 33 和 77。抽取空轨一端作为另一端，再把圆珠贴回。
            if (mesh.currentVertCount != 4 || !(graphic is SettingsInk face) || face.sprite == null)
            {
                return;
            }
            UIVertex a = default;
            UIVertex b = default;
            mesh.PopulateUIVertex(ref a, 0);
            mesh.PopulateUIVertex(ref b, 3);
            mesh.Clear();
            if (_right)
            {
                Strip(mesh, a, b, 0, 55, 0, 55);
                Strip(mesh, a, b, 55, 87, 54, 55);
                Strip(mesh, a, b, 87, 110, 23, 0);
            }
            else
            {
                Strip(mesh, a, b, 0, 55, 110, 55);
                Strip(mesh, a, b, 55, 110, 55, 110);
            }
            float x = _right ? 77f : 33f;
            float center = Mathf.Clamp(x + _delta, 31f, 79f);
            Strip(mesh, a, b, center - 21f, center + 21f, x - 21f, x + 21f);
        }

        /// <summary>按当前图集 UV 截取一列，目标和采样坐标都采用原稿像素，保留原图透明边。</summary>
        private static void Strip(VertexHelper mesh, UIVertex a, UIVertex b, float left, float right, float u, float v)
        {
            float x0 = Mathf.Lerp(a.position.x, b.position.x, left / 110f);
            float x1 = Mathf.Lerp(a.position.x, b.position.x, right / 110f);
            float u0 = Mathf.Lerp(a.uv0.x, b.uv0.x, u / 110f);
            float u1 = Mathf.Lerp(a.uv0.x, b.uv0.x, v / 110f);
            int i = mesh.currentVertCount;
            mesh.AddVert(new Vector3(x0, a.position.y), a.color, new Vector2(u0, a.uv0.y));
            mesh.AddVert(new Vector3(x0, b.position.y), a.color, new Vector2(u0, b.uv0.y));
            mesh.AddVert(new Vector3(x1, b.position.y), a.color, new Vector2(u1, b.uv0.y));
            mesh.AddVert(new Vector3(x1, a.position.y), a.color, new Vector2(u1, a.uv0.y));
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i + 2, i + 3, i);
        }
    }

    /// <summary>与 Slider 同节点观察第一根指针，不抢走原滑杆的拖拽和点击事件。</summary>
    [DisallowMultipleComponent]
    internal sealed class SettingsGrip : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        /// <summary>原控件负责可交互性判断。</summary>
        private Slider _slider;
        /// <summary>仅缩放握柄的可见顶点。</summary>
        private SettingsControlSpring _handle;
        /// <summary>手指按住握柄时立即停止外部值追赶，尚未拖动也要交还输入。</summary>
        private System.Action _takeOver;
        /// <summary>首个有效按下的指针，抬起和失焦后清空。</summary>
        private int? _pointer;

        /// <summary>只在设置页创建时装配一次，避免给握柄加指针处理器而截断 Slider 输入。</summary>
        internal void Bind(Slider slider, SettingsInk handle, System.Action takeOver)
        {
            _takeOver = takeOver;
            _slider = slider;
            _handle = handle.gameObject.AddComponent<SettingsControlSpring>();
        }

        /// <summary>鼠标左键或手指按住时立即跟手，其他指针不覆盖所有者。</summary>
        public void OnPointerDown(PointerEventData data)
        {
            if (!_pointer.HasValue && data.button == PointerEventData.InputButton.Left && _slider.IsInteractable())
            {
                _pointer = data.pointerId;
                _takeOver?.Invoke();
                _handle.Grip(true);
            }
        }

        /// <summary>松手仅释放图面，滑杆值仍交给原来的音量模型。</summary>
        public void OnPointerUp(PointerEventData data)
        {
            if (_pointer == data.pointerId)
            {
                _pointer = null;
                _handle.Grip(false);
            }
        }

        /// <summary>网页失焦、桌面切窗时可能丢失抬起事件。</summary>
        private void OnApplicationFocus(bool focus)
        {
            if (!focus)
            {
                Release();
            }
        }

        /// <summary>切页时不让旧指针影响下一次触摸。</summary>
        private void OnDisable()
        {
            Release();
        }

        /// <summary>中断不派发音量回调。</summary>
        private void Release()
        {
            _pointer = null;
            if (_handle != null)
            {
                _handle.Restore();
            }
        }
    }
}
