using RevGame.Patches;
using Revolution;
using System.Text.Json;

namespace RevGame.RevPatchChecks
{
    /// <summary>CI 在同一进程保留一份真实宿主，替换调用桥的目标再恢复，校验从同一入口观察到的结果。</summary>
    internal static class Program
    {
        /// <summary>任一条件不满足即让工作流拒绝签发版本。</summary>
        private static void Expect(bool ok, string detail)
        {
            if (!ok)
            {
                throw new InvalidDataException(detail);
            }
        }

        /// <summary>从指定索引读取实际对应的对象，不能捡到临时目录另一轮残留文件。</summary>
        private static IEnumerable<byte[]> Read(string folder)
        {
            using var index = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "index.json")));
            foreach (var item in index.RootElement.GetProperty("files").EnumerateArray())
            {
                string name = item.GetProperty("sha256").GetString();
                yield return File.ReadAllBytes(Path.Combine(folder, name + ".rvp"));
            }
        }

        /// <summary>同一宿主先核对整本清单，再用四个替代方法测试体积、调用、失败回退和版本撤销。</summary>
        private static void Main(string[] args)
        {
            RevPatchCatalog.RegisterAll();
            // 单独选择性能模式时只准备真实规则和变化稿，避免将任何业务断言计入微基准。
            if (args.Length == 3 && args[2] == "--bench")
            {
                Performance.Compare(RevPatch.Prepare(Read(args[0])), RevPatch.Prepare(Read(args[1])));
                return;
            }
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(args[0], "index.json")));
            Expect(manifest.RootElement.GetProperty("contract").GetString() == RevPatch.Contract, "宿主签名不匹配");
            int count = manifest.RootElement.GetProperty("files").GetArrayLength();
            var original = RevPatch.Prepare(Read(args[0]));
            Expect(original.Count == count, "有业务方法没有进入运行时表");
            var changed = RevPatch.Prepare(Read(args[1]));
            Expect(changed.Count == 4, "增量集合存在漏项或额外文件");
            try
            {
                RevPatch.Activate(original);
                Expect(GameRulesPatch.OpeningOrder(0) == GameRules.OpeningOrder(0),
                    "与内置代码同源的规则应返回相同结果");
                RevPatch.Activate(changed);
                Expect(GameRulesPatch.OpeningOrder(0) == 2, "起手牌顺序没有生效");
                Expect(GameRulesPatch.Outnumbered(1, 2, 4), "章末新增的劣势分支没有生效");
                Expect(!GameRulesPatch.Outnumbered(3, 2, 4), "正常局势判定被错误修改");
                Expect(!GameRulesPatch.OfferEyeStone(1, 3, true), "眼位石已满足排除条件");
                Expect(GameRulesPatch.OfferEyeStone(3, 3, true), "第三章应允许已解锁的候选");
                Expect(GameRulesPatch.Recommend(0, 3, true, false, false) == GameRules.Recommend(0, 3, true, false, false),
                    "执行出错后未退回原生判断");
                Expect(GameRulesPatch.ChapterIntro(1, 1, true) == GameRules.ChapterIntro(1, 1, true),
                    "本次没有变更的逻辑应回到安装版");
                Console.WriteLine(RevPatch.Details("Endless.OpeningOrder"));
                Console.WriteLine(RevPatch.Details("Campaign.Outnumbered"));
                Console.WriteLine(RevPatch.Details("Menu.Recommend"));
            }
            finally
            {
                RevPatch.Reset();
            }
            Expect(GameRulesPatch.OpeningOrder(1) == GameRules.OpeningOrder(1), "撤销后仍在使用补丁");
            Console.WriteLine($"校验 {count} 条注册规则、4 条变化稿和内置回退。");
        }
    }
}
