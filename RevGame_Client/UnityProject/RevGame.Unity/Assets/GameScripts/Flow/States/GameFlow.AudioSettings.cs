using System;
using RevGame.Core;
using RevGame.Endless;
using RevGame.Pvp;
using RevGame.UI;
using Revolution;

namespace RevGame.Flow
{
    /// <summary>本部分集中实现游戏流程中的音频设置相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class GameFlow
    {
        /// <summary>设置从首次资源请求开始阻止玩法输入，直到宿主完成装配或撤销。</summary>
        private bool _audioSettingsOpening;

        /// <summary>本次设置的运行实例，由当前页面的 RevUI 生命周期回收。</summary>
        private AudioSettingsPart _audioSettingsPart;

        /// <summary>设置打开、收起或加载期间禁止新的场景和战斗操作。</summary>
        public bool IsAudioSettingsVisible => _audioSettingsOpening || (_audioSettingsPart != null && _audioSettingsPart.IsOpened);

        /// <summary>准备请求与玩家请求共用 RevUI 的在途合并，同一时刻仅记录本代菜单宿主。</summary>
        private RevUIPanel _preparingSettings;

        /// <summary>前台点击优先。同一资源在途时由原请求直接打开，不在两次回调之间隐藏实例。</summary>
        internal bool IsPreparingSettings(RevUIPanel host)
        {
            return !_audioSettingsOpening && host != null && _preparingSettings == host;
        }

        /// <summary>只给已就绪的大厅或选关准备一个未显示的 Part。不会设置遮挡或打开玩法下载。</summary>
        internal void PrepareAudioSettings(RevUIPanel host)
        {
            if (_disposed || IsAudioSettingsVisible || host == null || !host.IsOpened ||
                (host.IsCovered && !IsTransitioning) || (Screen != GameScreen.Home && Screen != GameScreen.LevelSelect) ||
                host != GetAudioSettingsHost() || host.GetComponentInChildren<AudioSettingsPart>(true) != null)
            {
                return;
            }
            _preparingSettings = host;
            try
            {
                FrontFrameTrace.BeginPreparation(true);
                RevUIPart.Create<AudioSettingsPart>(host, part =>
                {
                    if (ReferenceEquals(_preparingSettings, host))
                    {
                        _preparingSettings = null;
                    }
                    if (part != null)
                    {
                        part.FinishPreparation();
                    }
                });
                FrontFrameTrace.EndPreparation("request");
            }
            catch (Exception error)
            {
                _preparingSettings = null;
                RevLog.Warn("设置准备已跳过 " + error.Message, "RevGame");
            }
        }

        /// <summary>首页、选关、战斗和 GM 使用同一入口。由当前可见页面承载设置。</summary>
        public bool OpenAudioSettings()
        {
            if (IsGameplayBlocked || _disposed)
            {
                LastError = "当前流程暂不能打开设置";
                return false;
            }

            RevUIPanel host = GetAudioSettingsHost();
            if (host == null || !host.IsOpened || host.IsCovered)
            {
                LastError = "当前页面暂不能承载设置";
                return false;
            }

            _audioSettingsOpening = true;
            FrontFrameTrace.Mark("request");
            try
            {
                RevUIPart.Create<AudioSettingsPart>(host, part => FinishOpeningAudioSettings(host, part));
                return true;
            }
            catch (Exception error)
            {
                _audioSettingsOpening = false;
                LastError = "声音设置打开失败：" + error.Message;
                RevLog.Exception(error, "声音设置打开失败", "RevGame");
                return false;
            }
        }

        /// <summary>选当前页面。战斗准备栏在 HUD 上方，因此准备阶段由准备栏承载模态设置。</summary>
        private RevUIPanel GetAudioSettingsHost()
        {
            return Screen switch
            {
                GameScreen.Home => RevUI.Get<HomePanel>(),
                GameScreen.LevelSelect => RevUI.Get<LevelSelectPanel>(),
                GameScreen.Battle => RevUI.IsOpen<PreparePanel>() ? (RevUIPanel)RevUI.Get<PreparePanel>() : RevUI.Get<BattleHudPanel>(),
                GameScreen.Endless => RevUI.Get<EndlessHudPanel>(),
                GameScreen.Pvp => (RevUIPanel)RevUI.Get<DuelHudPanel>() ?? RevUI.Get<PvpPanel>(),
                _ => null
            };
        }

        /// <summary>只发布仍归当前页面的结果。宿主关闭时框架交付空值，解除流程门禁。</summary>
        private void FinishOpeningAudioSettings(RevUIPanel host, AudioSettingsPart part)
        {
            FrontFrameTrace.Mark("delivered");
            _audioSettingsOpening = false;
            if (_disposed || host == null || !host.IsOpened || !ReferenceEquals(host, GetAudioSettingsHost()))
            {
                if (part != null)
                {
                    part.ClosePart();
                }
                return;
            }
            if (part == null || !part.IsOpened)
            {
                LastError = "声音设置子界面加载失败";
                RevLog.Error(LastError, "RevGame");
                return;
            }
            _audioSettingsPart = part;
        }
    }
}
