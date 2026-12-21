#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR && !UNITY_ANDROID)
#define REVGAME_TACTICAL_WINDOWS
#define REVGAME_TACTICAL_PARALLEL
#elif UNITY_ANDROID && !UNITY_EDITOR && (DEVELOPMENT_BUILD || REV_AUTOMATION)
#define REVGAME_TACTICAL_PARALLEL
#endif
using System;
using System.Collections.Generic;
#if REVGAME_TACTICAL_PARALLEL
using System.Runtime.ExceptionServices;
using System.Threading;
#endif

namespace RevGame.Pvp
{
    /// <summary>九路人机的有界两手搜索。先挑当前看起来好的着法，再逐一让对手走出最强的一手。</summary>
    internal sealed class GoTacticalSearch : Revolution.IRevFrameWork
    {
        /// <summary>首轮评分保留的候选数上限，沿用原两手搜索宽度。</summary>
        private const int ShortlistSize = 10;
        /// <summary>单次至多分四组，给渲染和游戏其他运行线程留出空间。</summary>
        private const int MaxPartitions = 4;
#if REVGAME_TACTICAL_WINDOWS
        /// <summary>Windows 至少报告八个逻辑处理器时才默认用并行试算。</summary>
        private const int MinimumProcessorCount = 8;
#endif
#if REVGAME_TACTICAL_PARALLEL
        /// <summary>最少六个可分的候选点，避免少量工作也等待调度。</summary>
        private const int MinimumParallelCandidates = 6;
        /// <summary>局面少于十八个空位时直接顺算。空位只用来估计试算量，不决定合法点。</summary>
        private const int MinimumParallelEmptyPoints = 18;
#endif
        /// <summary>每格的影响力覆盖和权重只算一次，初始化完成后所有试算组只读。</summary>
        private static readonly (int Point, int Weight)[][] InfluenceNeighbors = BuildInfluenceNeighbors();
        /// <summary>按第一手评分稳定排序的短名单，同分沿用原棋格扫描顺序。</summary>
        private readonly GoHint[] _ranked = new GoHint[ShortlistSize];
        /// <summary>各组只写自己负责的原下标，全部完成后主线程按短名单顺序读。</summary>
        private readonly int[] _replyScores = new int[ShortlistSize];
        /// <summary>当前查询的完整棋面和超级劫历史，开算前复制，工作组只读。</summary>
        private readonly GoCore _source;
        /// <summary>每组独占首手盘、应手盘和分析草稿。组 0 同时用于首轮和串行路径。</summary>
        private readonly SearchWorkspace[] _workspaces;
        /// <summary>最近一次查询启用的试算组数，用于核对平台和负载分支。</summary>
        internal int LastPartitionCount { get; private set; }

        /// <summary>绑定同一局的规则配置和可复用的工作区上限。安卓开发版只按显式试验请求预留多组，正式包只留一组。</summary>
        internal GoTacticalSearch(GoCore position, int maxPartitions = 0)
        {
            _source = position.Clone();
            int partitions = 1;
#if REVGAME_TACTICAL_WINDOWS
            partitions = maxPartitions > 0 ? Math.Min(maxPartitions, MaxPartitions)
                : Environment.ProcessorCount >= MinimumProcessorCount ? MaxPartitions : 1;
#elif REVGAME_TACTICAL_PARALLEL
            if (maxPartitions == 2 || maxPartitions == MaxPartitions)
            {
                partitions = maxPartitions;
            }
#endif
            _workspaces = new SearchWorkspace[partitions];
            _workspaces[0] = new SearchWorkspace(position);
        }

        /// <summary>按允许的组数在私有试盘上复用父盘历史，沿短名单顺序挑建议和反制，返回实际写入数。</summary>
        internal int Rank(GoCore position, GoHint[] best, out GoHint bait, int partitionLimit = MaxPartitions)
        {
            bait = default;
            LastPartitionCount = 1;
            if (best.Length == 0 || position.Phase != GoPhase.Playing)
            {
                return 0;
            }

            // 先复制一次真实棋局，所有后续试放访问的都是本次查询的棋盘。
            _source.CopyPositionFrom(position);
            GoSide side = _source.Turn;
            SearchWorkspace main = _workspaces[0];
            main.PrepareMoves(_source);
            int count = 0;
            int emptyPoints = 0;
            for (int i = 0; i < GoCore.PointCount; i++)
            {
                if (_source.GetStone(i) != GoSide.Empty)
                {
                    continue;
                }
                emptyPoints++;
                ConsiderMove(i, ref count);
            }

            if (count == 0)
            {
                return 0;
            }
            ScoreReplies(side, count, emptyPoints, partitionLimit);

            return WriteRanking(count, best, out bait);
        }

