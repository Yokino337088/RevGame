using DG.Tweening;
using RevGame.Services;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>设置内容由当前页面持有。沿用同一预制体显示声音、章节重放和平台显示偏好。</summary>
    [RevUIPart(AudioSettingsPart.ResourceRoot, AudioSettingsPart.ResourceName)]
    public abstract partial class AudioSettingsPart : RevUIPart
    {
        /// <summary>设置预制体在大厅、选关和玩法之间复用的现有逻辑根。</summary>
        public const string ResourceRoot = "UI/Panel/Settings";

        /// <summary>既有资源名及其 AB 清单中的预制体名。</summary>
        public const string ResourceName = "AudioSettingsPanel";

        /// <summary>外部改音量时滑杆追到新值的非缩放秒数。</summary>
        private const float VolumeTransitionSeconds = .16f;

        /// <summary>实际 UGUI 滑杆范围 0～1；程序写入时不重新发送输入。</summary>
        [RevBind] private Slider _sldBgm;

        /// <summary>静音开关只控制 BGM，偏好音量继续显示在滑杆上。</summary>
        [RevBind] private Toggle _tglMute;

        /// <summary>面板上显示给玩家的 0～100% 数值。</summary>
        [RevBind] private Text _volumeText;

        /// <summary>新版预制体的游戏音效滑杆，旧版资源可以没有这个节点。</summary>
        private Slider _sldSfx;

        /// <summary>游戏音效滑杆旁的整数百分比。</summary>
        private Text _sfxVolumeText;

        /// <summary>桌面构建才显示窗口模式按钮组。</summary>
        [RevBind("displayModes")] private GameObject _displayModes;

        /// <summary>切回窗口模式的控件，切换在途时禁用。</summary>
        [RevBind("displayModes/btnWindowed")] private Button _btnWindowed;

        /// <summary>切到无边框全屏的控件，切换在途时禁用。</summary>
        [RevBind("displayModes/btnFullscreen")] private Button _btnFullscreen;

        /// <summary>只在 Windows 同步可用时创建的复用复选框。</summary>
        private Toggle _tglVerticalSync;

        /// <summary>与复选框并排显示当前交帧方式。</summary>
        private Text _verticalSyncStatus;

        /// <summary>按现有复选框样式创建的章节重放选项，所有平台在设置卡内显示。</summary>
        private Toggle _tglCampaignStoryReplay;

        /// <summary>设置内容卡。关闭时只收起这张卡，使全屏挡板保留到最后一帧。</summary>
        [RevBind("card")] private RectTransform _card;

        /// <summary>设置关闭动画期间禁用本组控件，同时凭全屏遮罩拦住下方输入。</summary>
        private CanvasGroup _input;

        /// <summary>设置服务在本次打开期间提供的只读模型。</summary>
        private RevModelView<AudioSettingsFrame> _model;

        /// <summary>本次打开登记的模型监听。关闭和场景销毁均可重复取消。</summary>
        private RevModelSubscription _subscription;

        /// <summary>上次实际显示的字段。首次打开重新落值。</summary>
        private AudioSettingsFrame? _rendered;

        /// <summary>滑杆追赶动画。用户拖动、目标改变或关闭时停止。</summary>
        private Tween _volumeTween;

        /// <summary>正在收起时消费重复的返回请求，避免它们关掉宿主。</summary>
        private bool _closing;

        /// <summary>随宿主关闭立即归还设置预制体资源。重开宿主只显示它自己的页面。</summary>
        protected override bool ReleaseOnHostClose => true;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>实例首次激活时记录时间，前一段包含异步等候及克隆，不能视为纯磁盘耗时。</summary>
        private void Awake()
        {
            FrontFrameTrace.Mark("awake");
        }
#endif

        /// <summary>设置卡和章节选项进入安全区，最上层透明输入面继续覆盖屏幕。</summary>
        protected override void OnBindView()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var budget = Revolution.RevFrameBudget.Measure(Revolution.RevFramePhase.RenderPreparation, "RevGame.UI.Settings.Bind");
#endif
            FrontFrameTrace.Mark("bind");
            // 先配置原有安全区与输入遮罩，动态控件装配完成后再统一绑定反馈。
            GameMobileLayout.StretchToParent((RectTransform)transform);
            transform.SetAsLastSibling();
            GameMobileLayout.EnableSafePanel(transform);
            GameMobileLayout.EnableRootCanvasInput(transform.Find("veil")?.GetComponent<Image>());
            _input = GetComponent<CanvasGroup>();
            _preparing = RevServices.GetRequired<RevGame.Flow.GameFlow>().IsPreparingSettings(HostPanel);
            if (!_preparing)
            {
                EnsureGeneralPage();
            }
        }

        /// <summary>独立的装配阶段。每个阶段的节点和监听只创建一次，提前点击能接手未完成的阶段。</summary>
        private enum AssemblyStep { Controls, Header, Audio, Ready }
        /// <summary>下一步要构造的通用页内容。</summary>
        private AssemblyStep _nextStep;
        /// <summary>仅在预备的首次开关内生效，跳过真实订阅、动画及写盘。</summary>
        private bool _preparing;

        /// <summary>预备回调不对外发布。框架的同一 Part 在本帧绘制之前已失活，玩家看不到也点不到。</summary>
        internal void FinishPreparation()
        {
            if (!_preparing || !IsOpened)
            {
                return;
            }
            _retained = true;
            ClosePart(false);
            _preparing = false;
            AssembleHiddenAsync().Forget();
        }

        /// <summary>选关的后台控件准备遇到慢帧就退让。最多等三帧，持续低帧率下仍会取得进展。</summary>
        private async RevTask NextHiddenBatchAsync()
        {
            await RevTaskScheduler.NextFrame();
            if (this == null || !(HostPanel is LevelSelectPanel))
            {
                return;
            }
            for (int skipped = 0; skipped < 3 && _retained && !IsOpened && Time.unscaledDeltaTime > .018f; ++skipped)
            {
                await RevTaskScheduler.NextFrame();
                if (this == null)
                {
                    return;
                }
            }
        }

        /// <summary>各步只写隐藏控件。失去宿主或玩家已接手时立即结束，不跨帧持有画布或资源句柄。</summary>
        private async RevTask AssembleHiddenAsync()
        {
            try
            {
                while (true)
                {
                    await NextHiddenBatchAsync();
                    if (this == null || !_retained || IsOpened || HostPanel == null || !HostPanel.IsOpened)
                    {
                        return;
                    }
                    FrontFrameTrace.BeginPreparation();
                    if (_nextStep != AssemblyStep.Ready)
                    {
                        AssembleNext();
                        FrontFrameTrace.EndPreparation("general");
                    }
                    else if (_visualStep != VisualStep.Ready)
                    {
                        AssembleVisualStep();
                        FrontFrameTrace.EndPreparation("visual");
                    }
                    else
                    {
                        ButtonFeedback.AttachTree(transform);
                        FrontFrameTrace.EndPreparation("feedback");
                        break;
                    }
                }
                // 把首次 AddComponent 分摊在不可见的帧中。这里只准备网格修改器，不借网格、不打开播放器。
                using (UnityEngine.Pool.ListPool<Graphic>.Get(out var graphics))
                {
                    GetComponentsInChildren(true, graphics);
                    int batch = HostPanel is LevelSelectPanel ? 6 : 12;
                    for (int first = 0; first < graphics.Count; first += batch)
                    {
                        await NextHiddenBatchAsync();
                        if (this == null || !_retained || IsOpened || HostPanel == null || !HostPanel.IsOpened)
                        {
                            return;
                        }
                        FrontFrameTrace.BeginPreparation();
                        int end = Mathf.Min(first + batch, graphics.Count);
                        for (int i = first; i < end; ++i)
                        {
                            Graphic target = graphics[i];
                            if (target != null && target.enabled && !target.TryGetComponent<FrontMotionInk>(out _))
                            {
                                target.gameObject.AddComponent<FrontMotionInk>();
                            }
                        }
                        FrontFrameTrace.EndPreparation(end == graphics.Count ? "ready" : "ink");
                    }
                }
            }
            catch (System.Exception error)
            {
                // 不把装了一半的控件交给前台。释放自己，下次由正式入口按需创建。
                if (this != null && _retained && !IsOpened)
                {
                    ReleaseRetained(HostPanel);
                }
                RevLog.Warn("已放弃设置预备实例 " + error.Message, "RevGame");
            }
        }

        /// <summary>没有空闲帧或提前点击时，只补齐仍未完成的通用页，画面和下载页不阻塞本次操作。</summary>
        private void EnsureGeneralPage()
        {
            while (_nextStep != AssemblyStep.Ready)
            {
                AssembleNext();
            }
        }

        /// <summary>正常创建和后台装配共用一套顺序。只有整步成功后才推进。</summary>
        private void AssembleNext()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var budget = Revolution.RevFrameBudget.Measure(Revolution.RevFramePhase.RenderPreparation, "RevGame.UI.Settings.Assemble");
