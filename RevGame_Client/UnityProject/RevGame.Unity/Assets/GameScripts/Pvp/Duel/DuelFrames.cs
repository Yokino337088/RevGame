#nullable enable annotations
using System;
using System.Collections.Generic;

namespace RevGame.Pvp.Duel
{
    // 网络请求是意图；它从来不能直接交给 C++。只有 Authority 的两席封帧才有执行资格。
    [Serializable]
    public sealed class DuelRequest
    {
        // 操作类型，区分只读、发起、就绪和意图提交。
        public int operation;
        // 网络协议与规则的联合指纹，不同版本拒绝混用。
        public int fingerprint;
        // 请求端已连续持有的历史游标，可为窗口容量回退。权威从下一帧补发，对账仍用执行帧。
        public int afterFrame;
        // 联机时是本席本次连接的单调输入序号，本地人机时是下一逻辑帧号。afterFrame 独立用于补帧。
        public int inputFrame;
        // 输入操作携带单席六位意图或最多五个连续六位字，其他操作沿用各自参数。
        public int input;
        // 移动独立编号，按钮重试不能倒退方向。
        public int motionStamp;
        // 较早的八个未确认按钮。
        public long buttonsA;
        // 后续八个未确认按钮。
        public long buttonsB;
        // 连续收到推送的客户端才能请求精简当前普通输入的回包。
        public bool pushHealthy;
        // 附带的已执行样本帧号。0 表示本次不对账。
        public int hashFrame;
        // 样本帧的完整原生世界指纹。指纹本身可以为 0。
        public int hash;
    }

    /// <summary>集中处理决斗回执，供本模块调用。</summary>
    [Serializable]
    // 权威方的回复，携带两席就绪状态和已提交历史。
    public sealed class DuelReply
    {
        // 当前决斗标识，用来识别迟到的旧局回复。
        public string id = "";
        // 拒绝原因，空串表示本次已处理。
        public string error = "";
        // 低两位分别表示黑、白已完成场景加载。
        public int readyMask;
        // 这份回复的起算游标；第一个元素的帧号等于该值加一。
        public int afterFrame;
        // 普通回复为连续整帧，快照及录像专用回复由各自回调解码，禁止送入实时窗口。
        public int[] frames = Array.Empty<int>();
        // 最新胜负码，0 进行中、1 黑胜、2 白胜、3 平局。
        public int result;
        // 最新权威世界指纹，必须在相同帧号对账。
        public int finalHash;
        // 本次收到的有效对账样本帧。客户端收到确认后才从待发队列移除。
        public int hashAckFrame;
        // 双方共同确认一致的最新帧。0 表示本包没有公告。
        public int hashMatchedFrame;
        // 首个分歧样本的帧号。大于 0 时本局停止推进。
        public int hashMismatchFrame;
        // 以下回执属于哪个已封口帧。补帧未追到最新时为 0，防止客户端提前清理输入。
        public int inputAckFrame;
        // 回执帧已处理到的本席序号。方向和跳跃可退出预测重演，等待恢复期的招式见下两项。
        public int inputAckSequence;
        // 仅实时主动帧提供本席已接收的按钮上界。
        public int receivedSequence;
        // 权威封帧时最后使用的方向采样。
        public int motionStamp;
        // 方向生效的首帧，供预测重演时计算剩余寿命。
        public int motionFrame;
        // 封帧至落盘完成的等待时间。
        public int commitMs;
        // 回执帧之后仍在等恢复期结束的招式序号。0 表示没有等待的招式。
        public int pendingActionSequence;
        // 上述招式最后可进入的权威帧，包含本帧。由权威确定，回滚重演不能延长它。
        public int pendingActionUntil;
        // 权威准备快照；正式封帧后省略，客户端保留最后锁定结果。
        public DuelPrepState? preparation;
    }