        /// <summary>首手扫描位置，走到棋盘末尾后改为试应手。</summary>
        private int _point;
        /// <summary>当前首手短名单长度，沿原顺序保留至多十个候选。</summary>
        private int _count;
        /// <summary>下一个待评估的短名单下标，回合之间不共用。</summary>
        private int _candidate;
        /// <summary>当前候选已检查到的应手位置，零代表尚未准备子盘。</summary>
        private int _replyPoint;
        /// <summary>当前候选已经遇到的最差应手分，初值表示还没有合法应手。</summary>
        private int _worst;
        /// <summary>本地白方只需冠军。给建议与诱敌的完整排名禁止提前终止。</summary>
        private bool _firstOnly;
        /// <summary>已算完所有应手的最高分候选下标。没有可靠下界时为负一。</summary>
        private int _winner;
        /// <summary>每块最多八点；成本偏高时只试四、二或一点，不减少总搜索范围。</summary>
        internal int PointsPerStep { get; private set; } = 8;

        /// <summary>每轮调度前按上一块预测调节宽度。收缩与恢复使用不同阈值，避免边缘耗时导致反复切换。</summary>
        internal void AdaptWidth(double expectedMs)
        {
            if (expectedMs > .12)
            {
                PointsPerStep = Math.Max(1, PointsPerStep / 2);
            }
            else if (expectedMs > 0 && expectedMs < .04)
            {
                PointsPerStep = Math.Min(8, PointsPerStep * 2);
            }
        }

        /// <summary>以本手私有副本开始单线程试算。重开覆盖全部游标，绝不在真实棋面落子。</summary>
        internal void BeginSlices(GoCore position, bool firstOnly = false)
        {
            PointsPerStep = 8;
            _firstOnly = firstOnly;
            _winner = -1;
            LastPartitionCount = 1;
            _source.CopyPositionFrom(position);
            _workspaces[0].PrepareMoves(_source);
            _point = position.Phase == GoPhase.Playing ? 0 : GoCore.PointCount;
            _count = _candidate = _replyPoint = 0;
        }

        /// <summary>推进一小块并保留循环位置。只在整手算完时返回 true，未完成的分数不对外可见。</summary>
        public bool Step()
        {
            if (_point < GoCore.PointCount)
            {
                int end = Math.Min(_point + PointsPerStep, GoCore.PointCount);
                while (_point < end)
                {
                    int point = _point++;
                    if (_source.GetStone(point) == GoSide.Empty)
                    {
                        ConsiderMove(point, ref _count);
                    }
                }
                if (_point == GoCore.PointCount)
                {
                    _workspaces[0].PrepareMoves(_source);
                }
                return _point == GoCore.PointCount && _count == 0;
            }
            if (_candidate < _count)
            {
                GoHint move = _ranked[_candidate];
                if (_replyPoint == 0)
                {
                    _worst = int.MaxValue;
                }
                _workspaces[0].AdvanceReply(_source, _source.Turn, move, ref _replyPoint, ref _worst, PointsPerStep);
                // 继续找对手应手只能让最低分持平或更低。同分保留先出现者，故此时已不可能换冠军。
                if (_firstOnly && _winner >= 0 && _worst <= _replyScores[_winner])
                {
                    _candidate++;
                    _replyPoint = 0;
                }
                else if (_replyPoint == GoCore.PointCount)
                {
                    _replyScores[_candidate] = _worst == int.MaxValue ? move.Score : _worst;
                    if (_winner < 0 || _replyScores[_candidate] > _replyScores[_winner])
                    {
                        _winner = _candidate;
                    }
                    _candidate++;
                    _replyPoint = 0;
                }
            }
            return _candidate == _count;
        }

