using System;

namespace RevGame.Pvp
{
    /// <summary>只属于一轮本地教学的练习盘和进度。离场即释放，所有落子、计分和扩张均由 GoCore 判定。</summary>
    public sealed class PvpTutorial
    {
        /// <summary>区分点击落子、观察棋面、尝试禁着和使用计分按钮，确保读对白不能完成实操。</summary>
        private enum Exercise
        {
            /// <summary>只展示说明，由面板留足阅读时间后推进。</summary>
            Read,
            /// <summary>必须提交一个符合题意的合法落点。</summary>
            Play,
            /// <summary>必须指出相应现象，点击不吃掉一手棋。</summary>
            Inspect,
            /// <summary>必须亲手尝试禁着并收到真实规则拒绝。</summary>
            Reject,
            /// <summary>必须按停一手按钮进入计分。</summary>
            Pass,
            /// <summary>必须点中死子并改变计分草稿。</summary>
            MarkDead,
            /// <summary>必须主动确认数子，随后演示双方同意的结果。</summary>
            Confirm,
            /// <summary>先选示例黑棋，再点可同时吞噬和融合的右上区域。</summary>
            Expand,
            /// <summary>接过白方的扩张手，亲自跳过并回到普通落子。</summary>
            SkipExpansion
        }

        /// <summary>一课对应一个 Excel 事件和一种玩家动作，交叉点缺省为无。</summary>
        private readonly struct Lesson
        {
            /// <summary>供既有鸦鸦气泡从 Excel 查找教学对白的稳定事件名。</summary>
            public readonly string Cue;
            /// <summary>当前课程明确要求玩家执行的动作。</summary>
            public readonly Exercise Action;
            /// <summary>需要点击的交叉点。-1 表示课程不要求点击棋盘。</summary>
            public readonly int Point;

            /// <summary>将从零开始的棋盘坐标换成线性索引。说明页和按钮课使用缺省坐标。</summary>
            public Lesson(string cue, Exercise action, int x = -1, int y = -1)
            {
                Cue = cue;
                Action = action;
                Point = x < 0 ? -1 : y * GoCore.BoardSize + x;
            }
        }

        /// <summary>扩张课样例黑棋的格号，坐标为第 3 列和第 3 行（从零开始）。</summary>
        private const int ExpansionLessonAnchor = 3 * GoCore.BoardSize + 3;
        /// <summary>锚点位于 2×2 左下角，练习指向右上，能同时演示吞噬与融合。</summary>
        private const int ExpansionLessonCorner = 0;

        /// <summary>先走完普通围棋与数子，再演示本游戏的扩张规则和对战入口。</summary>
        private static readonly Lesson[] Lessons =
        {
            new Lesson("TutorialPlace", Exercise.Play, 4, 4),
            new Lesson("TutorialLiberty", Exercise.Inspect, 4, 5),
            new Lesson("TutorialConnect", Exercise.Play, 4, 4),
            new Lesson("TutorialEscape", Exercise.Play, 3, 4),
            new Lesson("TutorialCapture", Exercise.Play, 3, 4),
            new Lesson("TutorialSuicide", Exercise.Reject, 4, 4),
            new Lesson("TutorialKo", Exercise.Reject, 2, 1),
            new Lesson("TutorialKoAway", Exercise.Play, 5, 4),
            new Lesson("TutorialEyes", Exercise.Inspect, 0, 0),
            new Lesson("TutorialTerritory", Exercise.Inspect, 8, 8),
            new Lesson("TutorialPass", Exercise.Pass),
            new Lesson("TutorialDead", Exercise.MarkDead, 0, 0),
            new Lesson("TutorialScore", Exercise.Confirm),
            new Lesson("TutorialExpansion", Exercise.Expand, ExpansionLessonAnchor % GoCore.BoardSize, ExpansionLessonAnchor / GoCore.BoardSize),
            new Lesson("TutorialExpansionSkip", Exercise.SkipExpansion),
            new Lesson("TutorialModes", Exercise.Read),
            new Lesson("TutorialFinish", Exercise.Read)
        };

