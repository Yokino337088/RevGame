using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Revolution.Editor
{
    /// <summary>用 Unity 原生接口复核离线候选包。只在编辑态工作，不切换 Build Target 或改写项目资源。</summary>
    public static class RevOfflineBundleAudit
    {
        /// <summary>按顺序逐个还原的候选列表。</summary>
        private static List<RevOfflineBundles.Entry> _entries;
        /// <summary>同一时刻最多持有一个原生转码操作。</summary>
        private static AssetBundleRecompressOperation _job;
        /// <summary>本轮独立的临时 LZ4 文件，每个包验完即删。</summary>
        private static string _output;
        /// <summary>第二次将 LZ4 解到无压缩文件，要求 Unity 真正读完整个缓存再次验证原始 CRC。</summary>
        private static bool _checkingCache;
        /// <summary>已完成 Unity LZ4 转换及 CRC 复核的包数。</summary>
        private static int _checked;
        /// <summary>最近一次失败原因。未启动和未完成均不计作通过。</summary>
        private static string _error = "";

        /// <summary>预览地址固定在原工程 Library 中，不能让工单指定任意文件。</summary>
        private static string PreviewRoot => Path.GetFullPath("Library/RevOfflinePreview/Android");

        /// <summary>比对 Unity 构建清单和发行记录。实际字节由下方带 CRC 的原生异步转码复核。</summary>
        public static List<RevOfflineBundles.Entry> Verify(string folder)
        {
            string json = File.ReadAllText(Path.Combine(folder, "BuildManifest.json"));
            var entries = RevOfflineBundles.Select(JsonUtility.FromJson<RevOfflineBundles.Catalog>(json));
            foreach (var entry in entries)
            {
                CheckCrc(Path.Combine(folder, entry.name), entry);
            }
            return entries;
        }

        /// <summary>从构建清单获取 CRC；只用于带 .manifest 的发行输入。</summary>
        private static void CheckCrc(string path, RevOfflineBundles.Entry entry)
        {
            if (!BuildPipeline.GetCRCForAssetBundle(path, out uint crc) || crc != entry.offlineCrc)
            {
                throw new InvalidDataException("Unity 离线包 CRC 校验失败：" + entry.name);
            }
        }

        /// <summary>从固定目录开始原生转码复核，重复调用只读取当前进度。</summary>
        [RevAutomationAction("revab.offline-preview", Environment = "edit", Keys = new string[0],
            Description = "逐包验证 Library/RevOfflinePreview/Android 离线候选及运行时 LZ4 转码")]
        public static object Preview(RevAutomationRequest request)
        {
            if (_job == null)
            {
                _entries = null;
                _checked = 0;
                _checkingCache = false;
                _error = "";
                _entries = Verify(PreviewRoot);
                _output = Path.Combine(PreviewRoot, "../" + Guid.NewGuid().ToString("N") + ".tmp");
                EditorApplication.update += Advance;
                Advance();
            }
            return Status(request);
        }

        /// <summary>仅汇报本编辑器进程内的真实结果。</summary>
        [RevAutomationAction("revab.offline-status", Environment = "edit", ReadOnly = true, Keys = new string[0],
            Description = "读取离线包原生转码与 CRC 校验进度")]
        public static object Status(RevAutomationRequest request)
        {
            return new Dictionary<string, object>
            {
                ["total"] = _entries?.Count ?? 0, ["verified"] = _checked, ["error"] = _error,
                ["running"] = _job != null, ["passed"] = _entries != null && _checked == _entries.Count && _error.Length == 0
            };
        }

        /// <summary>引擎回传后再验一次 LZ4 的内容，收回临时文件，任何一步失败都停止队列。</summary>
        private static void Advance()
        {
            try
            {
                if (_job != null)
                {
                    if (!_job.isDone)
                    {
                        return;
                    }
                    if (!_job.success)
                    {
                        throw new IOException(_entries[_checked].name + "：" + _job.humanReadableResult);
                    }
                    // GetCRCForAssetBundle 读取同名 .manifest，不能用它验没有旁车清单的缓存。
                    if (!_checkingCache)
                    {
                        _checkingCache = true;
                        _job = AssetBundle.RecompressAssetBundleAsync(_output, _output + ".raw",
                            BuildCompression.UncompressedRuntime, (uint)_entries[_checked].offlineCrc);
                        return;
                    }
                    File.Delete(_output + ".raw");
                    File.Delete(_output);
                    _checkingCache = false;
                    _checked++;
                }
                if (_checked < _entries.Count)
                {
                    var entry = _entries[_checked];
                    _job = AssetBundle.RecompressAssetBundleAsync(Path.Combine(PreviewRoot, entry.name), _output,
                        BuildCompression.LZ4Runtime, (uint)entry.offlineCrc);
                    return;
                }
            }
            catch (Exception error)
            {
                _error = error.Message;
            }
            _job = null;
            EditorApplication.update -= Advance;
            File.Delete(_output + ".raw");
            File.Delete(_output);
        }
    }
}
