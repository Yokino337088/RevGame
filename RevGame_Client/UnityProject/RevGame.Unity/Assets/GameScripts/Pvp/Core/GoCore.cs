// 正规九路围棋的唯一规则入口。每局持有一份实例；不依赖单机 BoardModel、Unity、时钟或随机数。
// 先在私有草稿盘完整试算，确认提子、自杀与超级劫都合法后一次提交，网络拒绝不会留下半步棋。
using System;
using System.Collections.Generic;

namespace RevGame.Pvp
{
    /// <summary>每局独立的九路棋规与超级劫历史。玩家、联网和受控试盘共用同一落子校验。</summary>
    public sealed partial class GoCore
    {
        // 9 和 81 属于本模式棋盘/协议的固定结构，不是策划平衡数值；变更尺寸须升级协议及界面。
        public const int BoardSize = 9;
        /// <summary>棋盘总交叉点数，用于一维棋盘与二维坐标之间换算。</summary>
        public const int PointCount = BoardSize * BoardSize;
        /// <summary>三轮扩张的规则版本，参与对局指纹计算。</summary>
        public const int RulesVersion = 4;
        /// <summary>经典局面指纹版本，保留教学和旧棋谱的原有校验值。</summary>
        private const int ClassicRulesVersion = 2;
        /// <summary>联机握手使用的规则版本，确保双方都按免计时的扩张回合提交和重放。</summary>
        public const string MatchProtocolVersion = "revgo-5";
        /// <summary>联机与本地人机的共同预算，仅实际落子计入，避免双端从各自配置推算出不同上限。</summary>
        public const int MatchPlacementLimit = 68;
        /// <summary>仅在第 50 个合法回合动作完成时保存一次决斗局势。停一手也是一手，数子命令不计入。</summary>
        public const int DuelForecastMove = 50;

        /// <summary>按现有面积估算得到的黑方胜率百分数。开局、平估和第 50 手直接终局时均为 50。</summary>
        public int DuelBlackWinPercent { get; private set; } = 50;

        /// <summary>面积优势半目数与获胜把握的换算尺度，避免小幅领先被显示为绝对胜势。</summary>
        private const int DuelForecastScaleHalfPoints = 16;

        /// <summary>按格号存储左、右、下、上的四邻索引。-1 表示出界，全部九路棋局共用这一份只读表。</summary>
        private static readonly sbyte[] Neighbors = BuildNeighbors();
        /// <summary>按格号存储黑、白两种落子的固定指纹贡献，沿用已有种子和混合公式。</summary>
        private static readonly ulong[] StoneHashKeys = BuildStoneHashKeys();

        /// <summary>一维正式棋盘，索引为行乘边长加列，格值按阵营枚举编码。</summary>
        private readonly byte[] _board = new byte[PointCount];
        /// <summary>试落子和提子使用的暂存棋盘，规则确认后才写回正式格子。</summary>
        private readonly byte[] _working = new byte[PointCount];
        /// <summary>收集连通棋块时复用的格子索引数组，充当遍历队列。</summary>
        private readonly int[] _group = new int[PointCount];
        /// <summary>棋块搜索已访问的格子标记，阻止邻接环反复入队。</summary>
        private readonly bool[] _visited = new bool[PointCount];
        /// <summary>当前棋块已计入的气口标记，同一空点只累计一次。</summary>
        private readonly bool[] _liberty = new bool[PointCount];
        /// <summary>本盘曾经合法提交的精确棋面。草稿实例独占其集合，并从同规格父盘复制。</summary>
        private readonly HashSet<PositionKey> _positions = new HashSet<PositionKey>();
        /// <summary>已提交棋面的精确键。开局全零，仅合法落子或复制整盘时更新。</summary>
        private PositionKey _positionKey;
        /// <summary>数子阶段双方确认中的死子位置集合。</summary>
        private GoPointSet _dead;
        /// <summary>数子确认位图，按阵营标记黑白是否已认可当前结果。</summary>
        private byte _confirmed;
        /// <summary>连续虚手次数，落下有效棋子后恢复为零。</summary>
        private int _passes;
        /// <summary>滚动记录历史局面，供状态哈希校验对手或回放是否走过同样路径。</summary>
        private ulong _historyHash;

