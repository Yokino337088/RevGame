using System;
using RevGame.Pvp.Networking;
using RevGame.UI;
using RevGame.Flow;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>负责对战菜单交接、局域网邀请弹窗和普通棋局的入场，独立决斗由流程层接管。</summary>
    public sealed partial class PvpPanel
    {
        /// <summary>跟踪对战界面的战斗可见是否成立；跟踪对战界面的战斗转场是否成立。</summary>
        private bool _battleVisible, _battleTransition;
        /// <summary>保存已见状态，供对战界面读取。</summary>
        private string _seenStatus = "";
        /// <summary>切菜单或开始对局都会更新版本，旧开窗票据不能重写当前菜单。</summary>
        private int _menuVersion;
        /// <summary>卡片上实际展示的邀请副本，超时或换人后旧按钮不得回复新邀请。</summary>
        private LanPeerInfo _presentedInvitation;
        /// <summary>接受按钮直接写明将进入的玩法，避免玩家仅凭颜色判断。</summary>
        [RevBind("invite/accept/label")] private Text _acceptInvitationLabel;
        /// <summary>读取当前菜单，由所属对象在状态变化时更新。</summary>
        public string Menu { get; private set; } = "Entry";
        /// <summary>这一轮菜单请求的时间线，供程序判断是否已经交付。</summary>
        internal RevUIOpenTicket MenuTicket { get; private set; }
        /// <summary>跟踪对战界面的战斗可见是否成立。</summary>
        public bool BattleVisible { get { return _battleVisible; } }
        /// <summary>对战界面读取的战斗就绪，由当前实例提供。</summary>
        internal bool BattleReady => _battleVisible && !_battleTransition;

        /// <summary>将已绑定回调的邀请卡挂到发现页最上层。退回棋盘前先清除旧邀请，避免复用时闪现。</summary>
        public void MountInvitation(Transform parent)
        {
            PresentInvitation(parent == null ? null : Service.Lan?.IncomingInvitation);
            _invite.transform.SetParent(parent == null ? transform : parent, false);
            _invite.transform.SetAsLastSibling();
        }

        /// <summary>只撤下仍挂在关闭页的邀请控件，避免延迟关闭移走新页已接管的控件。</summary>
        internal void UnmountInvitation(Transform previousParent)
        {
            if (_invite.transform.parent == previousParent)
            {
                MountInvitation(null);
            }
        }

        /// <summary>按钮意图转发。当前菜单在目标页实际交割后更新。</summary>
        public void ShowDestination(string destination)
        {
            ShowDestinationAsync(destination).Forget();
        }

        /// <summary>走记录式开窗并等待页面交割。用于大厅切场首屏和后续菜单切换。</summary>
        internal async RevTask<bool> ShowDestinationAsync(string destination)
        {
            int version = ++_menuVersion;
            if (destination == "Tutorial")
            {
                // 业务先装配练习，再把同一块九路围棋盘交给教学操作。
                if (Service.Tutorial == null || _board == null)
                {
                    return false;
                }
                CloseMenus();
                Menu = "Tutorial";
                _battleTransition = false;
                _battleVisible = true;
                _board.gameObject.SetActive(true);
                RefreshView();
                return true;
            }
            if (destination == "Computer" || destination == "Local" || destination == "ModelMatch")
            {
                Menu = destination;
                if (destination == "ModelMatch")
                {
                    var settings = Service.AgentSettings;
                    if (!Service.StartModelMatch(settings.BlackId, settings.WhiteId))
                    {
                        PvpNoticePanel.ShowMessage(Service.AgentStatus);
                        return false;
                    }
                }
                else if (destination == "Computer")
                {
                    Service.StartComputer();
                }
                else
                {
                    Service.StartLocal();
                }
                // 从大厅直达本地对局时，外层GameFlow已有完整星雾遮挡；不重复打开同一过场面板。
                if (RevServices.GetRequired<GameFlow>().IsTransitioning && _board != null)
                {
                    CloseMenus();
                    _board.gameObject.SetActive(true);
                    _battleVisible = true;
                    Menu = "Battle";
                }
                return true;
            }

            RevUIOpenTicket ticket = destination switch
            {
                "Server" => RevUI.OpenTracked<PvpServerPanel>(deferAssembly: true),
                "Lan" => RevUI.OpenTracked<PvpLanPanel>(deferAssembly: true),
                _ => RevUI.OpenTracked<PvpEntryPanel>(deferAssembly: true)
            };
            MenuTicket = ticket;
            RevUIOpenStatus result = await ticket.WaitAsync();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            FrontPanelWarmup.Record(ticket);
#endif
            if (!_opening || version != _menuVersion)
            {
                return false;
            }
            if (result != RevUIOpenStatus.Succeeded)
            {
                if (result == RevUIOpenStatus.Failed)
                {
                    PvpNoticePanel.ShowMessage("页面打开失败，可继续使用当前菜单");
                }
                return false;
            }
            RevUI.Close<PvpAgentSettingsPanel>();
            Menu = destination == "Server" || destination == "Lan" ? destination : "Entry";
            PvpLanPanel lan = RevUI.Get<PvpLanPanel>();
            if (lan != null && Menu == "Lan")
            {
                MountInvitation(lan.transform);
                lan.StartListeningIfAllowed();
            }
            return true;
        }

        /// <summary>按实际棋盘状态刷新普通棋局与教学。未开局时接收邀请，决斗专局没有围棋棋盘。</summary>
        private void TickPresentation()
        {
            if (!_opening)
            {
                return;
            }
            if (Menu == "Tutorial" && Service.Tutorial != null)
            {
                // 先让反馈落屏，再由本轮面板的计时驱动下一课。
                RefreshView();
                TickTutorialAdvance(Service.Tutorial);
                return;
            }
            _confirmationQueue?.SetPhase(_battleVisible && !_battleTransition ? "Battle" : "Menu");
            if (_board != null && Service.Core != null && !_battleVisible && !_battleTransition && !RevServices.GetRequired<GameFlow>().IsTransitioning)
            {
                BeginBattlePresentation();
            }
            if (Service.Core == null && _battleVisible)
            {
                _battleVisible = false;
                // 切回大厅时资源组可能已经回收棋盘，不能再操作已失效的租约或重开菜单。
                if (_board != null)
                {
                    _board.gameObject.SetActive(false);
                }
                if (!RevServices.GetRequired<GameFlow>().IsTransitioning)
                {
                    ShowDestination("Entry");
                }
            }
            if (Service.Queued)
            {
                PvpNoticePanel.ShowQueue((int)Service.QueueElapsedSeconds);
                _seenStatus = Service.Status;
            }
            else if (Service.Status != _seenStatus && !string.IsNullOrEmpty(Service.Status))
            {
                _seenStatus = Service.Status;
                if (Service.ShouldShowStatusNotice)
                {
                    PvpNoticePanel.ShowMessage(_seenStatus);
                }
            }
            PresentInvitation(Service.Core == null ? Service.Lan?.IncomingInvitation : null);
            RefreshView();
        }

        /// <summary>仅在邀请换代时重写卡片。显示来自谁和接受后的玩法，与本机正在搜索的模式无关。</summary>
        private void PresentInvitation(LanPeerInfo invitation)
        {
            if (invitation != null && !ReferenceEquals(_presentedInvitation, invitation))
            {
                bool duel = invitation.DuelInvitation;
                string mode = duel ? "决斗" : "围棋";
                // 昵称与设备型号都可能很长，按卡片可用高度自动缩字，不遮挡接受和拒绝按钮。
                _invitationText.verticalOverflow = VerticalWrapMode.Truncate;
                _invitationText.color = duel ? PvpLanPanel.DuelInk : PvpLanPanel.GoInk;
                Set(_invitationText, "来自 " + invitation.Name + " 的" + mode + "邀请\n"
                    + invitation.DeviceName + " · " + invitation.DeviceModel);
                Set(_acceptInvitationLabel, duel ? "接受决斗" : "接受围棋邀请");
                // 卡片底图由对战面板动态装配，切回围棋时恢复原图颜色。
                var card = _invite.transform.Find("card");
                if (card != null && dialogCardSprite != null)
                {
                    card.GetComponent<Image>().color = duel ? PvpLanPanel.DuelPaper : Color.white;
                }
            }
            bool arriving = invitation != null && !_invite.activeSelf;
            _presentedInvitation = invitation;
            Show(_invite, invitation != null);
            if (arriving)
            {
                // 过期时立即移除旧应答，不让退场补间延长邀请有效期。
                FrontMotion.Open(_invite.transform, "dialog", null);
            }
        }

        // Unity计时器回调的薄适配；演出失败不吞错，退出版本检查避免旧异步关闭新面板。
        private async void BeginBattlePresentation()
        {
            _battleTransition = true;
            int version = _leaseVersion;
            LoadingPanel cover = null;
            try
            {
                // 先消费本次状态，防止同一Tick后续的普通“已连接”提示覆盖匹配成功提示。
                _seenStatus = Service.Status;
                PvpNoticePanel.ShowMessage(Service.Mode == PvpConnectionMode.Local ? "棋局准备就绪" : "匹配成功 · 即将进入对局");
                await RevTask.Delay(600);
                if (!_opening || version != _leaseVersion || Service.Core == null)
                {
                    return;
                }
                cover = await RevUI.OpenAsync<LoadingPanel>();
                cover.ResetCover();
                cover.SetData(new LoadingPanel.ProgressData(0, "正在展开棋盘…"));
                CloseMenus();
                _board.gameObject.SetActive(true);
                _battleVisible = true;
                Menu = "Battle";
                await RevTask.Yield();
                cover.SetData(new LoadingPanel.ProgressData(1, "棋局已就绪"));
                await cover.FadeOutAsync();
            }
            catch (Exception error)
            {
                RevLog.Exception(error, "对局转场失败", "Pvp");
                PvpNoticePanel.ShowMessage("对局转场失败，请返回后重试");
            }
            finally
            {
                if (cover != null)
                {
                    RevUI.Close<LoadingPanel>();
                }
                if (version == _leaseVersion)
                {
                    _battleTransition = false;
                }
            }
        }

        /// <summary>退出菜单时同步撤销候选，已关闭页面的回包不能覆盖棋局。</summary>
        private void CloseMenus()
        {
            ++_menuVersion;
            MenuTicket = null;
            // 决斗切场先关闭 HUD。此时发现页的 OnClose 可能已取不到宿主，需主动收回卡片。
            if (_invite.transform.parent != transform)
            {
                MountInvitation(null);
            }
            RevUI.Close<PvpAgentSettingsPanel>();
            RevUI.CloseGroup("PvpMenu");
        }

        /// <summary>接受卡片上这一份邀请，具体进围棋还是决斗由网络会话的票据决定。</summary>
        [RevButtonClick("accept")]
        private void AcceptInvitation()
        {
            ReplyPresentedInvitation(true);
        }

        /// <summary>拒绝卡片上这一份邀请，保留玩家自己的搜索模式。</summary>
        [RevButtonClick("decline")]
        private void DeclineInvitation()
        {
            ReplyPresentedInvitation(false);
        }

        /// <summary>点击和刷新可能相隔一个轮询周期，失效时只撤下旧弹窗，留给下一次刷新显示新邀请。</summary>
        private void ReplyPresentedInvitation(bool accept)
        {
            if (_presentedInvitation != null && ReferenceEquals(_presentedInvitation, Service.Lan?.IncomingInvitation))
            {
                Run(() => Service.ReplyInvitation(accept));
            }
            PresentInvitation(null);
        }
    }
}
