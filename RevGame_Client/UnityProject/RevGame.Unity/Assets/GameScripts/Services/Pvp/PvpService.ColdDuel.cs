using System;
using System.IO;
using System.Threading;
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
        // 本局按钮日志的随机标识。独立于恢复令牌，旧局残留不能覆盖新局。
        public string batch;
        // 近期按钮的首次发送序号，按十六槽取模。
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

        /// <summary>启动大厅时读取当前规则的恢复凭据。先核对基本版本，再尝试解封同批次按钮日志。</summary>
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
                if (data == null || data.fingerprint != DuelAuthority.NetworkFingerprint)
                {
                    ClearColdSlot();
                    return null;
                }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN || (UNITY_ANDROID && !UNITY_EDITOR)
                RestoreButtons(data);
#endif
                long age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - data.saved;
                if (age >= 0 && age <= 86400000 &&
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
                ResetButtonWrite();
                _journal = null;
                ClearColdSlot();
            }
            _coldPending = false;
        }

        // 保存最近一次真正完成的写入时间，不把网络等待计入磁盘开销。
        private long _lastSaveMs;
        // 持久化成功的新按钮序号，传输拒绝时复用已完成记录。
        private int _savedButton;
        // 同一序号可能在队首过期后被新按钮复用。
        private long _savedUntil;

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN || (UNITY_ANDROID && !UNITY_EDITOR)
        // 同进程串行发布固定大小的加密快照。只从主线程取得应用目录。
        private static string ButtonPath => Path.Combine(Application.persistentDataPath, "duel.buttons");
        // 换局或退出时作废旧工作，后台不再接触当前对局。
        private static int _buttonGeneration;
        // 跨局文件提交互斥，只有工作线程持锁。
        private static readonly object ButtonLock = new object();
        // 一次只允许一个写入在途。排队期间的方向仍可独立发送。
        private ButtonWrite _buttonWrite;

        // 仅传入按钮与期限的值副本，不把身份令牌或服务对象带到后台。
        private sealed class ButtonWrite
        {
            // 主线程提交时捕获唯一代次。
            internal readonly int Generation = Interlocked.Increment(ref _buttonGeneration);
            // 工作线程不调用 Unity 路径接口。
            internal readonly string PathName = ButtonPath;
            // 本轮请求序号。
            internal int Sequence;
            // 队首的原始单调期限。
            internal long Until;
            // 仅用于计算保存耗时。
            internal long Started;
            // 二进制记录只含批次标识、时间和十六组定长字段。
            internal byte[] Payload;
            // 主线程观察到完成标记后才能读取结果。
            internal volatile bool Done;
            // 保存失败时转入原有同步容错路径。
            internal bool Failed;
            // 只测量实际调度和持久化，不含下次绘制前的空闲。
            internal long CostMs;

            // 密文经框架临时文件写入、校验和原子发布，身份记录不跟随每个按钮重复写盘。
            internal void Run()
            {
                try
                {
                    lock (ButtonLock)
                    {
                        if (Generation != Volatile.Read(ref _buttonGeneration))
                        {
                            return;
                        }
                        string value = Convert.ToBase64String(PvpAgentSettingsStore.ProtectDuelButtons(Payload, true));
                        RevFileSave.Write(PathName, value, actual =>
                        {
                            if (actual != value)
                            {
                                throw new IOException("按钮日志回读失败");
                            }
                        }, false, _ => Failed = true);
                    }
                }
                catch (Exception)
                {
                    Failed = true;
                }
                finally
                {
                    Array.Clear(Payload, 0, Payload.Length);
                    CostMs = (System.Diagnostics.Stopwatch.GetTimestamp() - Started) * 1000 / System.Diagnostics.Stopwatch.Frequency;
                    Done = true;
                }
            }
        }

        // 缺少附加记录仍可用服务端的已收序号恢复，绝不拼接另一局的按钮。
        private static void RestoreButtons(ColdDuel data)
        {
            if (data == null || string.IsNullOrEmpty(data.batch) || !RevFileSave.Exists(ButtonPath))
            {
                return;
            }
            try
            {
                byte[] raw = RevFileSave.Read(ButtonPath, value =>
                    PvpAgentSettingsStore.ProtectDuelButtons(Convert.FromBase64String(value), false), out _);
                using var reader = new BinaryReader(new MemoryStream(raw));
                if (reader.ReadString() != data.batch)
                {
                    return;
                }
                long saved = reader.ReadInt64();
                if (saved < data.saved || reader.BaseStream.Length - reader.BaseStream.Position != DuelInputStream.Width * 16)
                {
                    return;
                }
                for (int i = 0; i < DuelInputStream.Width; i++)
                {
                    data.ids[i] = reader.ReadInt32();
                    data.words[i] = reader.ReadInt32();
                    data.until[i] = reader.ReadInt64();
                }
                data.saved = saved;
            }
            catch (Exception)
            {
                RevLog.Warn("按钮附加日志不可读，沿用原恢复记录。", "PvP");
            }
        }