        /// <summary>当前轮到落子或虚手的阵营，由规则核心在合法操作后切换。</summary>
        public GoSide Turn
        {
            get;
            private set;
        }
        /// <summary>当前处于行棋、数子还是结束，用于判断此刻允许哪些操作。</summary>
        public GoPhase Phase
        {
            get;
            private set;
        }
        /// <summary>对局结束时的胜方，和棋或尚未定胜负时为无阵营。</summary>
        public GoSide Winner
        {
            get;
            private set;
        }
        /// <summary>对局结束的原因，供结算层区分数子、认输、超时或断线。</summary>
        public GoEndReason EndReason
        {
            get;
            private set;
        }
        /// <summary>已计入手数的行棋次数，和所有正式指令的同步序号分别维护。</summary>
        public int MoveNumber
        {
            get;
            private set;
        }
        /// <summary>只数实际放到盘上的棋子，停一手和死子确认都不占预算。0 上限表示标准对局。</summary>
        public int PlacementCount
        {
            get;
            private set;
        }
        /// <summary>允许的最多落子次数，零表示未设置这一限制。</summary>
        public int PlacementLimit
        {
            get;
        }
        /// <summary>启用落子上限且实际落子数达到该上限时返回真。</summary>
        public bool PlacementLimitReached => PlacementLimit > 0 && PlacementCount >= PlacementLimit;
        /// <summary>匹配对局由终局那条合法命令直接计分，人工练习可保留协商死子。</summary>
        public bool AutomaticScoring
        {
            get;
        }

        /// <summary>已正式接纳的操作序号，供收发双方确认指令顺序。</summary>
        public int Sequence
        {
            get;
            private set;
        }
        /// <summary>黑方已经提走的白子数量。</summary>
        public int BlackCaptures
        {
            get;
            private set;
        }
        /// <summary>白方已经提走的黑子数量。</summary>
        public int WhiteCaptures
        {
            get;
            private set;
        }
        /// <summary>白方贴目，以半目为一个整数单位。</summary>
        public int KomiHalfPoints
        {
            get;
            private set;
        }
        /// <summary>当前棋盘局面哈希，供回放和同步快速核对。</summary>
        public ulong PositionHash
        {
            get;
            private set;
        }
        /// <summary>按当前正式数子状态计算的黑白得分信息。</summary>
        public GoScore Score
        {
            get;
            private set;
        }

        /// <summary>只读共享死子草稿。标记不会真的提子；双方同意后才用这份草稿计算最终面积。</summary>
        public GoPointSet DeadStones
        {
            get
            {
                return _dead;
            }
        }

        /// <summary>返回目前连续虚手的次数，供界面和规则诊断读取。</summary>
        public int ConsecutivePasses
        {
            get
            {
                return _passes;
            }
        }

        /// <summary>联机对账同时覆盖棋面、规则、轮次、历史、死子草稿与确认；只比棋面会漏掉错回合。</summary>
        public ulong StateHash
        {
            get
            {
                ulong hash = Mix(PositionHash ^ _historyHash);
                int version = ExpansionEnabled ? RulesVersion : ClassicRulesVersion;
                hash = Mix(hash ^ (ulong)KomiHalfPoints ^ ((ulong)version << 32) ^ (AutomaticScoring ? 1UL << 40 : 0));
                hash = Mix(hash ^ (ulong)Sequence ^ ((ulong)MoveNumber << 32));
                hash = Mix(hash ^ (ulong)Turn ^ ((ulong)Phase << 8) ^ ((ulong)_confirmed << 16) ^ ((ulong)_passes << 24));
                hash = Mix(hash ^ (ulong)Winner ^ ((ulong)EndReason << 8));
                hash = Mix(hash ^ (ulong)BlackCaptures ^ ((ulong)WhiteCaptures << 32));
                if (PlacementLimit > 0)
                {
                    hash = Mix(hash ^ (ulong)PlacementLimit ^ ((ulong)PlacementCount << 32));
                }
                if (ExpansionEnabled)
                {
                    // 同色点位相同也可能由不同大棋占住，覆盖合法性和回放需保留这层区别。
                    hash = Mix(hash ^ _largeOrigins.Low ^ Mix(_largeOrigins.High) ^ (ulong)PlacementCount);
                }
                return Mix(hash ^ _dead.Low ^ Mix(_dead.High));
            }
        }