    /// <summary>围棋转换为决斗的共享门禁。客户端预览，局域网宿主与服务器从实际棋谱重新核对。</summary>
    public static class DuelEligibility
    {
        /// <summary>当前仍在对弈且本席第 50 手的胜率严格低于 50% 时，允许发起决斗。</summary>
        public static bool CanChallenge(GoCore core, GoSide side)
        {
            if (core == null || core.Phase != GoPhase.Playing || core.MoveNumber < GoCore.DuelForecastMove)
            {
                return false;
            }
            return (side == GoSide.Black && core.DuelBlackWinPercent < 50) ||
                (side == GoSide.White && core.DuelBlackWinPercent > 50);
        }
    }

    /// <summary>每局一个权威封帧器。服务端归 Gate 线程，P2P 归黑方宿主线程，本机人机由本机所有。</summary>
    public sealed partial class DuelAuthority : IDisposable
    {
        // 只读取就绪与连续历史。
        public const int Read = 0;
        // 请求从围棋切换，传输入口会先校验资格。
        public const int Challenge = 1;
        // 声明本席已加载决斗场景。
        public const int Ready = 2;
        // 提交本席有序意图，由封帧器决定进入哪一逻辑帧。
        public const int Input = 3;
        // 开发环境从同一围棋房间强制发起决斗；传输入口校验后再转为 Read。
        public const int TestChallenge = 4;
        // 选角面板已显示、预选、锁定、上报进度、主动取消。后三个有值操作复用 input 字段。
        public const int PrepVisible = 5;
        /// <summary>准备阶段选取的统一取值，在本模块内复用。</summary>
        public const int PrepPick = 6;
        /// <summary>准备阶段锁定的统一取值，在本模块内复用。</summary>
        public const int PrepLock = 7;
        /// <summary>准备阶段加载的统一取值，在本模块内复用。</summary>
        public const int PrepLoad = 8;
        /// <summary>准备阶段中止的统一取值，在本模块内复用。</summary>
        public const int PrepAbort = 9;
        /// <summary>包含准备屏障和第 50 手授权规则的联机版本，避免不同授权规则的客户端互相开启决斗。</summary>
        public const int NetworkFingerprint = DuelConfig.Fingerprint ^ 0x78000000 ^ DuelConfig.PickDurationMs;
        // 只读补段用 input 表示请求长度，起点为 afterFrame 加一，不占用输入序号。
        public const int ReadRange = 10;
        // 同一进程恢复。afterFrame 和 hash 证明执行边界，input 与 inputFrame 是确认和发送序号。
        public const int Resume = 11;
        // 冷启动只读冻结的阵容、封口序号和服务器已接收序号，不允许直接打开时钟。
        public const int ColdStart = 12;
        // 冷启动优先取一份全量检查点和增量输入，失败时仍可使用原有逐帧恢复。
        public const int SnapshotStart = 13;
        // 只读补齐快照之前的录像，不参与实时封帧、预测和对账。
        public const int ArchivePage = 14;
        // 战斗进程恢复后，仍在线的旧连接也要先提交同帧指纹。此值不包含任何就绪位。
        public const int ServerRestored = 4;
        // 每条录像记录四个整数，单页最多一百二十八条。
        internal const int ArchiveLimit = 128;
        // 仅在联机封帧后分配一次，后续覆盖同一块原生检查点空间。
        private DuelRecoverySnapshot? _recovery;
        // 最后一次发给各席的快照末帧，必须同号核对后才能调整后续采样起点。
        private readonly int[] _offered = new int[2];
        // 已验证恢复帧之前无需重新上报的采样边界，不能冒充双方已对账进度。
        private readonly int[] _sampleBase = new int[2];
        // 带输入的补段把长度编码在操作号低位，双席命令、输入序号和指纹字段仍保持原义。
        internal const int RangeInputBase = 100;
        // 单次宿主更新最多补三个固定步长，防止暂停恢复后长时间占用主线程或 Gate。
        private const int MaxCatchUpFrames = 3;
        // 单个回复最多 64 帧，落后端按连续游标分批补。
        internal const int MaxBatch = 64;
        // 已执行的整帧历史，数组下标 0 对应逻辑帧 1。
        private readonly List<DuelReplayFrame> _frames = new List<DuelReplayFrame>(1200);
        // 下一待封帧的黑白输入槽，必须齐备才执行。
        private readonly int[] _input = new int[2];
        // 权威原生实例，和客户端副本执行同一整帧协议。
        private DuelCorePipe _judge;
        // 权威选角与加载准备归当前房间，和封帧使用同一个单调时钟。
        private readonly DuelPreparation _preparation;
        // 本机人机仍按两席同一帧输入运行。联网席位与权威时钟解耦。
        private readonly bool _networked;
        // 黑白各有一个连接内的输入邮箱，随本局创建，断线时清除未执行意图。
        private readonly DuelInputMailbox[] _networkInputs = new DuelInputMailbox[2];
        // 服务器和局域网共用按席隔离的接收窗口，在线换网不更换序号空间。
        private readonly DuelOrderedInputs[] _ordered = { new DuelOrderedInputs(), new DuelOrderedInputs() };
        // 场景加载屏障，双席就绪前不接战斗意图。
        private int _readyMask;
        // 当前帧已经占用的输入槽位，独立于场景就绪。
        private int _inputMask;
        // 允许下一次封帧的单调时间（毫秒），只用于限速。
        private long _nextSeal;

