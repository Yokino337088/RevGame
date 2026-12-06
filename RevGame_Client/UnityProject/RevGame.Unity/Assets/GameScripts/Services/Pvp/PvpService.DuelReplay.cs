using System;
using System.Collections.Generic;
using RevGame.Pvp.Duel;

namespace RevGame.Pvp
{
    /// <summary>本部分集中实现对战服务中的决斗回放相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class PvpService
    {
        /// <summary>本端成功执行的连续帧。预留一分钟，长局可继续增长到录像格式的上限。</summary>
        private readonly List<DuelReplayFrame> _acceptedReplayFrames = new List<DuelReplayFrame>(60 * 1000 / DuelConfig.FrameMs);
        /// <summary>只有终局对账成功才生成元数据，重复保存始终使用同一个本地键。</summary>
        private DuelReplayInfo _replayInfo;

        /// <summary>结算按钮只在终局核对成功并握有完整帧流时启用。</summary>
        internal bool CanSaveDuelReplay => _replayInfo != null && DuelError.Length == 0 &&
            DuelHashMismatchFrame == 0 && _duelPipe != null && _acceptedReplayFrames.Count == DuelSnapshot.Frame;

        /// <summary>权威末帧核对成功时冻结列表元数据，缺帧和超限对局仍可正常结算。</summary>
        private void MarkReplayTerminal()
        {
            DuelSnapshot result = DuelSnapshot;
            if (_replayInfo != null || result.Frame == 0 || result.Frame != _acceptedReplayFrames.Count)
            {
                return;
            }
            _replayInfo = new DuelReplayInfo
            {
                id = Guid.NewGuid().ToString("N"),
                endedUtc = DateTime.UtcNow.Ticks,
                seat = (int)MySide,
                result = result.Result,
                frames = result.Frame,
                hash = result.Hash,
                black = ReplayName(BlackName),
                white = ReplayName(WhiteName)
            };
        }

        /// <summary>限制索引中的昵称长度，保留可显示的安全长度。</summary>
        private static string ReplayName(string name)
        {
            return name.Length <= 96 ? name : name.Substring(0, 96);
        }

        /// <summary>由玩家保存动作取得完整帧流的独立副本。原局随后可以退出。</summary>
        internal DuelReplayArchive GetDuelReplayForSave()
        {
            if (!CanSaveDuelReplay)
            {
                return null;
            }
            var replay = new DuelReplay(DuelId, _acceptedReplayFrames.ToArray(), _duelPipe.FirstRole, _duelPipe.SecondRole);
            return new DuelReplayArchive(_replayInfo, replay);
        }
    }
}