#endif
            switch (_nextStep)
            {
                case AssemblyStep.Controls:
                    BindGeneralControls();
                    _nextStep = AssemblyStep.Header;
                    break;
                case AssemblyStep.Header:
                    FrontFrameTrace.Mark("pages");
                    BuildSettingsHeader(GameDisplaySettings.Visuals, _tglVerticalSync != null, GameDisplaySettings.Available);
                    _nextStep = AssemblyStep.Audio;
                    break;
                case AssemblyStep.Audio:
                    FinishSettingsPages(GameDisplaySettings.Available);
                    _nextStep = AssemblyStep.Ready;
                    FrontFrameTrace.Mark("bound");
                    break;
            }
        }

        /// <summary>挂载原来的窗口、章节与音量控件。实际显示时再订阅实时数值。</summary>
        private void BindGeneralControls()
        {
            _displayModes.SetActive(GameDisplaySettings.Available);
            BindCampaignStoryReplay();
            if (RevServices.GetRequired<GameDisplaySettings>().VerticalSyncAvailable)
            {
                BindVerticalSync(GameDisplaySettings.Available);
            }
            _sldSfx = transform.Find("card/sldSfx")?.GetComponent<Slider>();
            _sfxVolumeText = transform.Find("card/sfxVolumeText")?.GetComponent<Text>();
            if (_sldSfx != null)
            {
                BindSfxPreview();
            }
        }

        /// <summary>用正式布局创建远征选项，再把本面板的保存回调接到复选框。</summary>
        private void BindCampaignStoryReplay()
        {
            _tglCampaignStoryReplay = CreateCampaignStoryReplayRow(_card, (RectTransform)_displayModes.transform, _tglMute);
            _tglCampaignStoryReplay.onValueChanged.AddListener(OnCampaignStoryReplay);
        }

        /// <summary>为新实例增加一行。运行时与离屏预览共用间距，调用者自行绑定本次打开的保存回调。</summary>
        public static Toggle CreateCampaignStoryReplayRow(RectTransform card, RectTransform displayModes, Toggle mute)
        {
            const float RowHeight = 64f;
            var position = ((RectTransform)mute.transform).anchoredPosition;
            // 卡片原锚点居中。扩高后向下移半行，再把原有控件移回原来的位置。
            card.sizeDelta += new Vector2(0f, RowHeight);
            card.anchoredPosition -= new Vector2(0f, RowHeight / 2);
            foreach (RectTransform child in card)
            {
                // 非居中锚点也要按各自的比例补偿。后续动态创建的试听按钮单独对齐原静音行。
                float anchorY = Mathf.Lerp(child.anchorMin.y, child.anchorMax.y, child.pivot.y);
                child.anchoredPosition += new Vector2(0f, RowHeight * (1f - anchorY));
            }
            // 旧保存提示贴在卡片底部。它要随着底边再下移一行，为复选框留出完整的触控区域。
            if (card.Find("help") is RectTransform footer)
            {
                footer.anchoredPosition -= new Vector2(0f, RowHeight);
            }
            displayModes.anchoredPosition -= new Vector2(0f, RowHeight);
            Toggle replay = Instantiate(mute, card, false);
            replay.name = "tglCampaignStoryReplay";
            ((RectTransform)replay.transform).anchoredPosition = position - new Vector2(0f, RowHeight / 2);
            Text label = replay.GetComponentInChildren<Text>(true);
            label.text = "远征章节重放剧情";
            label.alignment = TextAnchor.MiddleLeft;
            label.rectTransform.anchoredPosition = new Vector2(115f, 0f);
            label.rectTransform.sizeDelta = new Vector2(250f, 50f);
            label.raycastTarget = true;
            replay.onValueChanged = new Toggle.ToggleEvent();
            return replay;
        }

        /// <summary>在既有显示卡中复用静音复选框和原字体，预览保留同步行，独立包同时显示窗口行。</summary>
        private void BindVerticalSync(bool windowModes)
        {
            var card = (RectTransform)_displayModes.transform;
            const float HalfExtraHeight = 40f;
            if (windowModes)
            {
                // 保留原窗口行的位置，只向下扩展卡片，为同步控件增加一行。
                card.sizeDelta += new Vector2(0f, HalfExtraHeight * 2f);
                card.anchoredPosition -= new Vector2(0f, HalfExtraHeight);
                foreach (RectTransform control in card)
                {
                    control.anchoredPosition += new Vector2(0f, HalfExtraHeight);
                }
            }
            else
            {
                foreach (Transform control in card)
                {
                    control.gameObject.SetActive(false);
                }
            }

            float rowY = windowModes ? -45f : 0f;
            _tglVerticalSync = Instantiate(_tglMute, card, false);
            _tglVerticalSync.name = "tglVerticalSync";
            ((RectTransform)_tglVerticalSync.transform).anchoredPosition = new Vector2(-238f, rowY);
            Text label = _tglVerticalSync.GetComponentInChildren<Text>(true);
            label.text = "垂直同步";
            label.fontSize = 28;
            label.raycastTarget = true;
            _tglVerticalSync.onValueChanged = new Toggle.ToggleEvent();
            _tglVerticalSync.onValueChanged.AddListener(OnVerticalSync);

            _verticalSyncStatus = Instantiate(label, card, false);
            _verticalSyncStatus.name = "verticalSyncStatus";
            _verticalSyncStatus.rectTransform.anchoredPosition = new Vector2(190f, rowY);
            _verticalSyncStatus.rectTransform.sizeDelta = new Vector2(320f, 50f);
            _verticalSyncStatus.raycastTarget = false;
            _displayModes.SetActive(true);
        }

        /// <summary>在静音与恢复默认之间复用按钮样式，试听声音走玩家当前的音效总线。</summary>
        private void BindSfxPreview()
        {
            var source = _card.Find("btnDefault").GetComponent<Button>();
            Button preview = Instantiate(source, _card, false);
            preview.name = "btnPreviewSfx";
            var rect = (RectTransform)preview.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(.51f, .5f);
            rect.anchoredPosition = new Vector2(0f, _tglMute.GetComponent<RectTransform>().anchoredPosition.y);
            rect.sizeDelta = new Vector2(128f, 52f);
            preview.GetComponentInChildren<Text>(true).text = "试听";
            preview.onClick = new Button.ButtonClickedEvent();
            preview.onClick.AddListener(() => RevSound.Play("Place", volume: .35f));
        }

        /// <summary>每次展开都读取最新设置，再用同一条时间线处理通用页、窗口行和遮罩。</summary>
        protected override void OnPartOpen()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var budget = Revolution.RevFrameBudget.Measure(Revolution.RevFramePhase.RenderPreparation, "RevGame.UI.Settings.Open");