        // 每席只顺序接纳固定间隔样本，再接纳终局样本。两者最小值就是共同对账上界。
        private readonly int[] _hashAccepted = new int[2];
        // 已经向各席发送的共同对账上界，避免每次普通回包都重复携带它。
        private readonly int[] _hashAnnounced = new int[2];
        // 首个有效样本分歧后冻结权威执行，保留原历史供诊断。
        private int _hashMismatchFrame;
        // 每席最后一帧实际封口后的输入回执。到包但尚未封口的意图只在邮箱内，不会出现在回执里。
        private readonly DuelInputMailbox[] _sealedInputs = new DuelInputMailbox[2];
        // 丢失连接时冻结最后一次封帧的邮箱，重复断开不能用空邮箱覆盖它。
        private readonly DuelInputMailbox[] _resumeInputs = new DuelInputMailbox[2];
        // 暂停时同时保留已验证但尚未消费的队尾。普通 Ready 明确放弃它。
        private readonly DuelOrderedInputs?[] _frozen = new DuelOrderedInputs?[2];
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 按黑白座位统计通过核对的唯一对账样本，用于验证重试不会重复计数。
        private readonly int[] _hashReportsForCheck = new int[2];
        // 读取指定座位已接纳样本的数量，side 使用棋局约定的 1/2。
        internal int HashReportsForCheck(int side) => _hashReportsForCheck[side - 1];
#endif

        // 创建权威封帧器，由所属房间或本地宿主结束时释放。
        public DuelAuthority(string id, bool networked = true, long now = 0, int computerSide = 0)
        {
            Id = id;
            _networked = networked;
            _preparation = new DuelPreparation(now, computerSide);
            _judge = new DuelCorePipe(id);
        }

        // 决斗标识，创建后固定。
        public string Id { get; }
        // 权威端已执行的最大连续帧号。
        public int Frame => _frames.Count;
        // 原生权威世界最后一帧的值副本。
        public DuelSnapshot Snapshot => _judge.Snapshot;
        // 原生终局或指纹分歧后，宿主可以停止定时推进，历史仍供补帧读取。
        public bool Stopped => Snapshot.Result != 0 || _hashMismatchFrame != 0;

        // 本地宿主读权威时钟再采样两席输入，避免主线程和封帧器各自等待 50 毫秒。
        internal bool LocalFrameDue(long now)
        {
            return !_networked && now >= _nextSeal;
        }

        /// <summary>仅本地人机已经双 Ready 后使用。两个输入一起提交并加入同一份权威帧历史。</summary>
        internal bool TrySealLocalFrame(int black, int white, long now, out int packed)
        {
            packed = 0;
            if (!LocalFrameDue(now) || _readyMask != 3 || _inputMask != 0 || Stopped ||
                !DuelCorePipe.ValidInput(black) || !DuelCorePipe.ValidInput(white))
            {
                return false;
            }
            packed = Seal(black, white);
            ScheduleNextLocalFrame(now);
            return true;
        }