        /// <summary>到原定出手时刻，补齐尚未执行的尾段。未减搜索宽度，也不延迟预告。</summary>
        internal int FinishSlices(GoHint[] best, out GoHint bait)
        {
            // 已到原定交付点，恢复完整块宽度降低收尾开销。首手与应手游标都沿用原位置。
            PointsPerStep = 8;
            while (!Step())
            {
                // 剩余工作严格受棋盘点数和短名单长度限制。
            }
            if (_firstOnly)
            {
                // 淘汰的项没有完整分数，绝不能交给需要完整候选或诱敌提示的调用方。
                bait = default;
                if (_winner < 0 || best.Length == 0)
                {
                    return 0;
                }
                best[0] = _ranked[_winner];
                best[0].Score = _replyScores[_winner];
                return 1;
            }
            return WriteRanking(_count, best, out bait);
        }

        /// <summary>两条搜索路径共用同一个稳定插入算法，分片边界不会改变同分顺序。</summary>
        private void ConsiderMove(int i, ref int count)
        {
            if (!_workspaces[0].TryMove(_source, i, out int score))
            {
                return;
            }
            int insert = count;
            while (insert > 0 && score > _ranked[insert - 1].Score)
            {
                insert--;
            }
            if (insert == _ranked.Length)
            {
                return;
            }
            int last = Math.Min(count, _ranked.Length - 1);
            for (int j = last; j > insert; j--)
            {
                _ranked[j] = _ranked[j - 1];
            }
            _ranked[insert] = new GoHint { X = i % GoCore.BoardSize, Y = i / GoCore.BoardSize, Score = score };
            count = Math.Min(count + 1, _ranked.Length);
        }

        /// <summary>所有应手完成后才写出完整排名和诱敌建议。没有合法点则由上层按原有规则停手。</summary>
        private int WriteRanking(int count, GoHint[] best, out GoHint bait)
        {
            bait = default;
            if (count == 0 || best.Length == 0)
            {
                return 0;
            }
            // 保持原有同分与诱敌顺序。各组完成的时间完全不参与排位。
            int written = 0;
            for (int i = 0; i < count; i++)
            {
                GoHint candidate = _ranked[i];
                candidate.Score = _replyScores[i];
                int insert = written;
                while (insert > 0 && candidate.Score > best[insert - 1].Score)
                {
                    insert--;
                }
                if (insert < best.Length)
                {
                    for (int j = Math.Min(written, best.Length - 1); j > insert; j--)
                    {
                        best[j] = best[j - 1];
                    }
                    best[insert] = candidate;
                    written = Math.Min(written + 1, best.Length);
                }
            }
            for (int i = 0; i < count; i++)
            {
                // 只从单手排名靠前的点挑陷阱，且必须真的比最强应对差。
                if (best[0].Score - _replyScores[i] >= 12)
                {
                    bait = _ranked[i];
                    bait.Score = _replyScores[i];
                    bait.Reason = "有反制";
                    break;
                }
            }
            return written;
        }

        /// <summary>用安卓系统热等级、前台和冷却确认后的状态限制试验组数。0 为正常、1 为轻度，未知或中度及以上回到一组。</summary>
        internal static int ResolveAndroidTrialPartitions(int requested, int thermalStatus, bool powerSave, bool focused, bool thermallyReady, int processorCount)
        {
            if ((requested != 2 && requested != MaxPartitions) || thermalStatus < 0 || thermalStatus >= 2 ||
                powerSave || !focused || !thermallyReady || processorCount < 2)
            {
                return 1;
            }

            // 轻度发热或只有两到三个逻辑处理器时，四组试验缩到两组，给画面线程留出余量。
            return requested == MaxPartitions && thermalStatus == 0 && processorCount >= MaxPartitions ? MaxPartitions : 2;
        }