#endif
            if (_preparing)
            {
                return;
            }
            FrontFrameTrace.Mark("open");
            EnsureGeneralPage();
            // 保留的实例只带回控件，重新读取当前值。切回通用页时不播放旧页的二次动画。
            _rendered = null;
            if (_retained)
            {
                _retained = false;
                transform.SetAsLastSibling();
                SelectPage(false);
            }
            _visual.Changed += DrawVisualState;
            _closing = false;
            _input.interactable = true;
            _tglCampaignStoryReplay.SetIsOnWithoutNotify(RevServices.GetRequired<StoryProgress>().ReplayCampaignChapters);
            _model = RevServices.GetRequired<GameAudioSettings>().Model;
            _subscription = _model.Subscribe(RenderSettings);
            if (_sldSfx != null)
            {
                _sldSfx.onValueChanged.AddListener(OnSfx);
            }
            RenderSettings();

            RevEvent.AddEventListener(GameDisplaySettings.ChangedEvent, RefreshDisplay, owner: this);
            RefreshDisplay();
            FrontFrameTrace.Mark("motion");
            FrontMotion.Open(transform, "dialog", null);
            if (_downloadPage != null && _updatePage == null)
            {
                PrepareDownloadPageAsync(++_downloadBuildVersion).Forget();
            }
        }

        /// <summary>把复选框的真实玩家输入写入当前会话的剧情偏好。</summary>
        private static void OnCampaignStoryReplay(bool enabled)
        {
            RevServices.GetRequired<StoryProgress>().SetReplayCampaignChapters(enabled);
        }

        /// <summary>每次模型提交只读一份快照，分别更新实际变化的音乐、音效与静音字段。</summary>
        private void RenderSettings()
        {
            AudioSettingsFrame value = _model.Read();
            if (!_rendered.HasValue || value.Volume != _rendered.Value.Volume)
            {
                RenderVolume(value.Volume, animate: _rendered.HasValue);
            }
            if (!_rendered.HasValue || value.Muted != _rendered.Value.Muted)
            {
                _tglMute.SetIsOnWithoutNotify(value.Muted);
            }
            if (_sldSfx != null && (!_rendered.HasValue || value.SfxVolume != _rendered.Value.SfxVolume))
            {
                _sldSfx.SetValueWithoutNotify(value.SfxVolume);
                if (_sfxVolumeText != null)
                {
                    _sfxVolumeText.text = Mathf.RoundToInt(value.SfxVolume * 100f) + "%";
                }
            }
            _rendered = value;
        }

        /// <summary>更新百分比和滑杆；外部变更可缓动，首次显示直接使用存档值。</summary>
        private void RenderVolume(float volume, bool animate)
        {
            StopVolumeTween();
            if (!Mathf.Approximately(_sldBgm.value, volume))
            {
                if (animate && FrontMotion.Enabled)
                {
                    _volumeTween = DOTween.To(() => _sldBgm.value, _sldBgm.SetValueWithoutNotify, volume, VolumeTransitionSeconds)
                        .SetEase(Ease.OutCubic).SetUpdate(true).SetRecyclable(false);
                }
                else
                {
                    _sldBgm.SetValueWithoutNotify(volume);
                }
            }
            _volumeText.text = Mathf.RoundToInt(volume * 100f) + "%";
        }

        /// <summary>停止上一段追赶并放掉句柄，让手动拖动拥有最终显示值。</summary>
        private void StopVolumeTween()
        {
            _volumeTween?.Kill(false);
            _volumeTween = null;
        }

        /// <summary>玩家拖动滑杆时接管显示，再通过业务写侧更新音量。</summary>
        [RevSliderChanged("sldBgm")]
        private void OnBgm(float value)
        {
            StopVolumeTween();
            RevServices.GetRequired<GameAudioSettings>().SetVolume(value);
        }

        /// <summary>滑杆直接提交游戏音效偏好，由服务更新音效总线。</summary>
        private static void OnSfx(float value)
        {
            RevServices.GetRequired<GameAudioSettings>().SetSfxVolume(value);
        }

        /// <summary>玩家切换静音，保留之前的音量偏好。</summary>
        [RevToggleChanged("tglMute")]
        private void OnMute(bool value)
        {
            RevServices.GetRequired<GameAudioSettings>().SetMuted(value);
        }

        /// <summary>一次业务指令恢复两路默认音量与音乐静音状态。</summary>
        [RevButtonClick("btnDefault")]
        private void OnDefault()
        {
            RevServices.GetRequired<GameAudioSettings>().RestoreDefault();
        }

        /// <summary>关闭按钮和返回键共用收起动画，动画完成后关闭本 Part。</summary>
        [RevButtonClick("btnClose")]
        private void OnCloseClick()
        {
            if (!IsOpened || _closing)
            {
                return;
            }
            _closing = true;
            _input.interactable = false;
            FrontMotion.Close(transform, "dialog", FinishClose);
        }

        /// <summary>只保留同一大厅或选关生命周期里的轻量设置页。进入资源页后仍按原路径销毁异步会话。</summary>
        private bool _retained;

        /// <summary>宿主退场时连同休眠的 Part 归还资源，避免下次打开宿主时被框架自动打开。</summary>
        internal static void ReleaseRetained(RevUIPanel host)
        {
            if (host == null)
            {
                return;
            }
            AudioSettingsPart part = host.GetComponentInChildren<AudioSettingsPart>(true);
            if (part != null && part._retained && !part.IsOpened && part.HostPanel == host)
            {
                part._retained = false;
                // Destroy 延迟到帧末，先摘下已失活的旧对象，防止同帧重新打开宿主时误命中。
                part.transform.SetParent(null, false);
                part.ClosePart();
            }
        }

        /// <summary>只缓存无下载与版本会话的实例。ClosePart(false) 仍会执行完整解绑、偏好保存与停表。</summary>
        private void FinishClose()
        {
            if (_closing && IsOpened)
            {
                _retained = _updates == null && (HostPanel is HomePanel || HostPanel is LevelSelectPanel);
                ClosePart(destroy: !_retained);
            }
        }

        /// <summary>设置在最上层时先关设置，重复按返回时等待当前关闭完成。</summary>
        protected override bool OnPartBack()
        {
            OnCloseClick();
            return true;
        }

        /// <summary>回读窗口状态与同步偏好，刷新控件时不重新产生玩家输入。</summary>
        private void RefreshDisplay()
        {
            var display = RevServices.GetRequired<GameDisplaySettings>();
            if (GameDisplaySettings.Available)
            {
                RenderModes(display.Fullscreen);
                _btnWindowed.interactable = !display.Switching && display.Fullscreen;
                _btnFullscreen.interactable = !display.Switching && !display.Fullscreen;
            }
            if (_tglVerticalSync != null)
            {
                _tglVerticalSync.SetIsOnWithoutNotify(display.VerticalSyncEnabled);
                _verticalSyncStatus.text = display.VerticalSyncEnabled ? "跟随显示器刷新率" : "不限帧";
            }
            // 移动端没有同步控件，重开停留在画面页时也需要刷新生效档位。
            DrawVisualState(false);
        }

        /// <summary>玩家点选复用的复选框，交给全局显示服务立即应用并保存偏好。</summary>
        private static void OnVerticalSync(bool enabled)
        {
            RevServices.GetRequired<GameDisplaySettings>().SetVerticalSync(enabled);
        }

        /// <summary>向桌面服务申请窗口模式，等平台确认。</summary>
        [RevButtonClick("btnWindowed")]
        private void OnWindowed()
        {
            RevServices.GetRequired<GameDisplaySettings>().SetFullscreen(false);
        }

        /// <summary>向桌面服务申请无边框全屏，等平台确认。</summary>
        [RevButtonClick("btnFullscreen")]
        private void OnFullscreen()
        {
            RevServices.GetRequired<GameDisplaySettings>().SetFullscreen(true);
        }

        /// <summary>先停观察和交互，再保存声音及窗口偏好。随宿主退场也走同一收尾。</summary>
        protected override void OnPartClose()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var budget = Revolution.RevFrameBudget.Measure(Revolution.RevFramePhase.RenderPreparation, "RevGame.UI.Settings.Close");
