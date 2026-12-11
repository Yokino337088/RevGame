using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using RevGame.Core;
using Revolution;
using UnityEngine;

namespace RevGame.Services
{
    /// <summary>按章节管理尚未结案的远征续档。文件存取交给 RevFileSave，隔离游玩仅读写本实例的内存。</summary>
    internal sealed class CampaignCheckpointStore
    {
        /// <summary>仅为本次隔离会话持有编码快照，防止测试对象原地变更已提交数据。</summary>
        private readonly Dictionary<int, string> _testFiles = new Dictionary<int, string>();

        /// <summary>只读选关结果。没有可续挑战和文件损坏分开，损坏时仍可由玩家确认重新开始。</summary>
        internal sealed class Slot
        {
            /// <summary>对应开局的实际回合状态。不存在、已结案和损坏时为空。</summary>
            public CampaignRoundCheckpoint checkpoint;
            /// <summary>本次独立挑战的身份，结案时防止误清另一趟挑战。</summary>
            public string attempt;
            /// <summary>本次实际由后备文件读取。下一次写入保留可用备份。</summary>
            public bool fromBackup;
            /// <summary>主档和备份均无法读取时为真。</summary>
            public bool damaged;
        }

        /// <summary>独立于剧情和历史通关记录的文件内容。结案记录没有可续回合。</summary>
        [Serializable]
        private sealed class Record
        {
            /// <summary>明示布局版本，不能用 JSON 默认零值代替旧版迁移。</summary>
            public int version = 1;
            /// <summary>文件中的章节号必须和槽一致。</summary>
            public int chapter;
            /// <summary>本次挑战的唯一身份。</summary>
            public string attempt;
            /// <summary>已完成的挑战写入终态，可区分“没有挑战”和“主档丢了需试后备”。</summary>
            public bool finished;
            /// <summary>未完成时保存的准备回合。</summary>
            public CampaignRoundCheckpoint checkpoint;
        }

        /// <summary>沿用项目文件的正文加摘要封套，能够识别截断或意外写坏的正文。</summary>
        [Serializable]
        private sealed class Envelope
        {
            /// <summary>序列化的章节记录。</summary>
            public string payload;
            /// <summary>正文 UTF-8 字节的 SHA-256。</summary>
            public string checksum;
        }

        /// <summary>仅在选关或清理时读一次槽。损坏内容保留在原处，退出弹窗也不会覆盖。</summary>
        internal Slot Read(int chapter, bool isolated)
        {
            string path = PathFor(chapter);
            try
            {
                if (isolated)
                {
                    return _testFiles.TryGetValue(chapter, out string text) ? Describe(Decode(text, chapter), false) : new Slot();
                }
                if (!RevFileSave.Exists(path))
                {
                    return new Slot();
                }
                Record record = RevFileSave.Read(path, text => Decode(text, chapter), out bool backup);
                return Describe(record, backup);
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                return new Slot { damaged = true };
            }
        }

        /// <summary>保存已交付的备战回合。调用方在重试成功前继续允许从上一次好档恢复。</summary>
        internal void Save(string attempt, CampaignRoundCheckpoint checkpoint, bool isolated, bool preserveBackup)
        {
            Write(new Record { chapter = checkpoint.chapter, attempt = attempt, checkpoint = checkpoint },
                isolated, preserveBackup);
        }

        /// <summary>只封存本次已赢下主将的挑战。主档与备份都记为完成，回退时也不会复活通关前的旧档。</summary>
        internal void Complete(int chapter, string attempt, bool isolated)
        {
            Slot prior = Read(chapter, isolated);
            if (prior.attempt != attempt)
            {
                return;
            }
            var record = new Record { chapter = chapter, attempt = attempt, finished = true };
            Write(record, isolated, false);
            if (!isolated)
            {
                // 第二次原子替换把已结案的主档滚进 .bak。网页写回也仍走框架的持久目录通知。
                Write(record, false, false);
            }
        }

        /// <summary>把有效文件转为选关能理解的续档状态，无需将历史成功标记当作准备回合。</summary>
        private static Slot Describe(Record record, bool backup)
        {
            return record.finished ? new Slot() : new Slot
            {
                attempt = record.attempt, checkpoint = record.checkpoint, fromBackup = backup
            };
        }

        /// <summary>生成、校验完整值后再提交。隔离回归不打开正式文件。</summary>
        private void Write(Record record, bool isolated, bool preserveBackup)
        {
            string payload = JsonUtility.ToJson(record);
            string text = JsonUtility.ToJson(new Envelope { payload = payload, checksum = Digest(payload) });
            if (isolated)
            {
                Decode(text, record.chapter);
                _testFiles[record.chapter] = text;
                return;
            }
            RevFileSave.Write(PathFor(record.chapter), text, value => Decode(value, record.chapter), preserveBackup);
        }

        /// <summary>先核对封套、版本和槽身份，再交由战斗规则验证独立棋盘。无效文件可以由 RevFileSave 尝试备份。</summary>
        private static Record Decode(string text, int chapter)
        {
            Envelope envelope = JsonUtility.FromJson<Envelope>(text);
            if (envelope == null || string.IsNullOrEmpty(envelope.payload) ||
                !string.Equals(envelope.checksum, Digest(envelope.payload), StringComparison.Ordinal))
            {
                throw new InvalidDataException("远征存档正文不完整");
            }
            Record record = JsonUtility.FromJson<Record>(envelope.payload);
            if (record == null || record.version != 1 || record.chapter != chapter ||
                !Guid.TryParseExact(record.attempt, "N", out _))
            {
                throw new InvalidDataException("远征存档的版本、章节或挑战身份不符");
            }
            if (!record.finished)
            {
                if (record.checkpoint == null || record.checkpoint.chapter != chapter)
                {
                    throw new InvalidDataException("回合与章节存档槽不一致");
                }
                BattleService.ValidateCampaignRound(record.checkpoint);
            }
            return record;
        }

        /// <summary>每章独立文件名。章节范围来自游戏定义，不接收外部路径。</summary>
        private static string PathFor(int chapter)
        {
            if (chapter < 1 || chapter > Consts.ChapterCount)
            {
                throw new ArgumentOutOfRangeException(nameof(chapter));
            }
            return Path.Combine(Application.persistentDataPath, "campaign", $"chapter-{chapter}.json");
        }

        /// <summary>计算正文内容摘要，以 Base64 存放。</summary>
        private static string Digest(string payload)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(payload)));
        }
    }
}