        /// <summary>沿用游戏当前配置的白方贴目，单位半目。</summary>
        private readonly int _komiHalfPoints;
        /// <summary>从零开始的课程下标，结课后仍停在最后一课。</summary>
        private int _index;
        /// <summary>当前实操是否已作答。切课和重试会清空。</summary>
        private bool _answered;
        /// <summary>当前课程的只读定义。</summary>
        private Lesson Current => Lessons[_index];

        /// <summary>给实景棋盘和数子面板读取。教学动作在独立草稿上判定，成功后才交付新实例。</summary>
        public GoCore Core { get; private set; }
        /// <summary>当前课程的 Excel 台词键，答题后保持到反馈展示结束。</summary>
        public string Cue => Current.Cue;
        /// <summary>界面显示的当前课程编号，从 1 开始。</summary>
        public int StepNumber => _index + 1;
        /// <summary>课程总数，用于显示当前进度。</summary>
        public int StepCount => Lessons.Length;
        /// <summary>未答时的练习高亮交叉点。按钮课程、说明页和已答课程返回 -1。</summary>
        public int HintPoint => _answered || Completed || ExpansionAnchor >= 0 ? -1 : Current.Point;
        /// <summary>当前已选中的扩张示例黑棋格号。未选中时为 -1。</summary>
        public int ExpansionAnchor { get; private set; } = -1;
        /// <summary>示例黑棋的合法方向，供棋盘显示和二次点选共用。</summary>
        public int ExpansionCornerMask { get; private set; }
        /// <summary>本节合法的固定推荐。选棋前即显示，提交或换课时清空。</summary>
        internal GoExpansion? ExpansionAdvice { get; private set; }
        /// <summary>本节实际提交的扩张回执，供服务播一次融合动画，换课或重练清空。</summary>
        internal GoExpansion? LastExpansion { get; private set; }
        /// <summary>扩张和跳过两节展示真实的棋谱手号及当前棋手。</summary>
        public bool IsExpansionLesson => Current.Action == Exercise.Expand || Current.Action == Exercise.SkipExpansion;
        /// <summary>气和连接两课主动展示这块棋的气口。其它课使用正常提示，返回 -1。</summary>
        public int FocusPoint => Cue switch
        {
            "TutorialLiberty" => 4 * GoCore.BoardSize + 4,
            "TutorialConnect" => 4 * GoCore.BoardSize + 3,
            _ => -1
        };
        /// <summary>最近实际落子的索引，供棋盘复用末手标记。未落子时为 -1。</summary>
        public int LastPoint { get; private set; } = -1;
        /// <summary>玩家最近动作的提示或规则回执，进入新课程和重试时清空。</summary>
        public string Feedback { get; private set; } = string.Empty;
        /// <summary>这是只读说明课，面板需要按台词配置留出完整阅读时间。</summary>
        public bool IsReadingLesson => Current.Action == Exercise.Read;
        /// <summary>实操已作答或本课是说明页时，允许面板推进。</summary>
        public bool CanContinue => !Completed && (_answered || IsReadingLesson);
        /// <summary>当前要求玩家停手或放弃扩张时才启用共用的教学按钮。</summary>
        public bool CanPass => !Completed && !_answered && (Current.Action == Exercise.Pass || Current.Action == Exercise.SkipExpansion);
        /// <summary>跳过扩张课中，按钮标题和指令采用「跳过扩张」。</summary>
        public bool CanSkipExpansion => CanPass && Current.Action == Exercise.SkipExpansion;
        /// <summary>当前要求玩家确认计分时才启用按钮。</summary>
        public bool CanConfirmScore => !Completed && !_answered && Current.Action == Exercise.Confirm;
        /// <summary>最后一课已推进完毕。调用方据此结束会话并记录完成。</summary>
        public bool Completed { get; private set; }

        /// <summary>为新教学会话建立第一课的空盘。</summary>
        public PvpTutorial(int komiHalfPoints)
        {
            _komiHalfPoints = komiHalfPoints;
            LoadLesson();
        }