#endif
            if (_preparing)
            {
                return;
            }
            ++_downloadBuildVersion;
            _showAfterBuild = false;
            FrontFrameTrace.Mark("close");
            FrontMotion.Reset(transform);
            DetachDownloads();
            if (_visual != null)
            {
                _visual.Changed -= DrawVisualState;
            }
            _subscription.Dispose();
            _subscription = default;
            _model = default;
            if (_sldSfx != null)
            {
                _sldSfx.onValueChanged.RemoveListener(OnSfx);
            }
            StopVolumeTween();
            gameObject.SetActive(false);
            RevServices.Get<GameAudioSettings>()?.Save();
            RevServices.Get<GameDisplaySettings>()?.Save();
        }

        /// <summary>宿主关闭和外部销毁共用的幂等清理。避免旧回调访问已经销毁的控件。</summary>
        private void DetachDownloads()
        {
            UnbindUpdates();
            GameDownloads.Changed -= RefreshDownloads;
            _cancelDownload = true;
        }

        /// <summary>外部销毁时兜底断开下载、模型和缓动，随后交给框架归还资源租约。</summary>
        protected override void OnDestroy()
        {
            FrontMotion.Reset(transform);
            DetachDownloads();
            if (_visual != null)
            {
                _visual.Changed -= DrawVisualState;
            }
            _subscription.Dispose();
            if (_tglVerticalSync != null)
            {
                _tglVerticalSync.onValueChanged.RemoveListener(OnVerticalSync);
            }
            if (_tglCampaignStoryReplay != null)
            {
                _tglCampaignStoryReplay.onValueChanged.RemoveListener(OnCampaignStoryReplay);
            }
            if (_sldSfx != null)
            {
                _sldSfx.onValueChanged.RemoveListener(OnSfx);
            }
            StopVolumeTween();
            _downloadBuilder?.Dispose();
            _downloadBuilder = null;
            base.OnDestroy();
        }
    }
}