        /// <summary>贴目由导表配置传入，单位半目；构造参数非法属于接线错误，不偷偷改成默认数值。</summary>
        public GoCore(int komiHalfPoints, int placementLimit = 0, bool expansion = false) : this(komiHalfPoints, placementLimit, false, expansion)
        {
        }

        /// <summary>装配固定规则并登记空盘，使之后的精确同形判断也覆盖开局。</summary>
        private GoCore(int komiHalfPoints, int placementLimit, bool automaticScoring, bool expansion)
        {
            if (komiHalfPoints < 0 || komiHalfPoints > PointCount * 2)
            {
                throw new ArgumentOutOfRangeException(nameof(komiHalfPoints), "贴目须在 0 至棋盘总面积之间，单位为半目。");
            }
            PlacementLimit = placementLimit;
            AutomaticScoring = automaticScoring;
            ExpansionEnabled = expansion;
            KomiHalfPoints = komiHalfPoints;
            Turn = GoSide.Black;
            _positions.Add(_positionKey);
        }

        /// <summary>客户端和服务端创建速战局。正式匹配默认启用扩张，旧棋谱可指定经典规则。</summary>
        public static GoCore CreateMatch(int komiHalfPoints, bool expansion = true)
        {
            return new GoCore(komiHalfPoints, MatchPlacementLimit, true, expansion);
        }

        /// <summary>复盘从空盘开始，复用本局贴目、上限和终局方式。</summary>
        public GoCore CreateEmptyReplay()
        {
            return new GoCore(KomiHalfPoints, PlacementLimit, AutomaticScoring, ExpansionEnabled);
        }

        /// <summary>把黑白阵营互换，传入无阵营时返回无阵营。</summary>
        public static GoSide Opponent(GoSide side)
        {
            return side == GoSide.Black ? GoSide.White : side == GoSide.White ? GoSide.Black : GoSide.Empty;
        }

        /// <summary>按列和行读取交叉点的棋色，越界时视为空点。</summary>
        public GoSide GetStone(int x, int y)
        {
            return IsInside(x, y) ? (GoSide)_board[y * BoardSize + x] : GoSide.Empty;
        }

        /// <summary>按一维棋盘索引读取棋色，超出范围时返回空点。</summary>
        public GoSide GetStone(int index)
        {
            return index >= 0 && index < PointCount ? (GoSide)_board[index] : GoSide.Empty;
        }

        /// <summary>复制给调用方自己的缓冲区，永不暴露可写棋盘数组，防止视图绕过规则改占格。</summary>
        public void CopyBoard(byte[] destination)
        {
            if (destination == null || destination.Length < PointCount)
            {
                throw new ArgumentException("棋盘缓冲区至少需要 81 项。", nameof(destination));
            }
            Array.Copy(_board, destination, PointCount);
        }

        /// <summary>检查指定阵营是否已经确认当前数子结果。</summary>
        public bool HasConfirmed(GoSide side)
        {
            return IsPlayer(side) && (_confirmed & (1 << (int)side)) != 0;
        }

        /// <summary>只有普通落子、停一手和超时结算携带棋钟用时。扩张及其它动作写零。</summary>
        public static bool UsesClock(GoAction action)
        {
            return action == GoAction.Play || action == GoAction.Pass || action == GoAction.Timeout;
        }

        /// <summary>网络、UI、回放共用的命令分派。断线/超时的时间判断归连接层，本类只记录其确定结果。</summary>
        public bool TryApply(GoAction action, GoSide side, int x, int y, out GoPlayResult result)
        {
            switch (action)
            {
                case GoAction.Play:
                    return TryPlay(side, x, y, out result);
                case GoAction.Pass:
                    return TryPass(side, out result);
                case GoAction.Resign:
                    return TryResign(side, out result);
                case GoAction.ToggleDead:
                    return TryMarkDead(side, x, y, out result);
                case GoAction.ConfirmScore:
                    return TryConfirmScore(side, out result);
                case GoAction.Resume:
                    return TryResume(side, out result);
                case GoAction.Timeout:
                    return TryForfeit(side, GoEndReason.Timeout, out result);
                case GoAction.Disconnect:
                    return TryForfeit(side, GoEndReason.Disconnected, out result);
                case GoAction.Expand:
                    return TryExpand(side, x, y, out result);
                case GoAction.SkipExpansion:
                    return TrySkipExpansion(side, x, y, out result);
                default:
                    return Reject("无法识别的围棋动作。", out result);
            }
        }

