using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>把原有房间快照投影到对局信息栏。不改计时器、规则或棋盘范围。</summary>
    public sealed partial class PvpPanel
    {
        /// <summary>面板持有的两组座位控件。</summary>
        private SeatDisplay _leftSeat, _rightSeat;
        /// <summary>仅对局可见的主操作底板。</summary>
        private GameObject _rail;

        /// <summary>只在快照文字或轮次变化时更新控件，避免每帧拆分相同字符串。</summary>
        private sealed class SeatDisplay
        {
            /// <summary>保存座位根以切换教学与正式对局。</summary>
            internal readonly GameObject Root;
            /// <summary>名称、时钟、提子和执色文字。</summary>
            private readonly Text _name, _time, _take, _side;
            /// <summary>上一次已应用的对局描述与轮次。</summary>
            private string _last;
            /// <summary>当前是否轮到本侧。</summary>
            private bool _active;

            /// <summary>从预制体绑定显示槽。</summary>
            internal SeatDisplay(Transform seat)
            {
                Root = seat.gameObject;
                _name = seat.Find("player").GetComponent<Text>();
                _time = seat.Find("time").GetComponent<Text>();
                _take = seat.Find("take").GetComponent<Text>();
                _side = seat.Find("color").GetComponent<Text>();
            }

            /// <summary>读取原快照独立输出的名字与第二行计时。复盘没有时钟，读秒保留剩余次数。</summary>
            internal void Paint(string name, string description, bool active)
            {
                if (_last == description && active == _active)
                {
                    return;
                }
                _last = description;
                _active = active;
                string line = description.Substring(description.IndexOf('\n') + 1);
                int cut = line.LastIndexOf("提子", System.StringComparison.Ordinal);
                string clock = cut > 0 ? line.Substring(0,cut).TrimEnd() : "";
                bool low = active && clock.StartsWith("00:") && clock.Length >= 5 &&
                    int.TryParse(clock.Substring(3,2), out int seconds) && seconds <= 30;
                var root = Root.transform;
                root.Find("Idle").gameObject.SetActive(!active);
                root.Find("Turn").gameObject.SetActive(active && !low);
                root.Find("Low").gameObject.SetActive(low);
                root.Find("Clock").gameObject.SetActive(!active && clock.Length > 0);
                root.Find("ClockLight").gameObject.SetActive(active && !low && clock.Length > 0);
                root.Find("ClockLow").gameObject.SetActive(low);
                root.Find("Captures").gameObject.SetActive(!active);
                root.Find("CapturesLight").gameObject.SetActive(active);
                Set(_name, name == "你 · 黑方" ? "你" : name == "棋盘助手 · 白方" ? "棋盘助手" : name);
                Set(_time, clock);
                Set(_take, cut >= 0 ? line.Substring(cut) : "");
                _name.color = _time.color = _take.color = active ? new Color32(255,249,223,255) : new Color32(18,63,61,255);
                _side.color = active ? new Color32(255,220,143,255) : new Color32(80,111,100,255);
            }
        }

        /// <summary>教学沿用原纵排计分文字。普通对局切回新座位，原始快照仍供诊断读取。</summary>
        private void ShowSeats(bool match)
        {
            if (_black.enabled == match)
            {
                _black.enabled = _white.enabled = !match;
            }
            Show(_leftSeat.Root,match);
            Show(_rightSeat.Root,match);
            if (!match)
            {
                Show(_rail,false);
            }
        }

        /// <summary>按实际按钮状态切换图标，断线和等待建议时保持可读。</summary>
        private static void Alternate(Button button, bool alternate)
        {
            Show(button.transform.Find("glyph").gameObject,!alternate);
            Show(button.transform.Find("alternate").gameObject,alternate);
        }
    }
}
