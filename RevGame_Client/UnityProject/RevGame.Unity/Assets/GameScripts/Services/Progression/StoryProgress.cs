using System;
using RevGame.Core;
using Revolution;
using UnityEngine;

namespace RevGame.Services
{
    /// <summary>长期剧情、教学进度和章节重放偏好。正式存档与隔离会话由各自的模型持有。</summary>
    public sealed class StoryProgress : IDisposable
    {
        /// <summary>原有正式 PlayerPrefs 键，兼容旧版位图。</summary>
        private const string Key = "RevGame.Story.Introduction.v1";

        /// <summary>玩家已经完成开场。</summary>
        private const int OpeningMask = 1;

        /// <summary>玩家已经完成远征教学。</summary>
        private const int TutorialMask = 2;

        /// <summary>玩家已完成或明确跳过九路围棋教学。</summary>
        private const int PvpTutorialMask = 4;

        /// <summary>玩家主动打开章节重放。旧版存档未使用此位，默认关闭。</summary>
        private const int ReplayCampaignMask = 1 << 3;

        /// <summary>正式存档对应的模型。隔离流程仅写内存模型。</summary>
        private readonly RevModelStore<int> _player;

        /// <summary>由开发会话按需建立的内存进度。用 null 表示当前读写正式存档。</summary>
        private RevModelStore<int> _isolated;

        /// <summary>切换隔离不会复制数据到另一侧。所有业务写入当前选中的同一个实例。</summary>
        private RevModelStore<int> Current => _isolated ?? _player;

        /// <summary>记录开场的正常结束。仅预览或中途退出不会改变此位。</summary>
        public bool OpeningComplete => (Current.Read() & OpeningMask) != 0;

        /// <summary>记录实际远征教学的正常结束。</summary>
        public bool TutorialComplete => (Current.Read() & TutorialMask) != 0;

        /// <summary>玩家有过明确的九路教学终态，可以直接选择对战方式。</summary>
        public bool PvpTutorialResolved => (Current.Read() & PvpTutorialMask) != 0;

        /// <summary>设置页读取当前会话的重放偏好，控制已通关章节第 1 回合的对白。</summary>
        public bool ReplayCampaignChapters => (Current.Read() & ReplayCampaignMask) != 0;

        /// <summary>开发验收读取这个状态来决定是否可用隔离入口。</summary>
        public bool IsIsolated => _isolated != null;

        /// <summary>启动根用正式键装配剧情数据。</summary>
        public StoryProgress() : this(Key)
        {
        }

        /// <summary>恢复已有位图。Editor 或开发包根据原有启动参数单独创建不落盘的模型。</summary>
        public StoryProgress(string storageKey)
        {
            if (string.IsNullOrWhiteSpace(storageKey))
            {
                throw new ArgumentException("剧情进度键不能为空", nameof(storageKey));
            }
            _player = RevModel.CreatePersistent(() => PlayerPrefs.GetInt(storageKey, 0), (in int flags) =>
            {
                PlayerPrefs.SetInt(storageKey, flags);
                PlayerPrefs.Save();
            }, RevModelSaveMode.Immediate, flushOnPause: false);

#if UNITY_EDITOR
            // 编辑态准备的 SessionState 只为下次测试 Play 提供内存初值。
            if (storageKey == Key && UnityEditor.SessionState.GetBool(Consts.EditorStoryTestSession, false))
            {
                _isolated = RevModel.Create(UnityEditor.SessionState.GetInt("RevGame.Story.TestFlags", 0));
            }
#elif DEVELOPMENT_BUILD || REV_AUTOMATION
            // Player 在首次业务动作之前隔离。还未连接 Agent 时也不会写正式位图。
            if (storageKey == Key && Array.IndexOf(Environment.GetCommandLineArgs(), "-revTestSession") >= 0)
            {
                _isolated = RevModel.Create(OpeningMask | TutorialMask);
            }
#endif
        }

        /// <summary>提交九路教学终态，已有标记不重复写盘。</summary>
        public void ResolvePvpTutorial()
        {
            SetFlag(PvpTutorialMask);
        }

        /// <summary>在开场实际完成时记账，旧位保持原状。</summary>
        public void CompleteOpening()
        {
            SetFlag(OpeningMask);
        }

        /// <summary>在远征实操确认完成后记账，旧位保持原状。</summary>
        public void CompleteTutorial()
        {
            SetFlag(TutorialMask);
        }

        /// <summary>由设置页提交偏好，立即写入当前模型。隔离游玩只写内存。</summary>
        public void SetReplayCampaignChapters(bool enabled)
        {
            RevModelStore<int> model = Current;
            int flags = model.Read();
            model.Set(enabled ? flags | ReplayCampaignMask : flags & ~ReplayCampaignMask);
        }

        /// <summary>第 1 回合按实际通关位决定对白。未通关时新开和读档都播放，已通关时由重放设置决定。</summary>
        public bool ShouldPlayCampaignChapter(int chapter, int round, int clearedChapters)
        {
            if (chapter < 1 || chapter > Consts.ChapterCount || round != 1)
            {
                return false;
            }
            return !HasClearedChapter(chapter, clearedChapters) || ReplayCampaignChapters;
        }

