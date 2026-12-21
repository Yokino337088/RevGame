#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using Revolution;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using RevGame.Core;
using RevGame.Pieces;
using UnityEngine;

namespace RevGame.Endless
{
    /// <summary>本部分集中实现无尽模式服务中的 ECS 检查相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class EndlessService
    {
        /// <summary>用独立临时目录验证写入门禁、满池落盘、主备档恢复与战绩读取，退出前清理测试文件。</summary>
        public static object CheckSaveRecovery()
        {
            string directory = Path.Combine(Path.GetTempPath(), "RevGame-Endless-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var checks = new List<string>();
            try
            {
                using var source = new EndlessService(directory);
                using var restored = new EndlessService(directory);
                source.Begin(0, 0, 1101, false);
                string path = Path.Combine(directory, RunFileName);
                string backup = path + ".bak";
                source.Run.score = 80;
                Check(source.Save(), "真实写出第一份无尽快照", checks);
                source.Run.score = 120;
                Check(source.Save(), "第二次保存生成上一份备份", checks);
                string savedBackup = File.ReadAllText(backup);
                Check(restored.Restore(false) && restored.Run.score == 120, "主档有效时恢复最新棋局", checks);

                // 模拟首屏未就绪时的后台写入，再丢弃候选。主档和备份都应保留原始字节。
                string savedMain = File.ReadAllText(path);
                using (var candidate = new EndlessService(directory))
                {
                    candidate.Begin(1, 0, 1103, deferFirstSave: true);
                    Check(!candidate.Save(), "无尽候选局在首屏交割前拒绝写入", checks);
                }
                Check(File.ReadAllText(path) == savedMain && File.ReadAllText(backup) == savedBackup,
                    "放弃候选局时旧续档和备份均保留", checks);

                File.WriteAllText(path, "{}");
                Check(restored.Restore(false) && restored.Run.score == 80 && restored.Run.seed == 1101
                    && restored.Run.runId == source.Run.runId && restored.PlayerCount() == source.PlayerCount()
                    && restored.Run.random == source.Run.random && restored.Run.hand.Count == source.Run.hand.Count,
                    "主档校验失败时从备份恢复同一局的比分、棋子、随机源和手牌", checks);
                Check(File.ReadAllText(path) == "{}" && File.ReadAllText(backup) == savedBackup, "恢复读取保留原始文件", checks);
                Check(restored.Save() && File.ReadAllText(backup) == savedBackup, "恢复后的首笔保存保留有效备份", checks);
                File.Delete(path);
                Check(RevFileSave.Exists(path) && restored.Restore(false) && restored.Run.score == 80, "只有备份时仍有可继续的棋局", checks);

                // 让主档通过校验和，却因棋盘冲突无法提交。备份必须通过完整的模型预检。
                var invalid = Decode(savedBackup);
                invalid.units[1].x = invalid.units[0].x;
                invalid.units[1].y = invalid.units[0].y;
                string payload = JsonUtility.ToJson(invalid);
                File.WriteAllText(path, JsonUtility.ToJson(new Envelope { payload = payload, checksum = Digest(payload) }));
                Check(restored.Restore(false) && restored.Run.score == 80, "主档模型非法时仍可使用备份", checks);
                File.WriteAllText(backup, "{}");
                EndlessRun current = restored.Run;
                Check(!restored.Restore(false) && ReferenceEquals(restored.Run, current) && File.ReadAllText(backup) == "{}",
                    "双档损坏时拒绝继续，并保留现有模型和备份文件", checks);

                string records = Path.Combine(directory, RecordFileName);
                source.Run.bankedScore = 42;
                source.RecordProgress();
                source.Run.bankedScore = 64;
                source.RecordProgress();
                Check(ReadRecords(records, out _).records[0].score == 64, "战绩优先读取有效主档", checks);
                string recordBackup = File.ReadAllText(records + ".bak");
                File.WriteAllText(records, "{\"records\":[null]}");
                Check(ReadRecords(records, out bool fromBackup).records[0].score == 42 && fromBackup, "战绩结构损坏时读取备份", checks);
                source.RecordProgress();
                Check(ReadRecords(records, out _).records[0].score == 64 && File.ReadAllText(records + ".bak") == recordBackup,
                    "战绩恢复后重新保存仍保留有效备份", checks);
                File.Delete(records);
                Check(ReadRecords(records, out fromBackup).records[0].score == 42 && fromBackup, "主战绩缺失时仍展示备份", checks);

                EndlessRun legacy = Decode(savedBackup);
                legacy.version = 0;
                legacy.bankedScore = 90;
                payload = JsonUtility.ToJson(legacy);
                string legacyBackup = JsonUtility.ToJson(new Envelope { payload = payload, checksum = Digest(payload) });
                File.WriteAllText(backup, legacyBackup);
                Check(restored.Restore(false) && restored.Run.phase == EndlessPhase.Result
                    && restored.Run.bankedScore == 90 && File.ReadAllText(backup) == legacyBackup,
                    "旧版备份安全结算可识别收益并保留原档", checks);

                // 成功交付后的提交要替换同一续玩槽；无需等待下一次自动保存。
                using var replacement = new EndlessService(directory);
                replacement.Begin(2, 0, 1104, deferFirstSave: true);
                replacement.CommitFirstSave();
                Check(restored.Restore(false) && restored.Run.runId == replacement.Run.runId && restored.Run.formation == 2,
                    "首屏成功后的提交可继续到新局", checks);
                Check(!replacement.DescribeSavedRun(false).Settled, "未结束的新档提供续玩入口", checks);

                // 布阵和整备的倒计时也要等玩家主动继续，避免续档一打开就跳过阵容操作。
                float savedFormationLeft = replacement.Run.formationLeft;
                Check(restored.Restore(false, pauseOnEntry: true) && restored.Run.phase == EndlessPhase.Paused
                    && restored.Run.previousPhase == EndlessPhase.Formation, "自动布阵档在暂停页交付", checks);
                restored.Tick(0.5f);
                Check(restored.Run.formationLeft == savedFormationLeft && restored.Pause()
                    && restored.Run.phase == EndlessPhase.Formation, "布阵倒计时只在确认继续后恢复", checks);
                replacement.Run.phase = EndlessPhase.Preparation;
                Check(replacement.Save() && restored.Restore(false, pauseOnEntry: true) && restored.Run.phase == EndlessPhase.Paused
                    && restored.Run.previousPhase == EndlessPhase.Preparation && restored.Pause()
                    && restored.Run.phase == EndlessPhase.Preparation, "整备档暂停交付并回到原阶段", checks);

                // 战斗中的自动档也要等玩家查看棋盘再推进；保持本局身份、时间与棋心。
                Check(replacement.StartWave() && replacement.Save(), "保存未暂停的战斗快照", checks);
                float savedSeconds = replacement.Run.seconds;
                Check(restored.Restore(false, pauseOnEntry: true) && restored.Run.phase == EndlessPhase.Paused
                    && restored.Run.previousPhase == EndlessPhase.Fighting && restored.Run.runId == replacement.Run.runId,
                    "玩家续玩未暂停的战斗档时先等在暂停页", checks);
                restored.Tick(0.5f);
                Check(restored.Run.seconds == savedSeconds && restored.Run.heart == replacement.Run.heart
                    && restored.Pause() && restored.Run.phase == EndlessPhase.Fighting,
                    "恢复后计时和棋心保持，确认继续回到战斗", checks);

                // 保存结算后，查看摘要必须包含归档分数，而且不改动保存文件。
                replacement.Run.score = 36;
                replacement.Finish();
                string settledFile = File.ReadAllText(path);
                var archive = replacement.DescribeSavedRun(false);
                Check(archive.Settled && archive.Description.Contains("战绩 36") && File.ReadAllText(path) == settledFile,
                    "结束的局提供只读战绩摘要，保留原始结算存档", checks);
                CheckResultSaveRetry(Path.Combine(directory, "blocked-result"), checks);
                CheckHordeSaveSlots(directory, checks);
                CheckFullPoolSaveRecovery(directory, checks);
#if UNITY_EDITOR || UNITY_ANDROID
                CheckIsolatedBackgroundCheckpoints(directory, checks);
#endif
                return new Dictionary<string, object> { ["success"] = true, ["passed"] = checks.Count, ["checks"] = checks };
            }
            finally
            {
                foreach (string file in Directory.GetFiles(directory))
                {
                    File.Delete(file);
                }
                Directory.Delete(directory);
            }
        }

        /// <summary>通过临时磁盘槽验证满池保存、异常读回、主档损坏后的续玩及备份保留。</summary>
        private static void CheckFullPoolSaveRecovery(string directory, List<string> checks)
        {
            using var source = new EndlessService(directory);
            using var restored = new EndlessService(directory);
            string path = Path.Combine(directory, RunFileName);
            string backupPath = path + ".bak";
            source.Begin(1, 0, 1101, deferFirstSave: true);
            source.CommitFirstSave();
            Check(source.StartWave(), "满池续玩夹具沿正式路径开战", checks);
            FillSaveCheckHorde(source);

            source.Run.score = 80;
            Check(source.Save(), "满池首次写入真实磁盘", checks);
            string backup = File.ReadAllText(path);
            source.Run.score = 120;
            Check(source.Save() && File.ReadAllText(backupPath) == backup, "满池新档提交时留下上一份有效备份", checks);
            string main = File.ReadAllText(path);
            Check(restored.Restore(false, pauseOnEntry: true) && restored.Run.score == 120 &&
                restored.Run.phase == EndlessPhase.Paused && restored.Run.runId == source.Run.runId &&
                SameFullHorde(source.Horde, restored.Horde), "满池主档恢复同一局以及每个敌人的槽号和状态", checks);

            // 两份文本都可读且各有正确校验和。故意提交不同的一份，验证读回比较能拒绝这次替换。
            bool rejectedReceipt = false;
            try
            {
                RevFileSave.Write(path, backup, value => VerifySaveReadback(main, value));
            }
            catch (InvalidDataException)
            {
                rejectedReceipt = true;
            }
            Check(rejectedReceipt && File.ReadAllText(path) == main && File.ReadAllText(backupPath) == backup &&
                Directory.GetFiles(directory, "*.tmp").Length == 0, "读回不同快照时拒绝替换、保留两份旧档并清除临时档", checks);

            source.Run.score = -1;
            Check(!source.Save() && source.RunSavePending && source.Run.scoreStopped &&
                File.ReadAllText(path) == main && File.ReadAllText(backupPath) == backup,
                "存档基本信息非法时暂停计分且保留主档和备份", checks);

            File.WriteAllText(path, "{}");
            Check(restored.Restore(false, pauseOnEntry: true) && restored.Run.score == 80 &&
                restored.Run.phase == EndlessPhase.Paused && restored.Run.random == source.Run.random &&
                SameFullHorde(source.Horde, restored.Horde), "满池主档损坏后回退备份并保留随机状态和全部敌人", checks);
            Check(restored.Save() && File.ReadAllText(backupPath) == backup, "满池恢复后的首笔保存保留原有效备份", checks);
            Check(restored.Pause() && restored.Run.phase == EndlessPhase.Fighting, "从满池备份恢复后可确认继续战斗", checks);
#if UNITY_EDITOR
            CheckBackgroundCheckpoints(restored, path, backupPath, backup, checks);
#endif
        }

        /// <summary>测试与计时都沿正式出生入口填满外围槽。任何出生失败立即结束当前检查。</summary>
        private static void FillSaveCheckHorde(EndlessService source)
        {
            for (int slot = 0; slot < source.Horde.Length; slot++)
            {
                if (!source.SpawnHorde())
                {
                    throw new InvalidOperationException("满池存档夹具未完成敌潮出生");
                }
            }
        }

#if UNITY_EDITOR || UNITY_ANDROID
        /// <summary>验证满池内存档在线程池编码，旧快照能交付，显式保存和换局仍遵守原有顺序。</summary>
        private static void CheckIsolatedBackgroundCheckpoints(string directory, List<string> checks)
        {
            string previousIsolatedSave = _isolatedSave;
            string path = Path.Combine(directory, RunFileName);
            string backupPath = path + ".bak";
            string diskBefore = File.ReadAllText(path);
            string backupBefore = File.ReadAllText(backupPath);
            try
            {
                using var source = new EndlessService(directory);
                source.Begin(0, 0, 1101, isolated: true, deferFirstSave: true);
                source.CommitFirstSave();
                Check(source.DebugStress(source.Horde.Length, backgroundCheckpoints: true),
                    "隔离满池压力局显式开启后台内存档", checks);

                source.Run.score = 80;
                string expected = EncodeSave(source.CaptureSaveSnapshot());
                string oldMemory = _isolatedSave;
                source.RequestRunCheckpoint();
                Check(source._checkpointWrite != null && _isolatedSave == oldMemory,
                    "工作线程接单后由主线程决定内存档提交", checks);
                source.Run.score = 90;
                source.Horde[0] = default;
                source.FinishRunCheckpoint();
                Check(_isolatedSave == expected && source._isolatedCheckpointCommits == 1,
                    "后台结果保留提交当下的满池棋局", checks);

                // 显式保存覆盖合并的自动请求，旧工单不能在手动结果之后覆盖续玩槽。
                source.RequestRunCheckpoint();
                source.RequestRunCheckpoint();
                source.Run.score = 100;
                Check(source.Save() && Decode(_isolatedSave).score == 100
                    && source._checkpointWrite == null && !source._checkpointRequested,
                    "显式隔离保存收完旧工单并发布最新快照", checks);
                source.Begin(0, 0, 1102, isolated: true, deferFirstSave: true);
                Check(!source._backgroundIsolatedCheckpoints && source._isolatedCheckpointRequests == 0
                    && File.ReadAllText(path) == diskBefore && File.ReadAllText(backupPath) == backupBefore,
                    "换局清除对照模式，主档与备份原样保留", checks);
            }
            finally
            {
                _isolatedSave = previousIsolatedSave;
            }
        }

        /// <summary>对临时磁盘槽检查后台快照隔离、备份保护、异常回执与显式保存顺序。</summary>
        private static void CheckBackgroundCheckpoints(EndlessService service, string path, string backupPath, string backup, List<string> checks)
        {
            File.WriteAllText(path, "{}");
            Check(service.Restore(false) && service.Run.score == 80, "后台回归先从同一份满池备份恢复", checks);
            service.Run.score = 180;
            string expected = EncodeSave(service.CaptureSaveSnapshot());
            EndlessRun detached = service.CaptureSaveSnapshot();
            // 遍历 Run 的公开字段。以后新增引用容器时，快照仍须持有独立副本。
            foreach (var field in typeof(EndlessRun).GetFields())
            {
                object live = field.GetValue(service.Run);
                if (live != null && !field.FieldType.IsValueType && field.FieldType != typeof(string) &&
                    ReferenceEquals(live, field.GetValue(detached)))
                {
                    throw new InvalidOperationException("后台存档仍共享实时容器：" + field.Name);
                }
            }
            service.RequestRunCheckpoint();
            Check(service._checkpointWrite != null, "原生自动存档已交给后台工作线程", checks);
            service.Run.score = 190;
            service.Run.hand.Clear();
            service.Horde[0] = default;
            service.FinishRunCheckpoint();
            Check(File.ReadAllText(path) == expected && File.ReadAllText(backupPath) == backup,
                "后台仍保存请求时的完整敌潮，并保留恢复所用的备份", checks);

            // 在旧任务仍可能写入时提交手动保存。完成后主档必须是手动保存的更新状态。
            service.RequestRunCheckpoint();
            service.RequestRunCheckpoint();
            service.Run.score = 200;
            Check(service.Save() && Decode(File.ReadAllText(path)).score == 200 && service._checkpointWrite == null &&
                !service._checkpointRequested, "显式保存等待旧任务并覆盖合并请求", checks);

            string recentMain = File.ReadAllText(path);
            string recentBackup = File.ReadAllText(backupPath);
            service.Run.score = -1;
            service.RequestRunCheckpoint();
            service.FinishRunCheckpoint();
            Check(service.RunSavePending && service.Run.scoreStopped &&
                File.ReadAllText(path) == recentMain && File.ReadAllText(backupPath) == recentBackup,
                "后台失败回执在主线程冻结计分并保留主备档", checks);

            service.Run.score = 210;
            service.RequestRunCheckpoint();
            service.Begin(1, 0, 1102, deferFirstSave: true);
            Check(service.Run.seed == 1102 && service._checkpointWrite == null && Decode(File.ReadAllText(path)).score == 210,
                "换局收齐后台任务，候选局首屏前保留旧档", checks);
        }

        /// <summary>真实文件上的满池保存对照。记录主线程调用窗口与从提交到观察到写完的时间，所有文件归临时目录。</summary>
        public static object BenchmarkFullPoolCheckpoints()
        {
            string directory = Path.Combine(Path.GetTempPath(), "RevGame-Endless-Bench-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                using var source = new EndlessService(directory);
                source.Begin(1, 0, 1101, deferFirstSave: true);
                source.CommitFirstSave();
                if (!source.StartWave())
                {
                    throw new InvalidOperationException(source.LastError);
                }
                source.Run.nextId = 100;
                source.Run.laneCursor = 0;
                FillSaveCheckHorde(source);
                const int samples = 96;
                const int warmups = 3;
                double millisecondsPerTick = 1000d / Stopwatch.Frequency;
                var synchronous = new double[samples];
                var foreground = new double[samples];
                var observedCommit = new double[samples];
                for (int round = -warmups; round < samples; round++)
                {
                    // 每对交换先后，快照内容和磁盘目录相同。轮询只用于计时台，不计入生产的主线程工作量。
                    for (int order = 0; order < 2; order++)
                    {
                        bool background = ((round + order) & 1) != 0;
                        long began = Stopwatch.GetTimestamp();
                        if (background)
                        {
                            source.RequestRunCheckpoint();
                            long returned = Stopwatch.GetTimestamp();
                            var work = source._checkpointWrite;
                            if (work == null || !System.Threading.SpinWait.SpinUntil(() => work.TryGetResult(wait: false, out _, out _), 5000))
                            {
                                throw new InvalidOperationException("后台满池保存未完成");
                            }
                            long committed = Stopwatch.GetTimestamp();
                            source.AdvanceRunCheckpoint();
                            if (source.RunSavePending)
                            {
                                throw new InvalidOperationException(source.LastError);
                            }
                            if (round >= 0)
                            {
                                foreground[round] = (returned - began) * millisecondsPerTick;
                                observedCommit[round] = (committed - began) * millisecondsPerTick;
                            }
                        }
                        else
                        {
                            if (!source.Save())
                            {
                                throw new InvalidOperationException(source.LastError);
                            }
                            if (round >= 0)
                            {
                                synchronous[round] = (Stopwatch.GetTimestamp() - began) * millisecondsPerTick;
                            }
                        }
                    }
                }
                string path = Path.Combine(directory, RunFileName);
                string main = File.ReadAllText(path);
                if (main != File.ReadAllText(path + ".bak") || Decode(main).horde.Length != source.Horde.Length ||
                    source.Horde.ActiveCount != source.Horde.Length)
                {
                    throw new InvalidDataException("同步和后台未保存同一份满池快照");
                }
                return new Dictionary<string, object>
                {
                    ["enemyCount"] = source.Horde.Length, ["fileBytes"] = new FileInfo(path).Length,
                    ["synchronousMs"] = synchronous, ["foregroundMs"] = foreground, ["observedCommitMs"] = observedCommit
                };
            }
            finally
            {
                // 测量实例先释放后台任务，随后只删除本次工作目录中的文件。
                foreach (string file in Directory.GetFiles(directory))
                {
                    File.Delete(file);
                }
                Directory.Delete(directory);
            }
        }
#endif

        /// <summary>逐槽对照满池快照的值。容量、存活数或任一敌人的字段不同，均视为恢复失败。</summary>
        private static bool SameFullHorde(EndlessHordeComponents expected, EndlessHordeComponents actual)
        {
            if (actual.Length != expected.Length || actual.ActiveCount != expected.Length)
            {
                return false;
            }
            for (int slot = 0; slot < expected.Length; slot++)
            {
                if (!actual[slot].Equals(expected[slot]))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>用临时槽验证零敌快照、完整长度旧档和含空洞的新档。续玩后还要按原槽号复用。</summary>
        private static void CheckHordeSaveSlots(string directory, List<string> checks)
        {
            using var source = new EndlessService(directory);
            using var restored = new EndlessService(directory);
            string path = Path.Combine(directory, RunFileName);
            source.Begin(1, 0, 1108, deferFirstSave: true);
            source.CommitFirstSave();
            EndlessRun legacy = Decode(File.ReadAllText(path));
            Check(legacy.horde.Length == 0 && restored.Restore(false) && restored.Horde.ActiveCount == 0
                && restored.Horde.FirstFree() == 0, "空外围写出空快照并恢复可用容量", checks);
            Check(source.SpawnHorde() && source.SpawnHorde() && source.SpawnHorde(), "用正式出生入口占用前三个槽", checks);
            EndlessHorde first = source.Horde[0];
            EndlessHorde vacant = source.Horde[1];
            EndlessHorde last = source.Horde[2];
            last.attackAt = 7.25f;
            last.burnDamage = 2.5f;
            source.Horde[2] = last;
            // 旧文件会保留死敌字段，夹具在中间和末尾都放一份，检验任何空槽都不会变成活敌。
            vacant.active = false;
            source.Horde[1] = vacant;
            source.Horde[source.Horde.Length - 1] = vacant;
            legacy.horde = new EndlessHorde[source.Horde.Length];
            for (int slot = 0; slot < legacy.horde.Length; slot++)
            {
                legacy.horde[slot] = source.Horde[slot];
            }
            legacy.nextId = source.Run.nextId;
            legacy.laneCursor = source.Run.laneCursor;
            string payload = JsonUtility.ToJson(legacy);
            File.WriteAllText(path, JsonUtility.ToJson(new Envelope { payload = payload, checksum = Digest(payload) }));
            Check(restored.Restore(false) && restored.Horde.ActiveCount == 2 && restored.Horde[2].Equals(last)
                && restored.Horde.FirstFree() == 1, "旧版满长度槽数组仍可恢复身份、状态与最低空槽", checks);

            Check(source.Save(), "带空洞的外围实际落盘", checks);
            EndlessHorde[] snapshot = Decode(File.ReadAllText(path)).horde;
            Check(snapshot.Length == 3 && snapshot[0].Equals(first) && snapshot[1].Equals(default(EndlessHorde))
                && snapshot[2].Equals(last), "新快照省略尾部空槽并保持活跃敌人的精确槽号和状态", checks);
            Check(restored.Restore(false) && restored.Horde.ActiveCount == 2 && restored.Horde[2].Equals(last)
                && restored.Horde.FirstFree() == 1, "新档恢复保留槽洞和剩余容量", checks);
            int nextId = restored.Run.nextId;
            Check(restored.SpawnHorde() && restored.Horde[1].id == nextId && restored.Horde.FirstFree() == 3,
                "续玩时下一个敌人先填最低空槽并使用续档身份", checks);

            // 用两槽世界覆盖满池后腾空的回退边界，避免等待实际棋局刷满才验证。
            var pool = new EndlessHordeComponents(2);
            pool[0] = first;
            pool[1] = last;
            Check(pool.FirstFree() == -1, "满槽返回不可出生", checks);
            Check(pool.RefreshBirthOrder() == 2 && pool.BirthSlot(0) == 0 && pool.BirthSlot(1) == 1,
                "连续出生时槽序和出生序一致", checks);
            // 低槽位后来者必须排在老成员之后，行军决不能直接按池槽顺序分配名次。
            Check(restored.Horde.RefreshBirthOrder() == 3 && restored.Horde.BirthSlot(0) == 0 &&
                restored.Horde.BirthSlot(1) == 2 && restored.Horde.BirthSlot(2) == 1, "跨存档复用低槽后仍按出生顺序行军", checks);
            pool[0] = default;
            Check(pool.FirstFree() == 0, "腾出低位后空槽查询及时回退", checks);
        }

        /// <summary>临时目录制造两个实际写入冲突，逐一解除，验证只补写失败文件且不重复入账。</summary>
        private static void CheckResultSaveRetry(string directory, List<string> checks)
        {
            string runPath = Path.Combine(directory, RunFileName);
            string recordsPath = Path.Combine(directory, RecordFileName);
            try
            {
                // 写目标同名目录令原子移动稳定失败，文件碰撞仅发生在测试目录。
                Directory.CreateDirectory(runPath);
                Directory.CreateDirectory(recordsPath);
                using var retry = new EndlessService(directory);
                retry.Begin(0, 0, 1105, deferFirstSave: true);
                retry.CommitFirstSave();
                Check(retry.RunSavePending && retry.Run.scoreStopped, "首存失败保留待写状态并停止新增计分", checks);
                Check(retry.Pause() && !retry.Save() && retry.Run.phase == EndlessPhase.Paused,
                    "暂停保存失败仍保留暂停棋局", checks);
                retry.Run.score = 20;
                retry.Finish();
                Check(retry.HasPendingResultSave && retry.RunSavePending && retry.RecordSavePending,
                    "结算能识别两份文件各自的写入失败", checks);

                Directory.Delete(runPath);
                Check(!retry.RetryResultSave() && !retry.RunSavePending && retry.RecordSavePending,
                    "续档补写成功后仍提示待保存战绩", checks);
                string settledFile = File.ReadAllText(runPath);
                Directory.Delete(recordsPath);
                Check(retry.RetryResultSave() && retry.RetryResultSave() && File.ReadAllText(runPath) == settledFile,
                    "只重试未写入文件，成功的结算档字节保持一致", checks);
                EndlessRecordBook result = ReadRecords(recordsPath, out _);
                Check(result.records.Count == 1 && result.records[0].runId == retry.Run.runId && result.records[0].score == 20,
                    "重复确认不重复记录已结算收益", checks);
            }
            finally
            {
                // 只清理上述两个确定的占位目录和本夹具创建的文件。
                if (Directory.Exists(runPath))
                {
                    Directory.Delete(runPath);
                }
                if (Directory.Exists(recordsPath))
                {
                    Directory.Delete(recordsPath);
                }
                if (Directory.Exists(directory))
                {
                    foreach (string file in Directory.GetFiles(directory))
                    {
                        File.Delete(file);
                    }
                    Directory.Delete(directory);
                }
            }
        }

        /// <summary>独立规则夹具：实体寿命、空间查询顺序、无限额布阵、固定一格升星、盘外Boss与总承伤预算。</summary>
        public static object CheckEcsRules()
        {
            var passed = new List<string>();
            CheckSpatialBucketReuse(passed);
            string previousSave = _isolatedSave;
            try
            {
                using (var s = new EndlessService())
                {
                    s.Begin(0, 0, 1102, true);
                    Check(s.Board.GetPiece(new BoardPos(4, 4)) == null && !s.CanPlaceAt(4, 4), "棋心禁放，保持中立不占炮架", passed);
                    s.Units.Clear();
                    s.Board.Reset();
                    for (int y = 0; y < 9; y++)
                    {
                        for (int x = 0; x < 9; x++)
                        {
                            if (x == 4 && y == 4)
                            {
                                continue;
                            }
                            s.AddPlayer((PieceKind)((x + y) % 2), x, y, false);
                        }
                    }
                    Check(s.PlayerCount() == 80 && s.Occupied(GameSide.Player) == 81, "80个可用格均可放，突破旧37枚/49格配额", passed);
                    Check(s.DebugSpawnBoss(6) && s.BossUnit().Outside && s.Occupied(GameSide.Enemy) == 0, "满盘时领主仍从盘外出场，不占玩家格", passed);
                    EndlessUnit boss = s.BossUnit();
                    int hp = boss.Piece.Hp;
                    s.HitUnit(boss, hp * 100f, 0);
                    Check(boss.Piece.Hp == hp, "入场交付前不受伤，不在出生首帧秒杀", passed);
                    s.Run.seconds = boss.BornAt + V("BossEntranceSeconds");
                    for (int i = 0; i < 200; i++)
                    {
                        s.HitUnit(boss, hp, i % 6);
                    }
                    Check(boss.Piece.Hp > 0 && hp - boss.Piece.Hp <= hp * V("BossDamagePerSecond") * V("SimulationStep"), "200次多来源伤害共用一个模拟步预算", passed);
                    float xBefore = boss.Center.x;
                    s.MarchOutsideBoss(boss, 1);
                    Check(boss.Center.x != xBefore && (boss.Center.x < 0 || boss.Center.x > 8), "领主真实步进逼近，始终保持盘外", passed);
                    Check(s.Save() && s.Restore(true) && s.BossUnit().Outside && s.PlayerCount() == 80, "ECS与盘外Boss存档恢复，不减玩家配额", passed);
                }
                using (var s = new EndlessService())
                {
                    s.Begin(0, 0, 1202, true);
                    s.Units.Clear();
                    s.Board.Reset();
                    s.AddPlayer(PieceKind.Archer, 0, 0, false);
                    s.AddPlayer(PieceKind.Archer, 1, 0, false);
                    s.AddPlayer(PieceKind.Archer, 2, 0, false);
                    int id = s.Units[0].Piece.Id;
                    s.Run.hand.Clear();
                    s.Run.hand.Add((int)PieceKind.Archer);
                    Check(s.PlayCardAt(0, 0, 0) && s.Units.Count == 3 && s.Find(id).Piece.Size == 1 && s.Find(id).Piece.Def.Star == StarTier.Two, "单卡升星只改变一枚棋的战力，身体仍一格且伙伴保留", passed);
                    s.Run.seconds = V("MinuteSeconds") * 12;
                    Check(s.WaveDensityScale() > 1 && s.WaveSpeedScale() > 1, "后续波次增加出生数量和现存敌人移速", passed);
                }
                object deathIndex = CheckHordeDeathIndex(passed);
                return new Dictionary<string, object> { ["success"] = true, ["passed"] = passed.Count, ["checks"] = passed, ["deathIndex"] = deathIndex };
            }
            finally
            {
                _isolatedSave = previousSave;
            }
        }

        /// <summary>逐次验证同桶、跨桶、外场、清空和槽复用，避免只验证静态索引遗漏旧桶头。</summary>
        private static void CheckSpatialBucketReuse(List<string> passed)
        {
            var world = new EndlessEcsWorld(3);
            var result = new List<int>(3);
            world.Horde[0] = new EndlessHorde { active = true, id = 1, hp = 10, maxHp = 10, x = 1, y = 1 };
            world.Horde[1] = new EndlessHorde { active = true, id = 2, hp = 10, maxHp = 10, x = 1, y = 1 };
            world.Query(0, 0, 2, 2, result);
            Check(result.Count == 2 && result[0] == 0 && result[1] == 1, "同桶占位只登记一次，保留槽顺序", passed);

            // 同一轮攻击中击杀链表头，后续查询仍能看到尾部，不得为每次死亡重建全图。
            long builds = world.SpatialBuilds;
            var member = world.Horde[1];
            member.hp = 0;
            world.Horde[1] = member;
            world.Query(0, 0, 2, 2, result);
            Check(result.Count == 1 && result[0] == 0 && world.SpatialBuilds == builds, "死亡过滤不重建桶链", passed);
            member.hp = 10;
            world.Horde[1] = member;
            world.Query(0, 0, 2, 2, result);
            Check(result.Count == 2 && world.SpatialBuilds == builds + 1, "复活重新纳入索引", passed);

            // 两个槽在同一位置，桶链表顺序与原始槽序相反。另验开区间与已命中排除。
            var skip = new[] { 0 };
            Check(world.Nearest(Vector2.one, 1, result, skip, 0) == 0 &&
                world.Nearest(Vector2.one, 1, result, skip, 1) == 1 &&
                world.Nearest(Vector2.right, 1, result, skip, 0) == -1, "同距取小槽、排除已命中且圆周不命中", passed);
            world.Horde[0] = new EndlessHorde { active = true, id = 1, hp = 10, maxHp = 10, x = 8, y = 8 };
            world.Horde[1] = new EndlessHorde { active = true, id = 2, hp = 10, maxHp = 10, x = 38, y = 40 };
            world.Query(0, 0, 2, 2, result);
            Check(result.Count == 0, "离开旧桶的最后一个敌人不留旧链表头", passed);
            world.Query(7, 7, 9, 9, result);
            Check(result.Count == 1 && result[0] == 0, "移动后只从新桶查到该敌人", passed);
            world.Query(37, 39, 39, 41, result);
            Check(result.Count == 1 && result[0] == 1, "外场补扫不受稀疏清桶影响", passed);

            world.Horde.Clear();
            world.Query(-50, -50, 50, 50, result);
            Check(result.Count == 0, "清空并重建时旧格内和外场都不再返回实体", passed);
            world.Horde[1] = new EndlessHorde { active = true, id = 3, hp = 10, maxHp = 10, x = 1, y = 1 };
            world.Query(0, 0, 2, 2, result);
            Check(result.Count == 1 && result[0] == 1, "重新占用旧格和旧槽不会接回上一轮的节点", passed);
        }

        /// <summary>核对外围待死亡槽在写入、跨字查询、恢复和真实连锁结算后的状态，并测无死亡查询成本。</summary>
        private static object CheckHordeDeathIndex(List<string> passed)
        {
            var slots = new EndlessHordeComponents(1024);
            slots[2] = TestDeathTarget(2, 0, 0);
            slots[63] = TestDeathTarget(63, 0, 0);
            slots[64] = TestDeathTarget(64, 0, 0);
            slots[1023] = TestDeathTarget(1023, 0, 0);
            Check(slots.FindNextDefeated(0) == 2 && slots.FindNextDefeated(3) == 63
                && slots.FindNextDefeated(64) == 64 && slots.FindNextDefeated(65) == 1023
                && slots.FindNextDefeated(1024) == -1, "跨64槽边界按升序查询", passed);
            slots[63] = TestDeathTarget(63, 0, 1);
            slots[64] = default;
            Check(slots.FindNextDefeated(3) == 1023, "恢复生命或直接移除时删除待死亡标记", passed);
            EndlessHorde[] saved = slots.Export();
            slots.Clear();
            Check(slots.FindNextDefeated(0) == -1, "清池撤销全部待死亡槽", passed);
            slots.Import(saved);
            Check(slots.FindNextDefeated(0) == 2 && slots.FindNextDefeated(3) == 1023, "读档仍通过组件写入重建索引", passed);
            slots[2] = TestDeathTarget(4000, 0, 1);
            Check(slots.FindNextDefeated(0) == 1023, "槽复用不继承旧死亡", passed);

            using (var service = new EndlessService())
            {
                service.Begin(0, 0, 1103, isolated: true, deferFirstSave: true);
                service.Run.evolved[1] = true;
                float step = Mathf.Sqrt(V("AreaLimit")) * .75f;
                // 高位起爆点先杀同轮的更高位，其余两个低位隔代连锁。距离只覆盖相邻目标。
                service.Horde[200] = TestDeathTarget(4200, 0, 0, burning: true);
                service.Horde[900] = TestDeathTarget(4900, 0, 1);
                service.Horde[120] = TestDeathTarget(4120, step, 1, burning: true);
                service.Horde[40] = TestDeathTarget(4040, 2 * step, 1);
                int before = service.DeathSerial;
                int kills = service.Run.kills;
                service.ResolveDeaths();
                int[] order = { 4200, 4900, 4120, 4040 };
                Check(service.DeathSerial == before + order.Length && service.Run.kills == kills + order.Length
                    && service.Horde.FindNextDefeated(0) == -1, "正式三轮连锁结算产生四份奖励回执", passed);
                for (int i = 0; i < order.Length; i++)
                {
                    int serial = before + i + 1;
                    Check(service.DeathReceipts[serial % service.DeathReceipts.Length].id == order[i], "原槽序死亡与奖励顺序，第" + (i + 1) + "笔", passed);
                }
            }

            slots.Clear();
            for (int i = 0; i < 120; i++)
            {
                slots[i] = TestDeathTarget(i + 5000, 0, 1);
            }
            const int ticks = 2000;
            var scan = new double[5];
            var indexed = new double[5];
            MeasureEmptyDeathReads(slots, 32, useIndex: false);
            MeasureEmptyDeathReads(slots, 32, useIndex: true);
            for (int round = 0; round < scan.Length; round++)
            {
                // 稳定不死亡的同一池反向交替，局部测量排除击杀奖励、表现和存档。
                if ((round & 1) == 0)
                {
                    scan[round] = MeasureEmptyDeathReads(slots, ticks, useIndex: false);
                    indexed[round] = MeasureEmptyDeathReads(slots, ticks, useIndex: true);
                }
                else
                {
                    indexed[round] = MeasureEmptyDeathReads(slots, ticks, useIndex: true);
                    scan[round] = MeasureEmptyDeathReads(slots, ticks, useIndex: false);
                }
            }
            Array.Sort(scan);
            Array.Sort(indexed);
            return new Dictionary<string, object>
            {
                ["ticks"] = ticks, ["poolCapacity"] = slots.Length, ["active"] = slots.ActiveCount,
                ["scanMs"] = scan[2], ["indexedMs"] = indexed[2]
            };
        }

        /// <summary>制造指定槽的固定显示无关数据，使用低生命让真实爆炸能够穿过多代目标。</summary>
        private static EndlessHorde TestDeathTarget(int id, float x, float hp, bool burning = false)
        {
            return new EndlessHorde { active = true, id = id, x = x, hp = hp, maxHp = 1, burnUntil = burning ? 10 : 0, burnDamage = 1000 };
        }

        /// <summary>重复查询同一组全部存活的敌人。旧版保留三轮槽扫描，新版复用生产索引的空队列出口。</summary>
        private static double MeasureEmptyDeathReads(EndlessHordeComponents slots, int count, bool useIndex)
        {
            int found = 0;
            long start = Stopwatch.GetTimestamp();
            for (int step = 0; step < count; step++)
            {
                if (useIndex)
                {
                    found += slots.FindNextDefeated(0) >= 0 ? 1 : 0;
                    continue;
                }
                for (int round = 0; round < 3; round++)
                {
                    for (int slot = 0; slot < slots.Length; slot++)
                    {
                        if (slots[slot].active && slots[slot].hp <= 0)
                        {
                            found++;
                        }
                    }
                }
            }
            double elapsed = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            if (found != 0)
            {
                throw new InvalidOperationException("无死亡基准不应找到待结算敌人");
            }
            return elapsed;
        }

        /// <summary>隔离压力局沿正式出生入口造敌，并可开启内存档的后台编码。返回值只表示造局完成。</summary>
        public bool DebugStress(int enemies, bool backgroundCheckpoints = false)
        {
            if (!Isolated || Run == null || enemies < 1 || enemies > Horde.Length)
            {
                return Reject("压力夹具需要隔离局与有效并发数");
            }
            if (!SetIsolatedCheckpointBackground(backgroundCheckpoints))
            {
                return Reject("当前平台无法后台编码隔离检查点");
            }
            Horde.Clear();
            for (int i = 0; i < enemies; i++)
            {
                if (!SpawnHorde())
                {
                    return Reject("压力夹具生成未完成");
                }
            }
            Run.phase = EndlessPhase.Fighting;
            return true;
        }

        /// <summary>对照真实棋盘上逐格查询和行缓存。覆盖两侧、棋心断点、移位、死亡和移除，并返回稳定占格的 CPU 局部用时。</summary>
        public static object CheckMarchBlockers()
        {
            using var service = new EndlessService();
            service.Begin(0, 0, 1101, isolated: true, deferFirstSave: true);
            var queries = new List<(int row, int gate, float x)>();
            for (int row = 0; row < MarchBoardSide; row++)
            {
                for (int gate = 0; gate < 2; gate++)
                {
                    // 四分之一格步长覆盖半格临界点和敌人从盘外入场的坐标。
                    for (int offset = -16; offset <= 48; offset++)
                    {
                        queries.Add((row, gate, offset * .25f));
                    }
                }
            }

            // 前一只敌人可能在同一步打死棋子。比较变更前后，确认缓存不滞后一只怪。
            int checkedQueries = 0;
            // 比较当前无尽对局。
            void Compare()
            {
                foreach (var q in queries)
                {
                    Piece old = service.ScanMarchBlocker(q.row, q.gate, q.x, out int oldCol);
                    Piece cached = service.FindMarchBlocker(q.row, q.gate, q.x, out int cachedCol);
                    if (!ReferenceEquals(old, cached) || oldCol != cachedCol)
                    {
                        throw new InvalidOperationException("无尽敌潮挡路棋子或列号与逐格查询不同");
                    }
                }
                checkedQueries += queries.Count;
            }

#if UNITY_5_3_OR_NEWER
            // 同一行两个来敌只申报一次。先预备部分行，再让原查询按需补齐。
            service._blockerDraft.Mark(service, 4);
            service._blockerDraft.Mark(service, 4);
            service._blockerDraft.Mark(service, 7);
            if (service._blockerDraft.Count != 2 || service._blockerDraft.Step() || service._blockerDraft.Count != 1)
            {
                throw new InvalidOperationException("阻挡行去重或逐行推进异常");
            }
#endif
            Compare();
            Piece moved = service.Units[0].Piece;
            bool didMove = false;
            for (int row = 0; row < MarchBoardSide && !didMove; row++)
            {
                for (int col = 0; col < MarchBoardSide && !didMove; col++)
                {
                    var destination = new BoardPos(col, row);
                    if (row != moved.Pos.Y)
                    {
                        didMove = service.Board.Move(moved, destination, respectEnemyEyes: false);
                    }
                }
            }
            if (!didMove)
            {
                throw new InvalidOperationException("挡路缓存对照未找到可移动到另一行的位置");
            }
#if UNITY_5_3_OR_NEWER
            if (!service._blockerDraft.Step() || service._blockerDraft.Count != 0)
            {
                throw new InvalidOperationException("移动后仍沿用旧阻挡行");
            }
#endif
            Compare();
            moved.TakeDamage(moved.Hp);
            Compare();
            if (!service.Board.Remove(moved))
            {
                throw new InvalidOperationException("挡路缓存对照无法移除棋子");
            }
            Compare();

            // 在相同占格上交替先后。校验和保持两条计时路径实际读取相同的棋子和列。
            const int rounds = 5;
            const int repeats = 80;
            var scanMs = new double[rounds];
            var cacheMs = new double[rounds];
            for (int round = -1; round < rounds; round++)
            {
                int checksum = 0;
                for (int order = 0; order < 2; order++)
                {
                    bool cached = ((round + order) & 1) != 0;
                    int sum = 0;
                    long began = Stopwatch.GetTimestamp();
                    for (int iter = 0; iter < repeats; iter++)
                    {
                        foreach (var q in queries)
                        {
                            int column;
                            Piece hit = cached ? service.FindMarchBlocker(q.row, q.gate, q.x, out column) :
                                service.ScanMarchBlocker(q.row, q.gate, q.x, out column);
                            sum += column + (hit?.Id ?? 0);
                        }
                    }
                    double ms = (Stopwatch.GetTimestamp() - began) * 1000d / Stopwatch.Frequency;
                    if (order == 0)
                    {
                        checksum = sum;
                    }
                    else if (checksum != sum)
                    {
                        throw new InvalidOperationException("计时遍历结果不同");
                    }
                    if (round >= 0)
                    {
                        (cached ? cacheMs : scanMs)[round] = ms;
                    }
                }
            }
            return new Dictionary<string, object>
            {
                ["success"] = true, ["checkedQueries"] = checkedQueries, ["queriesPerRound"] = queries.Count * repeats,
                ["scanMs"] = scanMs, ["cacheMs"] = cacheMs
            };
        }

        /// <summary>保留原来逐格取棋的验证口径。取棋心之前先判断坐标是否已越过，顺序与原生产循环一致。</summary>
        private Piece ScanMarchBlocker(int row, int gate, float x, out int column)
        {
            float dir = gate == 0 ? 1f : -1f;
            for (int step = 0; step < MarchBoardSide; step++)
            {
                int col = gate == 0 ? step : MarchBoardSide - 1 - step;
                if ((col - x) * dir < -.5f)
                {
                    continue;
                }
                if (row == 4 && col == 4)
                {
                    break;
                }
                Piece piece = Board.GetPiece(new BoardPos(col, row));
                if (piece != null && piece.Side == GameSide.Player && piece.IsAlive)
                {
                    column = col;
                    return piece;
                }
            }
            column = 4;
            return null;
        }

        /// <summary>
        /// 固定输入对照旧全扫描与ECS空间查询：同一组1024/240实体、2000矩形、逐个核对数量与顺序。
        /// 计时预热后各执行5轮，中位数只代表查询CPU，不替代整帧/GPU或手机验收。
        /// </summary>
        public static object BenchmarkEcs()
        {
            var rows = new List<object>();
            foreach (int count in new[] { 240, 1024 })
            {
                var world = new EndlessEcsWorld(count);
                var random = new System.Random(1102);
                var old = new EndlessHorde[count];
                for (int i = 0; i < count; i++)
                {
                    old[i] = new EndlessHorde { active = true, id = i + 1, hp = 100, maxHp = 100, x = (float)random.NextDouble() * 24 - 8, y = (float)random.NextDouble() * 12 - 2 };
                    world.Horde[i] = old[i];
                }
                var queries = new Vector2[2000];
                for (int i = 0; i < queries.Length; i++)
                {
                    queries[i] = new Vector2((float)random.NextDouble() * 12 - 2, (float)random.NextDouble() * 8);
                }
                var baseline = new List<int>(count);
                var result = new List<int>(count);
                foreach (Vector2 q in queries)
                {
                    Scan(old, q, baseline);
                    world.Query(q.x - 1.5f, q.y - 1.5f, q.x + 1.5f, q.y + 1.5f, result);
                    if (baseline.Count != result.Count)
                    {
                        throw new InvalidOperationException("ECS候选数量不一致");
                    }
                    for (int i = 0; i < result.Count; i++)
                    {
                        if (baseline[i] != result[i])
                        {
                            throw new InvalidOperationException("ECS候选顺序不一致");
                        }
                    }
                }
                var before = new double[5];
                var after = new double[5];
                for (int repeat = 0; repeat < 5; repeat++)
                {
                    long started = Stopwatch.GetTimestamp();
                    foreach (Vector2 q in queries)
                    {
                        Scan(old, q, baseline);
                    }
                    before[repeat] = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
                    started = Stopwatch.GetTimestamp();
                    foreach (Vector2 q in queries)
                    {
                        world.Query(q.x - 1.5f, q.y - 1.5f, q.x + 1.5f, q.y + 1.5f, result);
                    }
                    after[repeat] = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
                }
                Array.Sort(before);
                Array.Sort(after);
                rows.Add(new Dictionary<string, object> { ["entities"] = count, ["queries"] = queries.Length, ["repeats"] = 5, ["scanMedianMs"] = before[2], ["ecsMedianMs"] = after[2], ["scanRoundsMs"] = before, ["ecsRoundsMs"] = after, ["sameCandidatesAndOrder"] = true });
                int generation = world.Horde.Generation(0);
                world.Horde[0] = default;
                world.Horde[0] = new EndlessHorde { active = true, id = 100000, hp = 10, maxHp = 10 };
                if (world.Horde.Generation(0) == generation)
                {
                    throw new InvalidOperationException("实体槽复用未更新代次");
                }
            }
            return new Dictionary<string, object> { ["success"] = true, ["scope"] = "Unity主线程固定查询CPU，非整帧/设备", ["rows"] = rows };
        }
        /// <summary>执行扫描，处理本次无尽对局操作。</summary>
        private static void Scan(EndlessHorde[] data, Vector2 center, List<int> result)
        {
            result.Clear();
            for (int i = 0; i < data.Length; i++)
            {
                EndlessHorde h = data[i];
                if (h.active && h.hp > 0 && h.x >= center.x - 1.5f && h.x <= center.x + 1.5f && h.y >= center.y - 1.5f && h.y <= center.y + 1.5f)
                {
                    result.Add(i);
                }
            }
        }
    }
}
#endif