        // 调用方必须仍持有本局线程。只导出已执行的世界边界，不包含两席尚未封口的输入。
        public byte[] SaveCheckpoint()
        {
            return _judge.SaveCheckpoint();
        }

        // 复制截至当前的权威帧。后续继续对战不会改动已经交给调用方的录像。
        public DuelReplay CaptureReplay()
        {
            return new DuelReplay(Id, _frames.ToArray(), _judge.FirstRole, _judge.SecondRole);
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 仅本机人机的开发指令可设置，每局实例创建时默认关闭。
        internal bool DebugNoDamage { get; set; }
#endif

        // 按已认证座位收意图和对账样本，返回游标后的连续历史。
        public DuelReply Exchange(int side, DuelRequest? request, long now)
        {
            // 入参可能被传输层重用，归一化只用局部变量。拒绝越界长度和携带对账写入的只读请求。
            int operation = request?.operation ?? -1;
            bool snapshotStart = _networked && operation == SnapshotStart;
            bool archive = _networked && operation == ArchivePage;
            bool cold = _networked && (operation == ColdStart || snapshotStart);
            bool resume = _networked && operation == Resume;
            if (resume || cold || archive)
            {
                operation = Read;
            }
            int limit = MaxBatch;
            if (request != null && operation == ReadRange)
            {
                if (!_networked || request.input < 1 || request.input > MaxBatch || request.inputFrame != 0 ||
                    request.hashFrame != 0 || request.hash != 0)
                {
                    return new DuelReply { error = "决斗补段参数无效。" };
                }
                limit = request.input;
                operation = Read;
            }
            else if (_networked && operation > RangeInputBase && operation <= RangeInputBase + MaxBatch)
            {
                limit = operation - RangeInputBase;
                operation = Input;
            }
            bool preparation = request != null && request.operation >= PrepVisible && request.operation <= PrepAbort;
            if (side < 1 || side > 2 || request == null ||
                request.fingerprint != (_networked ? NetworkFingerprint : DuelConfig.Fingerprint) ||
                request.afterFrame < 0 || request.afterFrame > Frame ||
                (!preparation && operation != Read && operation != Ready && operation != Input))
            {
                return new DuelReply { error = "决斗协议或配置版本不一致。" };
            }
            if (archive)
            {
                // 独立回包只在双方就绪后读取，长度和位置必须落在现有历史里。
                if (_readyMask != 3 || request.input < 1 || request.input > ArchiveLimit ||
                    request.input > Frame - request.afterFrame || request.hashFrame != 0 || request.hash != 0)
                {
                    return new DuelReply { id = Id, error = "录像分段范围无效。" };
                }
                var page = new int[request.input * 4 + DuelRecoverySnapshot.DigestWords];
                for (int i = 0; i < request.input; i++)
                {
                    var item = _frames[request.afterFrame + i];
                    page[i * 4] = item.Packed;
                    page[i * 4 + 1] = item.Hash;
                    page[i * 4 + 2] = item.FirstHit;
                    page[i * 4 + 3] = item.SecondHit;
                }
                DuelRecoverySnapshot.WriteDigest(page);
                return new DuelReply { id = Id, afterFrame = request.afterFrame, frames = page, readyMask = _readyMask };
            }
            if (cold)
            {
                // 只对原席位提供冻结数据。此包不含可执行帧，不能提交给正常的输入确认路径。
                int index = side - 1;
                var prep = _preparation.Read(now);
                if (_frozen[index] == null || prep.phase != DuelPrepPhase.Released || Stopped ||
                    (_readyMask & (1 << index)) != 0 || request.afterFrame != 0)
                {
                    return new DuelReply { id = Id, error = "原决斗已结束或没有冻结的座位。" };
                }
                int confirmed = _resumeInputs[index].Sequence;
                int received = _frozen[index]!.Received;
                var reply = new DuelReply { id = Id, preparation = prep, inputAckSequence = confirmed,
                    pendingActionSequence = received };
                _offered[index] = 0;
                if (snapshotStart && Frame > 0)
                {
                    _recovery ??= new DuelRecoverySnapshot();
                    reply.frames = _recovery.Encode(_judge, _frames, confirmed, received);
                    _offered[index] = reply.frames.Length == 0 ? 0 : Frame;
                }
                return reply;
            }
            DuelPrepState? draft = null;
            if (Frame == 0 || preparation)
            {
                if (preparation)
                {
                    _preparation.Apply(side, request.operation, request.input, now);
                }
                else
                {
                    _preparation.Tick(now);
                }
                draft = _preparation.Read(now);
                if (draft.phase is DuelPrepPhase.Loading or DuelPrepPhase.Released)
                {
                    PrepareRoster(draft);
                }
                // 双端的真实加载还未完成，早到的 Ready 或输入不能打开封帧器。
                if (preparation || draft.phase != DuelPrepPhase.Released)
                {
                    return new DuelReply { id = Id, readyMask = _readyMask, preparation = draft };
                }
            }
            int seat = side - 1;
            if (resume)
            {
                // 恢复校验与周期对账分开。只接受与历史同号、且覆盖服务器封口水位的客户端日志。
                int expected = request.afterFrame == 0 ? 0 : _frames[request.afterFrame - 1].Hash;
                int accepted = _resumeInputs[seat].Sequence;
                bool snapshotAck = request.hashFrame > 0 && request.hashFrame == _offered[seat] &&
                    request.afterFrame == request.hashFrame;
                // 确认回包丢失后再次掉线，权威可能已多走几步。旧基线仍要核对，后续按普通增量补取。
                if ((request.hashFrame != 0 && !snapshotAck) || request.hash != expected || request.input < 0 ||
                    request.input > accepted || request.inputFrame < Math.Max(accepted, _frozen[seat]?.Received ?? 0) ||
                    request.inputFrame - request.input > DuelInputStream.Width)
                {
                    return new DuelReply { id = Id, error = "决斗恢复帧指纹或输入序号不一致，请重新进入对局。" };
                }
            }
            if (resume && request.hashFrame > 0 && _hashMismatchFrame == 0)
            {
                _sampleBase[seat] = request.afterFrame - request.afterFrame % DuelConfig.HashSampleFrames;
            }
            if (!resume && _hashMismatchFrame == 0 && !AcceptHashSample(seat, request))
            {
                return new DuelReply { id = Id, error = "决斗对账样本的帧号或顺序无效。" };
            }
            if (_hashMismatchFrame != 0)
            {
                return new DuelReply { id = Id, hashMismatchFrame = _hashMismatchFrame };
            }
            // 从已认证的 1/2 座位换算到掩码位，输入包本身不能指定替谁操作。
            int bit = 1 << (side - 1);
            if (request.operation == Ready || (resume && request.afterFrame == Frame))
            {
                // 必须先复算到冻结末帧。重复恢复请求不能倒退邮箱或重新触发已经消费的按钮。
                if (resume && (_readyMask & bit) == 0)
                {
                    _networkInputs[seat] = _sealedInputs[seat] = _resumeInputs[seat];
                    if (_frozen[seat] != null)
                    {
                        _ordered[seat] = _frozen[seat]!;
                    }
                    else
                    {
                        _ordered[seat].Resume(_networkInputs[seat].Sequence);
                    }
                }
                _frozen[seat] = null;
                _readyMask |= bit;
                if (_networked && _readyMask == 3 && _nextSeal == 0)
                {
                    _nextSeal = now + DuelConfig.FrameMs;
                }
            }
            else if (operation == Input && _readyMask == 3 && Snapshot.Result == 0)
            {
                if ((!_networked && !DuelCorePipe.ValidInput(request.input)) || request.inputFrame < (_networked && request.motionStamp > 0 ? 0 : 1) ||
                    (!_networked && request.inputFrame > Frame + 1))
                {
                    return new DuelReply { error = "决斗输入帧不在接收窗口。" };
                }
                if (_networked)
                {
                    if (!_ordered[seat].Accept(ref _networkInputs[seat], request, Frame))
                    {
                        return new DuelReply { id = Id, error = "决斗输入不连续或重发内容冲突。" };
                    }
                }
                else if (request.inputFrame == Frame + 1 && (_inputMask & bit) == 0)
                {
                    // 每个座位每帧第一条有效意图锁定，重发不能改写已确认材料。
                    _input[side - 1] = request.input;
                    _inputMask |= bit;
                }
            }
            if (!_networked && _inputMask == 3 && now >= _nextSeal && Snapshot.Result == 0)
            {
                Seal(_input[0], _input[1]);
                _inputMask = 0;
                ScheduleNextLocalFrame(now);
            }
            // 只返回请求游标之后的已执行帧，避免客户端自行填空或重播已经消费的输入。
            // 精简回执不冒充新的权威帧。对账、补洞、恢复和终局必须保留原有完整路径。
            bool thin = _networked && request.operation == Input && request.motionStamp > 0 && request.pushHealthy &&
                _readyMask == 3 && request.hashFrame == 0 && Snapshot.Result == 0;
            int count = thin ? 0 : Math.Min(limit, Frame - request.afterFrame);
            int[] frames = count == 0 ? Array.Empty<int>() : new int[count];
            for (int i = 0; i < count; i++)
            {
                frames[i] = _frames[request.afterFrame + i].Packed;
            }
            int matched = Math.Min(_hashAccepted[0], _hashAccepted[1]);
            // 终局 Read 会低频重询。即使共同确认的首个回包丢了，也能拿回相同上界。
            int announce = request.hashFrame > 0 || request.operation == Read || matched > _hashAnnounced[seat] ? matched : 0;
            if (announce > 0)
            {
                _hashAnnounced[seat] = announce;
            }
            // 只有本包能把接收方带到当前权威帧时，才附这个帧的回执，不能用较新的回执清掉旧基线的输入。
            bool includesReceipt = !thin && _networked && Frame > 0 && request.afterFrame + count == Frame &&
                (!resume || request.afterFrame == Frame);
            DuelInputMailbox receipt = includesReceipt ? _sealedInputs[seat] : default;
            return new DuelReply { id = Id, readyMask = _readyMask, afterFrame = request.afterFrame, frames = frames,
                result = Snapshot.Result, finalHash = Snapshot.Result != 0 ? Snapshot.Hash : 0,
                hashAckFrame = request.hashFrame, hashMatchedFrame = announce,
                inputAckFrame = includesReceipt ? Frame : 0, inputAckSequence = receipt.Sequence,
                pendingActionSequence = receipt.ActionSequence, pendingActionUntil = receipt.ActionUntil, preparation = draft };
        }

        // 方向采样是瞬时状态，恢复时必须回中。只有新增有序按钮才改变待恢复的队列。
        public bool IsMotionOnly(int seat, int sequence)
        {
            return sequence >= 0 && sequence <= _ordered[seat].Received;
        }

        // 稳态单步发送最新帧，停滞或追赶恢复三帧尾部；缺口继续由历史读取修复。
        public DuelReply PushTail(int seat, bool compact = false)
        {
            int start = Math.Max(0, Frame - (compact && Snapshot.Result == 0 ? 1 : 3));
            var tail = new int[Frame - start];
            for (int i = 0; i < tail.Length; i++)
            {
                tail[i] = _frames[start + i].Packed;
            }
            var receipt = _sealedInputs[seat];
            return new DuelReply { id = Id, readyMask = _readyMask, afterFrame = start, frames = tail,
                result = Snapshot.Result, finalHash = Snapshot.Result == 0 ? 0 : Snapshot.Hash,
                motionStamp = _ordered[seat].MotionStamp, motionFrame = _ordered[seat].MotionFrame,
                inputAckFrame = Frame, inputAckSequence = receipt.Sequence, receivedSequence = _ordered[seat].Received, pendingActionSequence = receipt.ActionSequence,
                pendingActionUntil = receipt.ActionUntil };
        }

        // 锁角后才确定真实角色规则。替换只发生在第 0 帧，不影响已有帧或录像。
        private void PrepareRoster(DuelPrepState draft)
        {
            if (Frame == 0 && (_judge.FirstRole != draft.black || _judge.SecondRole != draft.white))
            {
                var configured = new DuelCorePipe(Id, draft.black, draft.white);
                _judge.Dispose();
                _judge = configured;
            }
        }

        // 宿主在自己的线程按单调毫秒推进。即使某席没有输入，也由权威端产生可回放的完整帧。
        public void AdvanceNetwork(long now)
        {
            if (!_networked || _readyMask != 3 || _nextSeal == 0 || Stopped)
            {
                return;
            }
            for (int i = 0; i < MaxCatchUpFrames && now >= _nextSeal && !Stopped; i++)
            {
                DuelSnapshot before = Snapshot;
                Seal(_ordered[0].Take(ref _networkInputs[0], before, true),
                    _ordered[1].Take(ref _networkInputs[1], before, false));
                // Take 先消费按钮，Seal 成功后再发布回执。连续帧与回执由同一宿主线程按这个顺序写入。
                _sealedInputs[0] = _networkInputs[0];
                _sealedInputs[1] = _networkInputs[1];
                _nextSeal += DuelConfig.FrameMs;
            }
            if (now >= _nextSeal)
            {
                // 超过本次预算时重定时墙钟，逻辑帧号仍然连续，每步仍是固定的 50 毫秒。
                _nextSeal = now + DuelConfig.FrameMs;
            }
        }

        // 掉线后暂停封帧，保留未掉线席位的队列。掉线者只有核对冻结边界后才能复用已封邮箱。
        public void DisconnectNetworkSeat(int side)
        {
            if (!_networked || side < 1 || side > 2)
            {
                return;
            }
            int seat = side - 1;
            if ((_readyMask & (1 << seat)) != 0)
            {
                _resumeInputs[seat] = _sealedInputs[seat];
                _ordered[seat].ResetMotion();
                _frozen[seat] = _ordered[seat];
                // 断线期间不能让旧方向持续跑动。已确认但仍待释放的招式保留原到期帧。
                _resumeInputs[seat].RestoreDirection(0, Frame);
            }
            _readyMask &= ~(1 << seat);
            _nextSeal = 0;
            _networkInputs[seat] = _sealedInputs[seat] = default;
            _ordered[seat] = new DuelOrderedInputs();
        }

        // 两席输入打包后一次提交原生世界，成功后才开放连续历史给其他端。
        // 普通渲染帧迟到仍沿原节拍；长停顿后从当前时刻重启，只封一帧。
        private void ScheduleNextLocalFrame(long now)
        {
            long next = _nextSeal + DuelConfig.FrameMs;
            _nextSeal = next > now ? next : now + DuelConfig.FrameMs;
        }

        /// <summary>返回本模块的封印结果。</summary>
        private int Seal(int black, int white)
        {
            int packed = black | (white << DuelCorePipe.InputBits);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (DebugNoDamage)
            {
                packed |= DuelCorePipe.NoDamageFrame;
            }
#endif
            _judge.Append(Frame + 1, packed);
            _frames.Add(new DuelReplayFrame(packed, Snapshot));
            if (_networked && Snapshot.Result == 0 && Frame % DuelRecoverySnapshot.Interval == 0)
            {
                _recovery ??= new DuelRecoverySnapshot();
                _recovery.Capture(_judge);
            }
            return packed;
        }

        // 在收输入之前，用记录的同帧原生指纹核对样本。重复报文可重新确认，但不会增加已核对数量。
        private bool AcceptHashSample(int seat, DuelRequest request)
        {
            int frame = request.hashFrame;
            if (frame == 0)
            {
                return request.hash == 0;
            }
            // 运行中的哈希只在配置的采样帧上接纳，终局最后一帧可单独作为结算校验点。
            bool finished = Snapshot.Result != 0;
            if (frame < 0 || frame > request.afterFrame || request.hash < 0 ||
                (frame % DuelConfig.HashSampleFrames != 0 && (!finished || frame != Frame)))
            {
                return false;
            }
            int accepted = Math.Max(_hashAccepted[seat], _sampleBase[seat]);
            int next = accepted + DuelConfig.HashSampleFrames;
            if (finished)
            {
                next = Math.Min(next, Frame);
            }
            if (frame > accepted && frame != next)
            {
                return false;
            }
            if (_frames[frame - 1].Hash != request.hash)
            {
                _hashMismatchFrame = frame;
                return true;
            }
            if (frame > accepted)
            {
                _hashAccepted[seat] = frame;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                _hashReportsForCheck[seat]++;
#endif
            }
            return true;
        }

        // 释放权威原生实例，随对局或房间退出调用。
        public void Dispose()
        {
            _judge.Dispose();
        }
    }

