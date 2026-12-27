using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;

namespace Revolution.Patch.Editor
{
    /// <summary>
    /// 由可信工程指定编译器和源目录。RevCLI 不接受命令行、脚本路径或签名密钥。
    /// 构建只写 Library，新增入口另由开发者审查桥文件并编入下一版安装包。
    /// </summary>
    public static class RevPatchBuild
    {
        /// <summary>项目把路径配置放在 ProjectSettings/RevPatch.json。缺省使用框架示例。</summary>
        [Serializable]
        private sealed class Settings
        {
            /// <summary>相对 Unity 工程的 .NET 8 编译器目录，允许位于工程外。</summary>
            public string compiler = "../Revolution.PatchCompiler";
            /// <summary>纯规则目录，必须是本工程 Assets 内的一个单独目录。</summary>
            public string source = "Assets/Revolution.Demo/RevPatch.Demo/Rules";
            /// <summary>上次随包编译的调用桥，调用签名有变化时提示需要新的客户端。</summary>
            public string bridge = "Assets/Revolution.Demo/RevPatch.Demo/DemoRulesPatch.g.cs";
        }

        /// <summary>非阻塞构建，完成后返回索引文件与桥比较结果，不自动安装或签发补丁。</summary>
        [RevAutomationAction("patch.build", Keys = new string[0], Description = "构建本工程 RevPatch 规则并比较调用桥，产物写入 Library/RevPatch")]
        public static object Build(RevAutomationRequest request)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            {
                throw new InvalidOperationException("请等脚本编译完成并退出 Play。");
            }
            string root = Path.GetDirectoryName(Application.dataPath);
            string path = Path.Combine(root, "ProjectSettings", "RevPatch.json");
            var config = File.Exists(path) ? JsonUtility.FromJson<Settings>(File.ReadAllText(path)) : new Settings();
            string compiler = Path.GetFullPath(Path.Combine(root, config.compiler));
            string source = InAssets(root, config.source);
            string bridge = InAssets(root, config.bridge);
            if (!File.Exists(Path.Combine(compiler, "Revolution.PatchCompiler.csproj")) || !Directory.Exists(source))
            {
                throw new FileNotFoundException("找不到编译器或规则目录，请核对 ProjectSettings/RevPatch.json。");
            }
            return new BuildOperation(compiler, source, bridge, Path.Combine(root, "Library", "RevPatch"));
        }

        /// <summary>比较受信任的固定规则。不会进入 Play 或更换游戏补丁表。</summary>
        [RevAutomationAction("patch.benchmark", Keys = new string[0], Description = "编辑态对照原生、未命中、命中三条执行路径")]
        public static object Benchmark(RevAutomationRequest request)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            {
                throw new InvalidOperationException("性能对照需要空闲的编辑态。");
            }
            return new RevAutomationActions.RevAutomationText(RevPatchPerformance.Compare());
        }

        /// <summary>源文件和原生桥都应归本项目维护，禁止从绝对路径或上级目录隐式引入。</summary>
        private static string InAssets(string root, string relative)
        {
            string path = Path.GetFullPath(Path.Combine(root, relative));
            if (Path.IsPathRooted(relative) || !path.StartsWith(Path.Combine(root, "Assets") + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || path.IndexOf('"') >= 0)
            {
                throw new InvalidDataException("RevPatch 源文件必须在工程的 Assets 内。");
            }
            return path;
        }

        /// <summary>每次调用拥有一个编译进程。异步排空两个输出管道，主线程仅在 Tick 检查结束状态。</summary>
        private sealed class BuildOperation : RevAutomationOperation
        {
            /// <summary>独立的本地规则编译进程，不能让用户输入拼成 shell 命令。</summary>
            private readonly Process _process;
            /// <summary>完整正常输出，进程退出后再读。</summary>
            private readonly Task<string> _stdout;
            /// <summary>规则编译错误包含文件、行号和禁止的语法。</summary>
            private readonly Task<string> _stderr;
            /// <summary>本轮只写入 Library 的规则目录。</summary>
            private readonly string _output;
            /// <summary>只读的随包调用桥路径。</summary>
            private readonly string _bridge;

            /// <summary>传递固定参数，直接调用 dotnet，构建期间编辑器仍可刷新窗口。</summary>
            internal BuildOperation(string compiler, string source, string bridge, string output)
            {
                _output = output;
                _bridge = bridge;
                Directory.CreateDirectory(output);
                string candidate = Path.Combine(output, "Bridge.g.cs");
                var info = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    WorkingDirectory = compiler,
                    Arguments = $"run -c Release -- build --source \"{source}\" --out \"{output}\" --bridge \"{candidate}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardErrorEncoding = Encoding.UTF8,
                    StandardOutputEncoding = Encoding.UTF8,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                _process = Process.Start(info) ?? throw new InvalidOperationException("无法启动 dotnet。");
                _stdout = _process.StandardOutput.ReadToEndAsync();
                _stderr = _process.StandardError.ReadToEndAsync();
            }

            /// <summary>先等子进程和两个管道完成。桥变化时产物只供检查，不得发给旧安装包。</summary>
            public override bool Tick()
            {
                if (!_process.HasExited || !_stdout.IsCompleted || !_stderr.IsCompleted)
                {
                    return false;
                }
                string index = Path.Combine(_output, "index.json");
                string bridge = Path.Combine(_output, "Bridge.g.cs");
                Success = _process.ExitCode == 0 && File.Exists(index) && File.Exists(bridge);
                if (!Success)
                {
                    Message = _stderr.Result + "\n" + _stdout.Result;
                    return true;
                }
                bool compatible = File.Exists(_bridge) &&
                    File.ReadAllText(bridge).Replace("\r\n", "\n") == File.ReadAllText(_bridge).Replace("\r\n", "\n");
                Message = compatible ? "调用桥一致，发布前还需核对宿主和资源基线。" : "调用桥变化，需要编入新客户端。";
                Result = new RevAutomationActions.RevAutomationText(index + "\n" + Message + "\n" + _stdout.Result);
                return true;
            }

            /// <summary>取消只停止自己启动的 dotnet，不触碰游戏或其他工程的进程。</summary>
            public override void Cancel()
            {
                base.Cancel();
                if (!_process.HasExited)
                {
                    _process.Kill();
                }
            }

            /// <summary>释放操作系统句柄，产物留在 Library 供本地预览。</summary>
            public override void Dispose()
            {
                _process.Dispose();
            }
        }
    }
}
