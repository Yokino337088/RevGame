// ============================================================
// RuleChecks.cs —— 由 CI 验证发布前翻译、激活、隔离和撤销，不启动 Unity 或下载第三方包。
// 位置：Revolution.PatchCompiler/Checks
// 负例必须在适当的阶段被拒绝。不能仅凭编译器没有崩溃，便推断设备能够安全执行。
// ============================================================
using System.Buffers.Binary;
using RevPatchExample;
using UpdatedRules = RevPatchRevision.ExampleRules;

namespace Revolution.PatchCompiler
{
    /// <summary>使用发布工具自身和正式生成桥的离线回归入口，不链接额外测试框架。</summary>
    internal static class RuleChecks
    {
        /// <summary>失败时令命令退出非零，流水线不得继续发布。</summary>
        private static void Check(bool success, string message)
        {
            if (!success)
            {
                throw new InvalidOperationException("RevPatch 回归失败 " + message);
            }
        }

        /// <summary>负例只接受可说明原因的格式拒绝，其他异常仍应让 CI 报错。</summary>
        private static void Reject(Action action, string name)
        {
            try
            {
                action();
            }
            catch (InvalidDataException error) when (!string.IsNullOrWhiteSpace(error.Message))
            {
                return;
            }
            throw new InvalidOperationException("应当在激活前拒绝 " + name);
        }