#endif

        /// <summary>真实接纳后才准备队首日志。技巧模式只缩小尚未编号的队列，后续点按保留队首。</summary>
        private bool EnqueueButton(int buttons, int limit = DuelInputStream.Width)
        {
            long now = _clock.ElapsedMilliseconds;
            bool accepted = DuelInputs.TryPush(buttons, now, limit);
            if (accepted && DuelInputs.Count == 1)
            {
                PrepareButton(DuelInputs.Peek(now));
            }
            return accepted;
        }

        // 换局只撤销未完成的发布资格，已写数据由批次标识隔离。
        private void ResetButtonWrite()
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN || (UNITY_ANDROID && !UNITY_EDITOR)
            if (_buttonWrite != null)
            {
                Interlocked.CompareExchange(ref _buttonGeneration, unchecked(_buttonWrite.Generation + 1), _buttonWrite.Generation);
                _buttonWrite = null;
            }
#endif
            _savedButton = 0;
            _lastSaveMs = _savedUntil = 0;
        }

        // 提前准备队首按钮，等待时只让方向和之前的重发通过。
        private bool PrepareButton(int input)
        {
            int sequence = DuelInputs.Last + 1;
            long until = DuelInputs.HeadUntil;
            if (_server == null || _journal == null || _journalFailed || (input & ~3) == 0 ||
                DuelInputs.Pending >= DuelInputStream.Width || (_savedButton == sequence && _savedUntil == until))
            {
                return true;
            }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN || (UNITY_ANDROID && !UNITY_EDITOR)
            if (!string.IsNullOrEmpty(_journal.batch))
            {
                if (_buttonWrite != null)
                {
                    if (!_buttonWrite.Done)
                    {
                        return false;
                    }
                    var completed = _buttonWrite;
                    _buttonWrite = null;
                    _lastSaveMs = completed.CostMs;
                    if (completed.Failed)
                    {
                        _journal.batch = null;
                    }
                    else if (completed.Sequence == sequence && completed.Until == until)
                    {
                        _savedButton = sequence;
                        _savedUntil = until;
                        return true;
                    }
                }
                if (!string.IsNullOrEmpty(_journal.batch))
                {
                    try
                    {
                        var job = new ButtonWrite { Sequence = sequence, Until = until,
                            Started = System.Diagnostics.Stopwatch.GetTimestamp() };
                        StampButton(sequence, input & ~3);
                        using var bytes = new MemoryStream(320);
                        using var writer = new BinaryWriter(bytes);
                        writer.Write(_journal.batch);
                        writer.Write(_journal.saved);
                        for (int i = 0; i < DuelInputStream.Width; i++)
                        {
                            writer.Write(_journal.ids[i]);
                            writer.Write(_journal.words[i]);
                            writer.Write(_journal.until[i]);
                        }
                        job.Payload = bytes.ToArray();
                        _buttonWrite = job;
#if UNITY_ANDROID && !UNITY_EDITOR
                        new Thread(job.Run) { IsBackground = true }.Start();
#else
                        if (!ThreadPool.QueueUserWorkItem(_ => job.Run()))
                        {
                            throw new IOException("无法调度按钮保存");
                        }
#endif
                        return false;
                    }
                    catch (Exception)
                    {
                        _buttonWrite = null;
                        _journal.batch = null;
                    }
                }
            }
#endif
            // 旧存档与后台不可用时沿用同步写入，成功后同样不重复提交。
            SaveColdDuel(sequence, input & ~3);
            _savedButton = sequence;
            _savedUntil = until;
            return true;
        }

        // 写入当前序号的原始截止时间，重发绝不续期。
        private void StampButton(int sequence, int input)
        {
            _journal.saved = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            int i = sequence % DuelInputStream.Width;
            _journal.ids[i] = sequence;
            _journal.words[i] = input;
            _journal.until[i] = _journal.saved + DuelInputs.HeadUntil - _clock.ElapsedMilliseconds;
        }

        // 首次双就绪写入身份，旧记录和后台故障沿用同步保存。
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
            _journal ??= new ColdDuel { batch = Guid.NewGuid().ToString("N"), endpoint = Endpoint, nickname = Nickname, room = RoomId,
                token = _resumeToken, side = (int)MySide, rookie = Config.rookie, rules = Config.RulesJson,
                fingerprint = DuelAuthority.NetworkFingerprint };
            _journal.saved = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (sequence > 0)
            {
                StampButton(sequence, input);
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
