using System;
using RevGame.Core;
using Revolution;
using UnityEngine;

namespace RevGame.Services
{
    /// <summary>通关、插画已阅和续篇访问以同一位图保存。业务决定何时记账，RevModel 提交并通知大厅。</summary>
    public sealed class YayaMemoryProgress : IDisposable
    {
        /// <summary>收藏插画对应的章节总数。</summary>
        public const int ChapterCount = 6;

        /// <summary>位图中表示六个章节的掩码，通关和已阅各占一组。</summary>
        private const int ChapterMask = (1 << ChapterCount) - 1;

        /// <summary>接在两组章节位之后的续篇已访问标记。</summary>
        private const int CottageStoryVisited = 1 << (ChapterCount * 2);

        /// <summary>玩家现有的正式收藏进度键。</summary>
        private const string SaveKey = "RevGame.YayaMemories.Progress.v1";

#if UNITY_EDITOR
        /// <summary>Editor 本次重启验收的隔离键，由测试准备入口设置，用完清除。</summary>
        public const string RestartTestSession = "RevGame.YayaMemories.EditorRestartKey";

        /// <summary>重启验收只接受此前缀，避免测试路径读写正式进度键。</summary>
        public const string RestartTestPrefix = "RevGame.YayaMemories.IsolatedRestart.";

        /// <summary>编辑器可预览锁页。预览本身不会修改收藏存档。</summary>
        private bool _previewAll;

        /// <summary>只为游戏正常装配的收藏服务使用 Editor 预览规则，独立存档键照常回归。</summary>
        private readonly bool _previewCottage;
#endif

        /// <summary>持有本次启动的剧情隔离选择，收藏与其使用同一隔离边界。</summary>
        private readonly StoryProgress _story;

        /// <summary>正式档模型。没有磁盘键时读取纯内存实例。</summary>
        private readonly RevModelStore<int> _player;

        /// <summary>仅在工具建立了隔离重启键时存在。模拟真实写盘及下次启动恢复。</summary>
        private readonly RevModelStore<int> _isolatedDisk;

        /// <summary>普通隔离验收或没有磁盘键时按需创建，退出服务时回收。</summary>
        private RevModelStore<int> _memory;

        /// <summary>当前会话应当写入的模型。正式档和测试实例各自持有独立位图。</summary>
        private RevModelStore<int> Current
        {
            get
            {
                RevModelStore<int> saved = _story.IsIsolated ? _isolatedDisk : _player;
                return saved ?? (_memory ??= RevModel.Create(0));
            }
        }

        /// <summary>本会话的收藏位图只读视图。大厅在每次打开时重新取得。</summary>
        public RevModelView<int> Model => Current.View;

        /// <summary>真实通关位图，仅由实际章回结算记录。</summary>
        public int Cleared => Current.Read() & ChapterMask;

        /// <summary>玩家实际看过且允许记账的插画位图。</summary>
        public int Read
        {
            get
            {
                int flags = Current.Read();
                return (flags >> ChapterCount) & ReadableChapters(flags);
            }
        }

        /// <summary>已开放且仍未翻阅的插画位图，供大厅红点和起始页读取。</summary>
        public int Unread
        {
            get
            {
                int flags = Current.Read();
                return ReadableChapters(flags) & ~(flags >> ChapterCount);
            }
        }

        /// <summary>续篇访问许可由六章通关、测试包规则和编辑器临时预览决定。</summary>
        public bool IsCottageStoryUnlocked => Consts.PlayerContentOpenByDefault || IsCottageStoryPreviewOnly || Cleared == ChapterMask;

        /// <summary>编辑器预览可临时打开续篇，在有真实通关记录之前不写已访问位。</summary>
        public bool IsCottageStoryPreviewOnly
        {
            get
            {
#if UNITY_EDITOR
                return _previewCottage && Consts.EditorContentOpenByDefault && Cleared != ChapterMask;
#else
                return false;
#endif
            }
        }

        /// <summary>允许真实进入且没有记录被阅览时显示续篇红点。</summary>
        public bool IsCottageStoryUnread
        {
            get
            {
                int flags = Current.Read();
                return (Consts.PlayerContentOpenByDefault || (flags & ChapterMask) == ChapterMask) && (flags & CottageStoryVisited) == 0;
            }
        }

