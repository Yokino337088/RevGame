#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using System.Diagnostics;
using RevGame.Pvp.Duel;
using RevGame.Pvp.Networking;

namespace RevGame.Pvp
{
    /// <summary>
    /// 两份隔离 PvP 服务的真实局域网业务验收。两端只走 Begin、StartLan、Invite、ReplyInvitation、Submit、LeaveRoom。
    /// 不注入消息、不修改棋盘、不共享 GoCore：每手实际经过 UDP/UTP、版本握手、协议解析与独立规则重算。
    /// 外层每帧 Tick。超时只用于测试收尾，失败和取消都 Dispose 两端，保留玩家服务和存档。
    /// </summary>
    public sealed class PvpLanGameChecks : IDisposable
    {
        /// <summary>保存配置，供诊断用例读取。</summary>
        private readonly PvpConfig _config;
        /// <summary>跟踪诊断用例的 AI 助手是否成立。</summary>
        private readonly bool _agents;
        /// <summary>跟踪诊断用例的长游戏是否成立。</summary>
        private readonly bool _longGame;
        /// <summary>跟踪诊断用例的分析是否成立。</summary>
        private readonly bool _analysis;
        // 是否运行本次决斗分支；旧围棋回归仍使用原路径。
        private readonly bool _duel;
        /// <summary>独立决斗用例从局域网邀请直接选角，整个过程中不能创建九路棋局。</summary>
        private readonly bool _directInvite;
        /// <summary>只拒绝首次决斗邀请，第二次由同一设备正式接受。</summary>
        private bool _declinedOnce;
        // 通过白方真实 UTP 连接验证空棋盘测试入口，不伪造局面或权威回包。
        private readonly bool _duelTestEntry;
        // 对账验收延长决斗到真实终局。错误样本测试只改白方发出的对账值，原生命令和快照均不变。
        private readonly bool _duelHashAudit;
        /// <summary>跟踪诊断用例的决斗哈希不一致是否成立。</summary>
        private readonly bool _duelHashMismatch;
        // 画面验收时借用空闲场景的 PvP 服务作为黑方。仅夹具创建的端点由夹具直接 Dispose。
        private readonly PvpService _visibleHost;
        // 手动准备验收只给夹具白方接收测试操作，玩家黑方仍用正式 UI。
        private readonly bool _manualPreparation;
        /// <summary>跟踪诊断用例的客方加载已释放是否成立。</summary>
        private bool _guestLoadReleased;
        // 只读客端自己的回执，测试不可假设宿主先收到 Choosing 就等于白方可操作。
        internal bool GuestCanPick => _guest?.DuelCanPick == true;
        // Dispose 会清理服务的局内计数，报告保留最后一次观测。
        private int _hostMatchedFrame, _guestMatchedFrame, _hostMismatchFrame, _guestMismatchFrame;
        /// <summary>保存主方已确认，供诊断用例读取；保存客方已确认，供诊断用例读取；保存权威端黑方报告，供诊断用例读取；保存权威端白方报告，供诊断用例读取。</summary>
        private int _hostAcknowledged, _guestAcknowledged, _authorityBlackReports, _authorityWhiteReports;
        /// <summary>保存主方决斗帧，供诊断用例读取；保存客方决斗帧，供诊断用例读取；保存主方决斗哈希，供诊断用例读取；保存客方决斗哈希，供诊断用例读取；保存决斗终态帧，供诊断用例读取；保存首次周期已匹配帧，供诊断用例读取。</summary>
        private int _hostDuelFrame, _guestDuelFrame, _hostDuelHash, _guestDuelHash, _duelTerminalFrame, _firstPeriodicMatchedFrame;
        /// <summary>保存主方决斗错误，供诊断用例读取；保存客方决斗错误，供诊断用例读取。</summary>
        private string _hostDuelError = "", _guestDuelError = "";
        // 双方收到分歧后，跨过三个逻辑帧的墙钟时间再核对双方没有继续推进。
        private double _duelMismatchObservedAt;
        /// <summary>保存主方帧时刻不一致，供诊断用例读取；保存客方帧时刻不一致，供诊断用例读取。</summary>
        private int _hostFrameAtMismatch, _guestFrameAtMismatch;
        /// <summary>跟踪诊断用例的冻结之后不一致是否成立。</summary>
        private bool _frozenAfterMismatch;
        // 两席分别观察到本机预测先于该端已确认位置，退出后留作结构化验收证据。
        private bool _hostPredictedMotion;
        // 白方也必须通过相同入口采样，避免仅低五位输入的黑方有效。
        private bool _guestPredictedMotion;
        // 两端已核对的布置棋谱序号；下一手必须等双方同步才提交。
        private int _duelSeedSequence;
        /// <summary>供诊断用例执行业务操作和读取状态的主方服务引用。</summary>
        private PvpService _host;
        /// <summary>供诊断用例执行业务操作和读取状态的客方服务引用。</summary>
        private PvpService _guest;
        /// <summary>保存截止时间，供诊断用例读取。</summary>
        private double _deadline;
        /// <summary>显式启动聊天验收时保留可见棋局，直到清理或超时。</summary>
        internal bool ChatPreview { get; set; }
        /// <summary>保存步骤，供诊断用例读取。</summary>
        private int _step;
        /// <summary>跟踪诊断用例的已释放是否成立。</summary>
        private bool _disposed;

