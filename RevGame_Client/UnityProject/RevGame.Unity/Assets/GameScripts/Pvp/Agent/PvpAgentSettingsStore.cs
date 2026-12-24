using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Revolution;
using UnityEngine;

namespace RevGame.Pvp.Agent
{
    /// <summary>将玩家授权配置交给当前宿主的凭据保护，同一个槽内保存 Key、模型和授权。</summary>
    internal static partial class PvpAgentSettingsStore
    {
        /// <summary>正式槽沿用 Windows 的既有名称，测试必须使用独立槽。</summary>
        internal const string PlayerSlot = "RevGame.DeepSeek.ProtectedSettings.v1";

        /// <summary>限制明文 JSON 和浏览器读回缓冲的字节数。</summary>
        private const int RecordSizeLimit = 16384;

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN || (UNITY_ANDROID && !UNITY_EDITOR)
        // 工作线程只保护独立的按钮快照，不访问 PlayerPrefs 或游戏对象。
        internal static byte[] ProtectDuelButtons(byte[] data, bool save)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            // 写入使用专用短生命周期线程，加载调用者已在 Unity 主线程。
            if (save && AndroidJNI.AttachCurrentThread() != 0)
            {
                throw new IOException("按钮日志线程未能附加到虚拟机");
            }
            try
            {
                return TransformAndroid(data, save, "RevGame.Duel.Resume.v1");
            }
            finally
            {
                if (save)
                {
                    AndroidJNI.DetachCurrentThread();
                }
            }
#else
            return TransformWindows(data, save);
#endif
        }
#endif

        // 复用平台保护实现，决斗独占固定槽，不与玩家的智能助手配置共用密钥别名或存储项。
        internal static string DuelRecord(string operation, string json = "")
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN || (UNITY_ANDROID && !UNITY_EDITOR)
            // 这两个平台的 Exchange 同步完成。浏览器的异步凭据入口不能在此阻塞等待。
            return Exchange(operation, "RevGame.Duel.Resume.v1", json).GetAwaiter().GetResult();
#else
            return null;
#endif
        }

        /// <summary>三个平台共同使用的凭据内容，只在内存组装和解析。</summary>
        [Serializable]
        private sealed class Record
        {
            /// <summary>记录格式版本，未知版本会拒绝恢复。</summary>
            public int version = 1;

            /// <summary>用于调用 DeepSeek 的用户凭据。</summary>
            public string key;

            /// <summary>玩家选择的 DeepSeek 模型。</summary>
            public string model;

            /// <summary>玩家是否授权使用云端。</summary>
            public bool enabled;
            // 第二版保存全部配置和当前标识，旧记录仍按单个 DeepSeek 恢复。
            public AgentProfile[] profiles;
            // 当前授权对应的配置标识。
            public string active;
            // 旧版没有分席字段时继续使用默认配置。
            public string blackId;
            // 白方配置引用，不复制密钥。
            public string whiteId;
            // 新版每个连接仅加密保存一份凭据。
            public Connection[] connections;
        }

        /// <summary>连接级参数与模型级选项分开，允许保留各模型探测出的输出格式。</summary>
        [Serializable]
        private sealed class Connection
        {
            // 含地址、协议、密钥及显示名称。
            public AgentProfile profile;
            // 各模型的稳定标识和响应格式。
            public Choice[] models;
        }

        /// <summary>单个可选模型，不重复保存 API Key。</summary>
        [Serializable]
        private sealed class Choice
        {
            // 模型引用和实际接口名称。
            public string id, model, mode;
            // 合并前各模型可具有不同超时。
            public int timeout;
            // 部分模型只接受普通分析正文。
            public bool plainAnalysis;
        }

        /// <summary>将已经验证的授权写入指定槽，只有平台持久化完成才返回。</summary>
        internal static async RevTask Save(PvpAgentSettings settings, string slot = PlayerSlot)
        {
            if (!settings.Ready)
            {
                throw new InvalidOperationException("不能保存未授权的 Agent 配置");
            }

            await Exchange("save", slot, Encode(settings));
#if UNITY_ANDROID && !UNITY_EDITOR
            // 先确认密文写入，再删掉旧明文。异常退出后由下次读取补做清理。
            ClearLegacyAndroid(slot);
#endif
        }

        /// <summary>恢复当前槽，缺记录返回关闭状态，损坏和平台错误抛给业务统一处理。</summary>
        internal static async RevTask<PvpAgentSettings> Load(string slot = PlayerSlot)
        {
            string json = await Exchange("load", slot, "");
#if UNITY_ANDROID && !UNITY_EDITOR
            if (json == null && File.Exists(LegacyAndroidPath(slot)))
            {
                string path = LegacyAndroidPath(slot);
                if (new FileInfo(path).Length > RecordSizeLimit)
                {
                    throw new InvalidOperationException("旧 Agent 配置超出尺寸限制");
                }

                var migrated = Decode(File.ReadAllText(path));
                if (migrated.Ready)
                {
                    await Save(migrated, slot);
                    return migrated;
                }
            }

            // 清理上次迁移写成密文后留下的旧文件，以及未提交的旧写入。
            ClearLegacyAndroid(slot);
#endif
            return json == null ? new PvpAgentSettings() : Decode(json);
        }

        /// <summary>撤销指定槽的持久授权，Android 先移除旧来源以避免再次迁移。</summary>
        internal static async RevTask Clear(string slot = PlayerSlot)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            ClearLegacyAndroid(slot);
