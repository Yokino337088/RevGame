using System;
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
        private const float RowHeight = 84f;
        /// <summary>本次打开使用的虚拟列表，关闭时释放行与监听。</summary>
        private RevUIVirtualList<DuelReplayInfo> _rows;
        /// <summary>档案图集只在本次打开时持有，等真实图集就绪后才显示纸面。</summary>
        private GameSpriteAtlasService.ScopedAtlasLease _archiveAtlas;
        /// <summary>安全设计框。独立图集未就绪时只显示宿主遮罩。</summary>
        [RevBind("SafeFrame")] private GameObject _frame;
        /// <summary>预制体中的滚动区域，视口不覆盖标题、关闭按钮和档案插画。</summary>
        [RevBind("SafeFrame/Card/Replays")] private ScrollRect _scroll;
        /// <summary>离屏的行模板，由虚拟列表复用，点击事件随条目换绑。</summary>
        [RevBind("SafeFrame/Card/Replays/Viewport/Content/Row")] private RectTransform _template;
        /// <summary>预制体中央下方的空列表和读档失败提示。</summary>
        [RevBind("SafeFrame/Card/Message")] private Text _message;
        /// <summary>宿主退场时连同预制体与美术引用一起归还。</summary>
        protected override bool ReleaseOnHostClose => true;

        /// <summary>需要时才加载档案预制体，宿主退场会撤销在途加载。</summary>
        internal static void Open(RevUIPanel owner)
        {
            Create<DuelReplayLibraryPart>(owner, owner.transform, part =>
            {
                if (part == null && owner != null && owner.IsOpened)
                {
                    PvpNoticePanel.ShowMessage("回放列表加载失败");
                }
            });
        }

        /// <summary>预制体绑定完成后，将每次滚轮的移动距离与虚拟行高对齐。</summary>
        protected override void OnBindView()
        {
            _scroll.scrollSensitivity = RowHeight;
        }

        /// <summary>先挡住宿主输入，等档案独立图集就绪后再首次显示内容。</summary>
        protected override void OnPartOpen()
        {
            transform.SetAsLastSibling();
            _frame.SetActive(false);
            RevealArchiveAsync().Forget();
        }

        /// <summary>确认图集可绘制后再显示纸面与列表。等待期间关闭会归还租约，迟到结果直接丢弃。</summary>
        private async RevTask RevealArchiveAsync()
        {
            try
            {
                _archiveAtlas = RevServices.GetRequired<GameSpriteAtlasService>().AcquireScopedAtlas("DuelReplay");
                await _archiveAtlas.WaitReadyAsync();
                // 即使图集命中缓存，也等框架本轮打开与首次刷新完成，再绘制一次列表。
                await RevTask.Yield();
                if (this == null || !IsOpened)
                {
                    return;
                }
                _frame.SetActive(true);
                OnPartRefresh();
            }
            catch (Exception error)
            {
                if (this != null && IsOpened)
                {
                    ClosePart();
                    RevLog.Exception(error, "回放列表加载失败", "Pvp");
                    PvpNoticePanel.ShowMessage("回放列表加载失败");
                }
            }
        }

        /// <summary>每次打开或刷新时读取最新目录，列表只创建视口需要的行。</summary>
        protected override void OnPartRefresh()
        {
            if (!_frame.activeSelf)
            {
                return;
            }
            try
            {
                var items = DuelReplayStore.List();
                _rows ??= new RevUIVirtualList<DuelReplayInfo>(_scroll, _template, RowHeight, item => item.id, Bind);
                _rows.SetItems(items);
                _message.text = items.Count == 0 ? "还没有保存的决斗回放" : "";
            }
            catch (Exception error)
            {
                _message.text = "读取回放列表失败：" + error.Message;
            }
        }

        /// <summary>一行可换绑多条记录。回收前解绑对应点击，按稳定文件编号发起播放。</summary>
        private Action Bind(RevUIVirtualRow row, DuelReplayInfo item)
        {
            var button = row.Root.GetComponent<Button>();
            var date = new DateTime(item.endedUtc, DateTimeKind.Utc).ToLocalTime();
            var duration = TimeSpan.FromMilliseconds((long)item.frames * DuelConfig.FrameMs);
            button.GetComponentInChildren<Text>(true).text =
                date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "    " + item.Outcome + "    " +
                duration.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture) + "    " + item.black + " / " + item.white;
            int binding = row.BindingVersion;
            UnityEngine.Events.UnityAction click = () =>
            {
                if (row.IsCurrent(binding))
                {
                    Play(item.id);
                }
            };
            button.onClick.AddListener(click);
            return () => button.onClick.RemoveListener(click);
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

        /// <summary>圆形关闭按钮只回收本部件，玩家继续看到原菜单或结算。</summary>
        [RevButtonClick("Close")]
        private void Close()
        {
            ClosePart();
        }

        /// <summary>按钮关闭、播放切场和宿主退场共用同一条行与监听回收路径。</summary>
        protected override void OnPartClose()
        {
            _rows?.Dispose();
            _rows = null;
            _archiveAtlas?.Dispose();
            _archiveAtlas = null;
        }

        /// <summary>返回优先关闭当前列表。</summary>
        protected override bool OnPartBack()
        {
            ClosePart();
            return true;
        }
    }
}