        /// <summary>跟踪诊断用例的完成是否成立。</summary>
        public bool Complete { get; private set; }
        /// <summary>跟踪诊断用例的已通过是否成立。</summary>
        public bool Passed { get; private set; }
        /// <summary>跟踪诊断用例的已清理是否成立。</summary>
        public bool Cleaned { get; private set; }
        /// <summary>读取当前详情，由所属对象在状态变化时更新。</summary>
        public string Detail { get; private set; } = "尚未开始";
        /// <summary>读取当前断言，由所属对象在状态变化时更新。</summary>
        public int Assertions { get; private set; }
        /// <summary>读取当前主方时序，由所属对象在状态变化时更新。</summary>
        public int HostSequence { get; private set; }
        /// <summary>读取当前客方时序，由所属对象在状态变化时更新。</summary>
        public int GuestSequence { get; private set; }
        /// <summary>读取当前主方哈希，由所属对象在状态变化时更新。</summary>
        public string HostHash { get; private set; } = string.Empty;
        /// <summary>读取当前客方哈希，由所属对象在状态变化时更新。</summary>
        public string GuestHash { get; private set; } = string.Empty;
        /// <summary>读取当前胜方，由所属对象在状态变化时更新。</summary>
        public string Winner { get; private set; } = string.Empty;
        /// <summary>读取当前黑方提子数，由所属对象在状态变化时更新。</summary>
        public int BlackCaptures { get; private set; }

        // 仅允许 HUD 验收控制它自己创建的可见测试房间。
        internal bool OwnsVisibleDuel(PvpService service)
        {
            return !_disposed && _visibleHost == service && service.DuelId.Length != 0;
        }

        /// <summary>从隔离客端取同一逻辑帧，用于验证可见技巧局的封帧和命中共同结果。</summary>
        internal bool TryReadVisibleOpponent(PvpService visible, int frame, out DuelSnapshot snapshot)
        {
            snapshot = default;
            if (!OwnsVisibleDuel(visible) || _guest.DuelSnapshot.Frame < frame || _guest.DuelSnapshot.Frame - frame >= 32 ||
                _guest.DuelDisplay.Baseline > frame || _guest.DuelId != visible.DuelId)
            {
                return false;
            }
            snapshot = _guest.DuelDisplay.Get(frame);
            return true;
        }

        /// <summary>创建隔离双端。普通决斗走棋局挑战，独立邀请先切换两次玩法验证列表重置。</summary>
        public PvpLanGameChecks(PvpConfig config, bool agents = false, bool longGame = false, bool duel = false, bool duelHashAudit = false, bool duelHashMismatch = false, bool duelTestEntry = false, bool analysis = false, PvpService visibleHost = null, bool manualPreparation = false, bool directInvite = false)
        {
            _config = config;
            _agents = agents;
            _longGame = longGame;
            _analysis = analysis;
            _directInvite = directInvite;
            _duel = duel || directInvite;
            _duelTestEntry = duelTestEntry;
            _duelHashAudit = duelHashAudit;
            _duelHashMismatch = duelHashMismatch;
            _visibleHost = visibleHost;
            _manualPreparation = manualPreparation;
        }

        // 可见准备夹具的白方通过独立 PvpService 发选角、锁角和真实 UTP 上报。仅该夹具可控制。
        internal bool ApplyGuestPreparation(PvpService visible, int role, bool confirm, bool releaseLoad)
        {
            if (!_manualPreparation || !OwnsVisibleDuel(visible))
            {
                return false;
            }
            if (releaseLoad && _guest.DuelPrep?.phase == DuelPrepPhase.Loading)
            {
                _guestLoadReleased = true;
                return true;
            }
            return !releaseLoad && _guest.SelectDuelRole((DuelRole)role, confirm);
        }

        // 隔离夹具默认确认两席鸦鸦。无界面端由夹具上报进度，可见宿主仍需真实预加载。
        private void DriveFixturePreparation()
        {
            _guest.ShowDuelSelection();
            if (_visibleHost == null)
            {
                _host.ShowDuelSelection();
            }
            if (!_manualPreparation)
            {
                _host.SelectDuelRole(DuelRole.Yaya, true);
                _guest.SelectDuelRole(DuelRole.Yaya, true);
            }
            if (_visibleHost == null)
            {
                _host.ReportDuelSceneProgress(100);
            }
            _guest.ReportDuelSceneProgress(!_manualPreparation || _guestLoadReleased ? 100 : 37);
        }