#endif
            await Exchange("clear", slot, "");
        }

        /// <summary>定位旧 Android 版本的文件，只供迁移、清除和隔离回归使用。</summary>
        internal static string LegacyAndroidPath(string slot)
        {
            return Path.Combine(Application.persistentDataPath, slot == PlayerSlot ? "DeepSeekAgentSettings.txt" : slot + ".txt");
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>移除旧的正式明文和曾用于原子写入的明文临时文件。</summary>
        private static void ClearLegacyAndroid(string slot)
        {
            string path = LegacyAndroidPath(slot);
            File.Delete(path + ".tmp");
            File.Delete(path);
        }
#endif

        /// <summary>把授权编码成供加密使用的 JSON，避免把平台细节写入业务格式。</summary>
        private static string Encode(PvpAgentSettings settings)
        {
            var groups = settings.Profiles.GroupBy(item => item.GroupId).Select(group => new Connection
            {
                profile = group.First(),
                models = group.Select(item => new Choice { id = item.id, model = item.model,
                    mode = item.mode, timeout = item.timeout, plainAnalysis = item.plainAnalysis }).ToArray()
            }).ToArray();
            string json = JsonUtility.ToJson(new Record { version = 3, active = settings.Active.id,
                blackId = settings.BlackId, whiteId = settings.WhiteId,
                connections = groups, enabled = settings.Enabled });
            if (Encoding.UTF8.GetByteCount(json) > RecordSizeLimit)
            {
                throw new InvalidOperationException("配置过多，请先删除未使用的模型");
            }
            return json;
        }

        /// <summary>验证解密后的版本、模型和授权，再创建可供业务使用的设置。</summary>
        private static PvpAgentSettings Decode(string json)
        {
            if (Encoding.UTF8.GetByteCount(json) > RecordSizeLimit)
            {
                throw new InvalidOperationException("Agent 配置超出尺寸限制");
            }

            var settings = new PvpAgentSettings();
            Record record = JsonUtility.FromJson<Record>(json);
            if (record != null && record.version == 3 && record.connections != null)
            {
                record.profiles = record.connections.SelectMany(group => group.models.Select(choice =>
                {
                    var item = group.profile.Copy();
                    item.providerId = group.profile.GroupId;
                    item.id = choice.id;
                    item.model = choice.model;
                    item.mode = choice.mode;
                    if (choice.timeout > 0)
                    {
                        item.timeout = choice.timeout;
                    }
                    item.plainAnalysis = choice.plainAnalysis;
                    return item;
                })).ToArray();
                record.version = 2;
            }
            if (record != null && record.version == 2 && record.enabled && record.profiles != null &&
                settings.Select(new System.Collections.Generic.List<AgentProfile>(record.profiles), record.active, out _))
            {
                settings.BindSeats(record.blackId, record.whiteId);
                settings.MergeConnections();
                return settings;
            }
            if (record == null || record.version != 1 || !settings.TrySet(record.key, record.model, record.enabled, out _))
            {
                throw new InvalidOperationException("Agent 配置格式无效");
            }

            return settings;
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        /// <summary>从浏览器开始一次存储操作，逐帧等待事务完成并在读取后清除临时结果。</summary>
        private static async RevTask<string> Exchange(string operation, string slot, string json)
        {
            int id = RevGame_BeginAgentStorage(operation, slot, json);
            byte[] buffer = new byte[RecordSizeLimit];
            try
            {
                int status;
                while ((status = RevGame_PollAgentStorage(id, buffer, buffer.Length)) == -2)
                {
                    await RevTask.Yield();
                }

                if (status < -1 || status > buffer.Length)
                {
                    throw new InvalidOperationException("浏览器加密存储不可用");
                }

                return status < 0 ? null : Encoding.UTF8.GetString(buffer, 0, status);
            }
            finally
            {
                Array.Clear(buffer, 0, buffer.Length);
                RevGame_ReleaseAgentStorage(id);
            }
        }

        /// <summary>把操作及其输入交给浏览器并返回本次操作编号。</summary>
        [DllImport("__Internal")]
        private static extern int RevGame_BeginAgentStorage(string operation, string slot, string json);

        /// <summary>返回 UTF-8 长度，-1 表示无记录，-2 表示等待，-3 表示失败。</summary>
        [DllImport("__Internal")]
        private static extern int RevGame_PollAgentStorage(int id, [Out] byte[] buffer, int capacity);

        /// <summary>归还浏览器端本次回执，包括可能持有的明文缓冲。</summary>
        [DllImport("__Internal")]
        private static extern void RevGame_ReleaseAgentStorage(int id);
#else
        /// <summary>在原生宿主提交或读取密文，PlayerPrefs 只持有 Base64 编码的加密结果。</summary>
        private static RevTask<string> Exchange(string operation, string slot, string json)
        {
            if (operation == "clear")
            {
                PlayerPrefs.DeleteKey(slot);
                PlayerPrefs.Save();
#if UNITY_ANDROID && !UNITY_EDITOR
                RemoveAndroidKeys(slot);
#endif
                return RevTask<string>.FromResult(null);
            }

            bool save = operation == "save";
            if (!save && !PlayerPrefs.HasKey(slot))
            {
                return RevTask<string>.FromResult(null);
            }

            string stored = save ? "" : PlayerPrefs.GetString(slot);
            if (stored.Length > RecordSizeLimit)
            {
                throw new InvalidOperationException("Agent 密文超出尺寸限制");
            }

            byte[] input = save ? Encoding.UTF8.GetBytes(json) : Convert.FromBase64String(stored);
            byte[] output = null;
            try
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                output = TransformAndroid(input, save, slot);
#else
                output = TransformWindows(input, save);
#endif
                if (!save)
                {
                    return RevTask<string>.FromResult(Encoding.UTF8.GetString(output));
                }

                PlayerPrefs.SetString(slot, Convert.ToBase64String(output));
                PlayerPrefs.Save();
                return RevTask<string>.FromResult(null);
            }
            finally
            {
                Array.Clear(input, 0, input.Length);
                if (output != null)
                {
                    Array.Clear(output, 0, output.Length);
                }
            }
        }
#endif

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        /// <summary>在 AI 对战接入中保存或提交数据块用到的数据。</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Blob
        {
            /// <summary>保存长度，供 AI 对战接入读取。</summary>
            public int Length;
            /// <summary>保存数据，供 AI 对战接入读取。</summary>
            public IntPtr Data;
        }
        /// <summary>使用 Windows 当前用户的 DPAPI 保护输入。</summary>
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptProtectData(ref Blob input, string description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
        /// <summary>用 Windows 当前用户的 DPAPI 验证并解密。</summary>
        [DllImport("crypt32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
        /// <summary>释放 DPAPI 返回的系统缓冲。</summary>
        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);
#endif

        /// <summary>原生输入由本方法分配/清零/释放，系统输出必须LocalFree，不能混用FreeHGlobal。</summary>
        private static byte[] TransformWindows(byte[] bytes, bool protect)
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            var input = new Blob { Length = bytes.Length, Data = Marshal.AllocHGlobal(bytes.Length) };
            Blob output = default;
            try
            {
                Marshal.Copy(bytes, 0, input.Data, bytes.Length);
                // 仅禁止弹窗，不设置LOCAL_MACHINE，确保密文归当前用户而不是同机所有用户。
                bool ok = protect
                    ? CryptProtectData(ref input, "RevGame DeepSeek", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
                if (!ok)
                {
                    throw new InvalidOperationException("Windows本地凭据保护失败");
                }
                var result = new byte[output.Length];
                Marshal.Copy(output.Data, result, 0, result.Length);
                return result;
            }
            finally
            {
                for (int i = 0; i < input.Length; i++)
                {
                    Marshal.WriteByte(input.Data, i, 0);
                }
                Marshal.FreeHGlobal(input.Data);
                if (output.Data != IntPtr.Zero)
                {
                    for (int i = 0; i < output.Length; i++)
                    {
                        Marshal.WriteByte(output.Data, i, 0);
                    }
                    LocalFree(output.Data);
                }
            }
#else
            throw new PlatformNotSupportedException("本地凭据保护当前仅支持Windows");
#endif
        }
    }
}
