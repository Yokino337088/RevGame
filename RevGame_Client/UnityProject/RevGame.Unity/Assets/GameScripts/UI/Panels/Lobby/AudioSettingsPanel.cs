using DG.Tweening;
using RevGame.Services;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>设置面板把声音模型投影到控件，用户操作统一转交设置服务。</summary>
    [RevUIPanel("UI/Panel/Settings", RevUILayer.Popup, CacheMode = RevUICacheMode.DestroyOnClose, Mask = RevUIMaskMode.ClickBlock)]
    public sealed class AudioSettingsPanel : RevUIPanel
    {
        /// <summary>外部改音量时滑杆追到新值的非缩放秒数。</summary>
        private const float VolumeTransitionSeconds = .16f;

        /// <summary>实际 UGUI 滑杆范围 0～1，程序写入时不重新发送输入。</summary>
        [RevBind] private Slider _sldBgm;

        /// <summary>静音开关只控制 BGM，原音量继续在滑杆显示。</summary>
        [RevBind] private Toggle _tglMute;

        /// <summary>面板上显示给玩家的 0～100% 数值。</summary>
        [RevBind] private Text _volumeText;

        /// <summary>仅支持桌面窗口模式时显示这一组按钮。</summary>
        [RevBind("displayModes")] private GameObject _displayModes;

        /// <summary>切回窗口模式的控件，切换在途期间不可用。</summary>
        [RevBind("displayModes/btnWindowed")] private Button _btnWindowed;

        /// <summary>切到无边框全屏的控件，切换在途期间不可用。</summary>
        [RevBind("displayModes/btnFullscreen")] private Button _btnFullscreen;

        /// <summary>当前滑杆追赶动画。手动输入、重新显示值和关窗都会先停止它。</summary>
        private Tween _volumeTween;

        /// <summary>首屏直接落值，打开后才允许外部设置变化播放动画。</summary>
        private bool _animateVolume;

        /// <summary>首次装配适配移动安全区，并根据平台显示桌面窗口设置组。</summary>
        protected override void OnBindView()
        {
            GameMobileLayout.EnableSafePanel(transform, "veil");
            _displayModes.SetActive(GameDisplaySettings.Available);
        }

        /// <summary>本轮打开读取最新音量并按字段订阅。面板在关窗或交割取消时先解绑模型。</summary>
        protected override void OnOpen()
        {
            _animateVolume = false;
            var binding = CreateStateBinding(RevServices.GetRequired<GameAudioSettings>().Model);
            binding.Bind(frame => frame.Volume, RenderVolume);
            binding.Bind(frame => frame.Muted, RenderMute);
            binding.Refresh();
            _animateVolume = true;

            RevEvent.AddEventListener(GameDisplaySettings.ChangedEvent, RefreshDisplay, owner: this);
            RefreshDisplay();
        }

        /// <summary>音量字段变化时更新百分比与滑杆。玩家直接拖动时，手柄已由 UGUI 落位。</summary>
        private void RenderVolume(float volume)
        {
            _volumeTween?.Kill();
            _volumeTween = null;
            if (!Mathf.Approximately(_sldBgm.value, volume))
            {
                if (_animateVolume)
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

        /// <summary>写入模型里的选中态，避免程序变动再次触发玩家输入。</summary>
        private void RenderMute(bool muted)
        {
            _tglMute.SetIsOnWithoutNotify(muted);
        }

        /// <summary>玩家拖动滑杆时接管表现，并通过业务写侧更新音量。</summary>
        [RevSliderChanged("sldBgm")]
        private void OnBgm(float value)
        {
            _volumeTween?.Kill();
            _volumeTween = null;
            RevServices.GetRequired<GameAudioSettings>().SetVolume(value);
        }

        /// <summary>玩家设置静音，交给业务保留原音量偏好。</summary>
        [RevToggleChanged("tglMute")]
        private void OnMute(bool value)
        {
            RevServices.GetRequired<GameAudioSettings>().SetMuted(value);
        }

        /// <summary>一次业务指令恢复音量和静音默认值。</summary>
        [RevButtonClick("btnDefault")]
        private void OnDefault()
        {
            RevServices.GetRequired<GameAudioSettings>().RestoreDefault();
        }

        /// <summary>使用正常关窗流程结束这轮设置。</summary>
        [RevButtonClick("btnClose")]
        private void OnCloseClick()
        {
            CloseSelf();
        }

        /// <summary>按操作系统已确认的模式和切换状态更新两个按钮。</summary>
        private void RefreshDisplay()
        {
            if (!GameDisplaySettings.Available)
            {
                return;
            }
            var display = RevServices.GetRequired<GameDisplaySettings>();
            _btnWindowed.interactable = !display.Switching && display.Fullscreen;
            _btnFullscreen.interactable = !display.Switching && !display.Fullscreen;
        }

        /// <summary>请求切换到窗口模式，等待实际平台确认。</summary>
        [RevButtonClick("btnWindowed")]
        private void OnWindowed()
        {
            RevServices.GetRequired<GameDisplaySettings>().SetFullscreen(false);
        }

        /// <summary>请求无边框全屏，等待实际平台确认。</summary>
        [RevButtonClick("btnFullscreen")]
        private void OnFullscreen()
        {
            RevServices.GetRequired<GameDisplaySettings>().SetFullscreen(true);
        }

        /// <summary>模型观察已由面板框架解绑。随后停动画并显式提交设置检查点。</summary>
        protected override void OnClose()
        {
            _volumeTween?.Kill();
            _volumeTween = null;
            RevEvent.RemoveAllByOwner(this);

            RevServices.Get<GameAudioSettings>()?.Save();
            RevServices.Get<GameDisplaySettings>()?.Save();
        }

        /// <summary>按已有设置页淡入时长播放动画。</summary>
        protected override void PlayOpenTransition(System.Action onDone)
        {
            RevUIAnim.Play(this, RevUIAnimPreset.FadeIn, .12f, onDone, owner: this);
        }

        /// <summary>按已有设置页收起动画完成交割。</summary>
        protected override void PlayCloseTransition(System.Action onDone)
        {
            RevUIAnim.Play(this, RevUIAnimPreset.PopOut, .1f, onDone, owner: this);
        }
    }
}