        // 把同一 UTP 夹具的两席观测与宿主权威收包计数一起交给验收工具。
        internal Dictionary<string, object> DuelHashState()
        {
            return new Dictionary<string, object>
            {
                // 可见测试局不强制启用对账注错，直接读取两席当前的编号、就绪与实战帧。
                ["hostId"] = _host?.DuelId, ["guestId"] = _guest?.DuelId,
                ["hostReady"] = _host?.DuelBothReady, ["guestReady"] = _guest?.DuelBothReady,
                ["hostLiveFrame"] = _host?.DuelSnapshot.Frame, ["guestLiveFrame"] = _guest?.DuelSnapshot.Frame,
                ["enabled"] = _duelHashAudit, ["injectMismatch"] = _duelHashMismatch,
                ["sampleInterval"] = DuelConfig.HashSampleFrames, ["terminalFrame"] = _duelTerminalFrame,
                ["firstPeriodicMatchedFrame"] = _firstPeriodicMatchedFrame,
                ["hostFrame"] = _hostDuelFrame, ["guestFrame"] = _guestDuelFrame,
                ["hostHash"] = _hostDuelHash, ["guestHash"] = _guestDuelHash,
                ["hostMatchedFrame"] = _hostMatchedFrame, ["guestMatchedFrame"] = _guestMatchedFrame,
                ["hostMismatchFrame"] = _hostMismatchFrame, ["guestMismatchFrame"] = _guestMismatchFrame,
                ["hostAcknowledged"] = _hostAcknowledged, ["guestAcknowledged"] = _guestAcknowledged,
                ["authorityBlackReports"] = _authorityBlackReports, ["authorityWhiteReports"] = _authorityWhiteReports,
                ["frozenAfterMismatch"] = _frozenAfterMismatch,
                ["hostError"] = _hostDuelError, ["guestError"] = _guestDuelError,
                ["hostPredictedMotion"] = _hostPredictedMotion, ["guestPredictedMotion"] = _guestPredictedMotion
            };
        }

        /// <summary>只绑定回环设备。直接邀请先跑搜索切换，再复用双方原生决斗就绪和封帧检查。</summary>
        public bool Start(out string reason)
        {
            if (_disposed || _host != null || _config == null)
            {
                reason = "局域网业务夹具已使用或缺少真实导表配置。";
                return false;
            }
            _deadline = Now + (ChatPreview ? 300 : _longGame ? 120 : _duel ? 45 : 20);
            _host = _visibleHost ?? new PvpService();
            _guest = new PvpService();
            try
            {
                if (_visibleHost == null)
                {
                    _host.Begin(_config);
                }
                _guest.Begin(_config);
                // 两端都在本机，固定使用回环地址，避免并行广播改变测试夹具的端点选择。
                _host.StartLan("业务验收黑方", loopbackOnly: true, duel: _directInvite);
                _guest.StartLan("业务验收白方", loopbackOnly: true, listenOnly: true);
                _step = _directInvite ? -2 : 0;
                if (_analysis)
                {
                    PvpAgentChecks.InstallAnalysis(_host, false);
                    PvpAgentChecks.InstallAnalysis(_guest, false);
                }
                if (_host.Lan == null || !_host.Lan.IsDiscovering || _guest.Lan == null || !_guest.Lan.IsDiscovering)
                {
                    reason = "局域网业务发现未启动：" + _host.Status + "；" + _guest.Status;
                    Fail(reason);
                    return false;
                }
                Detail = "等待两份真实业务服务发现彼此";
                reason = string.Empty;
                return true;
            }
            catch (Exception error)
            {
                reason = "业务夹具启动失败：" + error.Message;
                Fail(reason);
                return false;
            }
        }

        /// <summary>推进当前诊断用例。</summary>
        public void Tick()
        {
            if (Complete || _disposed || _host == null)
            {
                return;
            }
            try
            {
                if (_visibleHost == null)
                {
                    // 场景使用的宿主已由 PvP 域驱动，夹具只替隔离端点轮询，避免同帧重复运行。
                    _host.Poll();
                }
                _guest.Poll();
                CaptureState();
                if (Now >= _deadline)
                {
                    Fail("局域网业务护栏超时，步骤 " + _step + "：" + Detail + "；黑方=" + _host.Status + "；白方=" + _guest.Status);
                    return;
                }
                Advance();
            }
            catch (Exception error)
            {
                Fail("局域网业务夹具异常：" + error);
            }
        }

