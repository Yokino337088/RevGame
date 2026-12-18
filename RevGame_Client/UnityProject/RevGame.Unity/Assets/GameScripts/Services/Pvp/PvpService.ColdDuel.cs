using System;
using RevGame.Pvp.Agent;
using RevGame.Pvp.Duel;
using RevGame.Pvp.Networking;
using Revolution;
using UnityEngine;

namespace RevGame.Pvp
{
    // 只持久化恢复身份和有限输入，不从磁盘直接还原胜负、血量或原生状态。
    [Serializable]
    internal sealed class ColdDuel
    {
        // 联机协议或规则变化后不再采用旧记录。
        public int fingerprint;
        // 上一次经过验证的服务器地址。
        public string endpoint;
        // 恢复握手需要的原昵称。
        public string nickname;
        // 匿名身份令牌只进平台保护槽，禁止写入诊断。
        public string token;
        // 原房也是本局的确定性种子。
        public string room;
        // 原座位，禁止在另一席重放输入。
        public int side;
        // 恢复握手所需的规则组。
        public bool rookie;
        // 原规则必须与本次表配置一致。
        public string rules;
        // 上次写入的 UTC 毫秒，超过一天不再自动尝试。
        public long saved;
        // 近期按钮的首次发送序号，按五槽取模。
        public int[] ids = new int[DuelInputStream.Width];
        // 首次发送的单席输入，恢复时只接受有效按钮。
        public int[] words = new int[DuelInputStream.Width];
        // 跨进程期限只用于淘汰失效点按，不进入战斗时钟。
        public long[] until = new long[DuelInputStream.Width];
    }

    // 持久记录仅用于真实服务器房间，离线夹具和隔离会话不访问正式槽。
    public sealed partial class PvpService
    {
        // 快照不可用时仅降级一次，原局仍按帧零恢复协议核对。
        private bool _coldFallback;
        // 首次向服务器报告的快照末帧，确认后清零，不影响以后普通断线。
        private int _snapshotAck;
        // 本次冷启动实际加载的原生检查点帧号。
        internal int ColdAnchor { get; private set; }
        // 从检查点补算至冻结末帧的步数，不含恢复以后的普通对战。
        internal int ColdSteps { get; private set; }
        // 当前进程正在更新的恢复记录，离场后释放。
        private ColdDuel _journal;
        // 等待新连接读回冻结元数据期间阻止普通准备命令。
        private bool _coldPending;
        // 本局持久化发生故障后停止高频重试，在线对战继续。
        private bool _journalFailed;
        // 仅在冷启动已经取得权威边界后为真。
        internal bool ColdRestored { get; private set; }

        // 启动大厅仅调用一次。无效、损坏或已换版的记录不得阻断正常启动。
        internal static ColdDuel ReadColdDuel()
        {
            try
            {
                string json = PvpAgentSettingsStore.DuelRecord("load");
                if (string.IsNullOrEmpty(json))
                {
                    return null;
                }
                var data = JsonUtility.FromJson<ColdDuel>(json);
                long age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - data.saved;
                if (age >= 0 && age <= 86400000 && data.fingerprint == DuelAuthority.NetworkFingerprint &&
                    data.token?.Length == 64 && !string.IsNullOrEmpty(data.room) && data.side is 1 or 2 &&
                    data.ids?.Length == DuelInputStream.Width && data.words?.Length == DuelInputStream.Width &&
                    data.until?.Length == DuelInputStream.Width && FantasyGoTransport.TryParseEndpoint(data.endpoint, out _, out _))
                {
                    return data;
                }
            }
            catch (Exception)
            {
                RevLog.Warn("无法读取上次决斗，已返回普通入口。", "PvP");
            }
            ClearColdSlot();
            return null;
        }

        // 明确退出、终局或服务器拒绝原身份后清除凭据。退出进程本身不代表主动退房。
        private static void ClearColdSlot()
        {
            try
            {
                PvpAgentSettingsStore.DuelRecord("clear");
            }
            catch (Exception)
            {
                RevLog.Warn("未能清除本机决斗记录。", "PvP");
            }
        }

        // 只在本局拥有存储槽时撤销授权，隔离测试不会清掉玩家记录。
        private void ForgetColdDuel()
        {
            if (_journal != null)
            {
                _journal = null;
                ClearColdSlot();
            }
            _coldPending = false;
        }

