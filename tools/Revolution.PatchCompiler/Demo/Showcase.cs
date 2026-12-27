// ============================================================
// Showcase.cs —— 在同一个 .NET 进程里切换一条规则和撤销，示范增量安装的边界。
// 位置：Revolution.PatchCompiler/Demo
// 演示只使用随工具交付的本地输入，不提供绕过游戏签名校验的网络加载入口。
// ============================================================
using RevPatchExample;

namespace Revolution.PatchCompiler
{
    /// <summary>让读者看到内置规则、增量候选、已激活规则和恢复原始实现四个状态。</summary>
    internal static class Showcase
    {
        /// <summary>从工具附带的静态源码或修改稿构建，保证演示、CI 和实际发布都经过同一套编译器。</summary>
        internal static RuleBuild Build(bool updated)
        {
            string file = Path.Combine(updated ? "Changed" : "Rules", "ExampleRules.cs");
            string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Demo", file));
            // 两版原生 C# 要并存于同一个基准进程，修改稿仅为此用了独立命名空间。发布输入还原其原名。
            source = source.Replace("namespace RevPatchRevision", "namespace RevPatchExample", StringComparison.Ordinal);
            return new RuleBuild(new[] { (file, source) });
        }

        /// <summary>只传本轮相对于安装包发生变化的方法，完成展示后即便出现错误也要恢复内置调用。</summary>
        internal static void Run()
        {
            RevPatchCatalog.RegisterAll();
            var original = Build(false);
            var next = Build(true);
            var delta = next.Programs.Where(item => !original.Programs[item.Key].AsSpan().SequenceEqual(item.Value)).Select(item => item.Value).ToArray();
            Console.WriteLine($"规则 {next.Programs.Count} 个，更新 {delta.Length} 个，补丁 {delta.Sum(data => data.Length)} 字节。");
            Console.WriteLine($"内置值 {ExampleRulesPatch.ExperienceNeeded(20, 100, 10, 2)}");
            try
            {
                var candidate = RevPatch.Prepare(delta);
                Console.WriteLine($"候选就绪，当前值 {ExampleRulesPatch.ExperienceNeeded(20, 100, 10, 2)}");
                RevPatch.Activate(candidate);
                Console.WriteLine($"激活后 {ExampleRulesPatch.ExperienceNeeded(20, 100, 10, 2)}");
                Console.WriteLine(RevPatch.Details("Demo.ExperienceNeeded"));
                Console.WriteLine($"边距更新 {ExampleRules.PanelBorder(100f)} -> {ExampleRulesPatch.PanelBorder(100f)}");
                Console.WriteLine(RevPatch.Details("Demo.PanelBorder"));
            }
            finally
            {
                RevPatch.Reset();
            }
            Console.WriteLine($"撤销后 {ExampleRulesPatch.ExperienceNeeded(20, 100, 10, 2)}");
        }
    }
}
