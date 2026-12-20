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
        // 已经恢复的冻结末帧。前缀单独补，不参与实时帧号或原生计算。
        private int _archiveEnd;
        // 前缀的最后一条必须对上恢复时的原生世界。
        private int _archiveHash;
        // 后台一页在途，下一页从成功接纳的实际长度开始。
        private bool _archivePending;
        // 限制后台录像带宽的下次单调毫秒时刻。
        private long _archiveNext;
        // 已补回的早期录像，和战斗后缀在保存时合并。
        private readonly List<DuelReplayFrame> _archivePrefix = new List<DuelReplayFrame>();
        // 只读进度供界面解释为何还不能保存。
        internal int MissingReplayFrames => _archiveEnd - _archivePrefix.Count;

        // 只占用空闲连接额度。弱网、切换连接以及本局超过录像上限时暂停。
        private void PollArchivePrefix(long now)
        {
            if (_archivePending || MissingReplayFrames <= 0 || now < _archiveNext || _server == null ||
                !_server.CanPrefetchDuel || _server.SwitchingRoute || DuelSnapshot.Frame > DuelReplay.MaxRecordedFrames)
            {
                return;
            }
            var request = DuelRequestFor(DuelAuthority.ArchivePage);
            request.afterFrame = _archivePrefix.Count;
            request.input = Math.Min(DuelAuthority.ArchiveLimit, MissingReplayFrames);
            _archiveNext = now + 250;
            _archivePending = true;
            if (!_server.ExchangeDuel(request, AcceptArchivePage))
            {
                _archivePending = false;
            }
        }

        // 整页验证后再写入。回包失败保留原位置，不能污染输入回执或重播旧事件。
        private void AcceptArchivePage(DuelReply reply)
        {
            _archivePending = false;
            int count = Math.Min(DuelAuthority.ArchiveLimit, MissingReplayFrames);
            if (reply == null || reply.id != DuelId || !string.IsNullOrEmpty(reply.error) || count <= 0 ||
                reply.afterFrame != _archivePrefix.Count || reply.frames == null || reply.frames.Length != count * 4 + DuelRecoverySnapshot.DigestWords ||
                !DuelRecoverySnapshot.ValidDigest(reply.frames))
            {
                return;
            }
            int[] words = reply.frames;
            for (int i = 0; i < count * 4; i += 4)
            {
                if (!DuelCorePipe.ValidInput(words[i] & DuelCorePipe.InputMask) ||
                    !DuelCorePipe.ValidInput(words[i] >> DuelCorePipe.InputBits) ||
                    words[i + 2] < 0 || words[i + 3] < 0)
                {
                    return;
                }
            }
            if (count == MissingReplayFrames && words[count * 4 - 3] != _archiveHash)
            {
                return;
            }
            for (int i = 0; i < count * 4; i += 4)
            {
                _archivePrefix.Add(new DuelReplayFrame(_archivePrefix.Count + 1, words[i], words[i + 1], words[i + 2], words[i + 3]));
            }
        }

        /// <summary>只有终局对账成功才生成元数据，重复保存始终使用同一个本地键。</summary>
        private DuelReplayInfo _replayInfo;

        /// <summary>结算按钮只在终局核对成功并握有完整帧流时启用。</summary>
        internal bool CanSaveDuelReplay => _replayInfo != null && DuelError.Length == 0 &&
            DuelHashMismatchFrame == 0 && _duelPipe != null && MissingReplayFrames == 0 && _archiveEnd + _acceptedReplayFrames.Count == DuelSnapshot.Frame;

        /// <summary>权威末帧核对成功时冻结列表元数据，缺帧和超限对局仍可正常结算。</summary>
        private void MarkReplayTerminal()
        {
            DuelSnapshot result = DuelSnapshot;
            if (_replayInfo != null || result.Frame == 0 || result.Frame > DuelReplay.MaxRecordedFrames || result.Frame != _archiveEnd + _acceptedReplayFrames.Count)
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

        /// <summary>最多缓存一万二千八百帧，约二百五十 KiB。后续记录仍在保存时由原序列化器完成。</summary>
        private sealed class ReplayPreparation : Revolution.IRevFrameWork
        {
            /// <summary>只有当前局已接纳的后缀，断线补前缀的局不走提前编码。</summary>
            internal readonly List<DuelReplayFrame> Frames;
            /// <summary>分块写入独立内存，绝不访问磁盘或原生模拟器。</summary>
            private readonly System.IO.MemoryStream _stream = new System.IO.MemoryStream();
            /// <summary>写入固定长度整数，无文本编码状态。</summary>
            private readonly System.IO.BinaryWriter _writer;
            /// <summary>已封好的完整帧数。</summary>
            internal int Count;
            /// <summary>独立保留本局的成本历史。</summary>
            internal readonly Revolution.RevSliceCost Cost = new Revolution.RevSliceCost();

            /// <summary>新对局首个完整块到来后建立，不保存实盘对象。</summary>
            internal ReplayPreparation(List<DuelReplayFrame> frames)
            {
                Frames = frames;
                _writer = new System.IO.BinaryWriter(_stream);
            }

            /// <summary>每次至多写六十四帧。实际入口已确认整块存在。</summary>
            public bool Step()
            {
                int end = Count + 64;
                while (Count < end)
                {
                    DuelReplay.WriteRecord(_writer, Frames[Count++]);
                }
                return true;
            }

            /// <summary>交给独立录像的副本不受退场清理影响。</summary>
            internal byte[] Copy() => _stream.ToArray();
        }

        /// <summary>当前对局的可丢弃前缀，恢复局保持原有完整编码。</summary>
        private ReplayPreparation _preparedReplay;
        /// <summary>只读统计当前对局已预先编码的权威帧数。</summary>
        internal int PreparedReplayFrames => _preparedReplay?.Count ?? 0;

        /// <summary>在输入、确认及追帧之后尝试，落后或正在恢复时让出全部预算。</summary>
        private void PrepareReplay()
        {
            int ready = PreparedReplayFrames;
            if (_duelPipe == null || _archiveEnd != 0 || _duelRecovering || _duelWindow.MoreHistory ||
                _duelWindow.HighestSeen > DuelSnapshot.Frame || ready >= 12800 || _acceptedReplayFrames.Count < ready + 64)
            {
                return;
            }
            _preparedReplay ??= new ReplayPreparation(_acceptedReplayFrames);
            Revolution.RevFrameScheduler.Shared.RunPredicted(UnityEngine.Time.frameCount, _preparedReplay, 1, .12, _preparedReplay.Cost);
        }

        /// <summary>由玩家保存动作取得完整帧流的独立副本。原局随后可以退出。</summary>
        internal DuelReplayArchive GetDuelReplayForSave()
        {
            if (!CanSaveDuelReplay)
            {
                return null;
            }
            var frames = new DuelReplayFrame[DuelSnapshot.Frame];
            _archivePrefix.CopyTo(frames, 0);
            _acceptedReplayFrames.CopyTo(frames, _archiveEnd);
            var replay = new DuelReplay(DuelId, frames, _duelPipe.FirstRole, _duelPipe.SecondRole, _archiveEnd == 0 ? _preparedReplay?.Copy() : null);
            return new DuelReplayArchive(_replayInfo, replay);
        }
    }
}