        // 首次双就绪和新按钮首次上行前写入，方向心跳、重复包和渲染帧均不落盘。
        private void SaveColdDuel(int sequence = 0, int input = 0)
        {
            if (Mode != PvpConnectionMode.Server || _journalFailed || _serverAddressPreferenceKey != LastServerAddressKey ||
                _resumeToken.Length != 64 || RoomId != DuelId || DuelId.Length == 0 || !DuelBothReady ||
                DuelSnapshot.Result != 0 || _leaving)
            {
                return;
            }
            if (_journal != null && sequence == 0)
            {
                return;
            }
            _journal ??= new ColdDuel { endpoint = Endpoint, nickname = Nickname, room = RoomId,
                token = _resumeToken, side = (int)MySide, rookie = Config.rookie, rules = Config.RulesJson,
                fingerprint = DuelAuthority.NetworkFingerprint };
            _journal.saved = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (sequence > 0)
            {
                int i = sequence % DuelInputStream.Width;
                _journal.ids[i] = sequence;
                _journal.words[i] = input;
                _journal.until[i] = _journal.saved + DuelInputs.HeadUntil - _clock.ElapsedMilliseconds;
            }
            try
            {
                PvpAgentSettingsStore.DuelRecord("save", JsonUtility.ToJson(_journal));
            }
            catch (Exception)
            {
                _journalFailed = true;
                RevLog.Warn("本局无法继续保存重启信息，在线对战仍可进行。", "PvP");
            }
        }

        // 从正常围棋场景发起限定原房的握手。严禁失败后自动创建身份或排队。
        internal void StartColdDuel(ColdDuel data)
        {
            if (_serverAddressPreferenceKey != LastServerAddressKey || data == null)
            {
                return;
            }
            var config = PvpConfig.Read(data.rookie);
            if (config.RulesJson != data.rules || !FantasyGoTransport.TryParseEndpoint(data.endpoint, out string host, out int port))
            {
                ClearColdSlot();
                Status = "上次决斗配置已变化。";
                return;
            }
            Config = config;
            var connection = PrepareServerConnection(data.endpoint, data.nickname);
            if (connection == null)
            {
                return;
            }
            _journal = data;
            _coldPending = true;
            _pendingRoomId = data.room;
            connection.Connect(host, port, Nickname, config.RulesJson, config.rookie ? "rookie" : "advanced",
                "C1:" + data.token + data.room, allowNewIdentity: false);
        }

        // 校验原身份握手返回的房间与席位后，重新取得阵容和服务器已接纳的序号，先在独立原生实例中验证全量和增量。
        private void AcceptColdDuel(DuelReply reply)
        {
            _resumePending = false;
            if (!_coldPending || _journal == null)
            {
                return;
            }
            if (reply == null || reply.id != DuelId || !string.IsNullOrEmpty(reply.error) ||
                reply.preparation?.phase != DuelPrepPhase.Released)
            {
                ForgetColdDuel();
                SetDuelError("服务器无法恢复原决斗。");
                return;
            }
            ApplyDuelPreparation(reply.preparation);
            if (DuelError.Length != 0)
            {
                return;
            }
            DuelCorePipe candidate = null;
            try
            {
                int anchor = 0;
                int packed = 0;
                if (!_coldFallback && reply.frames != null && reply.frames.Length != 0)
                {
                    candidate = DuelRecoverySnapshot.Restore(reply, out anchor, out packed);
                }
                var inputs = new DuelInputStream();
                inputs.Restore(reply.inputAckSequence, reply.pendingActionSequence, _journal.ids, _journal.words,
                    _journal.until, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _clock.ElapsedMilliseconds);
                // 所有字段都已核对才移交句柄。重建显示基线，不能把增量的最后一次命中再播放一遍。
                if (candidate != null)
                {
                    var old = _duelPipe;
                    _duelPipe = candidate;
                    candidate = null;
                    old.Dispose();
                    _snapshotAck = _archiveEnd = DuelSnapshot.Frame;
                    _archiveHash = DuelSnapshot.Hash;
                    _duelLastPacked = packed;
                    ColdAnchor = anchor;
                    ColdSteps = _snapshotAck - anchor;
                    DuelPreviousSnapshot = DuelSnapshot;
                    DuelDisplay.Restore(DuelSnapshot);
                }
                DuelInputs = inputs;
            }
            catch (Exception)
            {
                candidate?.Dispose();
                if (_coldFallback)
                {
                    SetDuelError("决斗恢复序号无效。");
                    return;
                }
                _coldFallback = true;
                RevLog.Warn("决斗快照校验失败，改用权威完整历史复算。", "PvP");
                return;
            }
            _coldPending = false;
            ColdRestored = true;
            BeginDuelRecovery();
        }
    }
}
