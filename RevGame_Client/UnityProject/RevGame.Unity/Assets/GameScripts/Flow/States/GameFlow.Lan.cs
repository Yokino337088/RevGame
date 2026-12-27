using System;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pvp;
using RevGame.Pvp.Networking;
using RevGame.Services;
using RevGame.UI;
using Revolution;
using UnityEngine;

namespace RevGame.Flow
{
    /// <summary>局域网邀请跟随整次游戏会话。页面只负责显示，切页不会撤销玩家授权。</summary>
    public sealed partial class GameFlow
    {
        // 使用常驻流程作为计时器所有者，暂停游戏时仍能处理邀请和过期。
        private RevTimerHandle _lanTimer;
        // 配置只在首次授权后加载，防止慢加载期间反复请求。
        private PvpConfig _lanConfig;
        // 只有玩家授权后才解析常驻服务，未开启邀请时保持围棋模块按需加载。
        private PvpService _lanService;
        // 配置在途时仅等待同一请求。
        private bool _loadingLanConfig;
        // 启动失败后限频重试，避免无网络时持续刷日志。
        private float _lanRetryAt;
        // 用邀请对象区分同名玩家以及同一玩家的第二次邀请。
        private LanPeerInfo _shownInvitation;
        // 弹窗随邀请失效而关闭，不能把上一张卡的点击交给下一条邀请。
        private GameConfirmation _lanPrompt;
        // 切场期间由流程独占原始票据，禁止重新宣告第二个身份。
        private LanPeerTransport _joiningLan;

        /// <summary>只读检查当前跨页邀请是否已经交付顶层窗口。</summary>
        internal bool LanInviteVisible => _lanPrompt?.IsVisible == true;

        /// <summary>只有支持发现的真实会话才能在玩家授权后接收同网邀请。</summary>
        private void StartLanReception()
        {
            if (LanPeerTransport.SupportsDiscovery && !RevServices.GetRequired<StoryProgress>().IsIsolated)
            {
                _lanTimer = RevTimer.Every(.2f, PollLanReception, domain: RevTimeDomain.Unscaled, owner: this);
            }
        }

        /// <summary>配置失败只影响被动接收，下一轮会重新核对授权。</summary>
        private async RevTask LoadLanConfigAsync()
        {
            _loadingLanConfig = true;
            try
            {
                await RevDataTableManager.LoadAsync<PvpRuleTable>();
                if (!_disposed)
                {
                    _lanConfig = PvpConfig.Read(true);
                }
            }
            catch (Exception error)
            {
                _lanRetryAt = Time.unscaledTime + 10f;
                RevLog.Warn("局域网配置加载失败：" + error.Message, "Pvp");
            }
            finally
            {
                _loadingLanConfig = false;
            }
        }

        /// <summary>局域网页自己接收。跨页弹窗只读来邀票据的玩法和昵称，过场中或票据变更时撤下旧窗。</summary>
        private void PollLanReception()
        {
            if (_disposed || _joiningLan != null || _acceptingLan)
            {
                return;
            }
            if (!PvpService.LobbyLanAllowed)
            {
                CloseLanPrompt();
                _lanService?.StopLobbyLan();
                _lanService = null;
                return;
            }
            var service = _lanService ??= RevServices.GetRequired<PvpService>();
            // 连接后原端口还会广播忙碌名片。不能再用新身份宣告空闲，否则别人会看到同一人两次。
            if (service.Lan is { IsDiscovering: true })
            {
                CloseLanPrompt();
                service.StopLobbyLan();
                return;
            }
            if (!service.LobbyLanListening && Time.unscaledTime >= _lanRetryAt)
            {
                if (_lanConfig == null)
                {
                    if (!_loadingLanConfig)
                    {
                        LoadLanConfigAsync().Forget();
                    }
                    return;
                }
                service.StartLobbyLan(_lanConfig);
                if (!service.LobbyLanListening)
                {
                    _lanRetryAt = Time.unscaledTime + 10f;
                }
            }
            service.PollLobbyLan();
            var invite = service.LobbyLanInvitation;
            if (!ReferenceEquals(invite, _shownInvitation) || IsTransitioning || _loading != null)
            {
                CloseLanPrompt();
            }
            if (invite == null || _lanPrompt != null || IsTransitioning || _loading != null)
            {
                return;
            }
            _shownInvitation = invite;
            string name = invite.Name.Replace('<', '＜').Replace('>', '＞');
            bool duel = invite.DuelInvitation;
            string title = "来自 " + name + (duel ? " 的决斗邀请" : " 的围棋邀请");
            string destination = duel ? "进入决斗选角" : "进入九路围棋对局";
            string message = Screen == GameScreen.Home || Screen == GameScreen.LevelSelect
                ? "接受后直接" + destination : "接受后将离开当前玩法，" + destination;
            _lanPrompt = new GameConfirmation(title, message, duel ? "接受决斗" : "接受对局", "暂不接受",
                () => ReplyGlobalInvitation(invite, true), () => ReplyGlobalInvitation(invite, false),
                () => ReplyGlobalInvitation(invite, false),
                new GameMessageBoxLayout(panelSize: new Vector2(1096, 551), confirmPosition: new Vector2(205, -143),
                    cancelPosition: new Vector2(-205, -143), titleArea: new Rect(.05f, .62f, .90f, .18f),
                    portrait: new GamePortraitReference { Atlas = "UIBattle", SpriteName = "MatchInvite" },
                    lanInvite: true, duelInvite: duel));
        }