        /// <summary>处理实际棋盘点击。扩张按格内偏移区分共享色块，选中锚点仍需提交动作才算答对。</summary>
        public bool Click(int x, int y, float offsetX = 0, float offsetY = 0)
        {
            if (Completed || _answered)
            {
                return false;
            }
            if (CanSkipExpansion)
            {
                return Reject("这一步请点「跳过扩张」。");
            }
            if (Current.Point < 0)
            {
                return Reject(CanPass ? "这一步请点“停一手”。" : CanConfirmScore ? "这一步请确认数子。" : "读一读鸦鸦的说明。");
            }
            if (x < 0 || x >= GoCore.BoardSize || y < 0 || y >= GoCore.BoardSize)
            {
                return Reject("请选择棋盘内的交叉点。");
            }
            int point = y * GoCore.BoardSize + x;
            if (Current.Action == Exercise.Expand)
            {
                return ClickExpansion(point, offsetX, offsetY);
            }
            if (point != Current.Point)
            {
                return Reject("先点棋盘上亮起的交叉点。");
            }
            if (Current.Action == Exercise.Inspect)
            {
                return Accept("找到了。看看这处交叉点。");
            }

            // 棋盘分析以 GoCore 实例缓存。提交成功后换一份规则盘，气、眼和圈地提示同一帧更新。
            GoCore board = Core.Clone();
            if (Current.Action == Exercise.MarkDead)
            {
                if (!board.TryMarkDead(GoSide.Black, x, y, out GoPlayResult mark))
                {
                    return Reject(mark.Error);
                }
                Core = board;
                return Accept("这块棋已标作死子，计分草稿更新。");
            }
            bool legal = board.TryPlay(x, y, out GoPlayResult move);
            if (Current.Action == Exercise.Reject)
            {
                return legal ? Reject("这个落点没有触发本课的禁着。") : Accept(move.Error);
            }
            if (!legal)
            {
                return Reject(move.Error);
            }
            LastPoint = Current.Point;
            if (_index == 0)
            {
                // 首课让玩家看一遍黑白轮流。白棋的示例手也必须由真实规则接受。
                PlayFixture(board, GoSide.White, 5, 4);
                LastPoint = 4 * GoCore.BoardSize + 5;
            }
            Core = board;
            return Accept(move.CapturedCount > 0 ? $"提走了 {move.CapturedCount} 颗棋子。" : "落子成功。");
        }

        /// <summary>提交本课的停手按钮。普通课演示两次停手，扩张课只让白方跳过当前手。</summary>
        public bool Pass()
        {
            if (!CanPass)
            {
                return false;
            }
            GoCore board = Core.Clone();
            if (CanSkipExpansion)
            {
                if (!board.TryApply(GoAction.SkipExpansion, board.Turn, -1, -1, out GoPlayResult result))
                {
                    return Reject(result.Error);
                }
                Core = board;
                return Accept("白棋跳过扩张，第15手恢复落子。");
            }
            PassBoth(board);
            Core = board;
            return Accept("双方连续停一手，进入数子。");
        }

        /// <summary>记录玩家的确认，并演示另一方同意死子草稿，交付真实终局分数。</summary>
        public bool ConfirmScore()
        {
            if (!CanConfirmScore)
            {
                return false;
            }
            GoCore board = Core.Clone();
            ConfirmBoth(board);
            Core = board;
            return Accept("双方确认完毕。棋盘上显示的是最终结果。");
        }

        /// <summary>已完成指定动作才能继续。计分系列保留刚才提交的盘面，结课返回真实完成标志。</summary>
        public bool Continue()
        {
            if (!CanContinue)
            {
                return false;
            }
            if (_index == Lessons.Length - 1)
            {
                Completed = true;
                return true;
            }
            _index++;
            switch (Cue)
            {
                case "TutorialKoAway":
                case "TutorialPass":
                case "TutorialDead":
                case "TutorialScore":
                case "TutorialExpansionSkip":
                case "TutorialFinish":
                    ResetAnswer();
                    return true;
                default:
                    LoadLesson();
                    return true;
            }
        }

        /// <summary>重建当前课程的规则盘和前置步骤，保留课程编号。已结束的会话拒绝重试。</summary>
        public bool Retry()
        {
            if (Completed)
            {
                return false;
            }
            LoadLesson();
            return true;
        }