        /// <summary>等待时不重放操作。独立决斗先检查重搜和拒绝重邀，随后跳过建盘与挑战步骤。</summary>
        private void Advance()
        {
            if (_directInvite && (_host.Core != null || _guest.Core != null))
            {
                Fail("决斗邀请错误地建立了围棋对局");
                return;
            }
            switch (_step)
            {
                case -2:
                case -1:
                    if (!HasPeer(_host.Lan, _guest.Lan.LocalId))
                    {
                        return;
                    }
                    // 确认列表非空后再按另一种搜索，避免用初次打开的空列表冒充刷新成功。
                    bool duel = _step == -1;
                    if (duel)
                    {
                        _host.StartLanDuel("业务验收黑方");
                    }
                    else
                    {
                        _host.StartLan("业务验收黑方");
                    }
                    if (Check(_host.Lan.IsSearching && _host.Lan.SearchDuel == duel && _host.Lan.Peers.Count == 0,
                        "切换邀请类型必须重新搜索并清空旧列表"))
                    {
                        Next(duel ? "等待决斗对手重新出现" : "等待普通围棋搜索结果");
                    }
                    return;
                case 0:
                    if (_host.Lan.PendingOutgoingInvitation || !HasPeer(_host.Lan, _guest.Lan.LocalId, requireIdle: true) ||
                        !HasPeer(_guest.Lan, _host.Lan.LocalId))
                    {
                        return;
                    }
                    Assertions += 2;
                    if (!Check(_host.Invite(_guest.Lan.LocalId), _host.Status))
                    {
                        return;
                    }
                    Next("等待白方收到并接受实际邀请");
                    break;
                case 1:
                    if (_guest.Lan.IncomingInvitation == null)
                    {
                        return;
                    }
                    if (!Check(_guest.Lan.IncomingInvitation.DuelInvitation == _directInvite,
                        "来邀玩法与发出时选择的玩法不一致"))
                    {
                        return;
                    }
                    if (_directInvite && !_declinedOnce)
                    {
                        if (Check(_guest.ReplyInvitation(false) && _guest.Lan.IncomingInvitation == null, "拒绝后未清除原邀请"))
                        {
                            _declinedOnce = true;
                            _step = 0;
                            Detail = "等待邀请方收到拒绝后重新邀请";
                        }
                        return;
                    }
                    if (!Check(_guest.ReplyInvitation(true), _guest.Status))
                    {
                        return;
                    }
                    Next("等待双方协议版本和规则握手完成");
                    break;
                case 2:
                    if (_directInvite)
                    {
                        if (_host.Connected && _guest.Connected &&
                            Check(_host.MySide == GoSide.Black && _guest.MySide == GoSide.White &&
                                _host.Lan.DuelInvitation && _guest.Lan.DuelInvitation, "直达决斗的席位或邀请类型错误"))
                        {
                            _step = 31;
                            Detail = "等待决斗邀请双方进入同一选角流程";
                        }
                        return;
                    }
                    if (!_host.Connected || !_guest.Connected || _host.Core == null || _guest.Core == null)
                    {
                        return;
                    }
                    if (ChatPreview)
                    {
                        // 玩家从真实棋盘点击决斗后，回环对手也要选角并报加载进度。
                        // 转入共用的双端校验步骤，保留玩家已经建立的决斗和棋谱。
                        if (_host.DuelId.Length != 0 || _guest.DuelId.Length != 0)
                        {
                            _step = 31;
                            Detail = "等待双方进入同一决斗";
                            return;
                        }
                        // 双端都通过正常发送接口投递，先等白方消息到达再回话。
                        if (_guest.ChatLines.Count == 0)
                        {
                            _guest.SendChat("你好，请多指教！");
                        }
                        else if (_host.ChatLines.Count == 1)
                        {
                            _host.SendChat("请多指教！");
                        }
                        else if (_guest.ChatLines.Count == 2 && _guest.ChatLines[1].Body == "请多指教！")
                        {
                            _guest.SendChat("这局一起加油！");
                        }
                        Detail = $"聊天回环 黑方{_host.ChatLines.Count} 白方{_guest.ChatLines.Count}";
                        return;
                    }
                    if (_analysis && !_host.AnalysisFresh)
                    {
                        return;
                    }
                    if (_analysis && !Check(_host.PositionAnalysis.BlackPercent == 35 && _guest.PositionAnalysis == null, "开局只有执黑的一方收到分析，棋盘未被修改"))
                    {
                        return;
                    }
                    if (!Check(_host.MySide == GoSide.Black && _guest.MySide == GoSide.White, "邀请者没有执黑或受邀者没有执白") || !Synced(0))
                    {
                        return;
                    }
                    if (_duel)
                    {
                        _step = 30;
                        return;
                    }
                    if (!Submit(_host, GoAction.Play, 1, 0))
                    {
                        return;
                    }
                    Next("等待黑(1,0)在双方提交");
                    break;
                // 用真实传输让黑方下子、白方停手，构造有分差的局面。
                case 30:
                    if (_duelTestEntry)
                    {
                        if (Check(_host.Core.MoveNumber == 0 && _guest.Core.MoveNumber == 0 &&
                                  !_host.CanChallengeDuel && !_guest.CanChallengeDuel &&
                                  _host.CanTestDuel && _guest.CanTestDuel && _guest.TestDuel(),
                                  "空棋盘正常挑战关闭，白方测试入口可经真实 UTP 请求"))
                        {
                            Next("等待黑方批准空棋盘测试并同步同一决斗标识");
                        }
                        return;
                    }
                    if (!Synced(_duelSeedSequence))
                    {
                        return;
                    }
                    if (_duelSeedSequence == GoCore.DuelForecastMove)
                    {
                        if (Check(_guest.CanChallengeDuel && !_host.CanChallengeDuel && _guest.ChallengeDuel(), "第 50 手只有劣势白方可走 P2P 决斗入口"))
                        {
                            Next("等待实际 UTP 传送决斗邀请");
                        }
                        return;
                    }
                    if (!Check(!_host.CanChallengeDuel && !_guest.CanChallengeDuel, "未到第 50 手，双方不可开启决斗"))
                    {
                        return;
                    }
                    int point = _duelSeedSequence / 2;
                    bool blackTurn = _duelSeedSequence % 2 == 0;
                    bool expansion = _host.Core.Phase == GoPhase.Expanding;
                    GoAction action = expansion ? GoAction.SkipExpansion : blackTurn ? GoAction.Play : GoAction.Pass;
                    if (Submit(blackTurn ? _host : _guest, action, expansion ? -1 : point % 9, expansion ? -1 : point / 9))
                    {
                        _duelSeedSequence++;
                    }
                    break;
                // 先对齐双端决斗标识，只标记宿主就绪以检验屏障。
                case 31:
                    if (_host.DuelId.Length == 0 || _guest.DuelId.Length == 0)
                    {
                        return;
                    }
                    if (Check(_host.DuelId == _guest.DuelId, "P2P 双端决斗标识一致"))
                    {
                        Next("等待双方选角并汇报预加载进度");
                    }
                    break;
                // 确认单边就绪没有推进后，再让白方就绪。
                case 32:
                    DriveFixturePreparation();
                    if (_host.DuelPrep?.phase != DuelPrepPhase.Released || _guest.DuelPrep?.phase != DuelPrepPhase.Released)
                    {
                        return;
                    }
                    if (!Check(_host.DuelSnapshot.Frame == 0 && _guest.DuelSnapshot.Frame == 0, "单边就绪不能推进帧"))
                    {
                        return;
                    }
                    if (_duelHashMismatch)
                    {
                        // 配置只属于本测试的客端。它仍走真实白方 UTP 请求，宿主不会收到本地伪造的结果。
                        _guest.DuelHashCorruptFrameForCheck = DuelConfig.HashSampleFrames;
                    }
                    if (_visibleHost == null)
                    {
                        _host.MarkDuelSceneReady();
                    }
                    _guest.MarkDuelSceneReady();
                    Next("等待双方原生 FIFO 和 UTP 帧流推进");
                    break;
                // 两端通过正式意图入口移动和攻击，在同一帧核对世界指纹与命中。
                case 33:
                    if (_visibleHost != null)
                    {
                        // 可见局等待真实 HUD 输入。正式 GameFlow 完成场景加载后才为黑方声明就绪。
                        Detail = "已建立可见双端决斗，等待真实 HUD 跳跃";
                        return;
                    }
                    int frame = _host.DuelSnapshot.Frame;
                    _host.SetDuelInput(frame < 12 ? 1 : 0, frame >= 12 ? 1 : 0);
                    _guest.SetDuelInput(frame < 12 ? -1 : 0, 0);
                    _hostPredictedMotion |= ObservePredictedMovement(_host, black: true);
                    _guestPredictedMotion |= ObservePredictedMovement(_guest, black: false);
                    if (_duelHashAudit)
                    {
                        CheckDuelHashExchange();
                        return;
                    }
                    if (frame >= 25 && frame == _guest.DuelSnapshot.Frame &&
                        Check(_host.DuelSnapshot.Hash == _guest.DuelSnapshot.Hash &&
                              _host.DuelSnapshot.SecondHealth < Duel.DuelConfig.Health &&
                              _hostPredictedMotion && _guestPredictedMotion &&
                              _host.DuelError.Length == 0 && _guest.DuelError.Length == 0, "P2P 同帧原生指纹和实际命中一致"))
                    {
                        Passed = true;
                        Complete = true;
                        Detail = (_directInvite ? "决斗重搜、拒绝重邀、无棋盘选角与封帧通过，帧=" :
                            _duelTestEntry ? "P2P UTP 空棋盘白方测试入口与封帧通过，棋步=0 帧=" : "P2P UTP 封帧验证通过，帧=") +
                            frame + " 指纹=" + _host.DuelSnapshot.Hash;
                        Dispose();
                    }
                    break;
                case 3:
                    if (_analysis && !_guest.AnalysisFresh)
                    {
                        return;
                    }
                    if (_analysis && !Check(!_host.AnalysisFresh && _guest.PositionAnalysis.BlackPercent == 76 &&
                        _guest.Core.TryPreview(GoSide.White, _guest.PositionAnalysis.Suggestion.X, _guest.PositionAnalysis.Suggestion.Y, out _),
                        "换手后旧建议过期，白方新建议在真实规则下合法"))
                    {
                        return;
                    }
                    if (!Synced(1) || !Submit(_guest, GoAction.Play, 0, 0))
                    {
                        return;
                    }
                    Next("等待白(0,0)在双方提交");
                    break;
                case 4:
                    if (!Synced(2) || !Submit(_host, GoAction.Play, 0, 1))
                    {
                        return;
                    }
                    Next("等待黑(0,1)提掉角上白子");
                    break;
                case 5:
                    if (!Synced(3))
                    {
                        return;
                    }
                    if (_agents)
                    {
                        // 仅替换HTTP策略，两端仍通过真实UTP发送、解析并独立重算每手指纹。
                        if (_longGame)
                        {
                            PvpAgentChecks.InstallLongGame(_host);
                            PvpAgentChecks.InstallLongGame(_guest);
                        }
                        else
                        {
                            PvpAgentChecks.Install(_host);
                            PvpAgentChecks.Install(_guest);
                        }
                        BindModelSeats(_host);
                        BindModelSeats(_guest);
                        if (!Check(_host.SetAgentControl(true) && _guest.SetAgentControl(true), "双方Agent托管未开启"))
                        {
                            return;
                        }
                        BlackCaptures = _host.Core.BlackCaptures;
                        _step = 20;
                        return;
                    }
                    bool capture = _host.Core.BlackCaptures == 1 && _guest.Core.BlackCaptures == 1
                        && _host.Core.GetStone(0, 0) == GoSide.Empty && _guest.Core.GetStone(0, 0) == GoSide.Empty;
                    if (!Check(capture, "角上提子结果或双方提子计数不一致") || !Submit(_guest, GoAction.Pass))
                    {
                        return;
                    }
                    BlackCaptures = 1;
                    Next("等待白方真实停一手");
                    break;
                case 6:
                    if (!Synced(4) || !Submit(_host, GoAction.Pass))
                    {
                        return;
                    }
                    _step = 9;
                    break;
                case 20:
                    if (_host.Core.Phase != GoPhase.Finished || _guest.Core.Phase != GoPhase.Finished)
                    {
                        return;
                    }
                    if (!Check(CorrectSeat(_host, "black-fixture") && CorrectSeat(_guest, "white-fixture"), "联机模型没有按实际座位分配"))
                    {
                        return;
                    }
                    if (_longGame && !Check(_host.Core.PlacementLimitReached && _host.Core.StateHash == _guest.Core.StateHash, "长局未落满68手或指纹分歧"))
                    {
                        return;
                    }
                    _step = 9;
                    break;
                case 9:
                    if (!Synced(_longGame ? _host.Core.Sequence : 5))
                    {
                        return;
                    }
                    bool result = _host.Core.Phase == GoPhase.Finished && _guest.Core.Phase == GoPhase.Finished
                        && _host.Core.Winner == _guest.Core.Winner && _host.Core.EndReason == GoEndReason.Scored
                        && _guest.Core.EndReason == GoEndReason.Scored && _host.Core.Score.DifferenceHalfPoints == _guest.Core.Score.DifferenceHalfPoints;
                    if (!Check(result, "双方终局阶段、胜者或计分不一致"))
                    {
                        return;
                    }
                    Winner = _host.Core.Winner.ToString();
                    if (_visibleHost != null && !_duel)
                    {
                        // HUD 验收保留双端终局，等待显式清理，原来的超时保护仍有效。
                        Detail = "双端计分一致，等待查看结算";
                        _step = 11;
                        break;
                    }
                    _host.LeaveRoom();
                    Next("等待真实离开消息送达并关闭连接");
                    break;
                case 10:
                    if (_host.Lan != null || _host.Core != null || _guest.Connected)
                    {
                        return;
                    }
                    if (!Check(_guest.Core != null && (_longGame ? _guest.Core.PlacementLimitReached : _guest.Core.Sequence == 5) && _guest.Core.Phase == GoPhase.Finished, "对方退出不应删掉本端已完成棋谱"))
                    {
                        return;
                    }
                    Dispose();
                    if (!Check(Cleaned && _host.Lan == null && _guest.Lan == null, "业务夹具退出后仍持有局域网端点"))
                    {
                        return;
                    }
                    Complete = true;
                    Passed = true;
                    Detail = "双端真实业务联机、规则握手、提子、每手指纹一致、" + (_longGame ? "落满68手" : "双停一手") + "自动计分及退出清理通过";
                    break;
            }
        }

