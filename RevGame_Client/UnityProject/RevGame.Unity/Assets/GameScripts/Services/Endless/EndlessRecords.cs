using System;
using System.Collections.Generic;
using System.IO;
using Revolution;
using UnityEngine;
namespace RevGame.Endless
{
    /// <summary>
    /// 只保存本地个人记录和横向图鉴，不给六章增加永久攻血。记录按规则版本/难度/每日种子分开。
    /// 相同runId只更新最大已记账收益，反复结算、继续后失败不会重发旧巡回奖励。
    /// </summary>
    [Serializable]
    public sealed class EndlessRecordBook
    {
        /// <summary>保存版本，供无尽对局读取；保存进化遮罩，供无尽对局读取；保存皮肤遮罩，供无尽对局读取。</summary>
        public int version = 1, evolutionMask, skinMask = 1;
        /// <summary>收集无尽对局当前使用的记录条目。</summary>
        public List<EndlessRecord> records = new List<EndlessRecord>();
        /// <summary>保存最优依难度的一组值，由无尽对局按索引使用。</summary>
        public EndlessRecord[] bestByDifficulty = new EndlessRecord[3];
    }
    /// <summary>集中处理无尽模式记录，供无尽对局调用。</summary>
    [Serializable]
    public sealed class EndlessRecord
    {
        /// <summary>保存运行标识，供无尽对局读取；保存标题，供无尽对局读取。</summary>
        public string runId, title;
        /// <summary>保存版本，供无尽对局读取；保存难度，供无尽对局读取；保存随机种子，供无尽对局读取；保存循环，供无尽对局读取；保存击杀，供无尽对局读取。</summary>
        public int version, difficulty, seed, circuits, kills;
        /// <summary>单位为秒。</summary>
        public float seconds;
        /// <summary>保存积分，供无尽对局读取。</summary>
        public long score;
    }
    /// <summary>集中处理无尽模式服务，供无尽对局调用。</summary>
    public sealed partial class EndlessService
    {
        /// <summary>查找记录文件名称时使用的固定键值。</summary>
        private const string RecordFileName = "endless-records-v1.json";
        /// <summary>本局最近一次战绩记账失败，重新记账或切换棋局后清除。</summary>
        public bool RecordSavePending { get; private set; }

        /// <summary>读取记录，并通过输出参数带回本次判断所需的结果。</summary>
        public static EndlessRecordBook ReadRecords()
        {
            return ReadRecords(Path.Combine(Application.persistentDataPath, RecordFileName), out _);
        }

        /// <summary>读取记录，并通过输出参数带回本次判断所需的结果。</summary>
        private static EndlessRecordBook ReadRecords(string path, out bool fromBackup)
        {
            if (!RevFileSave.Exists(path))
            {
                fromBackup = false;
                return new EndlessRecordBook();
            }
            return RevFileSave.Read(path, DecodeRecords, out fromBackup);
        }

        /// <summary>解码记录。</summary>
        private static EndlessRecordBook DecodeRecords(string json)
        {
            var book = JsonUtility.FromJson<EndlessRecordBook>(json);
            if (book == null || book.records == null || book.records.Exists(record => record == null || string.IsNullOrEmpty(record.runId)))
            {
                throw new InvalidDataException("无尽战绩结构不兼容");
            }
            return book;
        }

        /// <summary>按本局标识更新已结算成绩。重复记账合并同一记录，失败保留待保存状态。</summary>
        private void RecordProgress()
        {
            if (Isolated)
            {
                return;
            }
            try
            {
                string path = Path.Combine(_saveDirectory, RecordFileName);
                EndlessRecordBook book = ReadRecords(path, out bool fromBackup);
                EndlessRecord record = book.records.Find(item => item.runId == Run.runId);
                if (record == null)
                {
                    record = new EndlessRecord
                    {
                        runId = Run.runId, version = Run.version, difficulty = Run.difficulty, seed = Run.seed
                    };
                    book.records.Add(record);
                }
                record.score = Math.Max(record.score, Run.bankedScore);
                record.seconds = Math.Max(record.seconds, Run.seconds);
                record.circuits = Math.Max(record.circuits, Run.completedCircuits);
                record.kills = Math.Max(record.kills, Run.kills + Run.invaderKills);
                int leading = Run.formation;
                for (int i = 0; i < 6; i++)
                {
                    if (Run.damage[i] > Run.damage[leading])
                    {
                        leading = i;
                    }
                    if (Run.evolved[i])
                    {
                        book.evolutionMask |= 1 << i;
                    }
                }
                record.title = Run.evolved[leading] ? EndlessConfig.Route(leading).Evolution : EndlessConfig.Route(leading).Name + "棋手";
                if (book.bestByDifficulty == null || book.bestByDifficulty.Length != 3)
                {
                    book.bestByDifficulty = new EndlessRecord[3];
                }
                EndlessRecord best = book.bestByDifficulty[Run.difficulty];
                if (best == null || record.score > best.score || (Run.difficulty == 2 && best.seed != Run.seed))
                {
                    book.bestByDifficulty[Run.difficulty] = record;
                }
                book.skinMask |= 1 << Math.Min(3, Run.completedCircuits);
                // 本地只保留有限场次，不让“无限局数”成为无限历史内存；每种难度最高分优先保留。
                book.records.Sort((a, b) => b.score.CompareTo(a.score));
                while (book.records.Count > N("RecordLimit"))
                {
                    book.records.RemoveAt(book.records.Count - 1);
                }
                string json = JsonUtility.ToJson(book);
                RevFileSave.Write(path, json, value =>
                {
                    if (DecodeRecords(value).records.Count != book.records.Count)
                    {
                        throw new InvalidDataException("本地纪录写入校验失败");
                    }
                }, fromBackup);
                RecordSavePending = false;
            }
            catch (Exception error)
            {
                RecordSavePending = true;
                Run.scoreStopped = true;
                Run.error = "纪录保存失败，停止新增计分：" + error.Message;
            }
        }
    }
}
