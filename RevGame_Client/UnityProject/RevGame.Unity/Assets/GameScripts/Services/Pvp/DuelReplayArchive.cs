using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Revolution;
using UnityEngine;

namespace RevGame.Pvp.Duel
{
    /// <summary>本地索引记录。只含播放列表需要的事实，帧命令在选择后再读取。</summary>
    [Serializable]
    internal sealed class DuelReplayInfo
    {
        /// <summary>本地容器格式版本。</summary>
        public int version = 1;
        /// <summary>同一结算重复保存使用的稳定文件键。</summary>
        public string id;
        /// <summary>权威终局确认的 UTC 时间。</summary>
        public long endedUtc;
        /// <summary>保存者座位，1 为黑，2 为白。</summary>
        public int seat;
        /// <summary>原生终局，1 黑胜、2 白胜、3 平局。</summary>
        public int result;
        /// <summary>最后一个确认的逻辑帧。</summary>
        public int frames;
        /// <summary>最后一帧完整状态指纹。</summary>
        public int hash;
        /// <summary>结算时的黑方昵称。</summary>
        public string black;
        /// <summary>结算时的白方昵称。</summary>
        public string white;

        /// <summary>从保存者视角换算胜负文案。</summary>
        public string Outcome => result == 3 ? "平局" : result == seat ? "胜利" : "落败";

        /// <summary>本轮目录的显示缓存，绝不写入回放文件。滚出首屏的条目等真正显示时才格式化。</summary>
        [NonSerialized] private string _timeLabel;

        /// <summary>仅使用已校验的数字和固定格式，原生端可以在发布目录前算好本地时间。</summary>
        internal string TimeLabel()
        {
            if (_timeLabel == null)
            {
                var date = new DateTime(endedUtc, DateTimeKind.Utc).ToLocalTime();
                var duration = TimeSpan.FromMilliseconds((long)frames * DuelConfig.FrameMs);
                var culture = System.Globalization.CultureInfo.InvariantCulture;
                _timeLabel = date.ToString("yyyy-MM-dd HH:mm", culture) + "    " + Outcome + "    " +
                    duration.ToString(@"hh\:mm\:ss", culture);
            }
            return _timeLabel;
        }
    }

    /// <summary>经过容器校验的回放和结算信息，交给独立播放实例。</summary>
    internal sealed class DuelReplayArchive
    {
        /// <summary>供列表和 HUD 使用的结算信息。</summary>
        public DuelReplayInfo Info { get; }
        /// <summary>原格式的权威帧命令流。</summary>
        public DuelReplay Replay { get; }

        /// <summary>关联同一次终局的头和帧数据。</summary>
        public DuelReplayArchive(DuelReplayInfo info, DuelReplay replay)
        {
            Info = info;
            Replay = replay;
        }
    }

    /// <summary>每局写一个原子文件。首行可独立读取，滚动列表不加载所有帧。</summary>
    internal static class DuelReplayStore
    {
        /// <summary>文件后缀，与同目录的框架备份和临时文件区分。</summary>
        private const string Extension = ".rvduel";
        /// <summary>首行字符上限，避免损坏文件把帧体当元数据读完。</summary>
        private const int HeaderLimit = 4096;
        /// <summary>仅开发验收配发的独立目录，默认读取玩家目录。</summary>
        internal static string TestDirectory { get; set; }
        /// <summary>Unity 为当前设备和应用分配的本地存档子目录。</summary>
        private static string DirectoryPath => TestDirectory ?? Path.Combine(Application.persistentDataPath, "DuelReplays");

