// 九路围棋的数据契约。客户端、回放和离线断言直接编译同一份源码，不引用 Unity 或网络框架。

namespace RevGame.Pvp
{
    /// <summary>协议稳定编号：空点为 0，黑白为 1/2；它们与单机的玩家/敌人阵营完全独立。</summary>
    public enum GoSide : byte
    {
        /// <summary>空交叉点的编码，不能作为提交行棋操作的一方。</summary>
        Empty = 0,
        /// <summary>黑方棋色的固定编码。</summary>
        Black = 1,
        /// <summary>白方棋色的固定编码。</summary>
        White = 2
    }

    /// <summary>规定围棋会话当前可行棋、可数子或已终局的阶段。</summary>
    public enum GoPhase
    {
        /// <summary>对局正在进行，可按轮次落子或虚手。</summary>
        Playing = 0,
        /// <summary>双方标记死子并确认当前得分的阶段。</summary>
        Scoring = 1,
        /// <summary>胜负已经落定，等待界面展示或离场。</summary>
        Finished = 2,
        /// <summary>当前一手用于扩张已有棋子，或跳过本手。</summary>
        Expanding = 3
    }

    /// <summary>完整命令序列的动作编号；改动编号属于不兼容协议更新，必须同步提升 RulesVersion。</summary>
    public enum GoAction
    {
        /// <summary>按给定坐标提交一手落子。</summary>
        Play = 1,
        /// <summary>本手不落子，将行棋权交给对方。</summary>
        Pass = 2,
        /// <summary>行棋方主动认输。</summary>
        Resign = 3,
        /// <summary>在数子阶段切换选中棋块的死子标记。</summary>
        ToggleDead = 4,
        /// <summary>当前阵营认可本次得分与死子状态。</summary>
        ConfirmScore = 5,
        /// <summary>从数子阶段恢复行棋。</summary>
        Resume = 6,
        /// <summary>由对局计时规则提交超时结束。</summary>
        Timeout = 7,
        /// <summary>由会话处理断线导致的对局结束。</summary>
        Disconnect = 8,
        /// <summary>X 为锚点格号，Y 为锚点在 2×2 内的角编号，从左下起按行编号。</summary>
        Expand = 9,
        /// <summary>放弃当前扩张手。按一手推进，X 和 Y 均为 -1。</summary>
        SkipExpansion = 10
    }

    /// <summary>记录终局由数子或哪种提前结束条件触发。</summary>
    public enum GoEndReason
    {
        /// <summary>尚未确定对局结束原因。</summary>
        None = 0,
        /// <summary>按数子结果结束对局。</summary>
        Scored = 1,
        /// <summary>有一方主动认输。</summary>
        Resigned = 2,
        /// <summary>有一方棋钟耗尽。</summary>
        Timeout = 3,
        /// <summary>连接断开后由会话规则判定结束。</summary>
        Disconnected = 4
    }

    /// <summary>两个整数容纳 81 个交叉点；按值复制，提子结果不会被下一次落子的工作缓冲覆盖。</summary>
    public struct GoPointSet
    {
        /// <summary>低 64 位覆盖交叉点索引 0 到 63。</summary>
        public ulong Low;
        /// <summary>保存索引 64 及以后的交叉点，用来补齐整张棋盘。</summary>
        public ulong High;

        /// <summary>检查给定交叉点是否在集合中，超出棋盘的索引直接返回否。</summary>
        public bool Contains(int index)
        {
            if (index < 0 || index >= GoCore.PointCount)
            {
                return false;
            }
            return index < 64 ? (Low & (1UL << index)) != 0 : (High & (1UL << (index - 64))) != 0;
        }

        /// <summary>设置交叉点对应的位，重复加入同一位置不会重复计数。</summary>
        public void Add(int index)
        {
            if (index < 0 || index >= GoCore.PointCount)
            {
                return;
            }
            if (index < 64)
            {
                Low |= 1UL << index;
            }
            else
            {
                High |= 1UL << (index - 64);
            }
        }

        /// <summary>清除交叉点对应的位，不影响同一段位图的其他位置。</summary>
        public void Remove(int index)
        {
            if (index < 0 || index >= GoCore.PointCount)
            {
                return;
            }
            if (index < 64)
            {
                Low &= ~(1UL << index);
            }
            else
            {
                High &= ~(1UL << (index - 64));
            }
        }
    }

    /// <summary>合法扩张的只读预览。棋盘、Agent 和动效使用同一次试算得到的覆盖范围。</summary>
    public readonly struct GoExpansion
    {
        /// <summary>选中的普通棋格号，动画从该点开始。</summary>
        public readonly int Anchor;
        /// <summary>大棋 2×2 范围的左下格号。</summary>
        public readonly int Origin;
        /// <summary>范围内将被移除的对方棋格。</summary>
        public readonly GoPointSet Swallowed;
        /// <summary>范围内除锚点外将融入大棋的己方棋格。</summary>
        public readonly GoPointSet Merged;
        /// <summary>吞掉的敌方普通棋数，计入提子记录。</summary>
        public readonly int SwallowedCount;
        /// <summary>扩张后整块己棋的去重气数。</summary>
        public readonly int Liberties;

        /// <summary>由棋规完成试算后创建预览，不持有可写棋盘引用。</summary>
        internal GoExpansion(int anchor, int origin, GoPointSet swallowed, GoPointSet merged, int swallowedCount, int liberties)
        {
            Anchor = anchor;
            Origin = origin;
            Swallowed = swallowed;
            Merged = merged;
            SwallowedCount = swallowedCount;
            Liberties = liberties;
        }
    }