        /// <summary>保留玩家能理解的结果，面板展示反馈后可推进。</summary>
        private bool Accept(string message)
        {
            _answered = true;
            Feedback = message;
            return true;
        }

        /// <summary>解释怎么重试，当前课程与已提交棋面保持原状态。</summary>
        private bool Reject(string message)
        {
            Feedback = message;
            return false;
        }

        /// <summary>清空作答、扩张选择、金色推荐和上一次回执，调用方决定是否重建棋面。</summary>
        private void ResetAnswer()
        {
            _answered = false;
            Feedback = string.Empty;
            ExpansionAnchor = -1;
            ExpansionCornerMask = 0;
            ExpansionAdvice = null;
            LastExpansion = null;
        }

        /// <summary>通过正式规则调用回放课程前置，含劫前历史、停手阶段和计分草稿。</summary>
        private void LoadLesson()
        {
            ResetAnswer();
            LastPoint = -1;
            if (IsExpansionLesson)
            {
                Core = CreateExpansionLessonBoard();
                if (Current.Action == Exercise.Expand)
                {
                    // 进入第 13 手就让示例棋子和目标区域亮起，重练时从新棋盘重新核对目标。
                    if (!Core.TryPreviewExpansion(Core.Turn, ExpansionLessonAnchor, ExpansionLessonCorner,
                        out GoExpansion advice, out string error))
                    {
                        throw new InvalidOperationException("扩张教学的推荐棋步无效：" + error);
                    }
                    ExpansionAdvice = advice;
                }
                return;
            }
            var board = new GoCore(_komiHalfPoints);
            switch (Cue)
            {
                case "TutorialLiberty":
                    PlayFixture(board, GoSide.Black, 4, 4);
                    PlayFixture(board, GoSide.White, 0, 0);
                    break;
                case "TutorialConnect":
                    PlaceGroup(board, GoSide.Black, (3, 4), (5, 4));
                    PlayFixture(board, GoSide.White, 0, 0);
                    break;
                case "TutorialEscape":
                    PlayFixture(board, GoSide.Black, 3, 3);
                    PlaceGroup(board, GoSide.White, (2, 3), (3, 2), (4, 3));
                    break;
                case "TutorialCapture":
                    PlaceGroup(board, GoSide.Black, (2, 3), (3, 2), (4, 3));
                    PlayFixture(board, GoSide.White, 3, 3);
                    break;
                case "TutorialSuicide":
                    PlaceGroup(board, GoSide.White, (3, 4), (5, 4), (4, 3), (4, 5));
                    break;
                case "TutorialKo":
                case "TutorialKoAway":
                    // 先放被提的白棋，再用黑棋在底线提掉它。直接写棋面会丢掉打劫所需的前一盘。
                    PlaceGroup(board, GoSide.Black, (1, 1), (3, 1), (2, 2));
                    PlaceGroup(board, GoSide.White, (2, 1), (1, 0), (3, 0));
                    PlayFixture(board, GoSide.Black, 2, 0);
                    LastPoint = 2;
                    break;
                case "TutorialEyes":
                    PlaceGroup(board, GoSide.Black, (1, 0), (0, 1), (1, 1), (2, 1), (3, 1), (3, 0));
                    PlayFixture(board, GoSide.White, 8, 8);
                    break;
                case "TutorialTerritory":
                case "TutorialPass":
                case "TutorialDead":
                case "TutorialScore":
                case "TutorialModes":
                case "TutorialFinish":
                    // 同一结尾棋谱展示两边围地、中立空点和左下角的白方死子。
                    PlaceGroup(board, GoSide.Black, (0, 1), (1, 1), (2, 0));
                    PlaceGroup(board, GoSide.White, (0, 0), (8, 7), (7, 8));
                    if (Current.Action == Exercise.MarkDead || Current.Action == Exercise.Confirm || Current.Action == Exercise.Read)
                    {
                        PassBoth(board);
                    }
                    if (Current.Action == Exercise.Confirm || Current.Action == Exercise.Read)
                    {
                        Require(board.TryMarkDead(GoSide.Black, 0, 0, out GoPlayResult mark), mark);
                    }
                    if (Current.Action == Exercise.Read)
                    {
                        ConfirmBoth(board);
                    }
                    break;
            }
            Core = board;
        }