        /// <summary>构建两版同签名规则，核对模板、增量、激活中断、输入缓冲区复用和整体撤销。</summary>
        private static void Install()
        {
            var old = Showcase.Build(false);
            var newer = Showcase.Build(true);
            // 桌面 CLR 会帮空方法触发类型初始化，必须额外检查生成源码，防止 IL2CPP 再次退回空委托。
            int entry = old.Bridge.IndexOf("public static void RegisterAll()", StringComparison.Ordinal);
            int bind = old.Bridge.IndexOf("BindTemplates();", entry, StringComparison.Ordinal);
            foreach (var rule in old.Input.Rules.Values)
            {
                int slot = old.Bridge.IndexOf($"RevPatch.Register(\"{rule.Id}\", \"{rule.Signature}\")", entry, StringComparison.Ordinal);
                Check(slot > entry && slot < bind, "注册委托必须在绑定模板前显式登记 " + rule.Id);
            }
            Check(old.Input.Contract == newer.Input.Contract && old.Input.Contract == RevPatch.Contract, "设备和离线签名摘要不同");
            Check(old.Input.Host == newer.Input.Host && old.Bridge == newer.Bridge, "方法体变化误触发升级基础包");
            Check(old.Bridge == File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Demo", "ExampleRules.g.cs")).ReplaceLineEndings("\n"), "调用桥没有重新生成");
            Check(TemplateWriter.Generate(old) == File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Demo", "ExampleRulesAot.g.cs")).ReplaceLineEndings("\n"), "模板没有重新生成");
            var modified = newer.Programs.Where(pair => !pair.Value.AsSpan().SequenceEqual(old.Programs[pair.Key])).ToArray();
            Check(modified.Length == 3 && !modified.Any(pair => pair.Key == "Demo.IntroScale"), "差量没有正确跳过相同内容");
            var files = modified.Select(pair => (byte[])pair.Value.Clone()).ToArray();
            var candidate = RevPatch.Prepare(files);
            Check(candidate.Count == 3 && candidate.Signature("Demo.PanelBorder") == "float(float)", "候选内容或签名不符");
            Check(!candidate.Contains("Demo.IntroScale") && candidate.Signature("Demo.IntroScale") == null, "未替换规则错误进入候选");
            Check(ExampleRulesPatch.ExperienceNeeded(20, 100, 10, 2) == 1100, "准备候选影响了当前运行");
            RevPatch.Activate(candidate);
            foreach (var file in files)
            {
                Array.Fill(file, (byte)0);
            }
            Check(RevPatch.Details("Demo.Points").Contains("路径=AOT", StringComparison.Ordinal), "同结构常量变化未命中模板");
            Check(RevPatch.Details("Demo.ExperienceNeeded").Contains("路径=Interpreter", StringComparison.Ordinal), "更改分支后误用模板");
            for (int i = -5; i <= 1536; i++)
            {
                bool critical = (i & 1) != 0;
                int hits = i & 127;
                int level = i % 20;
                float scale = .25f * ((i & 7) + 1);
                Check(ExampleRulesPatch.ExperienceNeeded(level, i, 10, 2) == UpdatedRules.ExperienceNeeded(level, i, 10, 2), "新增分支结果不同");
                Check(ExampleRulesPatch.Points(hits, level, critical, scale) == UpdatedRules.Points(hits, level, critical, scale), "AOT 新积分不符");
                Check(ExampleRulesPatch.PanelBorder(i) == UpdatedRules.PanelBorder(i), "AOT 小数系数不符");
                Check(ExampleRulesPatch.IntroScale(critical) == ExampleRules.IntroScale(critical), "未安装规则没有使用内置逻辑");
            }
            var program = RevPatch.Register("Demo.Points", "int(int,int,bool,float)").Active;
            Check(program.Calls > 0 && program.Failures == 0, "诊断没有正确记录");
            Reject(() => RevPatch.Prepare(new[] { modified[0].Value, modified[0].Value }), "同版重复编号");
            Reject(() => RevPatch.Register("Demo.Points", "int(int)"), "重复编号换签名");
            Check(ExampleRulesPatch.ExperienceNeeded(20, 100, 10, 2) == 700, "候选失败覆盖了旧补丁");
            RevPatch.Activate(RevPatch.Prepare(new[] { newer.Programs["Demo.Points"] }));
            Check(ExampleRulesPatch.ExperienceNeeded(20, 100, 10, 2) == 1100, "新快照遗漏的旧方法没有恢复");
            RevPatch.Reset();
            Check(ExampleRulesPatch.PanelBorder(100f) == 70f && program.Calls > 0, "整体撤销失败");
        }

        /// <summary>验证单处损坏、未初始化读取、越界分支和不受信输入不会逃过检查。</summary>
        private static void Malformed()
        {
            var example = Showcase.Build(false);
            byte[] original = example.Programs["Demo.PanelBorder"];
            int start = RevPatchFormat.HeaderBytes + original[4] + original[5] + original[6];
            // 针对同一已知良好的文件，每次只破坏一处。
            void Alter(int offset, byte replacement)
            {
                byte[] damaged = (byte[])original.Clone();
                damaged[offset] = replacement;
                Reject(() => RevPatch.Prepare(new[] { damaged }), "损坏字节 " + offset);
            }
            Alter(0, 0);
            Alter(5, 0);
            Alter(6, 129);
            Alter(7, 1);
            Alter(RevPatchFormat.HeaderBytes, (byte)'Q');
            Alter(RevPatchFormat.HeaderBytes + original[4], (byte)'Q');
            Alter(start, 255);
            Alter(start + 1, 0);
            Alter(start + 9, 255);
            Alter(start + 11, 2);
            Reject(() => RevPatch.Prepare(new[] { original[..^1] }), "截断");
            Reject(() => RevPatch.Prepare(new[] { original.Append((byte)1).ToArray() }), "尾部多余内容");
            var infinity = (byte[])original.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(infinity.AsSpan(start + 4), 0x7f800000);
            Reject(() => RevPatch.Prepare(new[] { infinity }), "非有限立即数");
            var badTarget = (byte[])example.Programs["Demo.IntroScale"].Clone();
            int branch = RevPatchFormat.HeaderBytes + badTarget[4] + badTarget[5] + badTarget[6];
            BinaryPrimitives.WriteInt32LittleEndian(badTarget.AsSpan(branch + 4), int.MaxValue);
            Reject(() => RevPatch.Prepare(new[] { badTarget }), "越界跳转");
            var missing = (byte[])example.Programs["Demo.IntroScale"].Clone();
            BinaryPrimitives.WriteInt32LittleEndian(missing.AsSpan(branch + 4), 6);
            Reject(() => RevPatch.Prepare(new[] { missing }), "分支合流后可能读到未写入的变量");
        }

        /// <summary>构造最小的函数源码。输入只交给 Roslyn 检查和翻译，不加载任意程序集。</summary>
        private static RuleBuild Single(string body)
        {
            string source = $$"""
                using Revolution;
                namespace RevChecks
                {
                    public static class One
                    {
                        [RevPatchable("Check.Single")]
                        public static int Value(int x)
                        {
                            {{body}}
                        }
                    }
                }
                """;
            return new RuleBuild(new[] { ("Single.cs", source) });
        }

        /// <summary>检查受限语法、内联、循环边、提前返回、除零短路和超预算回退。</summary>
        private static void Language()
        {
            Reject(() => Single("return System.Environment.TickCount;"), "外部状态");
            Reject(() => Single("return System.Math.Sign(x);"), "未开放的数学函数");
            Reject(() => Single("x = 1; return x;"), "改写参数");
            Reject(() => Single("return Value(x);"), "递归");
            Reject(() => Single("while (x > 0) { } return x;"), "任意循环");
            Reject(() => Single("for (int i = 0; i < 65; i++) { } return x;"), "静态循环上限");
            Reject(() => Single("for (int i = 0; i < 4; i++) { i--; } return x;"), "改写循环递增规则");

            const string source = """
                using Revolution;
                namespace RevChecks
                {
                    public static class Examples
                    {
                        [RevPatchable("Check.Step")]
                        public static int Step(int x)
                        {
                            return x + 1;
                        }

                        [RevPatchable("Check.Loop")]
                        public static int Loop(int x)
                        {
                            int total = 0;
                            for (int i = 0; i < 4; i++)
                            {
                                total += Step(i);
                            }
                            switch (x)
                            {
                                case 0:
                                    total += 2;
                                    break;
                                case 1:
                                    return 30;
                                default:
                                    total++;
                                    break;
                            }
                            return total;
                        }

                        [RevPatchable("Check.Safe")]
                        public static bool Safe(int x)
                        {
                            return x != 0 && 100 / x >= 2;
                        }

                        [RevPatchable("Check.Budget")]
                        public static int Bounded(int x)
                        {
                            int sum = x;
                            for (int i = 0; i < 64; i++)
                            {
                                for (int j = 0; j < 64; j++)
                                {
                                    sum += i + j;
                                }
                            }
                            return sum;
                        }
                    }
                }
                """;
            var first = new RuleBuild(new[] { ("test.cs", source) });
            var again = new RuleBuild(new[] { ("different/path.cs", source.ReplaceLineEndings("\r\n") + "\n// 不影响输出") });
            Check(first.Index == again.Index && first.Bridge == again.Bridge, "同样内容因文件路径或注释发生变化");
            foreach (var rule in first.Input.Rules.Values)
            {
                RevPatch.Register(rule.Id, rule.Signature);
            }
            RevPatch.Activate(RevPatch.Prepare(first.Programs.Values));
            var step = RevPatch.Register("Check.Step", "int(int)").Active;
            var loop = RevPatch.Register("Check.Loop", "int(int)").Active;
            var safe = RevPatch.Register("Check.Safe", "bool(int)").Active;
            var budget = RevPatch.Register("Check.Budget", "int(int)").Active;
            Check(step.TryUnary(out int value, 5) && value == 6, "无模板的常用表达式");
            Check(loop.TryUnary(out value, 0) && value == 12, "循环与内联");
            Check(loop.TryUnary(out value, 1) && value == 30, "switch 提前返回");
            Check(loop.TryUnary(out value, 2) && value == 11, "switch 默认路径");
            Check(safe.TryUnary(out value, 0) && value == 0 && safe.Failures == 0, "短路没有跳过除零");
            Check(safe.TryUnary(out value, 10) && value == 1, "整除路径");
            Check(!budget.TryUnary(out value, 0) && budget.Failures == 1, "运行预算未生效");

            var broken = Single("return 1 / x;");
            var divide = RevPatch.Register("Check.Single", "int(int)");
            RevPatch.Activate(RevPatch.Prepare(broken.Programs.Values));
            Check(!divide.Active.TryUnary(out _, 0) && divide.Active.Failures == 1, "实际除零必须触发回退");
        }

        /// <summary>云端入口执行完毕后撤销活动版本和计数，确保演示工具后续调用不受污染。</summary>
        internal static void Run()
        {
            // 模拟 Player 将方法组交给异步引导。首次走委托，随后再直调，两个入口必须看到同一份完整契约。
            Action register = RevPatchCatalog.RegisterAll;
            register();
            string first = RevPatch.Contract;
            RevPatchCatalog.RegisterAll();
            Check(first == RevPatch.Contract, "委托和直接注册的契约不一致");
            RevPatch.CollectMetrics = true;
            try
            {
                Install();
                Malformed();
                Language();
                Console.WriteLine("RevPatch 编译、调用桥、模板、解释器、边界拒绝、撤销回归通过。");
            }
            finally
            {
                RevPatch.Reset();
                RevPatch.CollectMetrics = false;
            }
        }
    }
}
