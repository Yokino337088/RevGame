using System;
using System.Collections.Generic;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>模型赛与联机托管共用按颜色保存的本机配置。</summary>
    public sealed partial class PvpAgentSettingsPanel
    {
        // 黑白选择相互独立。
        private string _blackChoice, _whiteChoice;
        // 选择页来自默认模型时直接返回库。
        private bool _choosingSeat;

        /// <summary>分席配置仅用于开局，实战切换由棋盘 HUD 负责。</summary>
        private void OpenSeats()
        {
            var settings = Service.AgentSettings;
            if (!settings.Ready)
            {
                Notice("请先保存模型配置");
                return;
            }
            _blackChoice = settings.BlackId ?? settings.Active.id;
            _whiteChoice = settings.WhiteId ?? settings.Profiles.Find(item => item.id != _blackChoice)?.id ?? _blackChoice;
            RefreshSeats();
        }

        /// <summary>保留两侧未保存的选择，允许直接互换。</summary>
        private void RefreshSeats()
        {
            BeginPage(Page.Seats, "黑白模型", "对战");
            Button black = ButtonAt("blackModel", SeatTitle("黑方", _blackChoice), 0, 200, 964, () => PickSeat(true));
            Button white = ButtonAt("whiteModel", SeatTitle("白方", _whiteChoice), 0, 82, 964, () => PickSeat(false));
            ButtonAt("swapModels", "交换黑白", -246, -28, 462, () =>
            {
                (_blackChoice, _whiteChoice) = (_whiteChoice, _blackChoice);
                // 只切换两个已有标签，保留按下的按钮和两席各自的命中区。
                black.GetComponentInChildren<Text>().text = SeatTitle("黑方", _blackChoice);
                white.GetComponentInChildren<Text>().text = SeatTitle("白方", _whiteChoice);
                RevGame.UI.FrontMotion.Enter(black.transform, "tabs");
                RevGame.UI.FrontMotion.Enter(white.transform, "tabs");
            });
            ButtonAt("saveModels", "保存分席", 246, -28, 462, () => SaveSeats(false, false).Forget());
            ButtonAt("clearModels", "恢复默认托管", -246, -136, 462, () => SaveSeats(false, true).Forget());
            if (Service.Core == null && !Service.Connected && !Service.Queued)
            {
                ButtonAt("startModels", "保存并开始自动对战", 246, -136, 462, () => SaveSeats(true, false).Forget(), true);
            }
            Notice("本地对战消耗双方额度。联机托管只调用己方模型。");
            RevealPage();
        }

        /// <summary>只显示站点主机名，隐藏接口路径。</summary>
        private string SeatTitle(string side, string id)
        {
            var item = Service.AgentSettings.Profiles.Find(profile => profile.id == id);
            return item == null ? side + " · 请选择" : $"{side}    {item.model}    ·    {new Uri(item.url).Host}    ▼";
        }

        /// <summary>棋色选择和默认模型共用完整已授权清单。</summary>
        private void PickSeat(bool black)
        {
            _choosingSeat = true;
            BeginPage(Page.SeatOptions, black ? "黑方" : "白方", "模型");
            SavedChoices(black ? _blackChoice : _whiteChoice, item =>
            {
                if (black)
                {
                    _blackChoice = item.id;
                }
                else
                {
                    _whiteChoice = item.id;
                }
                RefreshSeats();
            });
        }

        /// <summary>同名模型以服务商和主机区分。</summary>
        private void SavedChoices(string selected, Action<Agent.AgentProfile> choose)
        {
            var list = Service.AgentSettings.Profiles;
            var rows = AgentLibraryUI.ListArea(_body, 0, 20, 1030, 600, list.Count * 100);
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                AgentLibraryUI.ActionButton(rows, Face, "choice" + i, item.Title + "  ·  " + item.model + "  ·  " +
                    new Uri(item.url).Authority, 0, AgentLibraryUI.Row(rows, 48 + 100 * i), 998, 82, () => choose(item), item.id == selected);
            }
            RevealPage();
        }

        /// <summary>先等待本机加密写入，再通过原菜单转场；离场后禁止发起新棋局。</summary>
        private async RevTask SaveSeats(bool start, bool clear)
        {
            if (Service.AgentStorageBusy)
            {
                return;
            }
            var lifetime = CaptureLifetime();
            bool saved = await Service.SaveAgentSeats(clear ? null : _blackChoice, clear ? null : _whiteChoice);
            if (!lifetime.IsCurrent || _page != Page.Seats)
            {
                return;
            }
            if (!saved)
            {
                Notice("保存失败，请检查模型配置或本机存储");
                return;
            }
            if (!start)
            {
                Notice(clear ? "已恢复使用默认模型托管" : "已保存，服务器和局域网托管将按本机棋色选择模型");
                return;
            }
            var entry = RevUI.Get<PvpEntryPanel>();
            if (entry == null)
            {
                Notice("请返回围棋入口开始自动对战");
                return;
            }
            CloseSelf();
            entry.StartModelMatch();
        }
    }
}