        /// <summary>足量时按本次实际组数划分连续下标并收齐结果。小局和终局前一手直接用常驻的组 0。</summary>
        private void ScoreReplies(GoSide side, int count, int emptyPoints, int partitionLimit)
        {
#if REVGAME_TACTICAL_PARALLEL
            int partitions = Math.Min(partitionLimit, _workspaces.Length);
            bool oneMoveToScoring = _source.PlacementLimit > 0 && _source.PlacementCount >= _source.PlacementLimit - 1;
            if (partitions > 1 && count >= MinimumParallelCandidates && emptyPoints >= MinimumParallelEmptyPoints && !oneMoveToScoring)
            {
                LastPartitionCount = partitions;
                // 每局首次达到门槛才准备额外试盘。退出本局随原搜索实例一起释放。
                for (int i = 1; i < partitions; i++)
                {
                    _workspaces[i] ??= new SearchWorkspace(_source);
                }
                ScoreInParallel(side, count, partitions);
                return;
            }
#endif
            ScoreRange(_workspaces[0], side, 0, count);
        }

#if REVGAME_TACTICAL_PARALLEL
        /// <summary>按本次实际组数派发，调用线程自己算一组。成功或异常都收齐当手已派出的任务，下一手才能复用草稿。</summary>
        private void ScoreInParallel(GoSide side, int count, int partitions)
        {
            var gate = new object();
            int queued = 0;
            int finished = 0;
            ExceptionDispatchInfo failure = null;

            // 同样的分段同时用于调用线程、后台线程和线程池拒绝入队的回退。
            void ScorePartition(int partition)
            {
                int start = count * partition / partitions;
                int end = count * (partition + 1) / partitions;
                ScoreRange(_workspaces[partition], side, start, end);
            }

            // 每组写完自己的分数才报告完成。后台异常交回发起者，避免拿到不完整排名。
            WaitCallback run = state =>
            {
                try
                {
                    ScorePartition((int)state);
                }
                catch (Exception error)
                {
                    lock (gate)
                    {
                        failure ??= ExceptionDispatchInfo.Capture(error);
                    }
                }
                finally
                {
                    lock (gate)
                    {
                        finished++;
                        Monitor.Pulse(gate);
                    }
                }
            };

            try
            {
                for (int partition = 1; partition < partitions; partition++)
                {
                    if (ThreadPool.QueueUserWorkItem(run, partition))
                    {
                        queued++;
                    }
                    else
                    {
                        ScorePartition(partition);
                    }
                }
                ScorePartition(0);
            }
            finally
            {
                // 仅等待真正入队的组，异常退出也不会把仍在写入的草稿交给下次查询。
                lock (gate)
                {
                    while (finished < queued)
                    {
                        Monitor.Wait(gate);
                    }
                }
            }
            failure?.Throw();
        }
#endif

        /// <summary>给本组独立试盘装入一次源历史，再按本组独占下标写入应手分数。</summary>
        private void ScoreRange(SearchWorkspace workspace, GoSide side, int first, int end)
        {
            // 组 0 可能刚跑完首轮，其余组也可能持有上一轮的棋面。各自先绑定当前同一份源盘。
            workspace.PrepareMoves(_source);
            for (int i = first; i < end; i++)
            {
                _replyScores[i] = workspace.ScoreReply(_source, side, _ranked[i]);
            }
        }

        /// <summary>建出原评估的菱形影响范围。缓存格号和整数权重，省掉每颗棋每次重复检查边界。</summary>
        private static (int Point, int Weight)[][] BuildInfluenceNeighbors()
        {
            var neighbors = new (int Point, int Weight)[GoCore.PointCount][];
            var points = new List<(int Point, int Weight)>(13);
            for (int i = 0; i < neighbors.Length; i++)
            {
                points.Clear();
                int x = i % GoCore.BoardSize;
                int y = i / GoCore.BoardSize;
                for (int dy = -2; dy <= 2; dy++)
                {
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int nx = x + dx;
                        int ny = y + dy;
                        int weight = 3 - Math.Abs(dx) - Math.Abs(dy);
                        if (weight > 0 && nx >= 0 && ny >= 0 && nx < GoCore.BoardSize && ny < GoCore.BoardSize)
                        {
                            points.Add((ny * GoCore.BoardSize + nx, weight));
                        }
                    }
                }
                neighbors[i] = points.ToArray();
            }
            return neighbors;
        }

        /// <summary>每个试算组的私有棋盘与分析缓存。按正式规则验证落子，不持有任何表现对象。</summary>
        private sealed class SearchWorkspace
        {
            /// <summary>前一手候选的完整试盘，也是试对方应手时的历史来源。</summary>
            private readonly GoCore _move;
            /// <summary>应手独占试盘。每个首手只复制一次完整历史，换应手时退回同一首手盘。</summary>
            private readonly GoCore _reply;
            /// <summary>当前组逐盘复用的气、眼和地盘分析结果。</summary>
            private readonly GoBoardAnalysis _analysis = new GoBoardAnalysis();
            /// <summary>当前被评估棋盘逐格累计的影响分数，评价下一张盘前清空。</summary>
            private readonly int[] _influence = new int[GoCore.PointCount];

