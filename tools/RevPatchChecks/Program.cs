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
                Expect(GameRulesPatch.ExperienceNeeded(30, 100, 5, 2) == GameRules.ExperienceNeeded(30, 100, 5, 2),
                    "与内置代码同源的规则应返回相同结果");
                RevPatch.Activate(changed);
                Expect(GameRulesPatch.PanelBorder(8) == 5f, "边距系数没有生效");
                Expect(GameRulesPatch.ExperienceNeeded(30, 100, 5, 2) == 400, "新经验分支没有生效");
                Expect(GameRulesPatch.ExperienceNeeded(3, 100, 5, 2) == 133, "低等级旧分支被错误修改");
                Expect(GameRulesPatch.UpgradeChoice(1, 2, 13, 4, 2, 100f, 150f) == 2, "未能选择第三项");
                Expect(GameRulesPatch.UpgradeChoice(1, 2, 13, 4, 2, 50f, 150f) == 0, "不满足条件时选错");
                Expect(GameRulesPatch.SupportIndex(0, 3, 1, 3) == GameRules.SupportIndex(0, 3, 1, 3),
                    "运行时拒绝后未退回原生规则");
                Expect(GameRulesPatch.IntroScale(true) == GameRules.IntroScale(true), "未变动方法继承了不应保留的代码");
                Console.WriteLine(RevPatch.Details("UI.PanelBorder"));
                Console.WriteLine(RevPatch.Details("Endless.ExperienceNeeded"));
                Console.WriteLine(RevPatch.Details("Campaign.SupportIndex"));
            }
            finally
            {
                RevPatch.Reset();
            }
            Expect(GameRulesPatch.PanelBorder(8) == GameRules.PanelBorder(8), "撤销后仍在使用补丁");
            Console.WriteLine($"校验 {count} 条注册规则、4 条变化稿和内置回退。");
        }
    }
}
