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
        // 首屏入口与子页控件由面板统一持有。
        private GameObject _seatEntry;
        // 仅在分席页面显示。
        private readonly List<GameObject> _seatControls = new List<GameObject>();
        // 当前是否在选择席位。
        private bool _seatMenu;
        // 下拉列表的目标棋色。
        private bool _pickBlack;
        // 两个选择框只保留本地配置标识。
        private string _blackChoice, _whiteChoice;
        // 分别展示实际站点和模型，避免同名配置混淆。
        private Text _blackLabel, _whiteLabel;
        // 活跃房间只能调整己方联机授权。
        private GameObject _startMatch;

        /// <summary>使用与普通配置相同的底板和动态列表。</summary>
        private void BuildSeatControls()
        {
            _seatEntry = Control("modelSeats", "黑白模型对战", 377, 342, 286, OpenSeats).transform.parent.gameObject;
            _extras.Clear();
            _blackLabel = Control("blackModel", "", 0, 200, 964, () => PickSeat(true));
            _whiteLabel = Control("whiteModel", "", 0, 82, 964, () => PickSeat(false));
            Control("swapModels", "交换黑白", -246, -28, 462, () =>
            {
                (_blackChoice, _whiteChoice) = (_whiteChoice, _blackChoice);
                RefreshSeats();
            });
            Control("saveModels", "保存分席", 246, -28, 462, () => SaveSeats(false, false).Forget());
            Control("clearModels", "恢复默认托管", -246, -136, 462, () => SaveSeats(false, true).Forget());
            _startMatch = Control("startModels", "保存并开始自动对战", 246, -136, 462,
                () => SaveSeats(true, false).Forget()).transform.parent.gameObject;
            _seatControls.AddRange(_extras);
            _extras.Clear();
        }

        /// <summary>复用预设页的密码框收尾，再显示两种棋色的选择。</summary>
        private void OpenSeats()
        {
            if (Service.AgentStorageBusy)
            {
                return;
            }
            var settings = Service.AgentSettings;
            if (!settings.Ready)
            {
                Notice("请先保存模型配置");
                return;
            }
            OpenPicker();
            _seatMenu = true;
            foreach (var item in _choices)
            {
                item.SetActive(false);
            }
            foreach (var item in _seatControls)
            {
                item.SetActive(true);
            }
            _startMatch.SetActive(Service.Core == null && !Service.Connected && !Service.Queued);
            ShowHeading("黑白模型", "对战");
            _blackChoice = settings.BlackId ?? settings.Active.id;
            _whiteChoice = settings.WhiteId ?? settings.Profiles.Find(item => item.id != _blackChoice)?.id ?? _blackChoice;
            RefreshSeats();
        }

        /// <summary>明确展示自动对局的付费范围及联机权限。</summary>
        private void RefreshSeats()
        {
            _blackLabel.text = SeatTitle("黑方", _blackChoice);
            _whiteLabel.text = SeatTitle("白方", _whiteChoice);
            Notice("本地自动对战消耗双方额度。联机请双方各自点击托管，仅调用本机所执颜色。");
        }

        /// <summary>只显示站点主机名，隐藏接口路径。</summary>
        private string SeatTitle(string side, string id)
        {
            var item = Service.AgentSettings.Profiles.Find(profile => profile.id == id);
            return item == null ? side + " · 请选择" : $"{side}    {item.model}    ·    {new Uri(item.url).Host}    ▼";
        }

        /// <summary>下拉框选中位置与当前棋色同步。</summary>
        private void PickSeat(bool black)
        {
            var list = Service.AgentSettings.Profiles;
            _pickBlack = black;
            ShowList(false, list.Count, list.FindIndex(item => item.id == (black ? _blackChoice : _whiteChoice)));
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
            if (!lifetime.IsCurrent || !_seatMenu)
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