        /// <summary>以当前行棋方提交给定坐标的落子，结果和失败原因由正式入口返回。</summary>
        public bool TryPlay(int x, int y, out GoPlayResult result)
        {
            return TryPlay(Turn, x, y, out result);
        }

        /// <summary>在草稿盘检查提子、自杀与超级劫。合法时一起提交棋面、精确键、联机指纹和轮次。</summary>
        public bool TryPlay(GoSide side, int x, int y, out GoPlayResult result)
        {
            if (!CanTakeTurn(side, out string error))
            {
                return Reject(error, out result);
            }
            if (!IsInside(x, y))
            {
                return Reject("请落在棋盘的交叉点上。", out result);
            }
            int index = y * BoardSize + x;
            if (_board[index] != 0)
            {
                return Reject("这里已经有子。", out result);
            }

            Array.Copy(_board, _working, PointCount);
            _working[index] = (byte)side;
            byte enemy = (byte)Opponent(side);
            // 只改新落子和实际被提走的格子。精确键和联机指纹都是局部候选值，非法手不改变实盘。
            ulong candidateHash = PositionHash ^ StoneHash(index, (byte)side);
            PositionKey candidate = _positionKey;
            candidate.SetStone(index, (byte)side);
            GoPointSet captured = new GoPointSet();
            int captureCount = 0;
            // 先提敌子再检查自己是否有气：看似无气但能提走敌人的落子是合法着法。
            for (int direction = 0; direction < 4; direction++)
            {
                int next = Neighbor(index, direction);
                if (next < 0 || _working[next] != enemy)
                {
                    continue;
                }
                int count = CollectGroup(_working, next, out int liberties);
                if (liberties != 0)
                {
                    continue;
                }
                for (int member = 0; member < count; member++)
                {
                    int removed = _group[member];
                    _working[removed] = 0;
                    candidateHash ^= StoneHash(removed, enemy);
                    candidate.SetStone(removed, 0);
                    captured.Add(removed);
                    captureCount++;
                }
            }
            CollectGroup(_working, index, out int ownLiberties);
            if (ownLiberties == 0)
            {
                return Reject("这里没有气，且不能提走对方棋子。", out result);
            }

            // 精确的 162 位棋面键做位置超级劫；公开 Zobrist 哈希仅作联机快速对账，不用碰撞概率判输赢。
            if (_positions.Contains(candidate))
            {
                return Reject("此着会使全局同形再现，请先在别处落子。", out result);
            }
            Array.Copy(_working, _board, PointCount);
            // 大棋四格属于同一正交棋块。普通提子带走原点时，一并删除它的覆盖标记。
            _largeOrigins.Low &= ~captured.Low;
            _largeOrigins.High &= ~captured.High;
            _positions.Add(candidate);
            _positionKey = candidate;
            PositionHash = candidateHash;
            _historyHash = Mix(_historyHash ^ PositionHash);
            if (side == GoSide.Black)
            {
                BlackCaptures += captureCount;
            }
            else
            {
                WhiteCaptures += captureCount;
            }
            Turn = Opponent(side);
            MoveNumber++;
            PlacementCount++;
            _passes = 0;
            if (PlacementLimitReached)
            {
                BeginScoring();
            }
            else
            {
                UpdateTurnPhase();
            }
            RecordDuelForecast();
            return Accept(captured, captureCount, out result);
        }

        /// <summary>停一手不改变棋面，所以明确豁免超级劫检查；连续双方停一手进入共同数子。</summary>
        public bool TryPass(GoSide side, out GoPlayResult result)
        {
            if (!CanTakeTurn(side, out string error))
            {
                return Reject(error, out result);
            }
            Turn = Opponent(side);
            MoveNumber++;
            _passes++;
            if (_passes == 2)
            {
                BeginScoring();
            }
            else
            {
                UpdateTurnPhase();
            }
            RecordDuelForecast();
            return Accept(new GoPointSet(), 0, out result);
        }

