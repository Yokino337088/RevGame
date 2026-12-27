// ============================================================
// Program.cs —— 构建机和本地命令行共用的 RevPatch 入口。
// 位置：Revolution.PatchCompiler
// 输入错误会以非零状态中止发布，详细原因输出到标准错误。
// ============================================================
using System.Globalization;

namespace Revolution.PatchCompiler
{
    /// <summary>独立于 Unity 的命令行入口，只使用 .NET SDK 附带的 Roslyn。</summary>
    internal static class Program
    {
        /// <summary>固定生成环境，避免机器的数字格式或区域设置改变补丁内容。</summary>
        private static int Main(string[] args)
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            try
            {
                switch (args)
                {
                    case ["build", .. var options]:
                        Build(options);
                        break;
                    case ["demo"]:
                        Showcase.Run();
                        break;
                    case ["test"]:
                        RuleChecks.Run();
                        break;
                    case ["bench"]:
                        Benchmarks.Run();
                        break;
                    default:
                        Console.Error.WriteLine("RevPatch build --source <规则目录> --out <输出目录> [--bridge <调用桥.cs>] [--aot <宿主模板.cs>]");
                        Console.Error.WriteLine("RevPatch demo | bench | test");
                        return 2;
                }
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("RevPatch 构建中止，" + error.Message);
                return 1;
            }
        }

        /// <summary>命令参数必须成对出现，拒绝重复值和误拼写的目录选项。</summary>
        private static void Build(string[] options)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < options.Length; i += 2)
            {
                if (i + 1 == options.Length || options[i] is not ("--source" or "--out" or "--bridge" or "--aot")
                    || string.IsNullOrWhiteSpace(options[i + 1]) || !values.TryAdd(options[i], Path.GetFullPath(options[i + 1])))
                {
                    throw new ArgumentException("无效选项 " + options[i]);
                }
            }
            if (!values.TryGetValue("--source", out string source) || !values.TryGetValue("--out", out string output))
            {
                throw new ArgumentException("必须提供 --source 和 --out。");
            }
            values.TryGetValue("--bridge", out string bridge);
            values.TryGetValue("--aot", out string aot);
            if (aot != null && string.Equals(aot, bridge, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("调用桥和宿主模板必须输出到不同文件。");
            }
            foreach (string target in new[] { bridge, aot })
            {
                if (target != null && !Path.GetRelativePath(source, target).StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    && !Path.IsPathRooted(Path.GetRelativePath(source, target)))
                {
                    throw new ArgumentException("调用桥和宿主模板必须在规则源码目录之外。");
                }
            }
            var build = RuleBuild.FromDirectory(source);
            build.Write(output, bridge, aot);
            Console.WriteLine($"RevPatch 编译完成，规则数 {build.Programs.Count}，调用约定 {build.Input.Contract}，宿主 {build.Input.Host}");
        }
    }
}
