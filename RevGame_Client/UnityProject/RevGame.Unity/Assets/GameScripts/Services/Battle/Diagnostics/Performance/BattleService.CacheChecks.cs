// ============================================================
// 开发回归：直接调用真实缓存，覆盖生死/章回/配置输入与文案完全一致，不另造计分公式用于生产。
// 验证只构造独立内存服务，缓存与直接路径使用同一生产公式，不写真实存档。
// ============================================================
#if UNITY_EDITOR || REVGAME_OFFLINE_TESTS
using System;
using System.Collections.Generic;
using System.Diagnostics;
using RevGame.Battle;
using RevGame.Board;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
namespace RevGame.Services
{
    /// <summary>本部分集中实现战斗服务中的缓存检查相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class BattleService
    {
        /// <summary>隔离棋盘对照射界两种读法，核对资格、位置、身份与实际选敌顺序，并返回局部中位耗时。</summary>
        public static object CheckAttackPresence()
        {
            var board = new BoardModel(Consts.BoardSize);
            var enemy = new Piece(801, PieceCatalog.Get(PieceKind.Crossbow, StarTier.One), GameSide.Enemy);
            var first = new Piece(802, PieceCatalog.Get(PieceKind.Shield, StarTier.One), GameSide.Player);
            var second = new Piece(803, first.Def, GameSide.Player);
            var third = new Piece(804, first.Def, GameSide.Player);
            var targets = new List<BoardPos>(81);
            var scratch = new List<BoardPos>(81);
            int passed = 0;
            // 检查当前远征对局，将不符合规则的情况汇报给调用方。
            void Check(bool condition, string detail)
            {
                if (!condition)
                {
                    throw new InvalidOperationException(detail);
                }
                passed++;
            }
            // 检查存在标记。
            void CheckPresence(Piece actor, string detail)
            {
                MoveRules.GetAttackTargets(board, actor, targets);
                Check(MoveRules.HasAttackTargets(board, actor, scratch) == (targets.Count != 0), detail);
            }

            Check(board.Place(enemy, new BoardPos(4, 4), respectEnemyEyes: false), "敌方重弩已落盘");
            CheckPresence(enemy, "没有敌对棋子时结果一致");
            Check(board.Place(first, new BoardPos(2, 4), respectEnemyEyes: false)
                && board.Place(second, new BoardPos(4, 2), respectEnemyEyes: false)
                && board.Place(third, new BoardPos(4, 7), respectEnemyEyes: false), "固定敌方射界夹具已装配");
            CheckPresence(enemy, "新增棋子后同一次射界能用于感知和选敌");
            Check(targets.Count >= 2 && targets[0] == first.Pos && targets[1] == second.Pos, "距离同分仍按编号破同分");
            int targetCount = targets.Count;
            scratch.Add(new BoardPos(0, 0));
            targets.Clear();
            Check(MoveRules.HasAttackTargets(board, enemy, scratch) && scratch.Count == 1, "在场棋感知不覆盖调用方缓冲");
            MoveRules.GetAttackTargets(board, enemy, targets);
            Check(targets.Count == targetCount, "修改复制名单不能改变缓存");
            first.BossHidden = true;
            CheckPresence(enemy, "目标隐藏后两种路径一致");
            Check(targets.Count == targetCount - 1, "隐藏目标从实际选敌中消失");
            first.BossHidden = false;
            second.TakeDamage(int.MaxValue);
            CheckPresence(enemy, "目标致死且尚未移除时两种路径一致");
            Check(targets.Count == targetCount - 1, "已经死亡的目标不在射界名单");
            enemy.BossFrozen = true;
            CheckPresence(enemy, "攻击者冻结时立刻失去射界");
            Check(targets.Count == 0, "冻结后名单为空");
            enemy.BossFrozen = false;
            var detached = new Piece(enemy.Id, enemy.Def, GameSide.Enemy) { Pos = new BoardPos(0, 0) };
            CheckPresence(detached, "同编号试算棋走独立几何");
            CheckPresence(enemy, "未入盘试算没有覆盖真正的重弩射界");
            Check(board.Move(third, new BoardPos(8, 8), respectEnemyEyes: false), "目标能经正式入口移动");
            CheckPresence(enemy, "占格变化后重新读到合法目标");

            // 比较同一个热缓存。旧路径也复用 List，差异来自复制输出而非为临时列表分配。
            const int queries = 20000;
            Check(targets.Count != 0, "计时使用非空射界");
            var copies = new double[5];
            var presence = new double[5];
            MeasureAttackPresence(board, enemy, scratch, 100, copyTargets: true);
            MeasureAttackPresence(board, enemy, scratch, 100, copyTargets: false);
            for (int round = 0; round < copies.Length; round++)
            {
                bool copyFirst = (round & 1) == 0;
                double left = MeasureAttackPresence(board, enemy, scratch, queries, copyFirst);
                double right = MeasureAttackPresence(board, enemy, scratch, queries, !copyFirst);
                copies[round] = copyFirst ? left : right;
                presence[round] = copyFirst ? right : left;
            }
            Array.Sort(copies);
            Array.Sort(presence);
            return new Dictionary<string, object>
            {
                ["success"] = true, ["passed"] = passed, ["queries"] = queries,
                ["targetCount"] = targets.Count, ["copyMs"] = copies[2], ["presenceMs"] = presence[2]
            };
        }

        /// <summary>固定一张有合法目标的棋盘，在已经预热的同一快照上量读取成本。</summary>
        private static double MeasureAttackPresence(BoardModel board, Piece enemy, List<BoardPos> scratch, int count, bool copyTargets)
        {
            int found = 0;
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
            {
                if (copyTargets)
                {
                    MoveRules.GetAttackTargets(board, enemy, scratch);
                    found += scratch.Count != 0 ? 1 : 0;
                }
                else
                {
                    found += MoveRules.HasAttackTargets(board, enemy, scratch) ? 1 : 0;
                }
            }
            double elapsed = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            if (found != count)
            {
                throw new InvalidOperationException("射界局部计时必须保有合法目标");
            }
            return elapsed;
        }

        /// <summary>在独立 48 棋盘核对职业缓存失效边界，并返回同棋盘原扫描与生产查询的局部 CPU 中位数。</summary>
        public static object CheckClassRosterCache()
        {
            var service = new BattleService(false, 742);
            var board = service._board;
            int passed = 0;
            // 检查当前远征对局，将不符合规则的情况汇报给调用方。
            void Check(bool condition, string detail)
            {
                if (!condition)
                {
                    throw new InvalidOperationException(detail);
                }
                passed++;
            }

            // 每方各 24 棋。每次结果都与独立的旧逐棋统计比较，不依赖固定导表倍率。
            Piece first = null;
            PieceKind[] kinds = { PieceKind.Shield, PieceKind.MageWater, PieceKind.Archer, PieceKind.Assassin };
            for (int i = 0; i < 48; i++)
            {
                var piece = new Piece(i + 1, PieceCatalog.Get(kinds[i % kinds.Length], StarTier.One), (GameSide)(i / 24));
                Check(board.Place(piece, new BoardPos(i % 9, i / 9), respectEnemyEyes: false), "固定棋阵应可装配");
                if (i == 0)
                {
                    first = piece;
                }
            }
            Check(service.ClassBonus(GameSide.Player) == service.ScanClassBonus(GameSide.Player)
                && service.ClassBonus(GameSide.Enemy) == service.ScanClassBonus(GameSide.Enemy), "双方职业计数逐一一致");
            int version = board.RosterVersion;
            Check(board.Move(first, new BoardPos(0, 8), respectEnemyEyes: false)
                && board.RosterVersion == version && service.ClassBonus(GameSide.Player) == service.ScanClassBonus(GameSide.Player), "纯移位保留计数");
            Check(!board.Place(first, new BoardPos(1, 8)) && board.RosterVersion == version, "拒绝重复入盘不会使缓存失效");
            Check(first.UpgradeInPlace() && service.ClassBonus(GameSide.Player) == service.ScanClassBonus(GameSide.Player), "原位升星的计数仍与实时名单一致");

            // 实际快照覆盖入口可以换职业。先用不同图鉴覆盖同一身份，再检查本次改动没有伪造占格版本。
            int topology = board.TopologyVersion;
            int beforeClassChange = board.RosterVersion;
            var replacement = new Piece(first.Id, PieceCatalog.Get(PieceKind.Assassin, StarTier.One), GameSide.Player);
            replacement.Pos = first.Pos;
            first.CopySnapshotState(replacement);
            Check(board.RosterVersion > beforeClassChange && board.TopologyVersion == topology
                && service.ClassBonus(GameSide.Player) == service.ScanClassBonus(GameSide.Player), "占格不变时换职业仍会失效");
            int beforeDeath = board.RosterVersion;
            first.TakeDamage(int.MaxValue);
            Check(board.RosterVersion == beforeDeath && service.ClassBonus(GameSide.Player) == service.ScanClassBonus(GameSide.Player), "死亡尚未撤格仍沿用原在场口径");
            Check(board.Remove(first) && service.ClassBonus(GameSide.Player) == service.ScanClassBonus(GameSide.Player), "撤去占格后统计更新");
            Check(board.Place(replacement, new BoardPos(0, 8), respectEnemyEyes: false)
                && service.ClassBonus(GameSide.Player) == service.ScanClassBonus(GameSide.Player), "新棋补位能进统计");

            const int queries = 20000;
            var oldRuns = new double[5];
            var newRuns = new double[5];
            MeasureClassReads(service.ScanClassBonus, 100);
            MeasureClassReads(service.ClassBonus, 100);
            for (int round = 0; round < oldRuns.Length; round++)
            {
                // 正反交替执行，缓解 JIT 与宿主负载漂移。每轮都查询同一份不变的内存盘面。
                if ((round & 1) == 0)
                {
                    oldRuns[round] = MeasureClassReads(service.ScanClassBonus, queries);
                    newRuns[round] = MeasureClassReads(service.ClassBonus, queries);
                }
                else
                {
                    newRuns[round] = MeasureClassReads(service.ClassBonus, queries);
                    oldRuns[round] = MeasureClassReads(service.ScanClassBonus, queries);
                }
            }
            Array.Sort(oldRuns);
            Array.Sort(newRuns);
            board.Reset();
            Check(service.ClassBonus(GameSide.Player) == 0 && service.ClassBonus(GameSide.Enemy) == 0, "清盘同时撤销双方计数");
            return new Dictionary<string, object>
            {
                ["success"] = true, ["passed"] = passed, ["queries"] = queries,
                ["boardPieces"] = 48, ["scanMs"] = oldRuns[2], ["cachedMs"] = newRuns[2]
            };
        }

        /// <summary>诊断专用的旧版逐棋扫描。计数方式保持旧实现，门槛运算与生产共用。</summary>
        private float ScanClassBonus(GameSide side)
        {
            Span<int> counts = stackalloc int[ClassCount];
            counts.Clear();
            foreach (Piece piece in _board.Pieces)
            {
                if (piece.Side == side)
                {
                    counts[(int)piece.Def.Class]++;
                }
            }
            return ResolveClassBonus(counts);
        }

        /// <summary>同一入口交替访问双方，保留查询结果，返回本轮局部耗时毫秒。</summary>
        private static double MeasureClassReads(Func<GameSide, float> read, int count)
        {
            float sum = 0;
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
            {
                sum += read((GameSide)(i & 1));
            }
            double elapsed = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            GC.KeepAlive(sum);
            return elapsed;
        }

        /// <summary>固定造局比较文案/积分、生死失效与数量阈值；失败由调用方立即抛出原因。</summary>
        public static void VerifyPresentationCaches(Action<bool, string> check)
        {
            var service = new BattleService(false, 731);
            // 默认路径真实跨过0→1→0→1边界，防止低人数分支沿用上次大盘面的旧结果。
            service.ScoreCacheThresholdOverride = -1;
            service.Chapter = 1;
            service.Round = 1;
            check(service.ScoreMultiplier == 1f && service.ScorePopulationScans == 1, "0棋走直接路径");
            var boundary = new Piece(999, PieceCatalog.Get(PieceKind.Archer, StarTier.One), GameSide.Player);
            service._board.Place(boundary, new BoardPos(0, 0));
            service._playerPieces.Add(boundary);
            float boundaryValue = service.ScoreMultiplier;
            long boundaryScans = service.ScorePopulationScans;
            check(service.ScoreMultiplier == boundaryValue && service.ScorePopulationScans == boundaryScans, "达到实测阈值1棋切换缓存");
            service._board.Remove(boundary);
            service._playerPieces.Remove(boundary);
            check(service.ScoreMultiplier == 1f && service.ScorePopulationScans == boundaryScans + 1, "降到0棋立即切回直接路径");
            service._board.Place(boundary, new BoardPos(0, 0));
            service._playerPieces.Add(boundary);
            check(service.ScoreMultiplier == boundaryValue && service.ScorePopulationScans == boundaryScans + 2, "再次跨入阈值必须重算不能沿用旧收据");
            service._board.Remove(boundary);
            service._playerPieces.Remove(boundary);
            service.ScoreCacheThresholdOverride = 0;
            service.Chapter = 1;
            service.Round = 1;
            Piece first = new Piece(1, PieceCatalog.Get(PieceKind.Archer, StarTier.One), GameSide.Player);
            Piece second = new Piece(2, PieceCatalog.Get(PieceKind.Shield, StarTier.One), GameSide.Player);
            Piece target = new Piece(3, PieceCatalog.Get(PieceKind.Crossbow, StarTier.One), GameSide.Enemy);
            service._board.Place(first, new BoardPos(0, 0));
            service._playerPieces.Add(first);
            service._board.Place(target, new BoardPos(8, 8));
            service._enemyPieces.Add(target);
            check(service.ScoreMultiplier == 1f, "初始计分倍率");
            long scans = service.ScorePopulationScans;
            for (int i = 0; i < 100; i++)
            {
                check(service.ScoreMultiplier == 1f, "稳定计分缓存命中");
            }
            check(service.ScorePopulationScans == scans, "100次计分不扫描玩家名单");
            service._board.Place(second, new BoardPos(1, 0));
            service._playerPieces.Add(second);
            float two = Math.Min(Balance.ScoreMultiplierCap, 1f + Balance.ScorePieceGrowth);
            check(service.ScoreMultiplier == two, "新增棋子失效人数与倍率");
            second.TakeDamage(int.MaxValue);
            check(service.ScoreMultiplier == 1f, "致死尚未Remove也失效人数");
            second.IsEyeGarrison = true;
            check(second.TryReviveInEye() && service.ScoreMultiplier == two, "复活立刻重算人数");
            service._board.Remove(second);
            service._playerPieces.Remove(second);
            check(service.ScoreMultiplier == 1f, "移除同步倍率");
            service.Chapter = 2;
            service.Round = 3;
            float progress = Math.Min(Balance.ScoreMultiplierCap, 1f + ((Balance.RoundsPerChapter + 2) * Balance.ScoreRoundGrowth));
            check(service.ScoreMultiplier == progress, "章回变化不复用旧倍率");
            target.GoState = GroupState.Locked;
            string expected = first.Def.DisplayName + " → " + target.Def.DisplayName + " -7（锁死×"
                + Balance.LockedDamageMultiplier.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "）";
            string actual = service.FormatAttackLog(first, target, 7);
            check(actual == expected, "StringBuilder文案与原版逐字一致");
            check(ReferenceEquals(actual, service.FormatAttackLog(first, target, 7)), "重复战报返回同字符串实例");
            for (int i = 0; i < 300; i++)
            {
                service.FormatAttackLog(first, target, i);
            }
            check(service._attackLogCache.Count <= 256, "文案缓存有界不无限保留伤害");
            target.IgnoreEncirclement = true;
            check(service.FormatAttackLog(first, target, 7) == first.Def.DisplayName + " → " + target.Def.DisplayName + " -7", "免疫后文案键失效");
            service.StopEnemyAI();
            BenchmarkPresentationCaches(service, first, target);
        }
        /// <summary>相同输入对照原字符串/人数扫描与新缓存，五轮取中位，仅.NET局部CPU非整场帧率。</summary>
        private static void BenchmarkPresentationCaches(BattleService service, Piece attacker, Piece target)
        {
            // 此历史对照把原公式内嵌在循环，新公式走属性，JIT内联条件不同；不能用它确定数量阈值。
            // 阈值由MeasureScoreCacheThreshold经同一属性强制两条路径、AB/BA多轮单独测定。
            for (int i = 1; i < 36; i++)
            {
                var piece = new Piece(10 + i, PieceCatalog.Get(PieceKind.Crossbow, StarTier.One), GameSide.Player);
                service._board.Place(piece, new BoardPos(i % 9, i / 9));
                service._playerPieces.Add(piece);
            }
            float warmed = service.ScoreMultiplier;
            var oldLog = new double[5];
            var newLog = new double[5];
            var oldScore = new double[5];
            var newScore = new double[5];
            string content = null;
            float score = 0;
            service.FormatAttackLog(attacker, target, 7);
            var watch = new System.Diagnostics.Stopwatch();
            for (int round = 0; round < 5; round++)
            {
                watch.Restart();
                for (int i = 0; i < 100000; i++)
                {
                    content = attacker.Def.DisplayName + " → " + target.Def.DisplayName + " -" + (i % 8);
                }
                watch.Stop();
                oldLog[round] = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                for (int i = 0; i < 100000; i++)
                {
                    content = service.FormatAttackLog(attacker, target, i % 8);
                }
                watch.Stop();
                newLog[round] = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                for (int i = 0; i < 100000; i++)
                {
                    int alive = 0;
                    foreach (Piece piece in service._playerPieces)
                    {
                        if (piece.IsAlive)
                        {
                            alive++;
                        }
                    }
                    int progress = Math.Max(0, (service.Chapter - 1) * Balance.RoundsPerChapter + service.Round - 1);
                    score = Math.Min(Balance.ScoreMultiplierCap, (1f + progress * Balance.ScoreRoundGrowth) * (1f + Math.Max(0, alive - 1) * Balance.ScorePieceGrowth));
                }
                watch.Stop();
                oldScore[round] = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                for (int i = 0; i < 100000; i++)
                {
                    score = service.ScoreMultiplier;
                }
                watch.Stop();
                newScore[round] = watch.Elapsed.TotalMilliseconds;
            }
            Array.Sort(oldLog);
            Array.Sort(newLog);
            Array.Sort(oldScore);
            Array.Sort(newScore);
            GC.KeepAlive(content);
            GC.KeepAlive(score);
            Console.WriteLine("100000次战报原拼接/缓存ms=" + oldLog[2].ToString("F3") + "/" + newLog[2].ToString("F3"));
            Console.WriteLine("100000次计分原扫描/缓存ms=" + oldScore[2].ToString("F3") + "/" + newScore[2].ToString("F3") + "；人数=" + service._playerPieces.Count);
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100000; i++)
            {
                content = attacker.Def.DisplayName + " → " + target.Def.DisplayName + " -" + (i % 8);
            }
            long oldBytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100000; i++)
            {
                content = service.FormatAttackLog(attacker, target, i % 8);
            }
            long newBytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            GC.KeepAlive(content);
            GC.KeepAlive(warmed);
            Console.WriteLine("100000次战报分配Bytes原/缓存=" + oldBytes + "/" + newBytes);
        }
    }
}
#endif