    // 权威与预测使用同一套输入邮箱规则。邮箱只决定送什么给 C++，出招、跳跃和命中是否成立由内核判断。
    internal partial struct DuelInputMailbox
    {
        // 如果没有更新，方向和等待中的招式各允许留四个待封帧，单位为逻辑帧。
        internal const int HoldFrames = 4;
        // 已接纳的最大输入序号。严格递增，同序号重试不会重复触发按钮。
        public int Sequence;
        // 当前等待恢复期结束的招式所对应的输入序号。0 代表没有。
        public int ActionSequence { get; private set; }
        // 允许等待招式进入的最后一帧，包含此帧。
        public int ActionUntil { get; private set; }
        // 持续方向，0 回中、1 左、2 右。
        private int _direction;
        // 当前方向仍有效的最后一个逻辑帧。
        private int _directionUntil;
        // 仍在等待的招式槽，0 表示无招式。
        private int _action;
        // 已收到、下一帧消费的跳跃边沿。
        private bool _jump;

        /// <summary>按新序号暂存本席意图。新招和跳跃若在同一输入字，消费跳跃，避免稍后补放同一招。</summary>
        public void Stage(int sequence, int packed, int frame)
        {
            if (sequence <= Sequence)
            {
                return;
            }
            Sequence = sequence;
            RestoreDirection(packed & 3, frame);
            int action = DuelCorePipe.ReadActionInput(packed);
            bool jump = (packed & DuelCorePipe.Jump) != 0;
            if (action != 0 && !(jump && action >= DuelCorePipe.SinkKickRequest))
            {
                RestoreAction(sequence, action, frame + HoldFrames);
            }
            _jump |= jump;
        }