    /// <summary>值类型动作回执。失败只提供原因，不消耗回合、不修改棋盘、历史、确认状态或序号。</summary>
    public struct GoPlayResult
    {
        /// <summary>标记本条操作是否已由规则核心接纳。</summary>
        public bool Success;
        /// <summary>操作遭拒时返回给调用者的可读原因。</summary>
        public string Error;
        /// <summary>本次操作提走的棋子坐标集合。</summary>
        public GoPointSet Captured;
        /// <summary>本次操作提走的棋子数。</summary>
        public int CapturedCount;
        /// <summary>该回执所属的局面操作序号。</summary>
        public int Sequence;
        /// <summary>回执对应的棋盘哈希。</summary>
        public ulong PositionHash;
        /// <summary>回执对应的完整对局状态哈希。</summary>
        public ulong StateHash;
    }

    /// <summary>
    /// 中国规则面积计分。面积是盘上活子加独占空点；提子计数仅供展示，不再重复加分。
    /// HalfPoints 的单位为半目，例如 15 表示 7.5 目，也就是 3.75 子；子差等于目差除以二。
    /// </summary>
    public struct GoScore
    {
        /// <summary>数子时计入黑方的在场棋子数。</summary>
        public int BlackStones;
        /// <summary>数子时计入白方的在场棋子数。</summary>
        public int WhiteStones;
        /// <summary>数子时归黑方的空点数。</summary>
        public int BlackTerritory;
        /// <summary>数子时归白方的空点数。</summary>
        public int WhiteTerritory;
        /// <summary>没有通过数子规则归属黑白任一方的空点数。</summary>
        public int Neutral;
        /// <summary>给白方的贴目，以半目为单位。</summary>
        public int KomiHalfPoints;

        /// <summary>黑方盘面面积，由在场棋子数和独占空点数相加得到。</summary>
        public int BlackArea
        {
            get
            {
                return BlackStones + BlackTerritory;
            }
        }

        /// <summary>白方盘面面积，由在场棋子数和独占空点数相加得到。</summary>
        public int WhiteArea
        {
            get
            {
                return WhiteStones + WhiteTerritory;
            }
        }

        /// <summary>黑方面积减白方面积和白方贴目，结果以半目表示。</summary>
        public int DifferenceHalfPoints
        {
            get
            {
                return (BlackArea - WhiteArea) * 2 - KomiHalfPoints;
            }
        }

        /// <summary>按贴目后的正负差确定胜方，差值为零时返回无阵营。</summary>
        public GoSide Winner
        {
            get
            {
                return DifferenceHalfPoints > 0 ? GoSide.Black : DifferenceHalfPoints < 0 ? GoSide.White : GoSide.Empty;
            }
        }
    }

    /// <summary>供视图重复填充的分析结果。只在棋局或选中点变化时计算，禁止每个棋子每帧单独遍历。</summary>
    public sealed class GoBoardAnalysis
    {
        /// <summary>每颗棋子所在块的代表点编号；空点为 -1。</summary>
        public readonly int[] Group = new int[GoCore.PointCount];
        /// <summary>每颗棋子所属块的共享气数；不是逐颗棋子各自的气数。</summary>
        public readonly int[] Liberties = new int[GoCore.PointCount];
        /// <summary>0 中立 / 1 黑 / 2 白；仅拓扑独占区域估计，不自动判死活。</summary>
        public readonly byte[] Territory = new byte[GoCore.PointCount];
        /// <summary>接触至少三条盘边的大开口不着色。只供对弈中预览，终局计分保留所有规则所属空点。</summary>
        public readonly bool[] OpenTerritory = new bool[GoCore.PointCount];
        /// <summary>0 无 / 1 眼形 / 2 假眼风险；眼形不等于证明活棋，视图不得据此显示“必活”。</summary>
        public readonly byte[] Eye = new byte[GoCore.PointCount];
        /// <summary>每个交叉点对应的眼位归属，以阵营编码保存。</summary>
        public readonly byte[] EyeOwner = new byte[GoCore.PointCount];
        /// <summary>本次棋盘分析给出的得分快照。</summary>
        public GoScore Score;
    }

    /// <summary>单条回放命令；网络序号/重传归连接层，规则只消费已经排好序的意图。</summary>
    public struct GoCommand
    {
        /// <summary>本条回放命令要执行的围棋操作。</summary>
        public GoAction Action;
        /// <summary>发出当前操作的持棋阵营。</summary>
        public GoSide Side;
        /// <summary>落子或标死操作涉及的列，从零开始。</summary>
        public int X;
        /// <summary>落子或标死操作涉及的行，从零开始。</summary>
        public int Y;
    }

    /// <summary>候选仅是局部启发式；它不承诺胜率，不属于裁判，也不会修改当前棋局。</summary>
    public struct GoHint
    {
        /// <summary>建议落子的列坐标，从零开始。</summary>
        public int X;
        /// <summary>围棋对局使用的 Y 轴坐标。</summary>
        public int Y;
        /// <summary>保存积分，供围棋对局读取。</summary>
        public int Score;
        /// <summary>保存原因，供围棋对局读取。</summary>
        public string Reason;
    }
}