        // 与决斗场景调用同一个服务入口。预测提前移动时，同步帧号和指纹必须仍保持原值。
        private static bool ObservePredictedMovement(PvpService service, bool black)
        {
            DuelSnapshot before = service.DuelSnapshot;
            if (!service.TrySampleDuelMotion(0, out DuelPredictedMotion motion))
            {
                return false;
            }
            DuelSnapshot after = service.DuelSnapshot;
            if (before.Frame != after.Frame || before.Hash != after.Hash)
            {
                throw new InvalidOperationException("预测试算修改了已确认副本。");
            }
            return black ? motion.X > before.FirstX : motion.X < before.SecondX;
        }

        // 健康用例必须等到两席收到终局确认。失败用例必须是同一个已封口样本的分歧。
        private void CheckDuelHashExchange()
        {
            DuelSnapshot host = _host.DuelSnapshot;
            DuelSnapshot guest = _guest.DuelSnapshot;
            _hostDuelFrame = host.Frame;
            _guestDuelFrame = guest.Frame;
            _hostDuelHash = host.Hash;
            _guestDuelHash = guest.Hash;
            _hostMatchedFrame = _host.DuelHashMatchedFrame;
            _guestMatchedFrame = _guest.DuelHashMatchedFrame;
            _hostMismatchFrame = _host.DuelHashMismatchFrame;
            _guestMismatchFrame = _guest.DuelHashMismatchFrame;
            _hostAcknowledged = _host.DuelHashSamplesAcknowledgedForCheck;
            _guestAcknowledged = _guest.DuelHashSamplesAcknowledgedForCheck;
            _authorityBlackReports = _host.DuelHashReportsForCheck((int)GoSide.Black);
            _authorityWhiteReports = _host.DuelHashReportsForCheck((int)GoSide.White);
            _hostDuelError = _host.DuelError;
            _guestDuelError = _guest.DuelError;
            if (_duelHashMismatch)
            {
                if (_hostMismatchFrame == 0 || _guestMismatchFrame == 0)
                {
                    return;
                }
                if (_duelMismatchObservedAt == 0)
                {
                    if (!Check(_hostMismatchFrame == DuelConfig.HashSampleFrames &&
                               _guestMismatchFrame == _hostMismatchFrame &&
                               _hostDuelError.Length > 0 && _guestDuelError.Length > 0 &&
                               host.Frame >= _hostMismatchFrame && guest.Frame >= _guestMismatchFrame,
                               "白方错误指纹应通过 UTP 被权威发现，并由两端报告同一个样本帧。"))
                    {
                        return;
                    }
                    _hostFrameAtMismatch = host.Frame;
                    _guestFrameAtMismatch = guest.Frame;
                    _duelMismatchObservedAt = Now;
                    return;
                }
                if (Now - _duelMismatchObservedAt < 3 * DuelConfig.FrameMs / 1000.0)
                {
                    return;
                }
                _frozenAfterMismatch = host.Frame == _hostFrameAtMismatch && guest.Frame == _guestFrameAtMismatch;
                if (!Check(_frozenAfterMismatch, "两端发现指纹分歧后不应继续推进。"))
                {
                    return;
                }
                CompleteDuelHashCheck("白方错误样本经 UTP 被权威拒绝，两端报告帧 " + _hostMismatchFrame + " 分歧并停止推进。");
                return;
            }
            if (_hostMismatchFrame != 0 || _guestMismatchFrame != 0 ||
                _hostDuelError.Length != 0 || _guestDuelError.Length != 0)
            {
                Fail("正常决斗的同帧对账不应报错。");
                return;
            }
            int interval = DuelConfig.HashSampleFrames;
            if (host.Result == 0 || guest.Result == 0)
            {
                if (_firstPeriodicMatchedFrame == 0 && _hostMatchedFrame >= interval && _guestMatchedFrame >= interval)
                {
                    _firstPeriodicMatchedFrame = Math.Min(_hostMatchedFrame, _guestMatchedFrame);
                }
                return;
            }
            _duelTerminalFrame = host.Frame;
            if (host.Frame != guest.Frame || host.Result != guest.Result || host.Hash != guest.Hash || host.SecondHealth != 0)
            {
                Fail("两个副本必须在实际命中结束后得到同一终局。");
                return;
            }
            if (_hostMatchedFrame < _duelTerminalFrame || _guestMatchedFrame < _duelTerminalFrame)
            {
                return;
            }
            // 终局恰好落在周期采样帧时，两种理由只产生一份报告。
            int expectedSamples = (_duelTerminalFrame + interval - 1) / interval;
            if (!Check(_firstPeriodicMatchedFrame == interval && _duelTerminalFrame > interval &&
                       _hostMatchedFrame == _duelTerminalFrame &&
                       _guestMatchedFrame == _duelTerminalFrame && _hostAcknowledged == expectedSamples &&
                       _guestAcknowledged == expectedSamples && _authorityBlackReports == expectedSamples &&
                       _authorityWhiteReports == expectedSamples, "黑白两席每个周期及终局样本应恰好被权威确认一次"))
            {
                return;
            }
            CompleteDuelHashCheck("P2P UTP 周期和终局对账通过，终局帧=" + _duelTerminalFrame + "，每席样本=" + expectedSamples);
        }