        // 用最近一次确认的方向启动预测。与新输入一样只能保留短窗，等待本机新采样替换。
        public void RestoreDirection(int direction, int frame)
        {
            _direction = direction;
            _directionUntil = frame + HoldFrames;
        }

        // 从权威回执恢复唯一还在缓冲的招式，沿用原到期帧，不能在重演时给它续期。
        public void RestoreAction(int sequence, int action, int untilFrame)
        {
            ActionSequence = sequence;
            _action = action;
            ActionUntil = untilFrame;
        }

        /// <summary>在接纳队尾之前淘汰已失去上下文的沉踢，确保不会占着邮箱阻挡另一个合法请求。</summary>
        internal void DiscardUnavailableSinkKick(DuelSnapshot before, bool black)
        {
            if (_action == DuelCorePipe.SinkKickRequest &&
                (before.Frame >= ActionUntil || !before.CanKeepPendingAction(black, _action)))
            {
                RestoreAction(0, 0, 0);
            }
        }

        /// <summary>根据步进前快照选择下帧输入。跳跃消费一次，攻击在资格开放、上下文失效或超期后移出。</summary>
        public int Take(DuelSnapshot before, bool black)
        {
            // 使用下一模拟帧判断方向是否还有效；跳跃是一次动作，写入该帧后就清除。
            int next = before.Frame + 1;
            int packed = next <= _directionUntil ? _direction : 0;
            if (_jump)
            {
                packed |= DuelCorePipe.Jump;
                _jump = false;
            }
            if (_action != 0)
            {
                if (next > ActionUntil || !before.CanKeepPendingAction(black, _action))
                {
                    RestoreAction(0, 0, 0);
                }
                else if (before.CanTakeAction(black, _action))
                {
                    packed |= _action << 2;
                    RestoreAction(0, 0, 0);
                }
            }
            return packed;
        }
    }
}