        /// <summary>用双方共享的围棋局势评估锁定第 50 手的胜率。重放同一棋谱会自然得到同一结果。</summary>
        private void RecordDuelForecast()
        {
            if (MoveNumber != DuelForecastMove || Phase != GoPhase.Playing)
            {
                return;
            }

            // 面积评估复用规则盘的工作缓冲，不请求外部模型。保持黑白互补、平估为 50%、非零优势至少相差一点。
            int lead = CalculateScore(false, null).DifferenceHalfPoints;
            if (lead != 0)
            {
                int distance = Math.Abs(lead);
                int confidence = Math.Max(1, distance * 49 / (distance + DuelForecastScaleHalfPoints));
                DuelBlackWinPercent = 50 + Math.Sign(lead) * confidence;
            }
        }

        /// <summary>进入数子时重置死子和确认位，并计算当前得分；自动数子规则会在这里直接结算。</summary>
        private void BeginScoring()
        {
            _dead = default;
            _confirmed = 0;
            Score = CalculateScore(false, null);
            if (AutomaticScoring)
            {
                // 强制计分只结算当前盘面，不猜测死子。结果随本手一起进入指纹，无需额外确认命令。
                FinishScoring();
            }
            else
            {
                Phase = GoPhase.Scoring;
            }
        }

        /// <summary>提交指定阵营的认输操作，由弃权规则校验并记录结算原因。</summary>
        public bool TryResign(GoSide side, out GoPlayResult result)
        {
            return TryForfeit(side, GoEndReason.Resigned, out result);
        }

        /// <summary>side 是认输/超时/断线的一方，绝不是获胜方。双方仍通过同一序列重放该事实。</summary>
        public bool TryForfeit(GoSide side, GoEndReason reason, out GoPlayResult result)
        {
            if (!IsPlayer(side) || Phase == GoPhase.Finished)
            {
                return Reject("对局已结束，或玩家身份无效。", out result);
            }
            if (reason != GoEndReason.Resigned && reason != GoEndReason.Timeout && reason != GoEndReason.Disconnected)
            {
                return Reject("结束原因无效。", out result);
            }
            if (reason == GoEndReason.Timeout && Phase == GoPhase.Expanding)
            {
                return Reject("扩张阶段暂停棋钟。", out result);
            }
            Winner = Opponent(side);
            EndReason = reason;
            Phase = GoPhase.Finished;
            Score = CalculateScore(false, null);
            return Accept(new GoPointSet(), 0, out result);
        }

        /// <summary>任一玩家可整块切换死子标记；每次修改都清掉双方旧确认，不能拿旧同意结算新方案。</summary>
        // 数子阶段整块切换死子标记，标记改变后双方要重新确认。
        public bool TryMarkDead(GoSide side, int x, int y, out GoPlayResult result)
        {
            if (!CanScore(side, out string error))
            {
                return Reject(error, out result);
            }
            if (!IsInside(x, y) || GetStone(x, y) == GoSide.Empty)
            {
                return Reject("请点选一块棋子来标记或取消死子。", out result);
            }
            int index = y * BoardSize + x;
            // 用点击到的那颗棋确定是标死还是取消，并将同一操作应用到整块相连棋。
            bool remove = _dead.Contains(index);
            int count = CollectGroup(_board, index, out _);
            for (int member = 0; member < count; member++)
            {
                if (remove)
                {
                    _dead.Remove(_group[member]);
                }
                else
                {
                    _dead.Add(_group[member]);
                }
            }
            _confirmed = 0;
            Score = CalculateScore(true, null);
            return Accept(new GoPointSet(), 0, out result);
        }

        /// <summary>登记一方确认数子，双方都完成确认后才提交最后的胜负。</summary>
        public bool TryConfirmScore(GoSide side, out GoPlayResult result)
        {
            if (!CanScore(side, out string error))
            {
                return Reject(error, out result);
            }
            if (HasConfirmed(side))
            {
                return Reject("你已确认当前死子方案，正在等待对手。", out result);
            }
            _confirmed |= (byte)(1 << (int)side);
            if (HasConfirmed(GoSide.Black) && HasConfirmed(GoSide.White))
            {
                Score = CalculateScore(true, null);
                FinishScoring();
            }
            return Accept(new GoPointSet(), 0, out result);
        }