        /// <summary>完成决斗哈希检查。</summary>
        private void CompleteDuelHashCheck(string detail)
        {
            Passed = true;
            Complete = true;
            Detail = detail;
            Dispose();
        }

        /// <summary>返回诊断用例的已同步结果。</summary>
        private bool Synced(int sequence)
        {
            if (_host.Core == null || _guest.Core == null || _host.Core.Sequence < sequence || _guest.Core.Sequence < sequence)
            {
                return false;
            }
            return Check(_host.Core.Sequence == sequence && _guest.Core.Sequence == sequence && _host.Core.StateHash == _guest.Core.StateHash,
                "第 " + sequence + " 手双方序号或完整状态指纹不一致");
        }

        /// <summary>提交当前诊断用例。</summary>
        private bool Submit(PvpService service, GoAction action, int x = -1, int y = -1)
        {
            return Check(service.Submit(action, x, y), "提交 " + action + " 失败：" + service.Status);
        }

        /// <summary>执行抓帧状态，处理本次诊断用例操作。</summary>
        private void CaptureState()
        {
            // 离开会清空房主棋局；保留退出前最后一次非空值，报告仍能核对最终双方指纹。
            if (_host.Core != null)
            {
                HostSequence = _host.Core.Sequence;
                HostHash = _host.Core.StateHash.ToString();
            }
            if (_guest.Core != null)
            {
                GuestSequence = _guest.Core.Sequence;
                GuestHash = _guest.Core.StateHash.ToString();
            }
        }

