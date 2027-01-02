using System;
using System.Collections.Generic;
using System.Globalization;
using RevGame.Flow;
using RevGame.Pvp;
using RevGame.Pvp.Duel;
using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>从同一份回放专用预制体装配列表，由当前对战入口或结算 HUD 按需打开并回收。</summary>
    [RevUIPart("UI/Panel/Pvp/DuelReplay", nameof(DuelReplayLibraryPart))]
    public sealed class DuelReplayLibraryPart : RevUIPart
    {
        /// <summary>按参考设计框的像素定义一行，占用高度也用于滚轮步长。</summary>
        public const float RowHeight = 142f;
        /// <summary>本次打开使用的虚拟列表，关闭时释放行与监听。</summary>
        private RevUIVirtualList<DuelReplayInfo> _rows;
        /// <summary>退出动画期间保持整页输入面，阻止旧行再次请求播放。</summary>
        private bool _retiring;
        /// <summary>档案图集只在本次打开时持有，等真实图集就绪后才显示纸面。</summary>
        private GameSpriteAtlasService.ScopedAtlasLease _archiveAtlas;
        /// <summary>原画覆盖整个画布，不受宿主菜单或结算页的安全边距限制。</summary>
        [RevBind("Artwork")] private GameObject _artwork;
        /// <summary>只在正常读取且没有回放时显示卷轴和保存说明。</summary>
        [RevBind("SafeFrame/Card/Empty")] private GameObject _empty;
        /// <summary>安全设计框。档案图集就绪后才显示内容，等待期间已有透明输入层。</summary>
        [RevBind("SafeFrame")] private GameObject _frame;
        /// <summary>预制体中的滚动区域，视口不覆盖标题、关闭按钮和档案插画。</summary>
        [RevBind("SafeFrame/Card/Replays")] private ScrollRect _scroll;
        /// <summary>离屏的行模板，由虚拟列表复用，点击事件随条目换绑。</summary>
        [RevBind("SafeFrame/Card/Replays/Viewport/Content/Row")] private RectTransform _template;
        /// <summary>列表下方的回放数量与读档失败提示。</summary>
        [RevBind("SafeFrame/Card/Message")] private Text _message;
        /// <summary>宿主退场时连同预制体与美术引用一起归还。</summary>
        protected override bool ReleaseOnHostClose => true;

        /// <summary>仅在同一个菜单下持有未读取任何文件的静态框架。</summary>
        private bool _sleeping;

        /// <summary>加载和列表装配分离，预备时不产生读档请求或可见输入层。</summary>
        internal static void Prepare(PvpEntryPanel owner)
        {
            if (owner == null || !owner.IsOpened || owner.IsCovered || owner.FindPart<DuelReplayLibraryPart>() != null)
            {
                return;
            }
            owner.PreparingReplay = true;
            Create<DuelReplayLibraryPart>(owner, owner.transform, part =>
            {
                if (owner != null)
                {
                    owner.PreparingReplay = false;
                }
                if (part != null && part._sleeping)
                {
                    part.ClosePart(false);
                    part.PrepareRowsAsync().Forget();
                }
            });
        }

        /// <summary>在隐藏部件里按行预备可见区。空槽没有档案、文字或点击回调，真实打开必须先换绑。</summary>
        private async RevTask PrepareRowsAsync()
        {
            try
            {
                int count = Mathf.Clamp(Mathf.CeilToInt(_scroll.viewport.rect.height / RowHeight) + 1, 1, 6);
                for (int i = 1; i <= count; i++)
                {
                    await RevTask.Yield();
                    if (this == null || !_sleeping || IsOpened || HostPanel == null || !HostPanel.IsOpened)
                    {
                        return;
                    }
                    EnsureRows();
                    _rows.SetItems(new DuelReplayInfo[i]);
                }
            }
            catch (Exception error)
            {
                _rows?.Dispose();
                _rows = null;
                RevLog.Warn("放弃回放行预备，改在打开时创建 " + error.Message, "Pvp");
            }
        }

        /// <summary>复用相同的模板和列表，空槽的键为空，与实际的 GUID 不会相等。</summary>
        private void EnsureRows()
        {
            _rows ??= new RevUIVirtualList<DuelReplayInfo>(_scroll, _template, RowHeight, item => item?.id, Bind);
        }

        /// <summary>宿主关闭前移除休眠节点，避免框架下次自动激活。真正打开的回放仍由原流程收尾。</summary>
        internal static void ReleasePrepared(PvpEntryPanel owner)
        {
            var part = owner.FindPart<DuelReplayLibraryPart>();
            if (part != null && part._sleeping && !part.IsOpened)
            {
                part._sleeping = false;
                part._rows?.Dispose();
                part._rows = null;
                part.transform.SetParent(null, false);
                part.ClosePart();
            }
        }

        /// <summary>需要时才加载档案预制体，宿主退场会撤销在途加载。</summary>
        internal static void Open(RevUIPanel owner)
        {
            if (owner is PvpEntryPanel entry)
            {
                entry.PreparingReplay = false;
            }
            FrontFrameTrace.Mark("replayRequest");
            CreateNextFrame(owner).Forget();
        }

        /// <summary>先给入口按压反馈一次提交机会，宿主已经退出时不再创建回放。</summary>
        private static async RevTask CreateNextFrame(RevUIPanel owner)
        {
            var lifetime = owner.CaptureLifetime();
            await RevTask.Yield();
            if (!lifetime.IsCurrent || owner.IsCovered)
            {
                return;
            }
            Create<DuelReplayLibraryPart>(owner, owner.transform, part =>
            {
                if (part == null && owner != null && owner.IsOpened)
                {
                    PvpNoticePanel.ShowMessage("回放列表加载失败");
                }
            });
        }

        /// <summary>根节点拦截整屏点击，前景单独适配安全框，滚轮每格移动一行。</summary>
        protected override void OnBindView()
        {
            ButtonFeedback.Attach(transform, "SafeFrame/Card/Close");
            GameMobileLayout.EnableRootCanvasInput(GetComponent<Image>());
            _scroll.scrollSensitivity = RowHeight;
            FrontFrameTrace.Mark("replayBind");
        }

        /// <summary>先挡住宿主输入，等回放图集就绪后再同时显示背景和内容。</summary>
        protected override void OnPartOpen()
        {
            _retiring = false;
            transform.SetAsLastSibling();
            _artwork.SetActive(false);
            _frame.SetActive(false);
            _sleeping = HostPanel is PvpEntryPanel entry && entry.PreparingReplay;
            if (!_sleeping)
            {
                RevealArchiveAsync().Forget();
            }
        }

        /// <summary>回放图集可绘制后再显示列表。用本次租约识别生命周期，关闭后的结果不会改写重开的档案。</summary>
        private async RevTask RevealArchiveAsync()
        {
            GameSpriteAtlasService.ScopedAtlasLease archiveAtlas = null;
            try
            {
                var atlasService = RevServices.GetRequired<GameSpriteAtlasService>();
                archiveAtlas = _archiveAtlas = atlasService.AcquireScopedAtlas("DuelReplay");
                // 真实点击后才读档，和图集、背景的准备并行。外层仍然隐藏，读完前不会显示空槽。
                _empty.SetActive(false);
                _scroll.gameObject.SetActive(false);
                _message.text = "正在读取回放…";
                RefreshRowsAsync(++_readVersion).Forget();
                await archiveAtlas.WaitReadyAsync();
                // 即使图集命中缓存，也等框架本轮打开与首次刷新完成，再绘制一次列表。
                await RevTask.Yield();
                if (this == null || !IsOpened || !ReferenceEquals(_archiveAtlas, archiveAtlas))
                {
                    return;
                }
                _artwork.SetActive(true);
                FrontFrameTrace.Mark("replayArt");
                await RevTask.Yield();
                if (this == null || !IsOpened || _retiring || !ReferenceEquals(_archiveAtlas, archiveAtlas))
                {
                    return;
                }
                _frame.SetActive(true);
                FrontMotion.Enter(_frame.transform, "list");
                FrontFrameTrace.Mark("replayReveal");
            }
            catch (Exception error)
            {
                if (this != null && IsOpened && ReferenceEquals(_archiveAtlas, archiveAtlas))
                {
                    ClosePart();
                    RevLog.Exception(error, "回放列表加载失败", "Pvp");
                    PvpNoticePanel.ShowMessage("回放列表加载失败");
                }
            }
        }

        /// <summary>页面关闭、刷新或切换预览时拒绝旧的目录回执。</summary>
        private int _readVersion;

        /// <summary>每次打开或刷新时读取最新目录，列表只创建视口需要的行。</summary>
        protected override void OnPartRefresh()
        {
            if (_frame.activeSelf && !_retiring)
            {
                RefreshRowsAsync(++_readVersion).Forget();
            }
        }

        /// <summary>等待目录时允许返回，确认本次读取仍有效才发布。错误与空目录使用不同状态。</summary>
        private async RevTask RefreshRowsAsync(int version)
        {
            // 既防切页也防止同一个列表较早的读档覆盖后一次刷新。
            bool Current()
            {
                return this != null && IsOpened && !_retiring && _readVersion == version;
            }

            try
            {
                var items = await DuelReplayStore.ListAsync(Current);
                if (Current() && items != null)
                {
                    ShowRows(items);
                    FrontFrameTrace.Mark("replayRows");
                }
            }
            catch (Exception error)
            {
                if (!Current())
                {
                    return;
                }
                // 读取失败不能误导成尚未保存，也不能让上一次的按钮继续响应。
                _empty.SetActive(false);
                _scroll.gameObject.SetActive(false);
                _message.text = "读取回放列表失败：" + error.Message;
            }
        }

        /// <summary>空目录和滚动列表共用同一块留白，空目录无需创建任何虚拟行。</summary>
        private void ShowRows(IReadOnlyList<DuelReplayInfo> items)
        {
            bool empty = items.Count == 0;
            _empty.SetActive(empty);
            _scroll.gameObject.SetActive(!empty);
            if (empty)
            {
                _rows?.Dispose();
                _rows = null;
                _message.text = "";
                return;
            }
            EnsureRows();
            _rows.SetItems(items);
            _message.text = $"共 {items.Count} 场  ·  点击对局查看回放";
        }

        /// <summary>两行分别列出时间、胜负、时长与对局双方。回收前解绑点击，按稳定文件编号发起播放。</summary>
        private Action Bind(RevUIVirtualRow row, DuelReplayInfo item)
        {
            var button = row.Root.GetComponent<Button>();
            ButtonFeedback.AttachFront(button);
            if (item == null)
            {
                return null;
            }
            button.GetComponentInChildren<Text>(true).text = item.TimeLabel() + "\n" +
                ReplayPlayerLabel(item.black, "黑方") + "    对阵    " + ReplayPlayerLabel(item.white, "白方");
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            // 样例仅用于排版检查，未绑定点击，不会向 GameFlow 提交虚构的文件键。
            if (DuelReplayStore.TestDirectory != null && item.id.StartsWith("preview-", StringComparison.Ordinal))
            {
                return null;
            }
#endif
            int binding = row.BindingVersion;
            UnityEngine.Events.UnityAction click = () =>
            {
                if (!_retiring && row.IsCurrent(binding))
                {
                    Play(item.id);
                }
            };
            button.onClick.AddListener(click);
            return () => button.onClick.RemoveListener(click);
        }

        /// <summary>保留原录像称呼和黑白方顺序。过长昵称完整保留在档案里，列表只显示一行并按文本元素省略。</summary>
        private static string ReplayPlayerLabel(string name, string fallback)
        {
            const int visibleCharacters = 20;
            string label = name.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            if (label.Length == 0)
            {
                return fallback;
            }
            if (label.Length <= visibleCharacters)
            {
                return label;
            }
            int[] characters = StringInfo.ParseCombiningCharacters(label);
            return characters.Length <= visibleCharacters ? label : label.Substring(0, characters[visibleCharacters - 1]) + "…";
        }

        /// <summary>只向 GameFlow 提交文件键，读取失败留在当前列表。</summary>
        private void Play(string id)
        {
            var flow = RevServices.GetRequired<GameFlow>();
            if (flow.OpenDuelReplay(id))
            {
                ClosePart();
                return;
            }
            _message.text = flow.LastError;
        }

        /// <summary>圆形关闭按钮和返回键共享退场路径，宿主回收仍直接调用 ClosePart。</summary>
        [RevButtonClick("Close")]
        internal void Dismiss()
        {
            if (_retiring || !IsOpened)
            {
                return;
            }
            if (!_frame.activeSelf)
            {
                ClosePart();
                return;
            }
            _retiring = true;
            _scroll.StopMovement();
            FrontMotion.Exit(_frame.transform, "list", FinishDismiss);
        }

        /// <summary>仅回收仍属于本轮关闭的档案，提前关闭的部件不再提交。</summary>
        private void FinishDismiss()
        {
            if (this != null && IsOpened && _retiring)
            {
                ClosePart();
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>隔离画面预览只替换本次列表中的索引，关闭即释放，不写入或播放虚构的帧数据。</summary>
        internal bool PreviewRowsForCheck()
        {
            if (!IsOpened || !_frame.activeInHierarchy || DuelReplayStore.TestDirectory == null)
            {
                return false;
            }
            var names = new[] { "山间明月", "远行棋手", "小桥听雨", "白云深处", "晨光棋院", "风起长安", "一叶知秋" };
            var samples = new List<DuelReplayInfo>();
            DateTime end = new DateTime(2026, 12, 15, 18, 35, 0, DateTimeKind.Local);
            for (int i = 0; i < names.Length; i++)
            {
                samples.Add(new DuelReplayInfo
                {
                    id = "preview-" + i,
                    endedUtc = end.AddMinutes(-i * 23).ToUniversalTime().Ticks,
                    seat = 1,
                    result = 1 + i % 3,
                    frames = (84 + i * 13) * 1000 / DuelConfig.FrameMs,
                    black = names[i],
                    white = names[(i + 3) % names.Length]
                });
            }
            ++_readVersion;
            ShowRows(samples);
            return true;
        }

        /// <summary>从已显示的真实行读回纸底、文字与居中状态，用于隔离回放验收。</summary>
        internal object RowsSnapshotForCheck()
        {
            var snapshot = new Dictionary<string, object> { ["ready"] = IsOpened && _frame.activeInHierarchy, ["visibleRows"] = 0 };
            if (!IsOpened || !_frame.activeInHierarchy)
            {
                return snapshot;
            }

            int visibleRows = 0;
            foreach (Transform row in _scroll.content)
            {
                if (!row.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (visibleRows++ == 0)
                {
                    var surface = row.GetComponent<Button>().targetGraphic as Image;
                    Text label = row.GetComponentInChildren<Text>();
                    RectTransform rect = label.rectTransform;
                    snapshot["sprite"] = surface.sprite == null ? "" : surface.sprite.name;
                    snapshot["packed"] = surface.sprite != null && surface.sprite.packed;
                    snapshot["sliced"] = surface.type == Image.Type.Sliced;
                    snapshot["centered"] = label.alignment == TextAnchor.MiddleCenter
                        && Mathf.Abs(rect.anchorMin.x + rect.anchorMax.x - 1f) < .001f
                        && Mathf.Abs(rect.anchorMin.y + rect.anchorMax.y - 1f) < .001f;
                    snapshot["caption"] = label.text;
                }
            }
            snapshot["visibleRows"] = visibleRows;
            return snapshot;
        }
#endif

        /// <summary>关闭时先回收所有虚拟行，再归还档案图集。</summary>
        protected override void OnPartClose()
        {
            ++_readVersion;
            _retiring = false;
            FrontMotion.Reset(_frame.transform);
            _rows?.Dispose();
            _rows = null;
            _archiveAtlas?.Dispose();
            _archiveAtlas = null;
        }

        /// <summary>返回优先关闭当前列表。</summary>
        protected override bool OnPartBack()
        {
            Dismiss();
            return true;
        }
    }
}