        /// <summary>从正式数子得分写入胜方和结束原因，再将阶段切为已结束。</summary>
        private void FinishScoring()
        {
            Winner = Score.Winner;
            EndReason = GoEndReason.Scored;
            Phase = GoPhase.Finished;
        }

        /// <summary>死活有争议时继续下，保留全部超级劫历史，不能借数子流程绕过全局同形禁令。</summary>
        public bool TryResume(GoSide side, out GoPlayResult result)
        {
            if (!CanScore(side, out string error))
            {
                return Reject(error, out result);
            }
            if (PlacementLimitReached)
            {
                return Reject("已达到本局落子上限，请确认死子并数子。", out result);
            }
            UpdateTurnPhase();
            _passes = 0;
            _dead = new GoPointSet();
            _confirmed = 0;
            Score = new GoScore();
            return Accept(new GoPointSet(), 0, out result);
        }

        /// <summary>深复制只用于显式悬停预览、建议和测试；复制全部劫历史，绝不在实盘上试着落下再撤销。</summary>
        public GoCore Clone()
        {
            var clone = CreateEmptyReplay();
            clone.CopyPositionFrom(this);
            return clone;
        }

        /// <summary>把同规格的源盘和完整劫历史复制到独立实例。搜索每次切换父盘时调用一次。</summary>
        internal void CopyPositionFrom(GoCore source)
        {
            CopyPositionStateFrom(source);
            _positions.Clear();
            // 直接遍历具体集合，使用值类型枚举器。保留集合容量供下一次复制。
            foreach (PositionKey key in source._positions)
            {
                _positions.Add(key);
            }
        }

        /// <summary>
        /// 私有试盘从同一个父盘尝试不同落子。先调用 CopyPositionFrom 完整复制父盘，之后保持父盘只读。
        /// 每次只撤掉上一次试放留下的新棋面。非法试放保留父盘状态，换父盘时重新复制完整历史。
        /// </summary>
        internal bool TryAlternativePlayFrom(GoCore parent, int point)
        {
            return TryAlternativePlayFrom(parent, point, out _);
        }

        /// <summary>给提示调用者保留提子结果，避免每个候选重复克隆历史。调用者只传父盘的行棋方。</summary>
        internal bool TryAlternativePlayFrom(GoCore parent, int point, out GoPlayResult result)
        {
            // 只有成功试放才增加一个落子计数和精确键。超级劫检查保证该键原先不在父盘历史中。
            if (PlacementCount > parent.PlacementCount)
            {
                _positions.Remove(_positionKey);
            }
            CopyPositionStateFrom(parent);
            return TryPlay(point % BoardSize, point / BoardSize, out result);
        }

        /// <summary>覆盖独立试盘的棋面和规则状态。完整复制或同一父盘的试放分别管理精确键集合。</summary>
        private void CopyPositionStateFrom(GoCore source)
        {
            Array.Copy(source._board, _board, PointCount);
            _positionKey = source._positionKey;
            _dead = source._dead;
            _confirmed = source._confirmed;
            _passes = source._passes;
            _historyHash = source._historyHash;
            _largeOrigins = source._largeOrigins;
            Turn = source.Turn;
            Phase = source.Phase;
            Winner = source.Winner;
            EndReason = source.EndReason;
            MoveNumber = source.MoveNumber;
            PlacementCount = source.PlacementCount;
            Sequence = source.Sequence;
            BlackCaptures = source.BlackCaptures;
            WhiteCaptures = source.WhiteCaptures;
            PositionHash = source.PositionHash;
            Score = source.Score;
            DuelBlackWinPercent = source.DuelBlackWinPercent;
        }