        /// <summary>检查当前诊断用例。</summary>
        private bool Check(bool condition, string reason)
        {
            if (!condition)
            {
                Fail(reason);
                return false;
            }
            Assertions++;
            return true;
        }

        /// <summary>执行下一个，处理本次诊断用例操作。</summary>
        private void Next(string detail)
        {
            _step++;
            Detail = detail;
        }

        /// <summary>执行失败，处理本次诊断用例操作。</summary>
        private void Fail(string reason)
        {
            Complete = true;
            Passed = false;
            Detail = reason;
            Dispose();
        }

        /// <summary>拒绝包可能早于新一轮空闲宣告。准备重邀时等对方名片也恢复可用。</summary>
        private static bool HasPeer(LanPeerTransport transport, string id, bool requireIdle = false)
        {
            foreach (LanPeerInfo peer in transport.Peers)
            {
                if (peer.Id == id && (!requireIdle || !peer.Busy))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>诊断用例读取的当前时刻，由当前实例提供。</summary>
        private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        // 结束两个端点。共享的场景服务沿玩家退房入口清理，其所有权仍归 PvP 域。
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            try
            {
                if (_visibleHost != null)
                {
                    _visibleHost.LeaveRoom();
                }
                else
                {
                    _host?.Dispose();
                }
            }
            finally
            {
                _guest?.Dispose();
                Cleaned = true;
            }
        }
        /// <summary>两端用相同的虚拟配置，验证邀请者与受邀者各自只调用所属棋色。</summary>
        internal static void BindModelSeats(PvpService service)
        {
            var settings = service.AgentSettings;
            settings.Profiles.Add(new Agent.AgentProfile { id = "black", protocol = "Chat", model = "black-fixture", key = "fixture" });
            settings.Profiles.Add(new Agent.AgentProfile { id = "white", protocol = "Claude", model = "white-fixture", key = "fixture" });
            settings.BindSeats("black", "white");
        }

        /// <summary>只有本端模型成功完成所有己方请求才计为通过。</summary>
        private static bool CorrectSeat(PvpService service, string expected)
        {
            foreach (var record in service.AgentTrace)
            {
                if ((string)record["model"] != expected || (string)record["outcome"] != "response_valid")
                {
                    return false;
                }
            }
            return service.AgentTrace.Count > 0;
        }

    }
}
#endif
