// ============================================================
// RevTaShaderSource.cs —— 将导入的 Shader 对应到工程源码和 Pass 的行号
//
// 【为什么】运行中实际使用的 Pass 和 ShaderLab 的声明各有自己的证据。
// 按资产与声明位置对照二者，避免把相似 Pass 或同名着色器当成已测事实。
// ============================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Revolution.Editor
{
    /// <summary>读取项目 Shader 或材质声明，可指定源码中的 SubShader、Pass 或行号。</summary>
    [Serializable]
    public sealed class RevTaShaderSourceInput
    {
        /// <summary>Assets 或 Packages 下的 Shader 或材质路径。</summary>
        public string source;

        /// <summary>从零编号的源码 SubShader，默认为第一段。</summary>
        [RevAutomationOptional] public int subShaderIndex;

        /// <summary>从零编号的源码 Pass，-1 返回总览。</summary>
        [RevAutomationOptional] public int passIndex = -1;

        /// <summary>从一编号的源码预览起点，0 从选中 Pass 或文件开头开始。</summary>
        [RevAutomationOptional] public int line;

        /// <summary>预览行数，范围 1..96。</summary>
        [RevAutomationOptional] public int lines = 36;
    }

    /// <summary>读取受 Unity 资产路径约束的文本，只把静态声明作为实测帧的参照。</summary>
    internal static class RevTaShaderSource
    {
        /// <summary>最大允许读取的文本文件大小，避免分析占住主线程和工单。</summary>
        private const long MaxBytes = 1024 * 1024;

        /// <summary>识别注释、字符串及结构词。字符串作为整体保留，内部的大括号不改变层级。</summary>
        private static readonly Regex Lex = new Regex(@"//[^\n]*|/\*[\s\S]*?(?:\*/|$)|""(?:\\.|[^""\\])*""|[A-Za-z_]\w*|[{}]", RegexOptions.CultureInvariant);

        /// <summary>提取 ShaderLab Tags 中的 LightMode 值，用来核对同名 Pass。</summary>
        private static readonly Regex LightMode = new Regex(@"""LightMode""\s*=\s*""([^""]*)""", RegexOptions.CultureInvariant);

        /// <summary>找出各行文本的预处理入口或资源依赖声明，行号保持源文件中的位置。</summary>
        private static readonly Regex Directive = new Regex(@"^\s*#\s*(pragma|include|include_with_pragmas)\b", RegexOptions.CultureInvariant);

        /// <summary>找出 ShaderLab 特有的管线状态，HLSL 内容已经在这一路过滤。</summary>
        private static readonly Regex RenderState = new Regex(@"^\s*(Cull|ZTest|ZWrite|Blend|BlendOp|ColorMask|Stencil|Offset|AlphaToMask)\b", RegexOptions.CultureInvariant);

        /// <summary>记录源码中的 Pass 声明/引用及其字符范围，范围采用半开区间。</summary>
        private sealed class PassSpan
        {
            /// <summary>从零开始的 SubShader 声明顺序。</summary>
            public int SubShader;

            /// <summary>该 SubShader 内从零开始的 Pass 声明或引用顺序。</summary>
            public int Index;

            /// <summary>声明关键字所在的字符偏移。</summary>
            public int Start;

            /// <summary>声明或引用占用的最后一个字符之后的位置。</summary>
            public int End;

            /// <summary>Pass、UsePass 或 GrabPass。引用不自动冒充被引用内容。</summary>
            public string Kind;

            /// <summary>Name 中的 Pass 名，或 UsePass 引用的目标。</summary>
            public string Name;

            /// <summary>本段声明的 LightMode 标签，未声明时为空。</summary>
            public string Tag;
        }

        /// <summary>通过现有素材入口验证项目路径。材质解析到它实际使用的 Shader 资产。</summary>
        internal static Shader Load(string source)
        {
            Object asset = RevTaRender.LoadSource(source);
            Shader shader = asset is Material material ? material.shader : asset as Shader;
            if (shader == null)
            {
                throw new ArgumentException("指定素材没有可用的 Shader。");
            }
            return shader;
        }

        /// <summary>读取用户选择的资产及源代码，按声明顺序定位 Pass 和需要的行。</summary>
        internal static Dictionary<string, object> Inspect(RevTaShaderSourceInput input)
        {
            if (input.subShaderIndex < 0 || input.passIndex < -1 || input.line < 0 || input.lines < 1 || input.lines > 96)
            {
                throw new ArgumentException("subShaderIndex 必须非负，passIndex 可取 -1 或非负数，line 必须非负，lines 可取 1..96。");
            }
            return Read(Load(input.source), "asset", input.subShaderIndex, input.passIndex, null, null, input.line, input.lines);
        }

        /// <summary>优先连接帧事件中的 Shader 实例。名称匹配的项目素材会保留独立的来源标记。</summary>
        internal static Dictionary<string, object> ForEvent(string name, Shader actual, Shader hint, int? subShader, int? pass, string passName, string tag)
        {
            if (string.IsNullOrEmpty(name))
            {
                return new Dictionary<string, object> { ["status"] = "noGraphicsShader" };
            }
            if (hint != null && !string.Equals(hint.name, name, StringComparison.Ordinal))
            {
                return new Dictionary<string, object>
                {
                    ["status"] = "hintMismatch", ["capturedShader"] = name, ["hintShader"] = hint.name,
                    ["hintPath"] = AssetDatabase.GetAssetPath(hint)
                };
            }
            if (actual != null && actual.name == name && IsProjectPath(AssetDatabase.GetAssetPath(actual)))
            {
                return Read(actual, "frameInstance", subShader ?? -1, pass ?? -1, passName, tag, 0, 48);
            }
            Shader candidate = hint != null ? hint : Shader.Find(name);
            if (candidate != null && IsProjectPath(AssetDatabase.GetAssetPath(candidate)))
            {
                return Read(candidate, hint != null ? "hintNameMatch" : "nameMatch", subShader ?? -1, pass ?? -1, passName, tag, 0, 48);
            }
            return new Dictionary<string, object>
            {
                ["status"] = "sourceUnavailable",
                ["shader"] = name,
                ["reason"] = "此帧的 Shader 没有关联到可读项目资产。若有同名工程源码，可用 source 明确指定。"
            };
        }

        /// <summary>打开小型 ShaderLab 文本，附带声明、Pass 对照和有界源码，不读取库文件的任意路径。</summary>
        private static Dictionary<string, object> Read(Shader shader, string resolution, int subShader, int pass,
            string passName, string tag, int line, int lines)
        {
            string asset = AssetDatabase.GetAssetPath(shader);
            var result = new Dictionary<string, object>
            {
                ["shader"] = shader.name, ["asset"] = asset, ["resolution"] = resolution, ["status"] = "available"
            };
            if (!IsProjectPath(asset) || !asset.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                result["status"] = "noShaderLabText";
                result["reason"] = "该资产没有可直接对应的 ShaderLab 文本。可以继续检查帧绑定和 ta.inspect 的 Pass 信息。";
                return result;
            }
            string physicalPath = PhysicalPath(asset);
            try
            {
                if (physicalPath == null || !File.Exists(physicalPath))
                {
                    result["status"] = "sourceUnavailable";
                    return result;
                }
                if (new FileInfo(physicalPath).Length > MaxBytes)
                {
                    result["status"] = "sourceTooLarge";
                    return result;
                }
                Analyze(File.ReadAllText(physicalPath).Replace("\r\n", "\n").Replace("\r", "\n"), result, subShader, pass, passName, tag, line, lines);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                result["status"] = "sourceUnavailable";
                result["reason"] = error.Message;
            }
            return result;
        }

        /// <summary>以当前工程或 Unity 已解析的包目录为根拼出实际读盘位置。</summary>
        private static string PhysicalPath(string asset)
        {
            if (asset.StartsWith("Assets/", StringComparison.Ordinal))
            {
                return Path.Combine(Directory.GetParent(Application.dataPath).FullName, asset);
            }
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(asset);
            string prefix = package?.assetPath + "/";
            return package != null && asset.StartsWith(prefix, StringComparison.Ordinal)
                ? Path.Combine(package.resolvedPath, asset.Substring(prefix.Length)) : null;
        }

        /// <summary>仅支持 Unity 正式识别的项目及已安装包资产。</summary>
        private static bool IsProjectPath(string path) => !string.IsNullOrEmpty(path) &&
            (path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal));

        /// <summary>分别扫描 ShaderLab 结构与源文件指令，确保 HLSL 内部结构不会被误认成 Pass。</summary>
        private static void Analyze(string text, Dictionary<string, object> result, int subShader, int pass,
            string passName, string tag, int line, int lines)
        {
            string withoutComments = Lex.Replace(text, token =>
                token.Value.StartsWith("/", StringComparison.Ordinal) ? Blanks(token.Value) : token.Value);
            char[] labChars = withoutComments.ToCharArray();
            int programStart = -1;
            string terminator = null;
            foreach (Match token in Lex.Matches(withoutComments))
            {
                if (programStart >= 0)
                {
                    if (token.Value == terminator)
                    {
                        BlankRange(labChars, programStart, token.Index + token.Length);
                        programStart = -1;
                    }
                    continue;
                }
                if (token.Value == "HLSLPROGRAM" || token.Value == "HLSLINCLUDE" || token.Value == "CGPROGRAM" || token.Value == "CGINCLUDE")
                {
                    programStart = token.Index;
                    terminator = token.Value.StartsWith("HLSL", StringComparison.Ordinal) ? "ENDHLSL" : "ENDCG";
                }
            }
            if (programStart >= 0)
            {
                BlankRange(labChars, programStart, labChars.Length);
            }

            string lab = new string(labChars);
            List<PassSpan> spans = FindPasses(lab);
            var starts = new List<int> { 0 };
            for (int index = 0; index < text.Length; index++)
            {
                if (text[index] == '\n')
                {
                    starts.Add(index + 1);
                }
            }
            PassSpan selected = SelectPass(spans, subShader, pass, passName, tag);
            result["passes"] = spans.Take(128).Select(item => Describe(item, starts)).ToArray();
            result["passCount"] = spans.Count;
            result["selectedPass"] = selected == null ? null : Describe(selected, starts);
            result["passStatus"] = selected != null ? "mapped" : pass >= 0 || !string.IsNullOrEmpty(passName) ? "unresolved" : "overview";

            string[] codeLines = withoutComments.Split('\n');
            string[] rawLines = text.Split('\n');
            string[] labLines = lab.Split('\n');
            result["directives"] = DescribeLines(codeLines, starts, Directive, spans, selected);
            result["renderStateDeclarations"] = DescribeLines(labLines, starts, RenderState, spans, selected);
            int from = line > 0 ? Math.Min(line, rawLines.Length) : selected == null ? 1 : LineNumber(starts, selected.Start);
            result["snippet"] = rawLines.Skip(from - 1).Take(lines).Select((value, offset) => SourceLine(from + offset, value)).ToArray();
            result["sourceLines"] = rawLines.Length;
        }

        /// <summary>按 ShaderLab 一层 Shader、两层 SubShader 的结构读取声明，记录 UsePass 的引用目标。</summary>
        private static List<PassSpan> FindPasses(string lab)
        {
            Match[] tokens = Lex.Matches(lab).Cast<Match>().ToArray();
            var spans = new List<PassSpan>();
            PassSpan current = null;
            int depth = 0;
            int sub = -1;
            int ordinal = 0;
            for (int index = 0; index < tokens.Length; index++)
            {
                Match token = tokens[index];
                Match next = index + 1 < tokens.Length ? tokens[index + 1] : null;
                string value = token.Value;
                if (depth == 1 && value == "SubShader" && next?.Value == "{")
                {
                    sub++;
                    ordinal = 0;
                }
                if (sub >= 0 && depth == 2 && (value == "Pass" || value == "GrabPass") && next?.Value == "{")
                {
                    current = new PassSpan { SubShader = sub, Index = ordinal++, Kind = value, Start = token.Index };
                }
                if (sub >= 0 && depth == 2 && value == "UsePass" && next?.Value.StartsWith("\"", StringComparison.Ordinal) == true)
                {
                    spans.Add(new PassSpan { SubShader = sub, Index = ordinal++, Kind = value, Start = token.Index,
                        End = next.Index + next.Length, Name = next.Value.Trim('"') });
                }
                if (current != null && depth == 3 && value == "Name" && next?.Value.StartsWith("\"", StringComparison.Ordinal) == true)
                {
                    current.Name = next.Value.Trim('"');
                }
                if (value == "{")
                {
                    depth++;
                }
                else if (value == "}")
                {
                    if (current != null && depth == 3)
                    {
                        current.End = token.Index + 1;
                        Match mode = LightMode.Match(lab, current.Start, current.End - current.Start);
                        current.Tag = mode.Success ? mode.Groups[1].Value : "";
                        spans.Add(current);
                        current = null;
                    }
                    depth--;
                }
            }
            return spans;
        }

        /// <summary>校验实测 Pass 的名字和标签后再关联源码。重复候选或者声明冲突时保留未定位结果。</summary>
        private static PassSpan SelectPass(List<PassSpan> spans, int subShader, int index, string name, string tag)
        {
            bool byName = !string.IsNullOrWhiteSpace(name);
            bool byTag = !string.IsNullOrWhiteSpace(tag);
            // Unity 向帧调试器报告的占位名不是 ShaderLab 的 Name。只在编号吻合且源码确实未命名时采信它。
            bool unnamed = index >= 0 && name == "<Unnamed Pass " + index.ToString(CultureInfo.InvariantCulture) + ">";
            var compatible = spans.Where(item => (subShader < 0 || item.SubShader == subShader)
                && (!byName || string.Equals(name, item.Name, StringComparison.OrdinalIgnoreCase)
                    || unnamed && item.Index == index && item.Kind == "Pass" && string.IsNullOrEmpty(item.Name)
                    || item.Kind == "UsePass" && (item.Name ?? "").EndsWith("/" + name, StringComparison.OrdinalIgnoreCase))
                && (!byTag || string.Equals(tag, item.Tag, StringComparison.OrdinalIgnoreCase)));
            PassSpan[] exact = compatible.Where(item => item.Index == index).Take(2).ToArray();
            if (exact.Length == 1)
            {
                return exact[0];
            }
            if (!byName && !byTag)
            {
                return null;
            }
            PassSpan[] matches = compatible.Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        /// <summary>沿实际字符偏移把声明换算成一基行号，方便编辑器和代码审查器打开同一位置。</summary>
        private static Dictionary<string, object> Describe(PassSpan span, List<int> starts)
        {
            return new Dictionary<string, object>
            {
                ["subShaderIndex"] = span.SubShader, ["passIndex"] = span.Index, ["kind"] = span.Kind,
                ["name"] = span.Name, ["lightMode"] = span.Tag,
                ["firstLine"] = LineNumber(starts, span.Start), ["lastLine"] = LineNumber(starts, span.End - 1)
            };
        }

        /// <summary>有选中 Pass 时保留它和共享区域的声明，跳过同文件里的其它 Pass。共享声明仍需人工对照作用域。</summary>
        private static object DescribeLines(string[] source, List<int> starts, Regex pattern, List<PassSpan> spans, PassSpan selected)
        {
            var values = new List<Dictionary<string, object>>();
            int total = 0;
            for (int row = 0; row < source.Length; row++)
            {
                Match match = pattern.Match(source[row]);
                if (!match.Success)
                {
                    continue;
                }
                int position = starts[row] + match.Length;
                PassSpan owner = spans.FirstOrDefault(item => position >= item.Start && position < item.End);
                if (selected != null && owner != null && owner != selected)
                {
                    continue;
                }
                total++;
                if (values.Count < 64)
                {
                    var item = SourceLine(row + 1, source[row].Trim());
                    item["scope"] = owner == null ? "outsidePass" : "pass";
                    values.Add(item);
                }
            }
            return new Dictionary<string, object> { ["total"] = total, ["truncated"] = values.Count < total, ["items"] = values };
        }

        /// <summary>单行预览使用字符上限，以免生成器的超长代码或字面量放大工具回执。</summary>
        private static Dictionary<string, object> SourceLine(int line, string text)
        {
            return new Dictionary<string, object> { ["line"] = line, ["text"] = text.Length > 480 ? text.Substring(0, 480) : text };
        }

        /// <summary>从已排序的每行起点求给定字符位置所在的源码行。</summary>
        private static int LineNumber(List<int> starts, int offset)
        {
            int index = starts.BinarySearch(offset);
            return index >= 0 ? index + 1 : ~index;
        }

        /// <summary>把注释置空而保留行列，后续源行引用仍对准原文本。</summary>
        private static string Blanks(string value)
        {
            char[] chars = value.ToCharArray();
            BlankRange(chars, 0, chars.Length);
            return new string(chars);
        }

        /// <summary>仅遮住字符内容，保留换行作为源码定位依据。</summary>
        private static void BlankRange(char[] text, int first, int end)
        {
            for (int index = first; index < end; index++)
            {
                if (text[index] != '\n')
                {
                    text[index] = ' ';
                }
            }
        }
    }
}
