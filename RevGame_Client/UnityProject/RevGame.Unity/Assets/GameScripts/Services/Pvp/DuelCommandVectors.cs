using System;

namespace RevGame.Pvp
{
    /// <summary>同一份白名单向量供 CI 和开发 GM 验证本机识别，从不操作实际房间或设备。</summary>
    internal static class DuelCommandVectors
    {
        /// <summary>一条独立的确定性向量，描述世界方向、相对时间、确认朝向与预期请求槽。</summary>
        private readonly struct Case
        {
            // 交接文档的稳定用例编号。
            internal readonly string Id;
            // 初始确认朝向，1 右，-1 左。
            internal readonly int Facing;
            // 空格分隔事件。前缀为毫秒，最后一字符为方向、物理键、F 换边或 R 清空。
            internal readonly string Events;
            // 按攻击出现次序给出的请求槽数字。
            internal readonly string Expected;
            // 经典只接受简化短指令，技巧额外检查完整方向串。
            internal readonly bool Technique;

            /// <summary>固定输入事件与相应的请求槽，运行时不读取外部资料。</summary>
            internal Case(string id, int facing, string events, string expected, bool technique = true)
            {
                Id = id;
                Facing = facing;
                Events = events;
                Expected = expected;
                Technique = technique;
            }
        }

        // 按技术交接中的 A01 至 A26 保留原始毫秒、方向和期望。
        private static readonly Case[] Cases =
        {
            new Case("A01", 1, "02 603 1206 155J", "2"),
            new Case("A02", -1, "02 601 1204 155J", "2"),
            new Case("A03", 1, "02 401 804 110J", "4"),
            new Case("A04", -1, "02 403 806 110J", "4"),
            new Case("A05", 1, "02 403 1006 1732 2153 2706 300J", "3"),
            new Case("A06", 1, "02 453 906 1253 1602 2053 2506 275J", "3"),
            new Case("A07", 1, "02 1003 2006 300J", "2"),
            new Case("A08", 1, "02 1013 2016 301J", "1"),
            new Case("A09", 1, "02 1313 1616 190J", "1"),
            new Case("A10", 1, "02 503 756 176J", "1"),
            new Case("A11", 1, "02 413 706 805 125J", "2"),
            new Case("A12", 1, "02 413 706 805 126J", "1"),
            new Case("A13", 1, "02 305 606 80J", "1"),
            new Case("A14", 1, "02 303 606 90J 1006 138J", "21"),
            new Case("A15", 1, "02 303 35F 604 90J", "1"),
            new Case("A16", 1, "02 303 50R 806 90J", "1"),
            new Case("A17", 1, "02 123 286 28J", "2"),
            new Case("A18", 1, "02 123 28J 286", "1"),
            new Case("A19", 1, "02 123 286 33L 49J", "41"),
            new Case("A20", 1, "02 503 708 906 101J", "1"),
            new Case("A21", 1, "02 903 1606 2802 3503 4206 520J", "3"),
            new Case("A22", 1, "02 903 1606 2802 3503 4216 521J", "2"),
            new Case("A23", 1, "02 305 753 956 118J", "2"),
            new Case("A24", 1, "02 305 763 956 118J", "1"),
            new Case("A25", 1, "0J 70J 140J 180K 205L 222I", "111243"),
            new Case("A26", 1, "02 1303 2006 240J", "2"),
            new Case("B01", 1, "0S 12 101J", "5", false),
            new Case("B02", 1, "02 1S 50J", "1"),
            new Case("B03", -1, "02 100K", "6", false),
            new Case("B04", 1, "06 602 1203 180K", "6"),
            new Case("B05", -1, "04 602 1201 180K", "6"),
            new Case("B06", 1, "06 602 1203 180K", "2", false),
            new Case("B07", 1, "0S 12 102J", "1"),
            new Case("B08", 1, "02 30F 50K", "2"),
            new Case("B09", 1, "02 30K 50K", "62"),
            new Case("B10", 1, "02 101K", "2")
        };

        /// <summary>只执行给定编号的固定向量。未知用例返回 false，已执行向量由调用者比较预期和结果。</summary>
        internal static bool TryRun(string id, out string expected, out string actual)
        {
            foreach (Case test in Cases)
            {
                if (test.Id == id)
                {
                    expected = test.Expected;
                    actual = Resolve(test);
                    return true;
                }
            }
            expected = actual = "";
            return false;
        }

        /// <summary>把文档中的小键盘世界方向转换成与真实摇杆相同的离散轴。</summary>
        internal static bool FeedWorld(DuelMotionRecognizer motion, DuelInputSource source, int world, int frame = 0)
        {
            int x = ((world - 1) % 3 - 1) * DuelMotionRecognizer.AxisScale;
            int y = ((world - 1) / 3 - 1) * DuelMotionRecognizer.AxisScale;
            return motion.FeedDirection(source, x, y, false, frame, out _, out _);
        }

        /// <summary>按输入表既定顺序同步时钟和朝向。事件同毫秒时由表中位置提供先后。</summary>
        private static string Resolve(Case test)
        {
            var motion = new DuelMotionRecognizer();
            int facing = test.Facing;
            long epoch = 1;
            int confirmedFrame = 0;
            int secondKickStarted = -1;
            string actual = "";
            foreach (string entry in test.Events.Split(' '))
            {
                char symbol = entry[entry.Length - 1];
                long ms = long.Parse(entry.Substring(0, entry.Length - 1), System.Globalization.CultureInfo.InvariantCulture);
                if (symbol == 'F')
                {
                    facing = -facing;
                }
                else if (symbol == 'R')
                {
                    epoch++;
                    motion.Reset(release: true);
                }
                else if (symbol == 'S')
                {
                    // 只改变采集上下文，之前已经按住的下方向保留它最初观察到的帧。
                    secondKickStarted = ++confirmedFrame;
                }
                motion.Synchronize(epoch, facing, ms);
                if (symbol >= '1' && symbol <= '9')
                {
                    FeedWorld(motion, DuelInputSource.Touch, symbol - '0', confirmedFrame);
                    continue;
                }
                DuelPhysicalButton button = symbol switch
                {
                    'J' => DuelPhysicalButton.Jab,
                    'K' => DuelPhysicalButton.Raven,
                    'L' => DuelPhysicalButton.Sweep,
                    'I' => DuelPhysicalButton.Feast,
                    _ => DuelPhysicalButton.None
                };
                if (button != DuelPhysicalButton.None && motion.ResolvePress(DuelInputSource.Keyboard, button, false,
                    motion.NextSequence(), confirmedFrame, out DuelResolvedPress press, test.Technique, secondKickStarted))
                {
                    actual += (char)('0' + (int)press.Slot);
                }
            }
            return actual;
        }
    }
}
