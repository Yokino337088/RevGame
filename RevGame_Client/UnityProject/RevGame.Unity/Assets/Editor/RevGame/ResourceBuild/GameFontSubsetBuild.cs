// 精简字体的构建门禁：字体制作在独立Python工具执行，这里只读校验，不在构建时修改文案或原字体。
// 保留原GUID和统一Font材质，原件在Unity Assets之外；失败阻止AB构建，避免发布后才发现缺字。
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;

namespace RevGame.Editor
{
    public static class GameFontSubsetBuild
    {
        /// <summary>运行时从资源包加载的精简字体，同时是 Unity 导入、摘要和字形检查的目标。</summary>
        private const string RuntimeFontPath = "Assets/GameRes/Fonts/CJK/NotoSansCJKsc-Bold.otf";

        [Serializable]
        private sealed class Input
        {
            public string path; public string sha256;
        }
        [Serializable]
        private sealed class Manifest
        {
            public string sourceSha256, outputSha256;
            public int characterCount;
            public int[] codepoints;
            public Input[] inputs;
        }
        /// <summary>源字体、运行时字库和全部输入必须来自同一批制作结果；新增文件也要重新生成，不只查旧清单。</summary>
        public static string Validate()
        {
            string repository = Path.GetFullPath("../../..");
            string client = Path.GetFullPath("../..");
            string fontSource = Path.Combine(client, "美术/第三方素材/字体/NotoSansCJKsc-Bold.full.otf");
            Manifest manifest = ReadManifest(client);
            if (Hash(fontSource) != manifest.sourceSha256 || Hash(RuntimeFontPath) != manifest.outputSha256)
            {
                throw new InvalidOperationException("原字体或精简字体已改变，请运行 python tools/font-subset.py");
            }
            var actual = new HashSet<string>(StringComparer.Ordinal);
            var extensions = new HashSet<string> { ".cs", ".txt", ".asset", ".prefab", ".unity" };
            foreach (string folder in new[] { "Assets/GameScripts", "Assets/GameRes", "Assets/Scenes" })
            {
                foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                {
                    string path = file.Replace('\\', '/');

                    if (extensions.Contains(Path.GetExtension(path)) && !path.Contains("/Generated/"))
                    {
                        actual.Add("RevGame_Client/UnityProject/RevGame.Unity/" + path);
                    }
                }
            }
            foreach (string file in Directory.GetFiles(Path.Combine(client, "配置表"), "*.xlsx"))
            {
                if (!Path.GetFileName(file).StartsWith("~$", StringComparison.Ordinal))
                {
                    actual.Add("RevGame_Client/配置表/" + Path.GetFileName(file));
                }
            }
            actual.Add("RevGame_Client/美术/第三方素材/字体/额外保留字符.txt");
            var expected = new HashSet<string>(StringComparer.Ordinal);
            foreach (Input input in manifest.inputs)
            {
                expected.Add(input.path);
                // C#、Prefab 等文本允许 Git 转换换行。Excel 是二进制，继续校验原始字节。
                bool normalizeText = Path.GetExtension(input.path) != ".xlsx";

                if (Hash(Path.Combine(repository, input.path), normalizeText) != input.sha256)
                {
                    throw new InvalidOperationException("字库输入变更，请重新生成：" + input.path);
                }
            }

            if (!actual.SetEquals(expected))
            {
                throw new InvalidOperationException("新增或删除字体输入文件，请运行 python tools/font-subset.py");
            }
            return ValidateImportedFont(manifest) + "，原件/字库SHA256及输入清单一致";
        }

        /// <summary>云端补 AB 时检查已提交字库的摘要与导入结果。工作流先核对 GameRes 当前实际用到的字符。</summary>
        internal static string ValidateAssetBundleFont()
        {
            Manifest manifest = ReadManifest(Path.GetFullPath("../.."));
            if (Hash(RuntimeFontPath) != manifest.outputSha256)
            {
                throw new InvalidOperationException("运行时字库与制作清单摘要不一致，请提交同一批字库制作产物。");
            }
            return ValidateImportedFont(manifest);
        }

        /// <summary>从项目的美术目录读取精简字库清单，两种校验共用同一份字形记录。</summary>
        private static Manifest ReadManifest(string client)
        {
            string path = Path.Combine(client, "美术/第三方素材/字体/字体精简清单.json");
            if (!File.Exists(path))
            {
                throw new InvalidOperationException("缺少精简字库清单，请运行 python tools/font-subset.py");
            }
            Manifest manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(path));
            if (manifest == null || manifest.inputs == null || manifest.codepoints == null || manifest.codepoints.Length != manifest.characterCount)
            {
                throw new InvalidOperationException("精简字库清单损坏");
            }
            return manifest;
        }

        /// <summary>通过 Unity 实际导入的字体逐一核对清单中的字符。</summary>
        private static string ValidateImportedFont(Manifest manifest)
        {
            Font font = AssetDatabase.LoadAssetAtPath<Font>(RuntimeFontPath);

            if (font == null)
            {
                throw new InvalidOperationException("Unity未导入精简字体");
            }
            foreach (int codepoint in manifest.codepoints)
            {
                if (codepoint > char.MaxValue || !font.HasCharacter((char)codepoint))
                {
                    throw new InvalidOperationException("Unity精简字体缺字：U+" + codepoint.ToString("X4"));
                }
            }
            return manifest.characterCount + "个字符全部可用";
        }
        /// <summary>构建期校验。仅文案输入统一 CRLF 到 LF，字体及 Excel 仍按原始字节校验。</summary>
        private static string Hash(string path, bool normalizeText = false)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] digest;
                if (normalizeText)
                {
                    // 保留 BOM 和其它字节，与 font-subset.py 只转换换行的行为一致。
                    string text = Encoding.UTF8.GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
                    digest = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                }
                else
                {
                    using (FileStream stream = File.OpenRead(path))
                    {
                        digest = sha.ComputeHash(stream);
                    }
                }
                return BitConverter.ToString(digest).Replace("-", string.Empty).ToLowerInvariant();
            }
        }
        [RevAutomationAction("game.font-subset.check", Environment = "edit", Keys = new string[0], Description = "检查精简字库输入和全部字符，缺字拒绝构建")]
        public static object Check(RevAutomationRequest request)
        {
            return new Result { text = Validate() };
        }
        [Serializable]
        private sealed class Result
        {
            public string text;
        }
    }
}