        /// <summary>点流金黑棋展开合法方向，再接受能同时演示吞噬与融合的金色区域。</summary>
        private bool ClickExpansion(int point, float offsetX, float offsetY)
        {
            if (ExpansionAnchor < 0)
            {
                if (point != Current.Point)
                {
                    return Reject("先点流金的黑棋。");
                }
                ExpansionAnchor = point;
                ExpansionCornerMask = Core.GetExpansionCornerMask(Core.Turn, point);
                Feedback = "再点右上金色区域里的任意一格。";
                return false;
            }

            int corner = GoCore.PickExpansionCorner(ExpansionAnchor, ExpansionCornerMask, point, offsetX, offsetY);
            // 右上区域同时包含两颗白棋和一颗己方黑棋，其余方向保留作为辨认练习。
            if (corner != ExpansionLessonCorner)
            {
                return Reject("请选择右上的金色区域，看看哪两颗白棋会被吞掉。");
            }

            GoCore board = Core.Clone();
            if (!board.TryPreviewExpansion(board.Turn, ExpansionAnchor, corner, out GoExpansion shape, out string error))
            {
                return Reject(error);
            }
            if (!board.TryApply(GoAction.Expand, board.Turn, ExpansionAnchor, corner, out GoPlayResult move))
            {
                return Reject(move.Error);
            }
            Core = board;
            LastExpansion = shape;
            ExpansionAdvice = null;
            ExpansionAnchor = -1;
            ExpansionCornerMask = 0;
            return Accept($"吞掉了 {move.CapturedCount} 颗白棋，己棋合成一枚占四格的圆棋。");
        }

        /// <summary>重放前十二手切到正式扩张阶段。重练白方时额外回放示例黑方的第十三手。</summary>
        private GoCore CreateExpansionLessonBoard()
        {
            GoCore board = GoCore.CreateMatch(_komiHalfPoints);
            foreach (int point in new[] { ExpansionLessonAnchor, 31, 40, 39, 11, 60, 12, 61, 20, 69, 21, 70 })
            {
                Require(board.TryPlay(point % GoCore.BoardSize, point / GoCore.BoardSize, out GoPlayResult move), move);
            }
            if (Current.Action == Exercise.SkipExpansion)
            {
                Require(board.TryApply(GoAction.Expand, GoSide.Black, ExpansionLessonAnchor, ExpansionLessonCorner, out GoPlayResult move), move);
            }
            return board;
        }

        /// <summary>为一块练习形状依次落指定一方的棋子，轮次由正式停一手换边。</summary>
        private static void PlaceGroup(GoCore board, GoSide side, params (int X, int Y)[] points)
        {
            foreach ((int x, int y) in points)
            {
                PlayFixture(board, side, x, y);
            }
        }

        /// <summary>合法回放一手示例棋。若轮次不同，先让对方停一手，保留真实规则历史。</summary>
        private static void PlayFixture(GoCore board, GoSide side, int x, int y)
        {
            if (board.Turn != side)
            {
                Require(board.TryPass(board.Turn, out GoPlayResult pass), pass);
            }
            Require(board.TryPlay(side, x, y, out GoPlayResult move), move);
        }

        /// <summary>通过现行的连续停一手规则从落子阶段切到共同数子。</summary>
        private static void PassBoth(GoCore board)
        {
            Require(board.TryPass(board.Turn, out GoPlayResult first), first);
            Require(board.TryPass(board.Turn, out GoPlayResult second), second);
        }

        /// <summary>保持双方确认分别提交，使用 GoCore 最终计算双方面积和贴目。</summary>
        private static void ConfirmBoth(GoCore board)
        {
            Require(board.TryConfirmScore(GoSide.Black, out GoPlayResult black), black);
            Require(board.TryConfirmScore(GoSide.White, out GoPlayResult white), white);
        }

        /// <summary>固定教学棋谱不合法属于配置错误，立即暴露具体拒绝原因。</summary>
        private static void Require(bool success, GoPlayResult result)
        {
            if (!success)
            {
                throw new InvalidOperationException("围棋教学棋谱无效：" + result.Error);
            }
        }
    }
}