        /// <summary>第 2 章到终章都能从上一章领奖进入。转场只看目标章号，各周目共用，重放开关只控制对白。</summary>
        public static bool ShouldPlayCampaignPassage(int destination)
        {
            return destination >= 2 && destination <= Consts.ChapterCount;
        }

        /// <summary>调用方先核对章号范围。查看目标章的实际通关位，上一章刚打赢的 Boss 只影响它自己的位。</summary>
        private static bool HasClearedChapter(int chapter, int clearedChapters)
        {
            return (clearedChapters & (1 << (chapter - 1))) != 0;
        }

        /// <summary>在同一当前模型读写位图，保留其它已记录标志。</summary>
        private void SetFlag(int mask)
        {
            RevModelStore<int> model = Current;
            model.Set(model.Read() | mask);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>经临时键复验章间转场范围和通关、重放组合，兼顾旧存档的章前对白已读位。</summary>
        public static object CheckCampaignStoryPreferences()
        {
            string key = Key + ".CampaignCheck." + Guid.NewGuid().ToString("N");
            try
            {
                // 模拟旧存档曾观看第 1 章对白，但尚未打赢该章 Boss。
                const int LegacyChapterOneSeen = 1 << 8;
                const int ChapterOneCleared = 1;
                const int FirstTwoCleared = 3;
                // 选关进入第一章和打赢最终 Boss 都没有相邻章转场。
                if (ShouldPlayCampaignPassage(1) || ShouldPlayCampaignPassage(Consts.ChapterCount + 1))
                {
                    throw new InvalidOperationException("首章入场和终章结局应走各自的演出");
                }
                for (int destination = 2; destination <= Consts.ChapterCount; destination++)
                {
                    if (!ShouldPlayCampaignPassage(destination))
                    {
                        throw new InvalidOperationException("缺少进入第 " + destination + " 章的转场");
                    }
                }
                PlayerPrefs.SetInt(key, OpeningMask | TutorialMask | LegacyChapterOneSeen);
                using (var fresh = new StoryProgress(key))
                {
                    if (fresh.ReplayCampaignChapters || !fresh.ShouldPlayCampaignChapter(1, 1, 0) ||
                        fresh.ShouldPlayCampaignChapter(1, 1, ChapterOneCleared) ||
                        !fresh.ShouldPlayCampaignChapter(2, 1, ChapterOneCleared) ||
                        fresh.ShouldPlayCampaignChapter(1, 2, 0))
                    {
                        throw new InvalidOperationException("关闭重放后，应按本章是否通关决定首回合对白");
                    }
                    if (fresh.ShouldPlayCampaignChapter(2, 1, FirstTwoCleared))
                    {
                        throw new InvalidOperationException("关闭重放时，已通关的第二章揭幕后应直接备战");
                    }
                    fresh.SetReplayCampaignChapters(true);
                }
                using (var enabled = new StoryProgress(key))
                {
                    if (!enabled.ReplayCampaignChapters || !enabled.ShouldPlayCampaignChapter(1, 1, ChapterOneCleared) ||
                        enabled.ShouldPlayCampaignChapter(1, 2, 0) ||
                        enabled.ShouldPlayCampaignChapter(1, 2, ChapterOneCleared))
                    {
                        throw new InvalidOperationException("重放只应恢复首回合剧情，并从正式存储读回");
                    }
                    if (!enabled.ShouldPlayCampaignChapter(2, 1, ChapterOneCleared) ||
                        !enabled.ShouldPlayCampaignChapter(2, 1, FirstTwoCleared))
                    {
                        throw new InvalidOperationException("开启重放时，第二章首次挑战和再次挑战都应在揭幕后播放对白");
                    }
                    enabled.SetReplayCampaignChapters(false);
                }
                using var disabled = new StoryProgress(key);
                if (disabled.ReplayCampaignChapters || disabled.ShouldPlayCampaignChapter(1, 1, ChapterOneCleared) ||
                    disabled.ShouldPlayCampaignChapter(2, 1, FirstTwoCleared) ||
                    !disabled.ShouldPlayCampaignChapter(1, 1, 0) || !disabled.OpeningComplete || !disabled.TutorialComplete)
                {
                    throw new InvalidOperationException("关闭重放只应跳过已通关章的首回合对白，并保留教学进度");
                }
                return new System.Collections.Generic.Dictionary<string, object>
                {
                    ["success"] = true, ["unclearedRoundOnePlays"] = true, ["unclearedPassageBothSettings"] = true,
                    ["clearedPassageBothSettings"] = true,
                    ["roundTwoSkips"] = true, ["replayPersists"] = true, ["clearedRoundOneSkips"] = true
                };
            }
            finally
            {
                PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }

        /// <summary>只重置隔离会话的九路教程位。没有隔离模型时拒绝写入。</summary>
        public bool ResetPvpTutorialForCheck()
        {
            if (_isolated == null)
            {
                return false;
            }
            _isolated.Set(_isolated.Read() & ~PvpTutorialMask);
            return true;
        }

        /// <summary>开始干净的内存会话，或释放测试模型后切回原有玩家状态。</summary>
        public void SetTestSession(bool enabled)
        {
            _isolated?.Dispose();
            _isolated = enabled ? RevModel.Create(0) : null;
        }
#endif

        /// <summary>服务退出时关闭两个寿命各自独立的模型。</summary>
        public void Dispose()
        {
            _isolated?.Dispose();
            _player.Dispose();
        }
    }
}