        /// <summary>回放在新实例中执行。任一命令非法即返回失败及准确索引，不发布半份“已同步”棋盘。</summary>
        // 用新棋局按序重放命令，只有每步都通过校验时才交出完整回放。
        public static bool TryReplay(int komiHalfPoints, IReadOnlyList<GoCommand> commands, out GoCore replay, out string error)
        {
            replay = null;
            error = string.Empty;
            if (commands == null)
            {
                error = "回放命令为空。";
                return false;
            }
            // 把所有回放命令应用到独立候选局面，直到整串检查成功才发布 replay。
            GoCore candidate = new GoCore(komiHalfPoints);
            for (int i = 0; i < commands.Count; i++)
            {
                GoCommand command = commands[i];
                if (!candidate.TryApply(command.Action, command.Side, command.X, command.Y, out GoPlayResult result))
                {
                    error = "第 " + (i + 1) + " 条命令无效：" + result.Error;
                    return false;
                }
            }
            replay = candidate;
            return true;
        }

        /// <summary>先检查是否仍在行棋阶段，再核对是否轮到这个持棋阵营操作。</summary>
        private bool CanTakeTurn(GoSide side, out string error)
        {
            error = string.Empty;
            if (Phase != GoPhase.Playing)
            {
                error = Phase switch
                {
                    GoPhase.Expanding => "这手用于扩张或跳过，请选己方普通棋。",
                    GoPhase.Scoring => "双方正在确认死子；有争议可继续对弈。",
                    _ => "对局已经结束。"
                };
                return false;
            }
            if (!IsPlayer(side) || side != Turn)
            {
                error = "还没有轮到你落子。";
                return false;
            }
            return true;
        }

        /// <summary>判断当前是否允许该方数子，并在拒绝时说明原因。</summary>
        private bool CanScore(GoSide side, out string error)
        {
            error = string.Empty;
            if (Phase != GoPhase.Scoring || !IsPlayer(side))
            {
                error = "当前不在双方数子阶段。";
                return false;
            }
            return true;
        }

        /// <summary>接纳操作并推进序号，把局面校验值和本次提子结果交给调用方。</summary>
        private bool Accept(GoPointSet captured, int count, out GoPlayResult result)
        {
            // 只有规则入口已接纳操作时才推进正式序号，拒绝回执继续沿用旧序号。
            Sequence++;
            result = new GoPlayResult
            {
                Success = true,
                Error = string.Empty,
                Captured = captured,
                CapturedCount = count,
                Sequence = Sequence,
                PositionHash = PositionHash,
                StateHash = StateHash
            };
            return true;
        }

        /// <summary>将拒绝原因和目前序号、哈希一起返回，让调用方知道局面仍以这份回执为准。</summary>
        private bool Reject(string error, out GoPlayResult result)
        {
            result = new GoPlayResult
            {
                Success = false,
                Error = error,
                Sequence = Sequence,
                PositionHash = PositionHash,
                StateHash = StateHash
            };
            return false;
        }

        /// <summary>判断枚举值能否作为实际的持棋阵营。</summary>
        private static bool IsPlayer(GoSide side)
        {
            return side == GoSide.Black || side == GoSide.White;
        }

        /// <summary>核对行列是否落在尺寸为 BoardSize 的正方形棋盘内。</summary>
        private static bool IsInside(int x, int y)
        {
            return x >= 0 && x < BoardSize && y >= 0 && y < BoardSize;
        }

        /// <summary>查合法格号的第 0 至第 3 个正交邻居。出界返回 -1，边角不会连到另一行。</summary>
        private static int Neighbor(int index, int direction)
        {
            return Neighbors[index * 4 + direction];
        }

        /// <summary>九路尺寸固定，启动时算完所有边界。保留原来左、右、下、上的遍历顺序。</summary>
        private static sbyte[] BuildNeighbors()
        {
            var neighbors = new sbyte[PointCount * 4];
            for (int y = 0; y < BoardSize; y++)
            {
                for (int x = 0; x < BoardSize; x++)
                {
                    int index = y * BoardSize + x;
                    int offset = index * 4;
                    neighbors[offset] = (sbyte)(x > 0 ? index - 1 : -1);
                    neighbors[offset + 1] = (sbyte)(x + 1 < BoardSize ? index + 1 : -1);
                    neighbors[offset + 2] = (sbyte)(y > 0 ? index - BoardSize : -1);
                    neighbors[offset + 3] = (sbyte)(y + 1 < BoardSize ? index + BoardSize : -1);
                }
            }
            return neighbors;
        }