            /// <summary>复制贴目、落子上限和自动数子约定。后续换候选只复用容量并覆盖盘面。</summary>
            internal SearchWorkspace(GoCore source)
            {
                _move = source.CreateEmptyReplay();
                _reply = source.CreateEmptyReplay();
            }

            /// <summary>进入新一轮首手或应手评分前绑定当前源局。之后只有本组写这份试盘。</summary>
            internal void PrepareMoves(GoCore source)
            {
                _move.CopyPositionFrom(source);
            }

            /// <summary>从已准备的源盘试一手。非法点不参与首轮短名单，合法点返回落子后的评分。</summary>
            internal bool TryMove(GoCore source, int index, out int score)
            {
                if (!_move.TryAlternativePlayFrom(source, index))
                {
                    score = 0;
                    return false;
                }
                score = Evaluate(_move, source.Turn);
                return true;
            }

            /// <summary>复用包含候选首手的历史，取全部合法应手中的最低分。无应手或已终局则沿用首轮评分。</summary>
            internal int ScoreReply(GoCore source, GoSide side, GoHint candidate)
            {
                int cursor = 0;
                int worst = int.MaxValue;
                AdvanceReply(source, side, candidate, ref cursor, ref worst, GoCore.PointCount);
                return worst == int.MaxValue ? candidate.Score : worst;
            }

            /// <summary>一份首手历史可供多块应手使用。只有第一块复制父盘，以后从保存的交叉点继续。</summary>
            internal void AdvanceReply(GoCore source, GoSide side, GoHint candidate, ref int cursor, ref int worst, int points)
            {
                if (cursor == 0)
                {
                    _move.TryAlternativePlayFrom(source, candidate.Y * GoCore.BoardSize + candidate.X);
                    if (_move.Phase != GoPhase.Playing)
                    {
                        cursor = GoCore.PointCount;
                        return;
                    }
                    _reply.CopyPositionFrom(_move);
                }
                int end = Math.Min(cursor + points, GoCore.PointCount);
                while (cursor < end)
                {
                    int i = cursor++;
                    if (_move.GetStone(i) == GoSide.Empty && _reply.TryAlternativePlayFrom(_move, i))
                    {
                        worst = Math.Min(worst, Evaluate(_reply, side));
                    }
                }
            }

            /// <summary>从固定执棋方计算原有气眼、叫吃与影响分。终局直接沿用正式数子结果。</summary>
            private int Evaluate(GoCore position, GoSide side)
            {
                if (position.Phase == GoPhase.Scoring || position.EndReason == GoEndReason.Scored)
                {
                    int points = position.Score.DifferenceHalfPoints;
                    return (side == GoSide.Black ? points : -points) * 16;
                }

                position.Analyze(_analysis);
                Array.Clear(_influence, 0, _influence.Length);
                int score = 0;
                for (int i = 0; i < GoCore.PointCount; i++)
                {
                    GoSide stone = position.GetStone(i);
                    if (stone == GoSide.Empty)
                    {
                        continue;
                    }
                    int sign = stone == side ? 1 : -1;
                    int liberties = _analysis.Liberties[i];
                    // 每颗被叫吃的棋子都扣分，因此一整条大龙只剩一口气比单颗棋危险得多。
                    score += sign * (14 + Math.Min(liberties, 5) * 2 - (liberties == 1 ? 27 : 0));
                    foreach (var neighbor in InfluenceNeighbors[i])
                    {
                        _influence[neighbor.Point] += sign * neighbor.Weight;
                    }
                }
                for (int i = 0; i < GoCore.PointCount; i++)
                {
                    if (position.GetStone(i) != GoSide.Empty)
                    {
                        continue;
                    }
                    GoSide owner = (GoSide)_analysis.Territory[i];
                    if (owner != GoSide.Empty && !_analysis.OpenTerritory[i])
                    {
                        score += (owner == side ? 1 : -1) * (_analysis.Eye[i] == 1 ? 19 : 9);
                    }
                    else
                    {
                        score += Math.Sign(_influence[i]) * Math.Min(Math.Abs(_influence[i]), 3);
                    }
                }
                return score;
            }
        }
    }
}