        /// <summary>可打开的插画位图。编辑器预览只影响打开许可。</summary>
        public int Unlocked
        {
            get
            {
#if UNITY_EDITOR
                if (_previewAll || (_previewCottage && Consts.EditorContentOpenByDefault))
                {
                    return ChapterMask;
                }
#endif
                return ReadableChapters(Current.Read());
            }
        }

        /// <summary>启动根使用正式键，并从同一宿主取得剧情隔离选择。</summary>
        public YayaMemoryProgress() : this(RevServices.GetRequired<StoryProgress>(), SaveKey)
        {
        }

        /// <summary>复用旧版位图格式。测试可以传独立键或依照启动选项走内存。</summary>
        public YayaMemoryProgress(StoryProgress story, string key)
        {
            _story = story ?? throw new ArgumentNullException(nameof(story));
            _player = key == null ? null : Restore(key);
#if UNITY_EDITOR
            _previewCottage = key == SaveKey;
            string restart = UnityEditor.SessionState.GetString(RestartTestSession, "");
            if (key == SaveKey && story.IsIsolated && restart.StartsWith(RestartTestPrefix, StringComparison.Ordinal))
            {
                _isolatedDisk = Restore(restart);
            }
#endif
        }

        /// <summary>续篇真正打开后才提交已访问位，保留其它通关和插画位。</summary>
        public void MarkCottageStoryVisited()
        {
            RevModelStore<int> model = Current;
            int flags = model.Read();
            if (Consts.PlayerContentOpenByDefault || (flags & ChapterMask) == ChapterMask)
            {
                model.Set(flags | CottageStoryVisited);
            }
        }

        /// <summary>检查目录页能否打开对应章节。超出章节范围时返回 false。</summary>
        public bool IsUnlocked(int chapter)
        {
            return (Unlocked & ChapterBit(chapter)) != 0;
        }

#if UNITY_EDITOR
        /// <summary>为当前服务实例打开全部插画预览，不改通关位图。</summary>
        public void UnlockAllForPreview()
        {
            _previewAll = true;
        }
#endif

        /// <summary>打开时优先选择第一章未读插画。没有未读时从已解锁插画中选第一章。</summary>
        public int OpeningChapter()
        {
            int unread = Unread;
            int preferred = unread != 0 ? unread : Unlocked;
            for (int chapter = 1; chapter <= ChapterCount; chapter++)
            {
                if ((preferred & ChapterBit(chapter)) != 0)
                {
                    return chapter;
                }
            }
            return 1;
        }

        /// <summary>真实通关结算提交章节位。重复通关维持原来的翻阅情况。</summary>
        public void RecordClear(int chapter)
        {
            RevModelStore<int> model = Current;
            model.Set(model.Read() | ChapterBit(chapter));
        }

        /// <summary>插画实际绘制且翻页完成才记入已阅位。预览中没有真实许可时仍保持原存档。</summary>
        public void MarkRead(int chapter)
        {
            RevModelStore<int> model = Current;
            int flags = model.Read();
            int bit = ReadableChapters(flags) & ChapterBit(chapter);
            model.Set(flags | (bit << ChapterCount));
        }

        /// <summary>兼容既有 PlayerPrefs 位图。低频通关和翻阅使用即时检查点。</summary>
        private static RevModelStore<int> Restore(string key)
        {
            return RevModel.CreatePersistent(() => PlayerPrefs.GetInt(key, 0), (in int flags) =>
            {
                PlayerPrefs.SetInt(key, flags);
                PlayerPrefs.Save();
            }, RevModelSaveMode.Immediate, flushOnPause: false);
        }

        /// <summary>已阅掩码按实际开放规则计算，未通关时的整页预览不额外授予记账许可。</summary>
        private static int ReadableChapters(int flags)
        {
            return Consts.PlayerContentOpenByDefault ? ChapterMask : flags & ChapterMask;
        }

        /// <summary>将 1～6 的章节号转成独立位，无效编号转换为 0。</summary>
        private static int ChapterBit(int chapter)
        {
            return chapter >= 1 && chapter <= ChapterCount ? 1 << (chapter - 1) : 0;
        }

        /// <summary>启动宿主退出时关闭本会话使用的存档和内存实例，断开全部收藏观察。</summary>
        public void Dispose()
        {
            try
            {
                _player?.Dispose();
            }
            finally
            {
                try
                {
                    _isolatedDisk?.Dispose();
                }
                finally
                {
                    _memory?.Dispose();
                }
            }
        }
    }
}