        /// <summary>将头部和原始帧格式组成单文件，读回一致后由 RevFileSave 提交。</summary>
        public static void Save(DuelReplayArchive archive)
        {
            ValidateInfo(archive.Info, archive.Info.id);
            string encoded = JsonUtility.ToJson(archive.Info) + "\n" + Convert.ToBase64String(archive.Replay.Serialize());
            RevFileSave.Write(FilePath(archive.Info.id), encoded, value =>
            {
                if (!string.Equals(value, encoded, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("决斗回放写入校验失败");
                }
            });
        }

        /// <summary>同步调用方与分帧入口共用相同的头部校验、备份回退和排序。</summary>
        public static List<DuelReplayInfo> List()
        {
            return ReadIndex(DirectoryPath, null);
        }

        /// <summary>路径在主线程取得。原生端在工作线程读目录和有限长度的首行，WebGL 使用分帧枚举。</summary>
        internal static async RevTask<List<DuelReplayInfo>> ListAsync(Func<bool> current)
        {
            string folder = DirectoryPath;
#if !UNITY_WEBGL || UNITY_EDITOR
            var read = new IndexRead();
            if (System.Threading.ThreadPool.QueueUserWorkItem(read.Run, folder))
            {
                while (!read.Done)
                {
                    await RevTask.Yield();
                    if (!current())
                    {
                        read.Cancelled = true;
                        return null;
                    }
                }
                if (read.Error != null)
                {
                    throw read.Error;
                }
                return read.Items;
            }
#endif
            var entries = new List<DuelReplayInfo>();
            double start = Time.realtimeSinceStartupAsDouble;
            foreach (var info in Headers(folder))
            {
                if (info != null)
                {
                    entries.Add(info);
                }
                if (Time.realtimeSinceStartupAsDouble - start >= .0015)
                {
                    await RevTask.Yield();
                    if (!current())
                    {
                        return null;
                    }
                    start = Time.realtimeSinceStartupAsDouble;
                }
            }
            Sort(entries);
            return entries;
        }

        /// <summary>工作线程不访问面板和 Unity 对象，完成标志最后发布。取消只作用于本次读取。</summary>
        private sealed class IndexRead
        {
            /// <summary>本轮关闭后不再继续读取下一条。</summary>
            internal volatile bool Cancelled;
            /// <summary>完成后主线程才允许读取结果和错误。</summary>
            internal volatile bool Done;
            /// <summary>通过校验的索引列表。</summary>
            internal List<DuelReplayInfo> Items;
            /// <summary>保留原始错误供主线程提示。</summary>
            internal Exception Error;

            /// <summary>仅解码纯数据类型的字符串首行，不解析帧体。</summary>
            internal void Run(object folder)
            {
                try
                {
                    Items = ReadIndex((string)folder, this);
                    if (Items != null)
                    {
                        // 只准备首屏和缓冲行，避免第一次时区初始化与列表克隆挤在一帧。
                        for (int i = 0; i < Math.Min(Items.Count, 6) && !Cancelled; i++)
                        {
                            Items[i].TimeLabel();
                        }
                    }
                }
                catch (Exception error)
                {
                    Error = error;
                }
                finally
                {
                    Done = true;
                }
            }
        }

        /// <summary>读完所有有效文件再排序，取消时直接放弃临时列表。</summary>
        private static List<DuelReplayInfo> ReadIndex(string folder, IndexRead read)
        {
            var entries = new List<DuelReplayInfo>();
            foreach (var info in Headers(folder))
            {
                if (read != null && read.Cancelled)
                {
                    return null;
                }
                if (info != null)
                {
                    entries.Add(info);
                }
            }
            Sort(entries);
            return entries;
        }

        /// <summary>新结算排在最前面，同刻结算按原键顺序显示。</summary>
        private static void Sort(List<DuelReplayInfo> entries)
        {
            entries.Sort((a, b) => b.endedUtc != a.endedUtc ? b.endedUtc.CompareTo(a.endedUtc) : string.CompareOrdinal(a.id, b.id));
        }

        /// <summary>只有通过 GUID 检查的文件名才能构造路径。无效项也交还控制权，避免坏档目录吞掉帧预算。</summary>
        private static IEnumerable<DuelReplayInfo> Headers(string folder)
        {
            if (!Directory.Exists(folder))
            {
                yield break;
            }
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in Directory.EnumerateFiles(folder, "*" + Extension + "*"))
            {
                string name = Path.GetFileName(file);
                if (!name.EndsWith(Extension, StringComparison.Ordinal) && !name.EndsWith(Extension + ".bak", StringComparison.Ordinal))
                {
                    yield return null;
                    continue;
                }
                string id = name.Substring(0, name.IndexOf('.'));
                if (!Guid.TryParseExact(id, "N", out _) || !keys.Add(id))
                {
                    yield return null;
                    continue;
                }
                string path = Path.Combine(folder, id + Extension);
                yield return TryReadHeader(path, id) ?? TryReadHeader(path + ".bak", id);
            }
        }

