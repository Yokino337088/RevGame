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

        /// <summary>读取可显示的元数据，坏档跳过。新结算在最前面。</summary>
        public static List<DuelReplayInfo> List()
        {
            var entries = new List<DuelReplayInfo>();
            if (!Directory.Exists(DirectoryPath))
            {
                return entries;
            }
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in Directory.EnumerateFiles(DirectoryPath, "*" + Extension + "*"))
            {
                string name = Path.GetFileName(file);
                if (!name.EndsWith(Extension, StringComparison.Ordinal) && !name.EndsWith(Extension + ".bak", StringComparison.Ordinal))
                {
                    continue;
                }
                string id = name.Substring(0, name.IndexOf('.'));
                if (!Guid.TryParseExact(id, "N", out _) || !keys.Add(id))
                {
                    continue;
                }
                DuelReplayInfo info = TryReadHeader(FilePath(id), id) ?? TryReadHeader(FilePath(id) + ".bak", id);
                if (info != null)
                {
                    entries.Add(info);
                }
            }
            entries.Sort((a, b) => b.endedUtc != a.endedUtc ? b.endedUtc.CompareTo(a.endedUtc) : string.CompareOrdinal(a.id, b.id));
            return entries;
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