        /// <summary>点击时再推进一次网络，先处理发送端撤回和超时，只有明确接受才离开当前页面。</summary>
        internal bool ReplyGlobalInvitation(LanPeerInfo invite, bool accept)
        {
            if (_disposed || invite == null || !ReferenceEquals(invite, _shownInvitation))
            {
                return false;
            }
            CloseLanPrompt();
            var service = RevServices.GetRequired<PvpService>();
            service.PollLobbyLan();
            if (!ReferenceEquals(invite, service.LobbyLanInvitation))
            {
                return false;
            }
            if (!accept || !PvpService.LobbyLanAllowed)
            {
                service.DeclineLobbyLanInvitation();
                return !accept;
            }
            if (IsTransitioning || _loading != null || _joiningLan != null)
            {
                return false;
            }
            _joiningLan = service.TakeLobbyLanInvitation();
            JoinLanAsync(invite).Forget();
            return true;
        }

        /// <summary>复用正常退场以保存进度、退房和关闭旧域。原票据只交给新对局一次。</summary>
        private async RevTask JoinLanAsync(LanPeerInfo invite)
        {
            var listener = _joiningLan;
            try
            {
                if (_audioSettingsPart != null && _audioSettingsPart.IsOpened)
                {
                    _audioSettingsPart.ClosePart();
                }
                if (Screen != GameScreen.Home)
                {
                    if (!ReturnHome())
                    {
                        return;
                    }
                    while (!_disposed && IsTransitioning)
                    {
                        listener.Poll();
                        await RevTask.Yield();
                    }
                }
                if (_disposed || Screen != GameScreen.Home || _loading != null)
                {
                    return;
                }
                listener.Poll();
                if (!ReferenceEquals(listener.IncomingInvitation, invite))
                {
                    LastError = "这条局域网邀请已失效";
                    return;
                }
                CancelStory();
                PvpDestination = "Lan";
                IsTransitioning = true;
                _joiningLan = null;
                EnterPvpFromButton(listener);
            }
            finally
            {
                if (ReferenceEquals(listener, _joiningLan))
                {
                    _joiningLan = null;
                    listener.Dispose();
                }
            }
        }

        /// <summary>先撤销身份再释放弹窗，防止关闭回调误拒下一次邀请。</summary>
        private void CloseLanPrompt()
        {
            _shownInvitation = null;
            _lanPrompt?.Dispose();
            _lanPrompt = null;
        }

        /// <summary>退出游戏时回收全局计时器、未回复和交接中的端口。</summary>
        private void StopLanReception()
        {
            _lanTimer.Stop();
            CloseLanPrompt();
            _joiningLan?.Dispose();
            _joiningLan = null;
            _lanService?.StopLobbyLan();
            _lanService = null;
        }
    }
}