        /// <summary>广度优先找棋块，同时按交叉点去重其气；同一口气邻接多个己子仍只算一次。</summary>
        // 沿四邻收集同色棋块并按空点索引去重计气，复用实例内的队列和标记数组。
        private int CollectGroup(byte[] board, int start, out int liberties)
        {
            // 每次从一个新棋块起步，先清访问和空点标记，避免上一块棋的气混进来。
            Array.Clear(_visited, 0, PointCount);
            Array.Clear(_liberty, 0, PointCount);
            byte color = board[start];
            int count = 1;
            _group[0] = start;
            _visited[start] = true;
            liberties = 0;
            for (int head = 0; head < count; head++)
            {
                for (int direction = 0; direction < 4; direction++)
                {
                    int next = Neighbor(_group[head], direction);
                    if (next < 0)
                    {
                        continue;
                    }
                    if (board[next] == 0)
                    {
                        if (!_liberty[next])
                        {
                            _liberty[next] = true;
                            liberties++;
                        }
                    }
                    else if (board[next] == color && !_visited[next])
                    {
                        _visited[next] = true;
                        _group[count++] = next;
                    }
                }
            }
            return count;
        }

        /// <summary>读取非空棋子的固定 Zobrist 指纹贡献。颜色 1 和 2 分别对应同一格的首项和次项。</summary>
        private static ulong StoneHash(int index, byte color)
        {
            return StoneHashKeys[index * 2 + (color - 1)];
        }

        /// <summary>一次生成每格黑白键，完全沿用联机原混合公式。空格贡献为零，无需占一个键位。</summary>
        private static ulong[] BuildStoneHashKeys()
        {
            var keys = new ulong[PointCount * 2];
            for (int i = 0; i < PointCount; i++)
            {
                int offset = i * 2;
                keys[offset] = Mix(0x72657667616D6500UL + (ulong)offset + (byte)GoSide.Black);
                keys[offset + 1] = Mix(0x72657667616D6500UL + (ulong)offset + (byte)GoSide.White);
            }
            return keys;
        }

        /// <summary>把输入位图混合成用于局面和集合索引的哈希，整数溢出参与混合。</summary>
        private static ulong Mix(ulong value)
        {
            unchecked
            {
                value += 0x9E3779B97F4A7C15UL;
                value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
                value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
                return value ^ (value >> 31);
            }
        }

        /// <summary>每点两位，三个 ulong 完整保存 81 点，避免以“哈希碰撞很少”代替规则正确性。</summary>
        private struct PositionKey : IEquatable<PositionKey>
        {
            /// <summary>格号 0 至 31，每格占两位。</summary>
            private ulong _a;
            /// <summary>格号 32 至 63，每格占两位。</summary>
            private ulong _b;
            /// <summary>格号 64 至 80，其余位保持为零。</summary>
            private ulong _c;

            /// <summary>在候选键的值副本上写单格。空格为 0，黑白为 1 和 2。</summary>
            internal void SetStone(int index, byte color)
            {
                int shift = (index & 31) * 2;
                ulong keep = ~(3UL << shift);
                ulong bits = (ulong)color << shift;
                if (index < 32)
                {
                    _a = (_a & keep) | bits;
                }
                else if (index < 64)
                {
                    _b = (_b & keep) | bits;
                }
                else
                {
                    _c = (_c & keep) | bits;
                }
            }

            /// <summary>逐段比较三份压缩棋盘位图，三段完全相同才代表同一局面。</summary>
            public bool Equals(PositionKey other)
            {
                return _a == other._a && _b == other._b && _c == other._c;
            }

            /// <summary>接收对象比较请求，只有同类型的位置键才按棋盘位图判等。</summary>
            public override bool Equals(object other)
            {
                return other is PositionKey && Equals((PositionKey)other);
            }

            /// <summary>混合三段棋盘位图并折叠成整数，供局面键集合快速查找。</summary>
            public override int GetHashCode()
            {
                ulong mixed = Mix(_a ^ Mix(_b) ^ Mix(_c));
                return unchecked((int)(mixed ^ (mixed >> 32)));
            }
        }
    }
}
