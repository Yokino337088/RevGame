using System;
using RevGame.Core;
using Revolution;
using UnityEngine;

namespace RevGame.Services
{
    /// <summary>长期剧情和教学位图。正式存档与隔离会话分别由独立模型持有。</summary>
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
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-revTestSession") >= 0)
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

        /// <summary>在同一当前模型读写位图，保留其它已记录标志。</summary>
        private void SetFlag(int mask)
        {
            RevModelStore<int> model = Current;
            model.Set(model.Read() | mask);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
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