        /// <summary>按本地键读取、校验版本和终局指纹。主档及备份都无法播放时，保留已知的不兼容原因。</summary>
        public static DuelReplayArchive Load(string id)
        {
            string path = FilePath(id);
            // 限制磁盘输入后再交由框架尝试主档与备份。
            EnsureBoundedFile(path);
            EnsureBoundedFile(path + ".bak");
            DuelReplayRulesMismatchException mismatch = null;
            try
            {
                return RevFileSave.Read(path, text =>
                {
                    try
                    {
                        return DecodeArchive(text, id);
                    }
                    catch (DuelReplayRulesMismatchException error)
                    {
                        mismatch ??= error;
                        throw;
                    }
                }, out _);
            }
            catch (InvalidDataException) when (mismatch != null)
            {
                // 框架仍可尝试同版备份。仅在备份也不可用时，把旧录像的明确原因还给列表。
                throw new InvalidDataException(mismatch.Message, mismatch);
            }
        }

        /// <summary>验证完整存档的首行、帧字节及末帧是否对应同一次结算。</summary>
        private static DuelReplayArchive DecodeArchive(string text, string id)
        {
            int newline = text.IndexOf('\n');
            if (newline <= 0 || newline > HeaderLimit)
            {
                throw new InvalidDataException("决斗回放头无效");
            }
            DuelReplayInfo info = DecodeHeader(text.Substring(0, newline), id);
            DuelReplay replay;
            try
            {
                replay = DuelReplay.Deserialize(Convert.FromBase64String(text.Substring(newline + 1)));
            }
            catch (FormatException error)
            {
                throw new InvalidDataException("决斗回放帧体编码无效", error);
            }
            if (replay.FrameCount != info.frames || replay.LastHash != info.hash)
            {
                throw new InvalidDataException("决斗回放与结算帧不匹配");
            }
            return new DuelReplayArchive(info, replay);
        }

        /// <summary>路径只接受应用生成的 GUID，列表的展示文本不会参与路径拼接。</summary>
        private static string FilePath(string id)
        {
            if (!Guid.TryParseExact(id, "N", out _))
            {
                throw new InvalidDataException("决斗回放编号无效");
            }
            return Path.Combine(DirectoryPath, id + Extension);
        }

        /// <summary>按原始帧体最大长度加上 Base64 和头部开销限流。</summary>
        private static void EnsureBoundedFile(string path)
        {
            if (File.Exists(path) && new FileInfo(path).Length > 2L * DuelReplay.MaxRecordedFrames * 20 + 16384)
            {
                throw new InvalidDataException("决斗回放文件过大");
            }
        }

        /// <summary>只读取首行，坏档交给备份或从列表略过。</summary>
        private static DuelReplayInfo TryReadHeader(string path, string id)
        {
            try
            {
                using var reader = new StreamReader(path);
                var head = new StringBuilder();
                for (int i = 0; i <= HeaderLimit; i++)
                {
                    int next = reader.Read();
                    if (next == '\n')
                    {
                        return DecodeHeader(head.ToString(), id);
                    }
                    if (next < 0)
                    {
                        break;
                    }
                    head.Append((char)next);
                }
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException)
            {
                return null;
            }
            return null;
        }

        /// <summary>从 JSON 构造列表值，并统一以存档错误反馈非法字段。</summary>
        private static DuelReplayInfo DecodeHeader(string text, string id)
        {
            try
            {
                DuelReplayInfo info = JsonUtility.FromJson<DuelReplayInfo>(text);
                ValidateInfo(info, id);
                return info;
            }
            catch (ArgumentException error)
            {
                throw new InvalidDataException("决斗回放头无法读取", error);
            }
        }

        /// <summary>校验索引与请求的文件键、时间、座位和长度在合同范围内。</summary>
        private static void ValidateInfo(DuelReplayInfo info, string id)
        {
            if (info == null || info.version != 1 || info.id != id || info.endedUtc <= 0 ||
                info.endedUtc > DateTime.MaxValue.Ticks || info.seat < 1 || info.seat > 2 ||
                info.result < 1 || info.result > 3 || info.frames < 1 || info.frames > DuelReplay.MaxRecordedFrames ||
                info.black == null || info.black.Length > 96 || info.white == null || info.white.Length > 96)
            {
                throw new InvalidDataException("决斗回放信息不完整");
            }
        }
    }
}
